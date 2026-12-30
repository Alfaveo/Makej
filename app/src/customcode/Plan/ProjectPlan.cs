namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class ProjectPlan
{
    public sealed class PlanTask
    {
        public Guid Id;
        public string Code = "";
        public string Name = "";
        public DateTime Start;
        public DateTime End;
        public bool Open;
        public bool Todo;
        public Guid? MilestoneId;
        public DateTime? MilestoneDue;
        public Guid? DisciplineId;
        public string Discipline = "";
        public string Owner = "";
        public bool HasOwner;
        public string Deliverable = "";
        public List<Guid> DependsOn = new List<Guid>();
    }

    public sealed class PlanMilestone
    {
        public Guid Id;
        public string Code = "";
        public string Name = "";
        public DateTime? Due;
        public bool Reached;
    }

    public sealed class Handoff { public PlanTask From; public PlanTask To; public DateTime Date; public bool AtRisk; }

    public sealed class Conflict { public PlanTask Task; public PlanTask Other; public string Kind = ""; }

    public sealed class Plan
    {
        public List<PlanTask> Tasks = new List<PlanTask>();
        public List<PlanMilestone> Milestones = new List<PlanMilestone>();
        public Dictionary<Guid, DateTime> LatestFinish = new Dictionary<Guid, DateTime>();
        public Dictionary<Guid, int> Slack = new Dictionary<Guid, int>();
        public Dictionary<Guid, DateTime?> Forecast = new Dictionary<Guid, DateTime?>();
        public Dictionary<Guid, int?> MilestoneSlack = new Dictionary<Guid, int?>();
        public List<Handoff> Handoffs = new List<Handoff>();
        public List<Conflict> Conflicts = new List<Conflict>();
        public ISet<DateTime> Holidays = new HashSet<DateTime>();

        public IEnumerable<PlanTask> Open => Tasks.Where(t => t.Open);
        public int SlackOf(PlanTask t) => Slack.TryGetValue(t.Id, out var s) ? s : 0;
        public bool IsCritical(PlanTask t) => t.Open && Slack.TryGetValue(t.Id, out var s) && s <= 0;
    }

    public static int Between(DateTime a, DateTime b, ISet<DateTime> holidays) =>
        b.Date >= a.Date ? PlanCalendar.CountWorkdays(a.Date.AddDays(1), b.Date, holidays) : -PlanCalendar.CountWorkdays(b.Date.AddDays(1), a.Date, holidays);

    public static int Duration(DateTime start, DateTime end, ISet<DateTime> holidays) => Math.Max(1, PlanCalendar.CountWorkdays(start, end, holidays));

    public static Plan Compute(List<PlanTask> tasks, List<PlanMilestone> milestones, ISet<DateTime> holidays, DateTime today)
    {
        var plan = new Plan { Tasks = tasks, Milestones = milestones, Holidays = holidays ?? new HashSet<DateTime>() };
        var h = plan.Holidays;
        var byId = tasks.ToDictionary(t => t.Id);
        var successors = tasks.ToDictionary(t => t.Id, t => new List<PlanTask>());
        foreach (var t in tasks)
            foreach (var p in t.DependsOn.Where(byId.ContainsKey))
                successors[p].Add(t);

        var dues = milestones.Where(m => m.Due.HasValue).Select(m => m.Due.Value.Date).ToList();
        var lastEnd = tasks.Count > 0 ? tasks.Max(t => t.End) : today;
        var projectEnd = dues.Count > 0 ? new[] { dues.Max(), lastEnd }.Max() : lastEnd;

        var visiting = new HashSet<Guid>();
        DateTime LF(PlanTask t)
        {
            if (plan.LatestFinish.TryGetValue(t.Id, out var memo)) return memo;
            if (!visiting.Add(t.Id))
            {
                plan.Conflicts.Add(new Conflict { Task = t, Kind = "CYCLE" });
                return projectEnd;
            }
            var lf = t.MilestoneDue?.Date ?? projectEnd;
            foreach (var s in successors[t.Id].Where(x => x.Open))
            {
                var ls = PlanCalendar.AddWorkdays(LF(s), -(Duration(s.Start, s.End, h) - 1), h);
                var cand = PlanCalendar.AddWorkdays(ls, -1, h);
                if (cand < lf) lf = cand;
            }
            visiting.Remove(t.Id);
            plan.LatestFinish[t.Id] = lf;
            return lf;
        }
        foreach (var t in tasks) plan.Slack[t.Id] = t.Open ? Between(t.End, LF(t), h) : 0;

        foreach (var m in milestones)
        {
            var mine = tasks.Where(t => t.MilestoneId == m.Id).ToList();
            DateTime? forecast = mine.Count == 0 ? (DateTime?)null : mine.Max(t => t.End);
            plan.Forecast[m.Id] = forecast;
            plan.MilestoneSlack[m.Id] = forecast.HasValue && m.Due.HasValue ? Between(forecast.Value, m.Due.Value, h) : (int?)null;
        }

        foreach (var t in tasks.Where(x => x.Open))
            foreach (var pid in t.DependsOn.Where(byId.ContainsKey))
            {
                var p = byId[pid];
                if (p.Open && t.Start <= p.End) plan.Conflicts.Add(new Conflict { Task = t, Other = p, Kind = "OVERLAP" });
                if (p.DisciplineId.HasValue && t.DisciplineId.HasValue && p.DisciplineId != t.DisciplineId)
                    plan.Handoffs.Add(new Handoff { From = p, To = t, Date = p.End, AtRisk = p.Open && plan.SlackOf(p) <= 1 });
            }
        plan.Handoffs = plan.Handoffs.OrderBy(x => x.Date).ThenBy(x => x.To.Name).ToList();
        return plan;
    }

    public static DateTime StartOf(WorkItem t) => (t.StartDate ?? t.DueDate ?? t.CreatedDate).Date;

    public static DateTime EndOf(WorkItem t)
    {
        var s = StartOf(t);
        var e = (t.DueDate ?? t.StartDate ?? t.CreatedDate).Date;
        return e < s ? s : e;
    }

    public static List<WorkItem> Tasks(AppDatabase db, Case c)
    {
        var cid = c.Id; var work = WorkItemKind.WORK; var canceled = WorkItemState.DISMISSED;
        return db.WorkItemSet.Where(x => x.Case.Id == cid && x.Kind == work && x.State != canceled).ToList();
    }

    public static List<Milestone> Milestones(AppDatabase db, Case c)
    {
        var cid = c.Id;
        return db.MilestoneSet.Where(m => m.Case.Id == cid && m.CancelledAt == null).ToList().OrderBy(m => m.Order).ThenBy(m => m.DueDate).ToList();
    }

    public sealed class Built
    {
        public Plan Plan;
        public List<WorkItem> Tasks;
        public List<Milestone> Milestones;
        public Tenant Tenant;
        public WorkItem Task(PlanTask t) => Tasks.First(x => x.Id == t.Id);
        public Milestone Milestone(PlanMilestone m) => Milestones.First(x => x.Id == m.Id);
    }

    public static Built Build(AppDatabase db, Case c, DateTime today)
    {
        var tenant = Scope.TenantOf(db, c);
        var tasks = Tasks(db, c);
        var milestones = Milestones(db, c);
        var rows = tasks.Select(t => new PlanTask
        {
            Id = t.Id, Code = t.Code ?? "", Name = t.Name ?? t.Title ?? "", Start = StartOf(t), End = EndOf(t), Open = WorkItems.IsOpen(t),
            Todo = t.State == WorkItemState.OPEN, MilestoneId = Gates.Cancelled(t.Milestone) ? null : t.Milestone?.Id, MilestoneDue = Gates.Cancelled(t.Milestone) ? null : t.Milestone?.DueDate,
            DisciplineId = t.Discipline?.Id, Discipline = t.Discipline?.Name ?? "", Owner = t.Assignee?.Name ?? "", HasOwner = t.Assignee != null,
            Deliverable = t.Deliverable ?? "", DependsOn = (t.DependsOn ?? new List<WorkItem>()).Select(d => d.Id).ToList(),
        }).ToList();
        var ms = milestones.Select(m => new PlanMilestone { Id = m.Id, Code = m.Code ?? "", Name = m.Name ?? "", Due = m.DueDate, Reached = m.ReachedAt.HasValue }).ToList();
        var from = rows.Count > 0 ? rows.Min(r => r.Start).AddDays(-7) : today.AddDays(-7);
        var to = new[] { rows.Count > 0 ? rows.Max(r => r.End) : today, ms.Where(m => m.Due.HasValue).Select(m => m.Due.Value).DefaultIfEmpty(today).Max() }.Max().AddDays(400);
        var holidays = PlanCalendar.Holidays(db, tenant, from, to);
        return new Built { Plan = Compute(rows, ms, holidays, today), Tasks = tasks, Milestones = milestones, Tenant = tenant };
    }

    public static string Recalculate(AppDatabase db, Case c, DateTime today)
    {
        if (c == null || !CaseProcesses.ProjectManagement(c)) return "";
        var b = Build(db, c, today);
        foreach (var t in b.Plan.Tasks)
        {
            var w = b.Task(t);
            long? slack = t.Open ? b.Plan.SlackOf(t) : (long?)null;
            if (w.SlackDays != slack) w.SlackDays = slack;
            var crit = b.Plan.IsCritical(t);
            if (w.Critical != crit) w.Critical = crit;
        }
        foreach (var m in b.Plan.Milestones)
        {
            var row = b.Milestone(m);
            var f = b.Plan.Forecast[m.Id];
            if (row.Forecast != f) row.Forecast = f;
            long? s = b.Plan.MilestoneSlack[m.Id];
            if (row.SlackDays != s) row.SlackDays = s;
        }
        c.PlanRecalculatedAt = DateTime.Now;
        var open = b.Plan.Open.ToList();

        return $"Plan recalculated: {open.Count} open tasks, {open.Count(b.Plan.IsCritical)} without slack, {b.Plan.Handoffs.Count} hand-offs, {b.Plan.Conflicts.Count} conflicts.";
    }
}
