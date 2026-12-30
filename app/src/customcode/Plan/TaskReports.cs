namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public static class TaskReports
{
    public const string Kind = "TASK_REPORT";
    public const int DefaultDays = 7;

    public static bool IsTaskReport(DocumentTemplate t) => t != null && IsTaskReportKind(t.Kind);

    public static bool IsTaskReport(CaseDocument d) => d != null && IsTaskReportKind(d.Kind);

    public static bool IsTaskReportKind(string kind)
    {
        var k = (kind ?? "").Trim();
        return string.Equals(k, Kind, StringComparison.OrdinalIgnoreCase)

            || string.Equals(k, "Current tasks report", StringComparison.OrdinalIgnoreCase);
    }

    public static string KindLabel(string kind)
    {
        var k = (kind ?? "").Trim();
        if (k == "") return "";
        var known = DocumentKind.AllEntries.FirstOrDefault(e => string.Equals(e.Code, k, StringComparison.OrdinalIgnoreCase));
        if (known != null) return known.Name;

        switch (k.ToUpperInvariant())
        {
            case "STATUS_REPORT": return "Project status";
            case "TEST_PROTOCOL": return "Test protocol";
            case "MINUTES": return "Meeting minutes";
            case "OFFER": return "Offer";
            case "HANDOVER": return "Hand-over protocol";
        }
        var words = k.Replace('_', ' ').Replace('-', ' ').ToLowerInvariant().Trim();
        return words.Length == 0 ? "" : char.ToUpperInvariant(words[0]) + words.Substring(1);
    }

    public static (DateTime From, DateTime To) Period(DateTime? from, DateTime? to, DateTime today)
    {
        var a = (from ?? today).Date;
        var b = (to ?? a.AddDays(DefaultDays)).Date;
        return b < a ? (b, a) : (a, b);
    }

    public static bool InPeriod(WorkItem w, DateTime from, DateTime to)
    {
        if (!WorkItems.IsWork(w) || !WorkItems.IsOpen(w)) return false;
        if (w.State == WorkItemState.IN_PROGRESS || w.State == WorkItemState.WAITING) return true;
        var due = w.DueDate?.Date;
        return due.HasValue && due.Value <= to.Date;
    }

    public static bool IsCritical(WorkItem w, DateTime today) => w.Critical || (w.DueDate.HasValue && w.DueDate.Value.Date < today.Date);

    public static List<WorkItem> Order(IEnumerable<WorkItem> tasks, DateTime today) =>
        tasks.OrderBy(w => IsCritical(w, today) ? 0 : 1).ThenBy(w => w.DueDate ?? DateTime.MaxValue).ThenBy(w => ActionList.CodeKey(w.Code)).ToList();

    public static List<WorkItem> Current(AppDatabase db, Case c, DateTime from, DateTime to, DateTime today) =>
        Order(ProjectPlan.Tasks(db, c).Where(w => InPeriod(w, from, to)), today);

    public static List<WorkItem> Done(AppDatabase db, Case c, DateTime from, DateTime to) =>
        ProjectPlan.Tasks(db, c).Where(w => WorkItems.IsWork(w) && w.State == WorkItemState.DONE && w.ClosedAt.HasValue
            && w.ClosedAt.Value.Date >= from.Date && w.ClosedAt.Value.Date <= to.Date)
            .OrderBy(w => w.ClosedAt).ThenBy(w => ActionList.CodeKey(w.Code)).ToList();

    static string D(Tenant t, DateTime? d) => Lang.Date(Lang.CsOf(t), d);

    public static string PeriodText(Tenant t, DateTime from, DateTime to) => D(t, from) + " – " + D(t, to);

    static List<WorkItemShift> Shifts(WorkItem w) => (w.Shifts ?? new List<WorkItemShift>()).OrderBy(s => s.CreatedDate).ToList();

    static string CoOwners(WorkItem w) => string.Join(", ", (w.CoOwnerPeople ?? new List<Employee>()).OrderBy(e => e.Name)
        .Where(e => e != null && (w.Assignee == null || e.Id != w.Assignee.Id)).Select(e => e.Name));

    static string ShiftText(Tenant t, WorkItem w)
    {
        var n = Shifts(w).Count;
        var original = w.OriginalDueDate.HasValue && w.OriginalDueDate != w.DueDate ? w.OriginalDueDate : null;
        if (n == 0 && original == null) return "";
        var s = n + "×";
        return original == null ? s : s + " (" + "originally " + D(t, original) + ")";
    }

    public static string WaitingText(Tenant t, WorkItem w)
    {
        var parts = new List<string>();
        if (w.WaitingKind != null && w.WaitingKind != WaitingKind.NONE)
        {
            var whom = w.WaitingForEmployee?.Name ?? w.WaitingForCompany?.Name
                ?? (w.WaitingForItem != null ? ((w.WaitingForItem.Code ?? "") + " " + (w.WaitingForItem.Name ?? "")).Trim() : null);
            parts.Add(w.WaitingKind.Name + (string.IsNullOrWhiteSpace(whom) ? "" : ": " + whom) + (string.IsNullOrWhiteSpace(w.WaitingNote) ? "" : " – " + w.WaitingNote.Trim()));
        }
        var before = (w.DependsOn ?? new List<WorkItem>()).Where(p => WorkItems.IsOpen(p)).Select(p => string.IsNullOrWhiteSpace(p.Code) ? p.Name : p.Code).ToList();
        if (before.Count > 0) parts.Add("after " + string.Join(", ", before));
        if (w.WaitingUntil.HasValue) parts.Add("until " + D(t, w.WaitingUntil));
        return string.Join("; ", parts);
    }

    public static void AddTokens(AppDatabase db, Case c, DateTime from, DateTime to, IDictionary<string, string> values, IDictionary<string, string> html)
    {
        var t = Scope.TenantOf(db, c);
        var today = DateTime.Today;
        values["period"] = PeriodText(t, from, to);
        values["period.from"] = D(t, from);
        values["period.to"] = D(t, to);
        html["tasks.period.table"] = Table(db, t, Current(db, c, from, to, today), today);
        var done = Done(db, c, from, to);
        html["tasks.period.done.list"] = done.Count == 0
            ? "<p>" + CaseDocuments.Html("No task was completed in the period.") + "</p>"
            : "<ul>" + string.Concat(done.Select(w => "<li>" + CaseDocuments.Html(((w.Code ?? "") + " " + (w.Name ?? "")).Trim()
                + (w.Assignee != null ? " (" + w.Assignee.Name + ")" : "") + " – " + D(t, w.ClosedAt)) + "</li>")) + "</ul>";
    }

    static string Table(AppDatabase db, Tenant t, List<WorkItem> rows, DateTime today)
    {

        if (rows.Count == 0) return "<p>" + CaseDocuments.Html("No current task in the period.") + "</p>";
        var head = new[]
        {
            "Code", "Task", "Assignee", "Co-owners", "Priority",
            "Due", "State", "Milestone", "Shifts", "Waiting for", "Last note",
        };
        var sb = new System.Text.StringBuilder("<table style=\"font-size:10px\"><tr>");
        foreach (var h in head) sb.Append("<th>").Append(CaseDocuments.Html(h)).Append("</th>");
        sb.Append("</tr>");
        foreach (var w in rows)
        {
            var critical = IsCritical(w, today);
            var cells = new[]
            {
                w.Code ?? "", w.Name ?? "", w.Assignee?.Name ?? "", CoOwners(w), WorkItems.PriorityLabel(db, t, w.Priority),
                D(t, w.DueDate), w.State?.Name ?? "", w.Milestone != null ? ((w.Milestone.Code ?? "") + " " + (w.Milestone.Name ?? "")).Trim() : "",
                ShiftText(t, w), WaitingText(t, w), (w.StatusNote ?? "").Trim(),
            };
            sb.Append(critical ? "<tr style=\"background:#fdecea\">" : "<tr>");
            for (var i = 0; i < cells.Length; i++)
            {
                var text = CaseDocuments.Html(cells[i]);
                if (critical && i == 5) text = "<strong>" + text + "</strong>";
                sb.Append("<td>").Append(text).Append("</td>");
            }
            sb.Append("</tr>");
        }
        return sb.Append("</table>").ToString();
    }

    public static string AiContext(AppDatabase db, Case c, DateTime from, DateTime to)
    {
        var today = DateTime.Today;
        string I(DateTime? d) => d.HasValue ? d.Value.ToString("yyyy-MM-dd") : "-";
        var t = Scope.TenantOf(db, c);
        var sb = new System.Text.StringBuilder();
        sb.Append($"Report period: {I(from)} .. {I(to)} (today {I(today)}).\n");
        sb.Append("Current tasks (critical = no slack or overdue):\n");
        foreach (var w in Current(db, c, from, to, today))
        {
            sb.Append($"- {w.Code} {w.Name} [{w.State?.Code}]{(IsCritical(w, today) ? " CRITICAL" : "")}{(w.Critical ? " (no slack)" : "")}, due date {I(w.DueDate)}");
            if (w.DueDate.HasValue && w.DueDate.Value.Date < today) sb.Append($" (overdue {(today - w.DueDate.Value.Date).Days} days)");
            if (w.Assignee != null) sb.Append($", assignee {w.Assignee.Name}");
            if (w.Priority != null) sb.Append($", priority {WorkItems.PriorityLabel(db, t, w.Priority)}");
            if (w.Milestone != null) sb.Append($", milestone {w.Milestone.Code}");
            var shifts = Shifts(w);
            if (shifts.Count > 0) sb.Append($", moved {shifts.Count}× (originally {I(w.OriginalDueDate)})");
            foreach (var s in shifts.Where(s => s.CreatedDate.Date >= from.Date && s.CreatedDate.Date <= to.Date))
                sb.Append($"; shift in period {I(s.FromDate)} -> {I(s.ToDate)}" + (string.IsNullOrWhiteSpace(s.Reason) ? "" : $" ({s.Reason.Trim()})"));
            var waiting = WaitingText(t, w);
            if (waiting != "") sb.Append($", waiting: {waiting}");
            if (!string.IsNullOrWhiteSpace(w.StatusNote)) sb.Append($", note: {w.StatusNote.Trim()}");
            sb.Append('\n');
        }
        sb.Append("Completed in period:\n");
        foreach (var w in Done(db, c, from, to)) sb.Append($"- {w.Code} {w.Name}, completed {I(w.ClosedAt)}\n");
        return sb.ToString();
    }
}
