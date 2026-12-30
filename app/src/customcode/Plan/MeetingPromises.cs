namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class MeetingPromises
{

    public const int Meetings = 3;

    public sealed class Promise
    {
        public WorkItem Task;
        public Meeting Meeting;

        public DateTime? PromisedDue;
        public bool Overdue;
    }

    public static List<Meeting> Previous(AppDatabase db, Meeting m)
    {

        var cids = MeetingCases.Of(m).Select(c => c.Id).ToList();
        if (cids.Count == 0) return new List<Meeting>();
        var id = m.Id; var date = m.Date; var created = m.CreatedDate;
        return db.MeetingSet.Where(x => x.Projects.Any(c => cids.Contains(c.Id)) && x.Id != id && (x.Date < date || (x.Date == date && x.CreatedDate < created)))
            .OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedDate).Take(Meetings).ToList();
    }

    public static List<Promise> Open(AppDatabase db, Meeting m, DateTime today)
    {
        var meetings = Previous(db, m);
        if (meetings.Count == 0) return new List<Promise>();
        var ids = meetings.Select(x => x.Id).ToList();
        var accepted = ProposalState.ACCEPTED;
        var kinds = new[] { ProposalKind.TASK, ProposalKind.DATE_CHANGE, ProposalKind.STATE_CHANGE };
        var proposals = db.ProposalSet.Where(p => ids.Contains(p.Meeting.Id) && p.State == accepted).ToList()
            .Where(p => kinds.Contains(p.Kind))
            .OrderByDescending(p => p.Meeting.Date).ThenByDescending(p => p.DecidedAt).ToList();
        var byTask = new Dictionary<Guid, Promise>();
        foreach (var p in proposals)
        {
            var (task, due) = Proposals.TaskAndDue(db, p);
            if (!WorkItems.IsWork(task) || !WorkItems.IsOpen(task)) continue;
            if (byTask.TryGetValue(task.Id, out var known))
            {

                if (!known.PromisedDue.HasValue && due.HasValue) known.PromisedDue = due;
                continue;
            }
            byTask[task.Id] = new Promise { Task = task, Meeting = p.Meeting, PromisedDue = due };
        }
        var list = byTask.Values.ToList();
        foreach (var x in list)
        {
            var due = x.Task.DueDate ?? x.PromisedDue;
            x.Overdue = due.HasValue && due.Value.Date < today.Date;
        }
        return list.OrderBy(x => x.Overdue ? 0 : 1).ThenBy(x => x.Task.DueDate ?? x.PromisedDue ?? DateTime.MaxValue)
            .ThenBy(x => ActionList.CodeKey(x.Task.Code)).ToList();
    }

    static string D(Tenant t, DateTime? d) => !d.HasValue ? "–" : Lang.Date(ProjectWatch.Czech(t), d.Value);

    static Tenant TenantOf(AppDatabase db, Meeting m) => MeetingCases.TenantOf(m);

    public static string Who(WorkItem w)
    {
        if (w == null) return "";
        var people = new List<Employee>();
        if (w.Assignee != null) people.Add(w.Assignee);
        people.AddRange((w.CoOwnerPeople ?? new List<Employee>()).Where(e => e != null && !people.Any(p => p.Id == e.Id)).OrderBy(e => e.Name));
        return string.Join(", ", people.Select(e => e.Name));
    }

    public static string Title(Tenant t) => "Open promises from the last meeting";

    public static string AiContext(AppDatabase db, Meeting m, List<Promise> open)
    {
        string I(DateTime? d) => d.HasValue ? d.Value.ToString("yyyy-MM-dd") : "-";
        var today = DateTime.Today;
        var t = TenantOf(db, m);

        var sb = new System.Text.StringBuilder();
        sb.Append("Promises from the previous meetings (tasks of accepted proposals) that are not done:\n");
        if (open.Count == 0) sb.Append("- none\n");
        foreach (var x in open)
        {
            var w = x.Task;
            sb.Append($"- {w.Code} {w.Name} [{w.State?.Code}], who: {(Who(w) == "" ? "unassigned" : Who(w))}, promised due date {I(x.PromisedDue)}");
            if (w.DueDate.HasValue && w.DueDate != x.PromisedDue) sb.Append($", now due {I(w.DueDate)}");
            if (x.Overdue) sb.Append($", OVERDUE {(today - (w.DueDate ?? x.PromisedDue).Value.Date).Days} days");
            sb.Append($", meeting {I(x.Meeting?.Date)} {x.Meeting?.Name}\n");
        }
        var last = Previous(db, m).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.Summary));
        if (last != null) sb.Append($"\nSummary of the previous meeting ({I(last.Date)} {last.Name}) with its action items:\n{last.Summary.Trim()}\n");
        return sb.ToString();
    }

    public static string ProjectBlock(AppDatabase db, Meeting m, List<Promise> open) =>
        (

            "Open promises from the last meeting: in the summary, write a short section \"Open promises from the last meeting\" – every task with its code, "
              + "who and the original (promised) due date; add the open action items of the previous meeting's summary that the minutes did not close. "
              + "What the minutes close or move, propose as STATE_CHANGE or DATE_CHANGE; an overdue task without a new due date in the minutes, only list.\n")
        + PlanAi.Fence(AiContext(db, m, open));

    public static string SummarySection(Tenant t, List<Promise> open)
    {
        if (open.Count == 0) return "";
        var sb = new System.Text.StringBuilder("### " + Title(t) + "\n");
        foreach (var x in open)
        {
            var w = x.Task;
            sb.Append($"- {((w.Code ?? "") + " " + (w.Name ?? "")).Trim()} – {(Who(w) == "" ? "unassigned" : Who(w))} – {"due"} {D(t, x.PromisedDue)}");
            if (w.DueDate.HasValue && w.DueDate != x.PromisedDue) sb.Append($" ({"now"} {D(t, w.DueDate)})");
            if (x.Overdue) sb.Append(", overdue");
            sb.Append('\n');
        }
        return sb.ToString();
    }

    public static bool HasSection(string summary) =>
        !string.IsNullOrEmpty(summary) && summary.IndexOf("Open promises", StringComparison.OrdinalIgnoreCase) >= 0;

}
