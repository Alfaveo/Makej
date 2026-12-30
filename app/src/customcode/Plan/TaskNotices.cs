namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;

public static class TaskNotices
{
    static string L(Tenant t, string en, string cs) => ProjectWatch.L(t, en, cs);
    static string E(string s) => WebUtility.HtmlEncode(s ?? "");
    static string D(Tenant t, DateTime? d) => d.HasValue ? Lang.Date(Lang.CsOf(t), d.Value) : "–";

    public static string Actor(IBusinessContext ctx) =>
        ctx?.User == null || TenantContext.IsTechnical(ctx) ? "" : ctx.User.Id.ToString();

    public static string ActorName(IBusinessContext ctx) => ctx?.User == null || TenantContext.IsTechnical(ctx) ? "" : ctx.User.Name ?? "";

    public static bool IsOwn(string actorId, string recipientAccountId) =>
        !string.IsNullOrWhiteSpace(actorId) && !string.IsNullOrWhiteSpace(recipientAccountId)
        && string.Equals(actorId.Trim(), recipientAccountId.Trim(), StringComparison.OrdinalIgnoreCase);

    static Tenant TenantOf(AppDatabase db, WorkItem w) => w?.Tenant;

    public static string Row(Tenant t)
    {
        if (t == null) return "";
        return t.TaskChangeMail
            ? "● Instant mail to the assignee and co-owners when somebody else moves the due date of their task or assigns a task to them (with the reason). On."
            : "○ Instant mail about a moved due date or a new task. Off: people learn it from the daily summary.";
    }

    public static string Shifted(AppDatabase db, WorkItemShift s, string actorId, string actorName)
    {
        var w = s?.WorkItem;
        if (w == null || s.FromDate == s.ToDate) return "";
        var t = TenantOf(db, w);
        var why = string.IsNullOrWhiteSpace(s.Reason) ? "no reason given" : s.Reason.Trim();
        var people = new List<Employee>();
        if (w.Assignee != null) people.Add(w.Assignee);
        people.AddRange((w.CoOwnerPeople ?? new List<Employee>()).Where(e => e != null));
        return Send(db, w, t, people, actorId, actorName,
            who => $"Makej: due date moved – {DailySummaryMail.TaskLabel(w)}",
            who => $"{who} moved the due date of your task:",
            e => $"{D(t, s.FromDate)} → {D(t, s.ToDate)} · {why}");
    }

    public static string Assigned(AppDatabase db, WorkItem w, Employee person, bool asCoOwner, string actorId, string actorName)
    {
        if (w == null || person == null) return "";
        var t = TenantOf(db, w);
        return Send(db, w, t, new List<Employee> { person }, actorId, actorName,
            who => $"Makej: a task for you – {DailySummaryMail.TaskLabel(w)}",
            who => asCoOwner ? $"{who} made you a co-owner of a task:"
                             : $"{who} assigned a task to you:",
            e => $"{(asCoOwner ? "co-owner" : "you solve it")} · {"due"} {D(t, w.DueDate)}");
    }

    static string Send(AppDatabase db, WorkItem w, Tenant t, List<Employee> people, string actorId, string actorName,
        Func<string, string> subject, Func<string, string> intro, Func<Employee, string> note)
    {
        if (t == null || !t.TaskChangeMail) return "off";
        if (WorkItems.Importing || DataImport.IsImported(w.Id) || !WorkItems.IsWork(w) || !WorkItems.IsOpen(w)) return "skipped";
        if (string.IsNullOrWhiteSpace(actorId)) return "no person changed it";
        var to = people.Where(e => e != null && e.Status == EmployeeStatus.ACTIVE && !e.DailySummaryOff)
            .GroupBy(e => e.Id).Select(g => g.First())
            .Where(e => !IsOwn(actorId, e.Account?.Id.ToString()))
            .Select(e => (Person: e, Email: DailySummaryMail.EmailOf(e, t))).Where(x => x.Email != "").ToList();
        if (to.Count == 0) return "nobody to notify";
        var mailer = Util.SmtpMailer.OrWarn(t, "Task notice " + DailySummaryMail.TaskLabel(w));
        if (mailer == null) return "no mail";
        var who = string.IsNullOrWhiteSpace(actorName) ? "Somebody" : actorName.Trim();
        var sent = new List<string>();
        foreach (var (e, email) in to)
        {
            try
            {
                mailer.SendHtmlEmail(email, subject(who), Html(t, e, intro(who), DailySummaryMail.TaskLine(w, note(e))));
                sent.Add(e.Name);
            }
            catch (Exception ex) { App.Log.Warning($"[Notice] {t.Code} {e.Name}: not sent - {ex.Message} {ex.InnerException?.Message}"); }
        }
        var text = $"{t.Code} {DailySummaryMail.TaskLabel(w)}: notice to {string.Join(", ", sent)}";
        App.Log.Info("[Notice] " + text);
        return text;
    }

    static string Html(Tenant t, Employee e, string intro, DailySummaryMail.Line line)
    {
        var sb = new StringBuilder();
        sb.Append("<div style=\"font-family:Segoe UI,Helvetica,Arial,sans-serif;font-size:14px;color:#1f2937;line-height:1.45\">");
        sb.Append("<p style=\"margin:0 0 12px\">").Append(E($"Hello {e?.Name},")).Append("</p>");
        sb.Append("<p style=\"margin:0 0 12px;color:#4b5563\">").Append(E(intro)).Append("</p>");
        DailySummaryMail.AppendLines(sb, t, new List<DailySummaryMail.Line> { line });
        sb.Append("<p style=\"margin:24px 0 0;color:#9ca3af;font-size:12px\">").Append(E($"Makej ({t?.Name}) sends this notice at once when somebody else changes your task. You can turn it off in your personal data (No daily summary e-mail) – it turns off the daily summary too.")).Append("</p>");
        sb.Append("</div>");
        return AppTemplates.MasterTemplate.Render(sb.ToString());
    }
}
