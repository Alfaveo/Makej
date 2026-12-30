namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class Gates
{
    public static bool IsGate(Milestone m) => m != null && m.Kind == MilestoneKind.GATE;

    public static bool Reached(Milestone m) => m?.ReachedAt != null;

    public static bool Cancelled(Milestone m) => m?.CancelledAt != null;

    public static List<string> CriteriaLines(string criteria) =>
        (criteria ?? "").Replace("\r", "").Split('\n')
            .Select(l => l.Trim().TrimStart('-', '*', '•', '·').Trim())
            .Where(l => l.Length > 0).ToList();

    public static string WhyNotPass(Milestone m)
    {
        if (m == null) return "No milestone.";
        if (Reached(m)) return "Already reached.";
        if (Cancelled(m)) return "The milestone is cancelled.";
        var open = (m.Items ?? new List<GateItem>()).Where(i => !i.Done).ToList();
        return open.Count == 0 ? null : $"{open.Count} checklist item(s) open: " + string.Join("; ", open.OrderBy(i => i.Order).Select(i => i.Text).Take(5));
    }

    public static void Pass(AppDatabase db, IBusinessContext ctx, Milestone m)
    {
        var why = WhyNotPass(m);
        if (why != null) throw new BusinessException(why);
        m.ReachedAt = DateTime.Now;
        m.ReachedBy = ctx?.User?.Name ?? "";
        CaseEvents.Record(db, m.Case, CaseEventKind.NOTE, "", $"{m.Code} {m.Name}: passed", "", "HUMAN");
    }

    public static void OpenWithReservation(AppDatabase db, IBusinessContext ctx, Milestone m, string reason)
    {
        if (m == null) throw new BusinessException("No milestone.");
        if (Reached(m)) throw new BusinessException("Already reached.");
        if (Cancelled(m)) throw new BusinessException("The milestone is cancelled.");
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Write the reservation: why the gate opens with open items.");
        m.ReachedAt = DateTime.Now;
        m.ReachedBy = ctx?.User?.Name ?? "";
        m.ReservationNote = reason.Trim();
        CaseEvents.Record(db, m.Case, CaseEventKind.NOTE, "", $"{m.Code} {m.Name}: opened with a reservation", reason.Trim(), "HUMAN");
    }

    public static void ToggleItem(IBusinessContext ctx, GateItem i, bool done)
    {
        if (i == null) return;
        i.Done = done;
        i.DoneAt = done ? DateTime.Now : (DateTime?)null;
        i.DoneBy = done ? ctx?.User?.Name ?? "" : "";
    }

    public static int EnsureFromProcess(AppDatabase db, Case c)
    {
        if (c?.Process == null || !c.Process.ProjectManagement) return 0;
        var cid = c.Id;
        if (db.MilestoneSet.Any(x => x.Case.Id == cid)) return 0;
        var n = 0;
        foreach (var g in (c.Process.Gates ?? new List<ProcessGate>()).OrderBy(g => g.Order).ToList())
        {
            var m = db.MilestoneSet.Add(new Milestone { Case = c, Tenant = c.Tenant, Code = g.Code, Name = g.Name, Kind = MilestoneKind.GATE, Order = g.Order, Criteria = g.Criteria });
            var order = 0;
            foreach (var line in CriteriaLines(g.Criteria))
                db.GateItemSet.Add(new GateItem { Milestone = m, Text = line, Order = ++order });
            n++;
        }
        return n;
    }

    public static Milestone CurrentGate(AppDatabase db, Case c)
    {
        if (c == null) return null;
        var cid = c.Id; var gate = MilestoneKind.GATE;
        return db.MilestoneSet.Where(m => m.Case.Id == cid && m.Kind == gate && m.ReachedAt == null && m.CancelledAt == null).OrderBy(m => m.Order).ThenBy(m => m.DueDate).FirstOrDefault();
    }

    public static Milestone NextMilestone(AppDatabase db, Case c)
    {
        if (c == null) return null;
        var cid = c.Id;
        return db.MilestoneSet.Where(m => m.Case.Id == cid && m.ReachedAt == null && m.CancelledAt == null && m.DueDate != null).OrderBy(m => m.DueDate).FirstOrDefault();
    }
}

public static class MilestoneCancel
{

    public static string WhyNot(Milestone m)
    {
        if (m == null) return "No milestone.";
        if (Gates.Cancelled(m)) return "The milestone is already cancelled.";
        if (Gates.Reached(m)) return "The milestone is reached; a reached milestone cannot be cancelled.";
        return null;
    }

    public static IQueryable<Milestone> Targets(AppDatabase db, Milestone m)
    {
        if (m?.Case == null) return db.MilestoneSet.Where(x => false);
        var cid = m.Case.Id; var mid = m.Id;
        return db.MilestoneSet.Where(x => x.Case.Id == cid && x.Id != mid && x.CancelledAt == null && x.ReachedAt == null).OrderBy(x => x.Order).ThenBy(x => x.DueDate);
    }

    public static List<WorkItem> OpenTasks(AppDatabase db, Milestone m)
    {
        if (m == null) return new List<WorkItem>();
        var mid = m.Id; var work = WorkItemKind.WORK;
        return db.WorkItemSet.Where(w => w.Milestone.Id == mid && w.Kind == work).ToList().Where(WorkItems.IsOpen).ToList();
    }

    public static string Cancel(AppDatabase db, IBusinessContext ctx, Milestone m, string reason, Milestone target)
    {
        var why = WhyNot(m);
        if (why != null) throw new BusinessException(why);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Write why the milestone is cancelled.");
        if (target != null && (target.Id == m.Id || target.Case == null || target.Case.Id != m.Case.Id || Gates.Cancelled(target) || Gates.Reached(target)))
            throw new BusinessException("The tasks can move only to another milestone of the same project that is neither cancelled nor reached.");
        var now = DateTime.Now;
        m.CancelledAt = now;
        m.CancelledBy = ctx?.User?.Name ?? "";
        m.CancelReason = reason.Trim();
        m.Forecast = null;
        m.SlackDays = null;

        var tasks = OpenTasks(db, m);
        foreach (var w in tasks) w.Milestone = target;
        string Moved(bool cs) => tasks.Count == 0 ? "no open tasks"
            : target != null ? $"{tasks.Count} open tasks moved to {target.Code} {target.Name}".Trim()
            : $"{tasks.Count} open tasks without a milestone";
        var hcs = Lang.CsOf(Scope.TenantOf(db, m.Case));

        var key = ProjectWatch.KeyPrefix + $"gate:{m.Id:N}:"; var open = WorkItemState.OPEN;
        foreach (var a in db.WorkItemSet.Where(x => x.State == open && x.Key.StartsWith(key)).ToList())
        {
            a.State = WorkItemState.DONE;
            a.Reason = "resolved: the milestone is cancelled";
            a.ClosedAt = now;
            a.ClosedBy = WorkItemInbox.SystemCloser;
        }
        CaseEvents.Record(db, m.Case, CaseEventKind.NOTE, "", $"{m.Code} {m.Name}: cancelled".Trim(), m.CancelReason + " (" + Moved(hcs) + ")", "HUMAN");
        db.SaveChanges();
        ProjectWatch.Run(db, m.Case, now);
        return $"{m.Code} {m.Name}: cancelled, {Moved(false)}.".Trim();
    }

    public static string Restore(AppDatabase db, IBusinessContext ctx, Milestone m)
    {
        if (m == null) throw new BusinessException("No milestone.");
        if (!Gates.Cancelled(m)) throw new BusinessException("The milestone is not cancelled.");
        var was = m.CancelReason;
        m.CancelledAt = null;
        m.CancelledBy = "";
        m.CancelReason = "";
        var hcs = Lang.CsOf(Scope.TenantOf(db, m.Case));
        CaseEvents.Record(db, m.Case, CaseEventKind.NOTE, "", $"{m.Code} {m.Name}: restored".Trim(), "It was cancelled: " + (was ?? ""), "HUMAN");
        db.SaveChanges();
        ProjectWatch.Run(db, m.Case, DateTime.Now);
        return $"{m.Code} {m.Name}: restored.".Trim();
    }
}

public static class PromisedDates
{
    public static void Change(AppDatabase db, IBusinessContext ctx, Case c, DateTime? date, string reason)
    {
        if (c == null) throw new BusinessException("No case.");
        if (c.PromisedDate.HasValue && string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Write why the promised date changes.");
        var before = c.PromisedDate;
        if (before?.Date == date?.Date) return;
        c.PromisedDate = date?.Date;
        var cs = Lang.CsOf(Scope.TenantOf(db, c));
        CaseEvents.Record(db, c, CaseEventKind.PROMISED_DATE, Lang.Date(cs, before), Lang.Date(cs, date), reason ?? "", "HUMAN");
    }

    public static DateTime? Watched(Case c) => c?.PromisedDate ?? c?.EstimatedFinish;
}
