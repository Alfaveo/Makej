namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class TemplatePreview
{

    public static Tenant TenantFor(AppDatabase db, IBusinessContext ctx, DocumentTemplate t) =>
        TenantContext.Current(db, ctx) ?? t?.Tenant;

    public static Case Project(AppDatabase db, IBusinessContext ctx, DocumentTemplate t)
    {
        if (t == null) return null;
        var tenant = TenantFor(db, ctx, t);
        var cases = Scope.TenantProjects(db, tenant, db.CaseSet);
        if (t.Process != null)
        {
            var pid = t.Process.Id;

            return cases.Where(c => c.Process != null && (c.Process.Id == pid || (c.Process.BasedOn != null && c.Process.BasedOn.Id == pid))).OrderByDescending(c => c.CreatedDate).ThenByDescending(c => c.Id).FirstOrDefault();
        }
        return cases.Where(c => c.Process != null && c.Process.ProjectManagement).OrderByDescending(c => c.CreatedDate).ThenByDescending(c => c.Id).FirstOrDefault()
            ?? cases.OrderByDescending(c => c.CreatedDate).ThenByDescending(c => c.Id).FirstOrDefault();
    }

    public static string Source(AppDatabase db, IBusinessContext ctx, DocumentTemplate t)
    {

        var c = Project(db, ctx, t);
        if (c == null)
            return ("Sample data (the company has no project" + (t?.Process != null ? " with the template's process" : "") + " yet). The AI sections show their hint only; the preview refreshes on save.");
        var name = ((c.Number ?? "") + " " + (c.Name ?? "")).Trim();
        return ("Data of the newest project " + name + ". The AI sections show their hint only (no AI call); the preview refreshes on save.");
    }

    public static string Html(AppDatabase db, IBusinessContext ctx, DocumentTemplate t)
    {
        if (t == null) return "";
        var tenant = TenantFor(db, ctx, t);
        var c = Project(db, ctx, t);
        using (CaseDocuments.InTenantLanguage(c?.Tenant ?? tenant))
        {
            var prefix = string.IsNullOrWhiteSpace(t.NumberPrefix) ? "DOC" : t.NumberPrefix.Trim().TrimEnd('-');
            Dictionary<string, string> tokens;
            Dictionary<string, string> html;
            string number;
            if (c != null)
            {
                var cid = c.Id;
                number = $"{prefix}-{db.CaseDocumentSet.Count(d => d.Case.Id == cid && d.Number.StartsWith(prefix)) + 1:000}";
                tokens = CaseDocuments.Tokens(c);
                html = CaseDocuments.HtmlTokens(db, ctx, c);
                var period = TaskReports.Period(null, null, DateTime.Today);
                TaskReports.AddTokens(db, c, period.From, period.To, tokens, html);
                MeetingMinutes.AddTokens(db, c, MeetingMinutes.Default(db, c), tokens, html);
            }
            else
            {
                number = prefix + "-001";
                (tokens, html) = Sample(tenant);
                MeetingMinutes.AddSamples(tenant, tokens, html);
            }
            tokens["document.number"] = number;
            var body = CaseDocuments.Fill(t.Body, tokens, html);
            var label = "AI will fill in:";
            body = CaseDocuments.ReplaceSections(body, (name, hint) =>
                "<div class=\"jv-ai-placeholder\"><span class=\"jv-ai-label\">" + CaseDocuments.Html(label) + "</span> " + hint + "</div>");
            return DocLook.IsWholePage(body) ? body : DocLook.Wrap(tenant, t.Name, number, body);
        }
    }

    public static string Css(AppDatabase db, IBusinessContext ctx, DocumentTemplate t)
    {
        const string placeholder = ".jv-ai-placeholder{color:#6b7280;font-style:italic;background:#f9fafb;border-left:3px solid #d1d5db;padding:4px 10px;margin:6px 0}"
            + ".jv-ai-label{font-weight:600}";
        if (t == null) return "";
        if (DocLook.IsWholePage(t.Body)) return placeholder;
        return CaseDocuments.BaseCss + LoadUi.Css + DocLook.Css(TenantFor(db, ctx, t)) + placeholder;
    }

    static (Dictionary<string, string> Values, Dictionary<string, string> Html) Sample(Tenant tenant)
    {

        var today = DateTime.Today;
        var cz = ProjectWatch.Czech(tenant);
        var d = Lang.Date(cz, today);
        var period = TaskReports.Period(null, null, today);
        var values = new Dictionary<string, string>
        {
            ["case.name"] = "Sample project", ["case.number"] = "P-001", ["case.goal"] = "The project's goal",
            ["case.sponsor"] = "Sponsor", ["company"] = "Customer Ltd.", ["product"] = "Product",
            ["owner"] = "Project manager", ["today"] = d, ["promised"] = Lang.Date(cz, today.AddMonths(2)),
            ["document.date"] = d, ["week"] = Lang.WeekYear(cz, today),
            ["period"] = TaskReports.PeriodText(tenant, period.From, period.To),
            ["period.from"] = Lang.Date(cz, period.From), ["period.to"] = Lang.Date(cz, period.To),
        };
        foreach (var k in new[] { "name", "number", "goal", "sponsor" }) values["project." + k] = values["case." + k];
        values["project.owner"] = values["owner"];
        values["project.deputy"] = "Deputy";
        string Table(string[] head, string[] row) =>
            "<table><tr>" + string.Concat(head.Select(h => "<th>" + CaseDocuments.Html(h) + "</th>")) + "</tr><tr>"
            + string.Concat(row.Select(x => "<td>" + CaseDocuments.Html(x) + "</td>")) + "</tr></table>";
        string List(string item) => "<ul><li>" + CaseDocuments.Html(item) + "</li></ul>";
        var html = new Dictionary<string, string>
        {
            ["milestones.table"] = Table(new[] { "Milestone", "Due", "Forecast", "Reserve", "State" }, new[] { "M1 " + "Milestone", d, d, "5", "on track" }),
            ["risks.table"] = Table(new[] { "Risk", "Level", "Mitigation", "Owner" }, new[] { "Sample risk", "Medium", "Mitigation", "Owner" }),
            ["tasks.open.table"] = Table(new[] { "Task", "Assignee", "Due", "State" }, new[] { "T1 " + "Sample task", "Assignee", d, "In progress" }),
            ["tasks.critical.table"] = Table(new[] { "Task", "Assignee", "Due", "Reserve (working days)" }, new[] { "T1 " + "Sample task", "Assignee", d, "0" }),
            ["tasks.done.list"] = List("T0 " + "Finished task"),
            ["decisions.list"] = List("Sample decision"),
            ["handoffs.table"] = "",
            ["capacity.table"] = "",
            ["meeting.last.summary"] = "<p>" + CaseDocuments.Html("The summary of the last meeting.") + "</p>",
            ["tasks.period.table"] = Table(new[] { "Code", "Task", "Assignee", "Due", "State" },
                new[] { "T1", "Sample task", "Assignee", d, "In progress" }),
            ["tasks.period.done.list"] = List("T0 " + "Finished task"),
        };
        return (values, html);
    }
}
