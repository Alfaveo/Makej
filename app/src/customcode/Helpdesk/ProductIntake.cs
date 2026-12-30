namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

public static class ProductIntake
{
    public const string TokenNamePrefix = "Helpdesk:";
    private static readonly Regex Email = new Regex(@"^[^@\s<>]+@[^@\s<>]+\.[^@\s<>]+$");

    public static DataResult Handle(AppDatabase db, IBusinessContext ctx, string data)
    {
        var watch = Stopwatch.StartNew();
        AgentApi.Caller caller = null;
        var externalId = "";
        try
        {
            caller = AgentApi.CallerOf(db, ctx, TokenNamePrefix);
            var payload = AgentApi.ParseObject(data);
            AgentApi.Throttle(caller.Token.Id, true);
            var result = Create(db, caller, payload, out externalId);
            db.SaveChanges();
            Log(caller, externalId, "ok", watch);
            return DataResult.CommandJson(result, true, "ok");
        }
        catch (AgentApi.ApiError e)
        {
            Log(caller, externalId, e.Code, watch);
            return AgentApi.Fail(e.Code, e.Message, e.Field, e.Details, null);
        }
        catch (BusinessException e)
        {
            Log(caller, externalId, "CONFLICT", watch);
            return AgentApi.Fail("CONFLICT", e.Message, null, null, null);
        }
        catch (Exception e)
        {
            App.Log.Error($"[Helpdesk intake] {externalId} failed: {e.GetType().Name}", e);
            Log(caller, externalId, "INTERNAL", watch);
            return AgentApi.Fail("INTERNAL", "Internal error (" + e.GetType().Name + ").", null, null, null);
        }
    }

    private static void Log(AgentApi.Caller c, string externalId, string outcome, Stopwatch watch) =>
        App.Log.Info($"[Helpdesk intake] token={c?.Prefix ?? "-"} {(externalId == "" ? "-" : externalId)} {outcome} {watch.ElapsedMilliseconds}ms");

    private static object Create(AppDatabase db, AgentApi.Caller c, AgentApi.Obj p, out string externalId)
    {
        p.Only("application", "subject", "description", "requesterEmail", "requesterName", "externalId", "externalUrl", "kind");
        externalId = (p.Str("externalId", 100) ?? "").Trim();
        var subject = (p.Str("subject", 200) ?? "").Trim();
        var description = (p.Str("description", AgentApi.MaxNote) ?? "").Trim();
        if (subject == "" && description == "") throw AgentApi.Bad("subject or description is required.", "subject");
        var email = (p.Str("requesterEmail", 200) ?? "").Trim();
        if (email != "" && !Email.IsMatch(email)) throw AgentApi.Bad("requesterEmail is not an e-mail address.", "requesterEmail");
        var name = Regex.Replace((p.Str("requesterName", 200) ?? "").Trim(), "[<>\"\n\r]", "");
        var url = (p.Str("externalUrl", 500) ?? "").Trim();
        if (url != "" && !Regex.IsMatch(url, "^https?://", RegexOptions.IgnoreCase)) throw AgentApi.Bad("externalUrl must be an http(s) link.", "externalUrl");
        RequestKind kind = null;
        if (p.Has("kind"))
        {
            var code = p.Str("kind").Trim();
            kind = new[] { RequestKind.BUG, RequestKind.CHANGE, RequestKind.QUESTION }.FirstOrDefault(k => string.Equals(k.Code, code, StringComparison.OrdinalIgnoreCase))
                ?? throw AgentApi.Bad("kind: BUG, CHANGE or QUESTION.", "kind");
        }
        var application = AgentApi.ApplicationOf(db, c.Tenant, p.Str("application"), "application");
        if (application.AppStatus == AppStatus.CLOSED) throw AgentApi.Err("CONFLICT", $"The application '{application.Name}' is closed.", "application");
        if (application.Company == null) throw AgentApi.Err("CONFLICT", $"The application '{application.Name}' has no company.", "application");

        var reference = externalId;
        if (reference != "")
        {
            var existing = Scope.TenantProjects(db, c.Tenant, db.CaseSet).FirstOrDefault(x => x.ExternalRef == reference);
            if (existing != null) return Result(db, existing, false);
        }

        var sender = email == "" ? (name == "" ? "product user" : name) : name == "" ? email : $"{name} <{email}>";
        var body = (description == "" ? "" : string.Concat(description.Replace("\r", "").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => "<p>" + WebUtility.HtmlEncode(x.Trim()).Replace("\n", "<br>") + "</p>")))
            + "<p style=\"color:#6b7280\">" + WebUtility.HtmlEncode($"Reported in {application.Name} by {sender}")
            + (url == "" ? "" : $" (<a href=\"{WebUtility.HtmlEncode(url)}\">{WebUtility.HtmlEncode(url)}</a>)") + ".</p>";

        if (Requests.On(db, c.Tenant))
        {
            if (reference != "")
            {
                var had = db.RequestSet.Where(x => x.ExternalRef == reference).ToList().FirstOrDefault(x => x.Tenant?.Id == c.Tenant?.Id);
                if (had != null) return RequestResult(db, had, false);
            }
            var r = Requests.Create(db, c.Tenant, application.Company, application, null, email, name, subject == "" ? WorkItemInbox.Plain(description, 80) : subject, body,
                CustomerComms.SourceProduct, DateTime.Now, externalRef: externalId == "" ? null : externalId);
            return RequestResult(db, r, true);
        }

        var project = Intake.CreateRequest(db, application, null, sender, subject == "" ? WorkItemInbox.Plain(description, 80) : subject, body, kind,
            Intake.SourceManual, DateTime.Now, externalRef: externalId == "" ? null : externalId);
        project.RequestSource = CustomerComms.SourceProduct;
        project.ProjectSource = ProjectSettings.SourceOf(db, project.Tenant, CustomerComms.SourceProduct) ?? project.ProjectSource;
        HelpdeskTriage.AfterIntake(db, project, HelpdeskTriage.TriggerProduct);
        db.SaveChanges();
        var pid = project.Id;
        var customer = MessageType.CUSTOMER;
        var first = db.CaseMessageSet.Where(m => m.Case.Id == pid && m.Type == customer).ToList().FirstOrDefault();
        if (first != null) WorkItemInbox.CustomerMessage(db, project, first);
        var mailed = email != "" && CustomerComms.Notify(db, project, CustomerComms.Received);
        App.Log.Info($"[Helpdesk intake] request {project.Number} '{project.Name}' in '{application.Name}' ({project.ProjectBilling?.Code}){(mailed ? ", received notice mailed" : email == "" ? ", no requester e-mail" : "")}.");
        return Result(db, project, true);
    }

    private static object RequestResult(AppDatabase db, Request r, bool created) => new
    {
        created,

        projectId = Requests.ProjectOf(r)?.Id,
        number = r.Number,
        status = r.State?.Code,
        requestUrl = Requests.ProjectOf(r) == null ? "" : CustomerComms.RequestUrl(db, Requests.ProjectOf(r)),
    };

    private static object Result(AppDatabase db, Case p, bool created) => new
    {
        created,
        projectId = p.Id,
        number = p.Number,
        status = p.Status?.Code,
        requestUrl = CustomerComms.RequestUrl(db, p),
    };
}
