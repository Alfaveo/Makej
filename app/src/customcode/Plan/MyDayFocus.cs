namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class MyDayFocus
{
    public const int DecideMax = 5, TasksMax = 6, BurnMax = 3;

    static bool Cs => false;
    static string L(string en, string cs) => en;

    public static bool Simple(AppDatabase db, IBusinessContext ctx) =>
        ctx?.User != null && !TenantContext.IsTechnical(ctx)
        && TenantModules.OnCurrent(db, ctx, TenantModule.Plan)
        && TenantModules.SimpleOnCurrent(db, ctx);

    public static bool Assistant(AppDatabase db, IBusinessContext ctx) =>
        TenantModules.AssistantOnlyOnCurrent(db, ctx);

    public static bool Full(AppDatabase db, IBusinessContext ctx) =>
        !Simple(db, ctx) && !Assistant(db, ctx);

    public static string Subtitle(AppDatabase db, IBusinessContext ctx)
    {
        var me = TenantContext.EmployeeOf(db, ctx);
        var parts = new List<string>();
        if (me != null) { parts.Add(me.Name); if (me.Discipline != null) parts.Add(me.Discipline.Name); }
        var today = DateTime.Today;
        parts.Add(Lang.Date(today));
        parts.Add(Lang.Week(today));
        return string.Join(" · ", parts);
    }

    public static bool IsBurnKind(WorkItemKind k) =>
        k != null && (k.Id == WorkItemKind.GATE_SLACK.Id || k.Id == WorkItemKind.OVERDUE.Id || k.Id == WorkItemKind.PLAN_END_PASSED.Id
            || k.Id == WorkItemKind.CAPACITY_OVERLOAD.Id || k.Id == WorkItemKind.CAPACITY_CONFLICT.Id);

    static string Project(Case c) => c == null ? "" : c.Name ?? "";

    public static bool ManyProjects(AppDatabase db, IBusinessContext ctx)
    {
        var key = $"{ctx?.User?.Id}";
        if (Many.TryGetValue(key, out var hit) && DateTime.Now - hit.At < ManyFor) return hit.Many;
        var many = CountProjects(db, ctx);
        Many[key] = (DateTime.Now, many);
        return many;
    }

    static readonly TimeSpan ManyFor = TimeSpan.FromSeconds(10);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, bool Many)> Many = new();

    static bool CountProjects(AppDatabase db, IBusinessContext ctx)
    {
        var ids = MyWork.Led(db, ctx);
        if (ids.Count > 1) return true;
        var mine = WorkItems.Mine(db, ctx, db.WorkItemSet).Where(w => w.Case != null).Select(w => w.Case.Id).Distinct().Take(3).ToList();
        return mine.Union(ids).Distinct().Count() > 1;
    }

    static List<Proposal> AllProposals(AppDatabase db, IBusinessContext ctx) =>
        MorningOverview.Proposals(db, ctx, db.ProposalSet).ToList()
            .OrderBy(p => Project(p.Case)).ThenBy(p => p.CreatedDate).ToList();

    static List<WorkItem> AllDecisions(AppDatabase db, IBusinessContext ctx) =>
        WorkItemInbox.Mine(db, ctx, db.WorkItemSet).ToList()
            .Where(w => !IsBurnKind(w.Kind))
            .OrderBy(w => Project(w.Case)).ThenBy(w => w.DueDate ?? DateTime.MaxValue).ThenBy(w => w.CreatedDate).ToList();

    public static IQueryable<Proposal> Proposals(AppDatabase db, IBusinessContext ctx, bool all)
    {
        var list = AllProposals(db, ctx);
        return (all ? list : list.Take(DecideMax).ToList()).AsQueryable();
    }

    public static IQueryable<WorkItem> Decisions(AppDatabase db, IBusinessContext ctx, bool all)
    {
        var list = AllDecisions(db, ctx);
        if (all) return list.AsQueryable();
        var left = Math.Max(0, DecideMax - Math.Min(DecideMax, AllProposals(db, ctx).Count));
        return list.Take(left).ToList().AsQueryable();
    }

    public static int DecideCount(AppDatabase db, IBusinessContext ctx) => AllProposals(db, ctx).Count + AllDecisions(db, ctx).Count;
    public static bool AnyProposals(AppDatabase db, IBusinessContext ctx, bool all) => Proposals(db, ctx, all).Any();
    public static bool AnyDecisions(AppDatabase db, IBusinessContext ctx, bool all) => Decisions(db, ctx, all).Any();
    public static int DecideMore(AppDatabase db, IBusinessContext ctx) => Math.Max(0, DecideCount(db, ctx) - DecideMax);

    public static string DecideLine(AppDatabase db, IBusinessContext ctx)
    {
        var n = DecideCount(db, ctx);
        return n == 0 ? "Nothing waits for your decision."
            : $"{n} to decide: proposals from meetings and alerts of your projects.";
    }

    public static string KindOf(AppDatabase db, IBusinessContext ctx, string kind, Case c) =>
        (kind ?? "") + (ManyProjects(db, ctx) && c != null ? " · " + Project(c) : "");

    public static string ProjectLabel(AppDatabase db, IBusinessContext ctx) => ManyProjects(db, ctx) ? "Project" : "";

    public static string ProjectOf(AppDatabase db, IBusinessContext ctx, Case c) => c != null && ManyProjects(db, ctx) ? Project(c) : "";

    public static string ProposalWhy(AppDatabase db, IBusinessContext ctx, Proposal p) => MorningOverview.ProposalRow(db, ctx, p).Why;

    public static string ItemWhy(WorkItem w)
    {
        if (w == null) return "";
        var days = (int)(DateTime.Today - w.CreatedDate.Date).TotalDays;
        return days <= 0 ? "today" : $"{days} d old";
    }

    static List<WorkItem> AllWeek(AppDatabase db, IBusinessContext ctx) => Planned(db, ctx, MyWork.MyBlock(db, ctx, "now").ToList());

    static List<WorkItem> Planned(AppDatabase db, IBusinessContext ctx, List<WorkItem> items)
    {
        if (!Simple(db, ctx)) return items;
        return items.Where(w => w.Case == null || CaseProcesses.ProjectManagement(w.Case)).ToList();
    }

    public static IQueryable<WorkItem> Week(AppDatabase db, IBusinessContext ctx, bool all)
    {
        var list = AllWeek(db, ctx);
        return (all ? list : list.Take(TasksMax).ToList()).AsQueryable();
    }

    static List<WorkItem> Part(AppDatabase db, IBusinessContext ctx, string part)
    {
        var today = DateTime.Today;
        return AllWeek(db, ctx).Where(w =>
        {
            var end = ProjectPlan.EndOf(w).Date;
            return part == "late" ? end < today : part == "today" ? end == today : end > today;
        }).ToList();
    }

    public static IQueryable<WorkItem> WeekPart(AppDatabase db, IBusinessContext ctx, string part, bool all)
    {
        var list = Part(db, ctx, part);
        return (all ? list : list.Take(TasksMax).ToList()).AsQueryable();
    }

    public static bool AnyPart(AppDatabase db, IBusinessContext ctx, string part) => Part(db, ctx, part).Count > 0;

    public static int WeekMore(AppDatabase db, IBusinessContext ctx) =>
        new[] { "today", "late", "week" }.Sum(x => Math.Max(0, Part(db, ctx, x).Count - TasksMax));
    public static bool AnyWeek(AppDatabase db, IBusinessContext ctx) => AllWeek(db, ctx).Count > 0;
    public static bool AnyLater(AppDatabase db, IBusinessContext ctx) => Planned(db, ctx, MyWork.MyBlock(db, ctx, "next").ToList()).Count > 0;

    public static string TaskTitle(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w == null ? "" : ((w.Code ?? "") + " " + (w.Name ?? "")).Trim() + (ManyProjects(db, ctx) && w.Case != null ? " · " + Project(w.Case) : "");

    public static string Due(WorkItem w)
    {
        if (w == null) return "";

        if (!w.DueDate.HasValue) return "no due date";
        var end = ProjectPlan.EndOf(w);
        var day = end.ToString("ddd d MMM", System.Globalization.CultureInfo.InvariantCulture);
        return $"by {day} ({Lang.Week(end)})";
    }

    static List<WorkItem> AllBurning(AppDatabase db, IBusinessContext ctx)
    {
        var today = DateTime.Today;
        var late = MyWork.LeaderLate(db, ctx).ToList()
            .Concat(WorkItems.Mine(db, ctx, db.WorkItemSet).Where(w => w.DueDate != null && w.DueDate < today).ToList())
            .GroupBy(w => w.Id).Select(g => g.First())
            .OrderBy(w => w.DueDate).ToList();
        late = Planned(db, ctx, late);
        var alerts = WorkItemInbox.Mine(db, ctx, db.WorkItemSet).ToList().Where(w => IsBurnKind(w.Kind))
            .OrderBy(w => w.Kind.Id == WorkItemKind.GATE_SLACK.Id ? 0 : 1).ThenBy(w => w.DueDate ?? DateTime.MaxValue).ToList();
        return late.Concat(alerts).ToList();
    }

    public static IQueryable<WorkItem> Burning(AppDatabase db, IBusinessContext ctx, bool all)
    {
        var list = AllBurning(db, ctx);
        return (all ? list : list.Take(BurnMax).ToList()).AsQueryable();
    }

    public static bool AnyBurning(AppDatabase db, IBusinessContext ctx) => AllBurning(db, ctx).Count > 0;
    public static int BurnMore(AppDatabase db, IBusinessContext ctx) => Math.Max(0, AllBurning(db, ctx).Count - BurnMax);

    public static int BurnRank(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        var i = AllBurning(db, ctx).FindIndex(x => x.Id == w.Id);
        return i < 0 ? int.MaxValue : i;
    }

    public static string BurnTitle(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        WorkItems.IsWork(w) ? TaskTitle(db, ctx, w) : (w?.Title ?? "") + (ManyProjects(db, ctx) && w?.Case != null ? " · " + Project(w.Case) : "");

    public static string BurnWhy(WorkItem w)
    {
        if (w == null) return "";
        if (WorkItems.IsWork(w)) return "overdue " + MyWork.LateBy(Lang.Cs, w.DueDate, DateTime.Today);
        return w.Kind?.Name ?? "";
    }

    public static string BurnLine(AppDatabase db, IBusinessContext ctx) =>
        "Overdue, little slack before a gate, overload.";

    public static int ShiftsThisWeek(AppDatabase db, IBusinessContext ctx)
    {
        var ids = MyWork.Led(db, ctx);
        var today = DateTime.Today; var week = PlanCalendar.IsoWeek(today); var year = PlanCalendar.IsoYear(today);
        return db.WorkItemShiftSet.Count(s => s.WorkItem.Case != null && ids.Contains(s.WorkItem.Case.Id) && s.IsoWeek == week && s.IsoYear == year);
    }

    public static bool AnyShifts(AppDatabase db, IBusinessContext ctx) => MyWork.LeaderShifts(db, ctx).Any();

    public static string ShiftsLabel(AppDatabase db, IBusinessContext ctx) =>
        $"Shifted due dates this week: {ShiftsThisWeek(db, ctx)}";

    public static string MoreLabel(int n) => $"+{n} more";
}
