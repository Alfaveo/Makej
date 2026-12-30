namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class ActionList
{

    public static string Kt(bool cs, DateTime? d) => d.HasValue ? Lang.Week(cs, d.Value) : "";

    public static IQueryable<WorkItem> Rows(AppDatabase db, IBusinessContext ctx, Case only, DateTime day)
    {
        var none = Priority.NONE;
        var monday = Load.Monday(day); var sunday = monday.AddDays(7);
        var done = WorkItemState.DONE; var canceled = WorkItemState.DISMISSED;
        var q = WorkItems.Visible(db, ctx, db.WorkItemSet).Where(w => w.Priority != none);
        if (only != null) { var cid = only.Id; q = q.Where(w => w.Case.Id == cid); }
        else
        {
            var user = ctx.User;
            q = q.Where(w => w.Case != null && (w.Case.Owner.Account == user || w.Case.Team.Any(t => t.Account == user) || w.Assignee.Account == user || w.CoOwnerPeople.Any(e => e.Account == user)));
        }
        return q.Where(w => (w.State != done && w.State != canceled) || (w.ClosedAt >= monday && w.ClosedAt < sunday));
    }

    public static string Mark(WorkItem w, DateTime today)
    {
        if (w.State == WorkItemState.DONE) return "✓";
        if (w.State == WorkItemState.DISMISSED) return "X";
        if (w.DueDate.HasValue && w.DueDate.Value.Date < today.Date) return "!";
        return "";
    }

    public static string Term(bool cs, WorkItem w) => Kt(cs, w.OriginalDueDate ?? w.DueDate);

    public static string Term(WorkItem w) => Term(Lang.Cs, w);

    public static string NewTerm(bool cs, WorkItem w) =>
        w.OriginalDueDate.HasValue && w.DueDate.HasValue && w.OriginalDueDate.Value.Date != w.DueDate.Value.Date ? Kt(cs, w.DueDate) : "";

    public static string NewTerm(WorkItem w) => NewTerm(Lang.Cs, w);

    public static string Bar(WorkItem w, DateTime today)
    {
        var start = w.StartDate ?? w.DueDate; var due = w.DueDate ?? w.StartDate;
        if (!start.HasValue && !due.HasValue) return "";
        var a = PlanCalendar.IsoWeek(start.Value); var b = PlanCalendar.IsoWeek(due.Value);
        var text = a == b ? Lang.Week(a) : $"{Lang.Week(a)}–{b}";
        if (w.State == WorkItemState.DONE) return text + " ✓";
        if (due.Value.Date < today.Date && WorkItems.IsOpen(w)) return text + " ▲";
        return text;
    }

    public static string TodayLabel(bool cs, DateTime day) => ("Today is " + Lang.Week(false, day));

    public static string TodayLabel(DateTime day) => TodayLabel(Lang.Cs, day);

    public static string CodeSort(WorkItem w) => CodeKey(w?.Code);

    public static string CodeKey(string raw)
    {
        var code = (raw ?? "").Trim();
        var m = System.Text.RegularExpressions.Regex.Match(code, @"^(\D*)(\d+)(.*)$");
        return m.Success ? m.Groups[1].Value.ToUpperInvariant() + m.Groups[2].Value.PadLeft(6, '0') + m.Groups[3].Value : code.ToUpperInvariant();
    }

    public static string TermHtml(WorkItem w)
    {
        var term = System.Net.WebUtility.HtmlEncode(Term(w));
        return NewTerm(w) == "" ? term : "<s>" + term + "</s>";
    }

    public const int GridWeeks = 16;

    public static DateTime GridWeek(DateTime day, int i) => Load.Monday(day).AddDays(7 * (i - 2));

    public static string WeekHeader(DateTime day, int i)
    {
        var kt = PlanCalendar.IsoWeek(GridWeek(day, i)).ToString();
        return i == 2 ? "▸" + kt : kt;
    }

    public static string CellKind(DateTime? start, DateTime? due, bool open, DateTime week, DateTime today)
    {
        var s = start ?? due; var d = due ?? start;
        if (!s.HasValue || !d.HasValue) return "";
        var a = Load.Monday(s.Value); var b = Load.Monday(d.Value); if (b < a) b = a;
        var w = Load.Monday(week); var now = Load.Monday(today);
        if (w >= a && w <= b) return open ? "plan" : "done";
        if (open && w > b && w <= now) return "late";
        return "";
    }

    public static string WeekCell(WorkItem w, DateTime day, int i)
    {
        var kind = CellKind(w.StartDate, w.DueDate, WorkItems.IsOpen(w), GridWeek(day, i), day);
        var color = kind == "plan" ? "#f6c28b" : kind == "late" ? "#f4a6a6" : kind == "done" ? "#d9dee3" : "";
        var now = i == 2 ? "border-left:2px solid #2563eb;border-right:2px solid #2563eb;" : "";
        if (color == "" && now == "") return "";
        return $"<div style=\"{now}{(color == "" ? "" : "background-color:" + color + ";")}min-height:18px;min-width:14px\" title=\"{Lang.Week(GridWeek(day, i))}\">&nbsp;</div>";
    }

    public static int ShiftCount(WorkItem w) => w.Shifts?.Count ?? 0;

    public static string LastReason(WorkItem w) =>
        (w.Shifts ?? new List<WorkItemShift>()).OrderByDescending(s => s.CreatedDate).Select(s => s.Reason).FirstOrDefault(r => !string.IsNullOrWhiteSpace(r)) ?? "";

    public static string StatusText(WorkItem w) => (w.State?.Name ?? "") + (string.IsNullOrWhiteSpace(w.StatusNote) ? "" : " – " + w.StatusNote);

    public static string TeamAbsence(AppDatabase db, Case c, DateTime day) => TeamAbsence(Lang.Cs, db, c, day);

    public static string TeamAbsence(bool cs, AppDatabase db, Case c, DateTime day)
    {
        var monday = Load.Monday(day); var friday = monday.AddDays(4);
        var people = new List<Employee>();
        if (c != null)
        {
            if (c.Owner != null) people.Add(c.Owner);
            people.AddRange(c.Team ?? new List<Employee>());
            var cid = c.Id; var work = WorkItemKind.WORK;
            people.AddRange(db.WorkItemSet.Where(w => w.Case.Id == cid && w.Kind == work && w.Assignee != null).Select(w => w.Assignee).ToList());
        }
        var ids = people.Where(p => p != null).Select(p => p.Id).Distinct().ToList();
        var away = db.VacationSet.Where(v => ids.Contains(v.Employee.Id) && v.DateFrom <= friday && v.DateTo >= monday).ToList();
        if (away.Count == 0) return "Nobody of the team is away this week.";
        return string.Join("; ", away.GroupBy(v => v.Employee.Id).Select(g =>
        {
            var v = g.First();
            var kind = v.Kind == AbsenceKind.VACATION || v.Kind == null ? ("vacation") : ("away");
            var from = v.DateFrom < monday ? monday : v.DateFrom.Date; var to = v.DateTo > friday ? friday : v.DateTo.Date;
            return $"{WorkItems.Initials(v.Employee)} {kind} {Lang.Day(cs, from)}–{Lang.Day(cs, to)}";
        }));
    }

    public static ActionWeek Archive(AppDatabase db, IBusinessContext ctx, Case c, DateTime day, string note)
    {
        if (c == null) throw new BusinessException("Choose a project.");
        var year = PlanCalendar.IsoYear(day); var week = PlanCalendar.IsoWeek(day); var cid = c.Id;
        if (db.ActionWeekSet.Any(w => w.Case.Id == cid && w.IsoYear == year && w.IsoWeek == week && !w.Missing))
            throw new BusinessException($"{Lang.WeekYear(week, year)} is archived already.");
        var aw = db.ActionWeekSet.Add(new ActionWeek { Case = c, Tenant = c.Tenant, IsoYear = year, IsoWeek = week, Date = day.Date, Team = TeamAbsence(Lang.CsOf(Scope.TenantOf(db, c)), db, c, day), Note = note ?? "" });
        var tenant = Scope.TenantOf(db, c); var cs = Lang.CsOf(tenant);
        var order = 0;
        foreach (var w in Rows(db, ctx, c, day).ToList().OrderBy(w => w.Priority?.Rank ?? 9).ThenBy(w => w.Code))
            db.ActionWeekRowSet.Add(new ActionWeekRow
            {
                Week = aw, Order = ++order, Kind = ActionRowKind.NORMAL, Code = w.Code ?? "", Name = w.Name ?? w.Title ?? "",
                Priority = WorkItems.PriorityLabel(db, tenant, w.Priority), Responsible = WorkItems.Responsible(w),
                Term = Term(cs, w), NewTerm = NewTerm(cs, w), Status = StatusText(w), Mark = Mark(w, day), Reason = LastReason(w),
                StartWeek = Kt(cs, w.StartDate), DueWeek = Kt(cs, w.DueDate), Shifts = ShiftCount(w),
            });
        return aw;
    }
}
