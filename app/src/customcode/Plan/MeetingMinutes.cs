namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class MeetingMinutes
{
    public const string Kind = "MINUTES";

    static bool Cs => false;
    static string L(string en, string cs) => en;

    public static bool UsesMeeting(DocumentTemplate t) =>
        t != null && (string.Equals((t.Kind ?? "").Trim(), Kind, StringComparison.OrdinalIgnoreCase) || UsesMeeting(t.Body));

    public static bool UsesMeeting(string body) =>
        System.Text.RegularExpressions.Regex.IsMatch(body ?? "", "\\{\\{\\s*meeting\\.", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static bool Processed(Meeting m) => m != null && (m.DigestedAt.HasValue || !string.IsNullOrWhiteSpace(m.Summary));

    public static bool CanCreate(AppDatabase db, IBusinessContext ctx, Meeting m) =>
        m != null && Processed(m) && !MeetingJobs.Busy(m) && Allowed(db, ctx, m);

    public static bool Allowed(AppDatabase db, IBusinessContext ctx, Meeting m) =>
        m != null && Scope.CanView(db, ctx, m) && Scope.InCurrentTenant(db, ctx, m)
        && (MeetingCases.First(m) != null ? CaseDocuments.CanCreate(db, ctx, Home(db, ctx, m)) : CaseDocuments.CanCreateOf(db, ctx, m));

    public static Case Home(AppDatabase db, IBusinessContext ctx, Meeting m) =>
        MeetingCases.Of(m).FirstOrDefault(c => CaseDocuments.CanCreate(db, ctx, c)) ?? MeetingCases.First(m);

    public static IQueryable<Meeting> Options(AppDatabase db, Case c)
    {
        if (c == null) return new List<Meeting>().AsQueryable();
        var cid = c.Id;
        return db.MeetingSet.Where(x => x.Projects.Any(p => p.Id == cid)).OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedDate).ToList().AsQueryable();
    }

    public static Meeting Default(AppDatabase db, Case c)
    {
        var all = Options(db, c).ToList();
        var held = all.Where(m => m.Date <= DateTime.Now).ToList();
        return held.FirstOrDefault(Processed) ?? all.FirstOrDefault(Processed) ?? held.FirstOrDefault() ?? all.FirstOrDefault();
    }

    public static bool OfProject(Meeting m, Case c) => m == null || MeetingCases.Has(m, c);

    public static string OptionLabel(Meeting m) => OptionLabel(m, Lang.Cs);

    public static string OptionLabel(Meeting m, bool cs) => m == null ? "" : ((m.Name ?? "") + " – " + Lang.Date(cs, m.Date)).Trim(' ', '–');

    public static DocumentTemplate EnsureTemplate(AppDatabase db, Tenant tenant)
    {
        var tid = tenant?.Id;
        var kind = Kind;
        var row = db.DocumentTemplateSet.Where(t => t.Tenant.Id == tid && t.Kind == kind).OrderBy(t => t.Name).FirstOrDefault();
        if (row != null) return row;
        var cs = ProjectWatch.Czech(tenant);
        return db.DocumentTemplateSet.Add(new DocumentTemplate
        {
            Tenant = tenant,
            Code = Kind,
            Kind = Kind,
            Name = "Meeting minutes",
            NumberPrefix = "MM",
            Body = BuiltInBody(cs),
        });
    }

    public static string BuiltInBody(bool cs) => ("<h2 style=\"margin:0 0 4px\">Minutes: {{meeting.name}}</h2>\n"
          + "<p style=\"color:#52606d;margin:0 0 14px\">{{document.number}} · {{meeting.date}} · project {{project.name}} · written by {{project.owner}}</p>\n"
          + "<h3>Participants</h3>\n{{meeting.participants}}\n"
          + "<h3>Summary</h3>\n{{meeting.summary}}\n"
          + "<h3>Decisions</h3>\n{{meeting.decisions}}\n"
          + "<h3>Actions</h3>\n{{meeting.actions}}\n"
          + "<h3>Next steps</h3>\n<section data-ai-field=\"next_steps\">A short list of the next steps after the meeting from its summary, decisions and actions: what, who, by when. Invent nothing.</section>\n"
          + "<p>Next meeting: {{meeting.next}}</p>");

    public static CaseDocument Create(AppDatabase db, IBusinessContext ctx, Meeting m)
    {
        if (m == null) throw new BusinessException("No meeting.");
        var home = Home(db, ctx, m);
        if (!Allowed(db, ctx, m)) throw new BusinessException("You can't make documents of this meeting.");
        var t = EnsureTemplate(db, home != null ? Scope.TenantOf(db, home) : MeetingCases.TenantOf(m) ?? Scope.TenantOf(db, m));
        db.SaveChanges();
        return CaseDocuments.Create(db, ctx, home, t, true, null, null, m);
    }

    static string D(Tenant t, DateTime? d) => Lang.Date(ProjectWatch.Czech(t), d);

    public static void AddTokens(AppDatabase db, Case c, Meeting m, IDictionary<string, string> values, IDictionary<string, string> html)
    {
        if (m == null) return;
        var t = c?.Tenant ?? m.Tenant;

        string P(string text) => "<p>" + CaseDocuments.Html(text) + "</p>";
        string List(IEnumerable<string> items, string empty)
        {
            var l = items.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            return l.Count == 0 ? P(empty) : "<ul>" + string.Concat(l.Select(x => "<li>" + CaseDocuments.Html(x) + "</li>")) + "</ul>";
        }
        values["meeting.name"] = m.Name ?? "";
        values["meeting.date"] = D(t, m.Date);
        var people = (m.Participants ?? new List<Employee>()).Where(e => e != null).OrderBy(e => e.Name).Select(e => e.Name)
            .Concat((m.ContactParticipants ?? new List<Contact>()).Where(k => k != null).OrderBy(k => k.Name)
                .Select(k => k.Name + (k.Company == null || string.IsNullOrWhiteSpace(k.Company.Name) ? "" : " (" + k.Company.Name + ")")));
        html["meeting.participants"] = List(people, "No participants recorded.");
        html["meeting.summary"] = string.IsNullOrWhiteSpace(m.Summary)
            ? P("The meeting has not been processed yet.")
            : CaseDocuments.Markdown(m.Summary);
        html["meeting.last.summary"] = string.IsNullOrWhiteSpace(m.Summary)
            ? P("The meeting has not been processed yet.")
            : "<h3>" + CaseDocuments.Html(m.Name) + " – " + D(t, m.Date) + "</h3>" + CaseDocuments.Markdown(m.Summary);
        html["meeting.decisions"] = List(Decisions(db, m), "No decisions.");
        var actions = Actions(db, m);
        html["meeting.actions"] = actions.Count == 0 ? P("No tasks.")
            : "<table><tr><th>" + CaseDocuments.Html("Who") + "</th><th>" + CaseDocuments.Html("What") + "</th><th>" + CaseDocuments.Html("By when") + "</th></tr>"
              + string.Concat(actions.Select(a => "<tr><td>" + CaseDocuments.Html(a.Who) + "</td><td>" + CaseDocuments.Html(a.What) + "</td><td>" + CaseDocuments.Html(D(t, a.Due)) + "</td></tr>")) + "</table>";
        var next = Next(db, m);
        values["meeting.next"] = next == null ? "not scheduled yet" : OptionLabel(next, ProjectWatch.Czech(t));
    }

    public static List<string> Decisions(AppDatabase db, Meeting m)
    {
        var id = m.Id; var accepted = ProposalState.ACCEPTED; var proposed = ProposalState.PROPOSED; var decision = ProposalKind.DECISION;
        var t = MeetingCases.TenantOf(m);
        return db.ProposalSet.Where(p => p.Meeting.Id == id && (p.State == accepted || p.State == proposed) && p.Kind == decision).ToList()
            .OrderBy(p => p.State == accepted ? 0 : 1).ThenBy(p => p.DecidedAt ?? p.CreatedDate)
            .Select(p => (p.Title ?? "") + (p.State == accepted ? "" : ToConfirm(t))).ToList();
    }

    static string ToConfirm(Tenant t) => " (to be confirmed)";

    public sealed class Action { public string Who = "", What = ""; public DateTime? Due; }

    public static List<Action> Actions(AppDatabase db, Meeting m)
    {
        var id = m.Id; var accepted = ProposalState.ACCEPTED; var proposed = ProposalState.PROPOSED; var task = ProposalKind.TASK;
        var t = MeetingCases.TenantOf(m);
        return db.ProposalSet.Where(p => p.Meeting.Id == id && (p.State == accepted || p.State == proposed) && p.Kind == task).ToList()
            .OrderBy(p => p.DecidedAt ?? p.CreatedDate).Select(p =>
            {
                var (w, due) = Proposals.TaskAndDue(db, p);
                if (p.State != accepted)
                    return new Action { Who = PayloadText(p, "owner"), What = (p.Title ?? "") + ToConfirm(t), Due = due };
                var what = w == null ? (p.Title ?? "") : ((w.Code ?? "") + " " + (w.Name ?? "")).Trim();
                return new Action { Who = MeetingPromises.Who(w), What = what, Due = w?.DueDate ?? due };
            })
            .OrderBy(a => a.Due ?? DateTime.MaxValue).ToList();
    }

    static string PayloadText(Proposal p, string key)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(string.IsNullOrWhiteSpace(p.Payload) ? "{}" : p.Payload);
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object && doc.RootElement.TryGetProperty(key, out var v)
                && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? "" : "";
        }
        catch (System.Text.Json.JsonException) { return ""; }
    }

    public static Meeting Next(AppDatabase db, Meeting m)
    {
        var cids = MeetingCases.Of(m).Select(c => c.Id).ToList();
        if (cids.Count == 0) return null;
        var id = m.Id; var date = m.Date;
        return db.MeetingSet.Where(x => x.Projects.Any(c => cids.Contains(c.Id)) && x.Id != id && x.Date > date).OrderBy(x => x.Date).FirstOrDefault();
    }

    public static string AiContext(AppDatabase db, Meeting m)
    {
        if (m == null) return "";
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Meeting: {m.Name} ({m.Date:yyyy-MM-dd})");
        var people = (m.Participants ?? new List<Employee>()).Select(e => e?.Name).Concat((m.ContactParticipants ?? new List<Contact>()).Select(k => k?.Name)).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        sb.AppendLine("Participants: " + string.Join(", ", people));
        if (!string.IsNullOrWhiteSpace(m.Summary)) sb.AppendLine("Summary:\n" + m.Summary.Trim());
        var decisions = Decisions(db, m);
        if (decisions.Count > 0) sb.AppendLine("Decisions:\n" + string.Join("\n", decisions.Select(x => "- " + x)));
        var actions = Actions(db, m);
        if (actions.Count > 0) sb.AppendLine("Actions:\n" + string.Join("\n", actions.Select(a => $"- {a.What}; {a.Who}; {a.Due:yyyy-MM-dd}")));
        var transcript = (m.Transcript ?? "").Trim();
        if (transcript != "") sb.AppendLine("Transcript:\n" + (transcript.Length > 12000 ? transcript.Substring(0, 12000) + " …" : transcript));
        return sb.ToString();
    }

    public static void AddSamples(Tenant tenant, IDictionary<string, string> values, IDictionary<string, string> html)
    {

        values["meeting.name"] = "Weekly project meeting";
        values["meeting.date"] = D(tenant, DateTime.Today);
        values["meeting.next"] = "Weekly project meeting" + " – " + D(tenant, DateTime.Today.AddDays(7));
        html["meeting.participants"] = "<ul><li>" + CaseDocuments.Html("Project manager") + "</li><li>" + CaseDocuments.Html("Team member") + "</li></ul>";
        html["meeting.summary"] = "<p>" + CaseDocuments.Html("The summary of the meeting.") + "</p>";
        html["meeting.decisions"] = "<ul><li>" + CaseDocuments.Html("Sample decision") + "</li></ul>";
        html["meeting.actions"] = "<table><tr><th>" + CaseDocuments.Html("Who") + "</th><th>" + CaseDocuments.Html("What") + "</th><th>" + CaseDocuments.Html("By when") + "</th></tr><tr><td>"
            + CaseDocuments.Html("Team member") + "</td><td>T1 " + CaseDocuments.Html("Sample task") + "</td><td>" + D(tenant, DateTime.Today.AddDays(7)) + "</td></tr></table>";
    }
}
