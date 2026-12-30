namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class TasksPage
{

    public static IQueryable<WorkItem> Rows(AppDatabase db, IBusinessContext ctx, IEnumerable<WorkItemState> states)
    {
        var visible = WorkItems.Visible(db, ctx, db.WorkItemSet);
        var picked = states == null ? new List<WorkItemState>() : states.ToList();
        var includeClosed = picked.Count == 0 || picked.Any(s => !WorkItems.IsOpen(s));
        return includeClosed ? visible : WorkItems.OpenWork(visible);
    }

    public static IQueryable<WorkItem> PersonRows(AppDatabase db, IBusinessContext ctx, Employee who, string show, IEnumerable<WorkItemState> states)
    {
        var q = Rows(db, ctx, states);
        if (who != null)
        {
            var id = who.Id;
            q = q.Where(w => (w.Assignee != null && w.Assignee.Id == id) || w.CoOwnerPeople.Any(e => e.Id == id));
        }
        var today = DateTime.Today;
        var a = WorkItemState.IN_PROGRESS; var b = WorkItemState.WAITING;
        return show switch
        {
            "progress" => q.Where(w => w.State == a),
            "waiting" => q.Where(w => w.State == b),
            "late" => WorkItems.OpenWork(q).Where(w => w.DueDate != null && w.DueDate < today),
            _ => q,
        };
    }

    public static string ProjectShort(Case c) =>
        c == null ? "" : !string.IsNullOrWhiteSpace(c.Number) ? c.Number.Trim() : Short(c.Name, 14);

    public static string ShortDate(DateTime? d) =>
        d == null ? "" : d.Value.Year == DateTime.Today.Year ? d.Value.ToString("d. M.") : d.Value.ToString("d. M. yy");

    public static string SizeLabel(TaskSize s) =>
        s == null ? "" : (s.Name ?? "").Replace(" (", " ").Replace("(", "").Replace(")", "").Trim();

    public static string Short(string text, int max)
    {
        var t = (text ?? "").Trim();
        return t.Length <= max ? t : t.Substring(0, max - 1).TrimEnd() + "…";
    }

    public static List<WorkItemState> OpenStates() => WorkItemState.AllEntries.Where(s => WorkItems.IsOpen(s)).ToList();

    public static bool Overdue(WorkItem w, DateTime today) =>
        w != null && WorkItems.IsOpen(w) && w.DueDate.HasValue && w.DueDate.Value.Date < today.Date;

    public static bool Critical(WorkItem w) => w != null && WorkItems.IsOpen(w) && w.Critical;

    public static bool TopPriority(WorkItem w) => w != null && WorkItems.IsOpen(w) && w.Priority == Priority.CRITICAL;

    public static string Marks(WorkItem w, DateTime today) =>
        string.Join(" ", new[] { Overdue(w, today) ? "▲" : "", Critical(w) ? "◆" : "", TopPriority(w) ? "★" : "" }.Where(x => x != ""));

    public static int Group(WorkItem w, DateTime today) =>
        Overdue(w, today) ? 0 : Critical(w) ? 1 : TopPriority(w) ? 2 : WorkItems.IsOpen(w) ? 3 : 4;

    public static string SortKey(WorkItem w, DateTime today) =>
        Group(w, today).ToString()
        + (w.DueDate.HasValue ? w.DueDate.Value.ToString("yyyyMMdd") : "99999999")
        + ActionList.CodeSort(w);

    public static IQueryable<Discipline> Disciplines(AppDatabase db, WorkItem w) => DisciplinesOf(db, w?.Tenant ?? w?.Case?.Tenant);

    public static IQueryable<Discipline> Disciplines(AppDatabase db, IBusinessContext ctx) => DisciplinesOf(db, TenantContext.Current(db, ctx));

    static IQueryable<Discipline> DisciplinesOf(AppDatabase db, Tenant tenant)
    {
        return TenantConfig.Of(tenant, db.DisciplineSet).OrderBy(d => d.Order).ThenBy(d => d.Name);
    }

    public static string Date(DateTime? d) => Lang.Date(d);

    public static string Waiting(WorkItem w)
    {
        if (w == null || w.State != WorkItemState.WAITING) return "";
        var whom = w.WaitingForEmployee?.Name ?? w.WaitingForCompany?.Name
            ?? (w.WaitingForItem == null ? null : ((w.WaitingForItem.Code ?? "") + " " + (w.WaitingForItem.Name ?? "")).Trim());
        var parts = new List<string>();
        if (w.WaitingKind != null && w.WaitingKind != WaitingKind.NONE) parts.Add(w.WaitingKind.Name + (string.IsNullOrWhiteSpace(whom) ? "" : ": " + whom));
        else if (!string.IsNullOrWhiteSpace(whom)) parts.Add(whom);
        if (w.WaitingUntil.HasValue) parts.Add(Date(w.WaitingUntil));
        var text = string.Join(", ", parts);
        if (!string.IsNullOrWhiteSpace(w.WaitingNote)) text = text == "" ? w.WaitingNote.Trim() : text + " – " + w.WaitingNote.Trim();
        return text;
    }

    public static string Predecessors(WorkItem w) =>
        string.Join(", ", (w?.DependsOn ?? new List<WorkItem>())
            .OrderBy(ActionList.CodeSort)
            .Select(d => (string.IsNullOrWhiteSpace(d.Code) ? (d.Name ?? "") : d.Code) + (WorkItems.IsOpen(d) ? "" : " ✓")));

    public static IQueryable<Milestone> Milestones(AppDatabase db, IBusinessContext ctx)
    {
        var ids = Scope.Projects(db, ctx, db.CaseSet).Select(p => p.Id).ToList();
        return db.MilestoneSet.Where(m => m.Case != null && ids.Contains(m.Case.Id));
    }
}
