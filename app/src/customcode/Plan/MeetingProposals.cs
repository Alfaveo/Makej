namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public static class MeetingProposals
{
    static string L(string en, string cs) => Lang.L(en, cs);

    public static bool CanCreateProjects(AppDatabase db, IBusinessContext ctx) =>
        Access.Can(ctx, db, Permission.PlanWrite) && Access.CanWrite(db, ctx) && !Access.IsExternal(db, ctx) && Access.IsManager(db, ctx);

    public static string Name(Proposal p) => Read(p, e => Proposals.Any(e, "name", "title")) is string n && n != "" ? n : p?.Title ?? "";
    public static string Sponsor(Proposal p) => Read(p, e => Proposals.Str(e, "sponsor")) ?? "";
    public static string Goal(Proposal p) => Read(p, e => Proposals.Str(e, "goal")) ?? "";
    public static string Reason(Proposal p) => Read(p, e => Proposals.Any(e, "reason", "note")) ?? "";

    static T Read<T>(Proposal p, Func<JsonElement, T> read)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(p?.Payload) ? "{}" : p.Payload);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? read(doc.RootElement) : default;
        }
        catch (JsonException) { return default; }
    }

    static Product ProductFor(AppDatabase db, IBusinessContext ctx, Proposal p, Tenant tenant, string named)
    {
        var apps = Scope.Applications(db, ctx, db.ProductSet).OrderBy(x => x.Name).ToList().Where(x => DbHelper.CanAddProject(db, ctx, x)).ToList();
        if (!string.IsNullOrWhiteSpace(named))
        {
            var n = named.Trim().ToLowerInvariant();
            var hit = apps.FirstOrDefault(x => (x.Name ?? "").Trim().ToLowerInvariant() == n) ?? apps.FirstOrDefault(x => (x.Name ?? "").ToLowerInvariant().Contains(n) || n.Contains((x.Name ?? "").ToLowerInvariant()));
            if (hit != null) return hit;
        }
        var simple = ProjectsUi.DefaultProduct(db, ctx);
        if (simple != null) return simple;
        var fromMeeting = MeetingCases.Of(p.Meeting).Select(c => c.Product).FirstOrDefault(x => x != null && apps.Any(a => a.Id == x.Id));
        if (fromMeeting != null) return fromMeeting;
        return apps.FirstOrDefault() ?? ProjectsUi.EnsureDefaultProduct(db, tenant);
    }

    public static Case CreateProject(AppDatabase db, IBusinessContext ctx, Proposal p, JsonElement e)
    {
        var tenant = p.Tenant ?? MeetingCases.TenantOf(p.Meeting) ?? TenantContext.Current(db, ctx);
        if (!Access.CanWrite(db, ctx) || Access.IsExternal(db, ctx) || (tenant != null && !Scope.IsCurrentTenant(db, ctx, tenant)))
            throw new BusinessException("You cannot create a project in this company.");
        var name = Proposals.Any(e, "name", "title");
        if (name == "") name = p.Title ?? "";
        if (string.IsNullOrWhiteSpace(name)) throw new BusinessException("The new project has no name.");
        var product = ProductFor(db, ctx, p, tenant, Proposals.Any(e, "application", "product"))
            ?? throw new BusinessException("There is no product to create the project in; create it with New project.");
        if (!DbHelper.CanAddProject(db, ctx, product) && !Access.IsManager(db, ctx))
            throw new BusinessException("You cannot create a project here.");
        var owner = Proposals.PersonOf(db, null, Proposals.Any(e, "owner", "leader", "manager"));
        if (owner != null && !Load.PeopleOf(db, tenant).Any(x => x.Id == owner.Id)) owner = null;
        owner ??= TenantContext.EmployeeOf(db, ctx);
        var request = Proposals.Any(e, "request", "originalRequest");
        if (request == "") request = p.Quote ?? "";
        var start = Proposals.AnyDate(e, "start", "startDate");
        var finish = Proposals.AnyDate(e, "finish", "end", "due", "dueDate");
        var c = db.CaseSet.Add(new Case
        {
            Tenant = tenant,
            Name = name.Trim(),
            Product = product,
            Company = product.Company ?? ProjectsUi.OwnCompany(db, ctx),
            Owner = owner,
            BillingType = Billing.Resolve(product, null),
            Goal = Proposals.Str(e, "goal"),
            Sponsor = Proposals.Str(e, "sponsor"),
            OriginalRequest = string.IsNullOrWhiteSpace(request) ? "" : "<p>" + System.Net.WebUtility.HtmlEncode(request.Trim()) + "</p>",
            EstimatedStart = start ?? DateTime.Today,
            EstimatedFinish = finish,
            RequestSource = "MEETING",
        });

        ProjectSettings.FromLegacy(db, c);
        NumberSeriesService.AssignProjectNumber(db, c);
        db.SaveChanges();
        CaseProcesses.Ensure(db, c);
        var from = p.Meeting != null ? "From the meeting " + p.Meeting.Name + " (" + Lang.Date(p.Meeting.Date) + ")" : "From a proposal";
        CaseEvents.Record(db, c, CaseEventKind.NOTE, "", "Project created from a proposal",
            from + (string.IsNullOrWhiteSpace(p.Quote) ? "" : ": \"" + p.Quote.Trim() + "\""), p.Source ?? "AI");
        if (p.Meeting != null) MeetingCases.Add(p.Meeting, c);
        return c;
    }

    public static int MoveToNewProject(AppDatabase db, Proposal p, string reference, Case made)
    {
        if (p?.Meeting == null || made == null) return 0;
        var mid = p.Meeting.Id; var pid = p.Id; var proposed = ProposalState.PROPOSED;
        var waiting = db.ProposalSet.Where(x => x.Meeting.Id == mid && x.Id != pid && x.State == proposed && x.Case == null).ToList();
        var r = (reference ?? "").Trim().ToLowerInvariant();
        var name = (made.Name ?? "").Trim().ToLowerInvariant();
        var n = 0;
        foreach (var x in waiting.Where(x => x.Kind != ProposalKind.PROJECT))
        {
            var said = (Read(x, e => Proposals.Any(e, "newProject")) ?? "").Trim().ToLowerInvariant();
            var project = (Read(x, e => Proposals.Any(e, "project")) ?? "").Trim().ToLowerInvariant();
            if ((r != "" && said == r) || (said != "" && said == name) || (project != "" && project == name))
            {
                x.Case = made;
                n++;
            }
        }
        return n;
    }

    public static List<(string Label, string Value)> Lines(ProposalEdit.Shape s)
    {
        var list = new List<(string, string)>();
        if (s?.Proposal == null) return list;
        string Get(params string[] keys)
        {
            try
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(s.Payload) ? "{}" : s.Payload);
                return doc.RootElement.ValueKind == JsonValueKind.Object ? Proposals.Any(doc.RootElement, keys) : "";
            }
            catch (JsonException) { return ""; }
        }
        if (s.Kind == ProposalKind.PROJECT)
        {
            list.Add(("", Get("name", "title") is string n && n != "" ? n : s.Proposal.Title ?? ""));
            list.Add(("Leader", Get("owner", "leader", "manager")));
            list.Add(("Sponsor", Get("sponsor")));
            list.Add(("Goal", Get("goal")));
            var start = Get("start", "startDate"); var finish = Get("finish", "end", "due", "dueDate");
            list.Add(("Start – end", start == "" && finish == "" ? "" : Day(start) + " – " + Day(finish)));
            list.Add(("Original request", Get("request", "originalRequest")));
        }
        else if (s.Kind == ProposalKind.REOPEN)
        {
            list.Add(("", s.Case == null ? "No project (choose it below)" : WorkItemInbox.ProjectLabel(s.Case)));
            list.Add(("State", s.Case == null ? "" : (s.Case.Status?.Name ?? "") + " → " + CaseStatus.OPEN.Name));
            list.Add(("Reason", Get("reason", "note")));
        }
        return list.Where(x => !string.IsNullOrWhiteSpace(x.Item2)).ToList();
    }

    static string Day(string iso) => DateTime.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? Lang.Date(d) : "…";
}
