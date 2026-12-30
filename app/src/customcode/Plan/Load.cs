namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class Load
{
    public const int Weeks = 12;

    public static Dictionary<DateTime, decimal> Spread(decimal remaining, DateTime start, DateTime end, DateTime today, ISet<DateTime> holidays)
    {
        if (remaining <= 0m) return new Dictionary<DateTime, decimal>();
        if (end.Date < today.Date) return null;
        var from = start.Date < today.Date ? today.Date : start.Date;
        var days = PlanCalendar.Workdays(from, end.Date, holidays).ToList();
        if (days.Count == 0) days.Add(PlanCalendar.IsWorkday(end.Date, holidays) ? end.Date : PlanCalendar.AddWorkdays(end.Date, -1, holidays));
        var per = remaining / days.Count;
        return days.ToDictionary(d => d, d => per);
    }

    public static decimal Percent(decimal hours, decimal capacity) => capacity <= 0m ? (hours > 0m ? 999m : 0m) : Math.Round(100m * hours / capacity);

    public static DateTime Monday(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    public sealed class Item
    {
        public Case Case;
        public WorkItem Task;
        public Employee Person;
        public Discipline Discipline;
        public decimal Remaining;
        public Dictionary<DateTime, decimal> Days;
    }

    public sealed class Result
    {
        public Tenant Tenant;
        public DateTime From;
        public List<DateTime> WeekStarts = new List<DateTime>();
        public List<Employee> People = new List<Employee>();
        public List<Discipline> Disciplines = new List<Discipline>();
        public List<Item> Items = new List<Item>();
        public Dictionary<(Guid, DateTime), decimal> PersonCapacity = new Dictionary<(Guid, DateTime), decimal>();
        public decimal Overdue, Unscheduled, NoTask;
        public int WithoutEstimate;
    }

    public static List<Employee> PeopleOf(AppDatabase db, Tenant tenant)
    {
        var active = EmployeeStatus.ACTIVE;
        return Scope.PeopleOf(db, tenant, db.EmployeeSet.Where(e => e.Status == active).ToList());
    }

    public static List<Case> CasesInWork(AppDatabase db, Tenant tenant)
    {
        var open = CaseStatus.OPEN; var testing = CaseStatus.TESTING;
        var q = Scope.TenantProjects(db, tenant, db.CaseSet)
            .Where(c => (c.Status == open || c.Status == testing) && c.WaitingForCustomerSince == null && !c.ExcludeFromPlanning);
        return q.ToList();
    }

    public static Result Compute(AppDatabase db, Tenant tenant, DateTime from, int weeks, DateTime today)
    {
        var r = new Result { Tenant = tenant, From = Monday(from) };
        for (var i = 0; i < weeks; i++) r.WeekStarts.Add(r.From.AddDays(7 * i));
        var to = r.From.AddDays(7 * weeks - 1);
        var horizonTo = to.AddYears(2);
        var holidays = PlanCalendar.Holidays(db, tenant, (r.From < today ? r.From : today).AddYears(-1), horizonTo);
        r.People = PeopleOf(db, tenant);
        r.Disciplines = TenantConfig.Of(tenant, db.DisciplineSet).ToList().OrderBy(d => d.Order).ThenBy(d => d.Name).ToList();
        foreach (var p in r.People)
            foreach (var kv in Capacity.ForPerson(db, p, tenant, r.From, to, holidays))
                r.PersonCapacity[(p.Id, kv.Key)] = kv.Value;

        Discipline Own(Discipline d) => d == null || r.Disciplines.Any(x => x.Id == d.Id) ? d : (r.Disciplines.FirstOrDefault(x => x.Code == d.Code) ?? d);
        var cases = CasesInWork(db, tenant);
        var caseIds = cases.Select(c => c.Id).ToList();
        var work = WorkItemKind.WORK;
        var tasks = WorkItems.OpenWork(db.WorkItemSet).Where(w => w.Case != null && caseIds.Contains(w.Case.Id)).ToList();
        var taskIds = tasks.Select(t => t.Id).ToList();
        var loggedOnTask = db.ActivitySet.Where(a => a.WorkItem != null && taskIds.Contains(a.WorkItem.Id)).Select(a => new { a.WorkItem.Id, a.Hours }).ToList()
            .GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.Sum(x => x.Hours));
        var withTasks = db.WorkItemSet.Where(w => w.Kind == work && w.Case != null && caseIds.Contains(w.Case.Id)).Select(w => w.Case.Id).Distinct().ToList().ToHashSet();

        foreach (var t in tasks)
        {
            var estimate = MyWork.Hours(t);
            if (estimate <= 0m) { r.WithoutEstimate++; continue; }
            var remaining = estimate - (loggedOnTask.TryGetValue(t.Id, out var h) ? h : 0m);
            if (remaining <= 0m) continue;
            var days = Spread(remaining, ProjectPlan.StartOf(t), ProjectPlan.EndOf(t), today, holidays);
            if (days == null) { r.Overdue += remaining; continue; }
            r.Items.Add(new Item { Case = t.Case, Task = t, Person = t.Assignee, Discipline = Own(t.Discipline ?? t.Assignee?.Discipline), Remaining = remaining, Days = days });
        }
        foreach (var c in cases.Where(c => !withTasks.Contains(c.Id)))
        {
            if (c.EstimatedHours <= 0m) { r.WithoutEstimate++; continue; }
            var remaining = c.EstimatedHours - c.ActualHours;
            if (remaining <= 0m) continue;
            if (!c.EstimatedFinish.HasValue) { r.Unscheduled += remaining; continue; }
            var days = Spread(remaining, (c.EstimatedStart ?? today).Date, c.EstimatedFinish.Value.Date, today, holidays);
            if (days == null) { r.Overdue += remaining; continue; }
            r.Items.Add(new Item { Case = c, Person = c.Owner, Discipline = Own(c.Owner?.Discipline), Remaining = remaining, Days = days });
        }
        var withTaskIds = withTasks.ToList();
        r.NoTask = db.ActivitySet.Where(a => a.WorkItem == null && a.Case != null && withTaskIds.Contains(a.Case.Id)).Select(a => a.Hours).ToList().Sum();
        return r;
    }

    public sealed class Cell
    {
        public Discipline Discipline;
        public Employee Person;
        public DateTime WeekStart;
        public decimal Hours;
        public decimal Capacity;
        public HashSet<Guid> CaseIds = new HashSet<Guid>();
        public List<string> CaseNames = new List<string>();
        public decimal Percent => Load.Percent(Hours, Capacity);
    }

    public static List<Cell> Cells(Result r)
    {
        var cells = new List<Cell>();
        void Add(Cell cell, Item it, decimal hours)
        {
            cell.Hours += hours;
            if (it.Case != null && cell.CaseIds.Add(it.Case.Id)) cell.CaseNames.Add(it.Case.Name);
        }
        foreach (var w in r.WeekStarts)
        {
            var wEnd = w.AddDays(6);
            foreach (var p in r.People)
            {
                var cell = new Cell { Person = p, WeekStart = w };
                for (var d = w; d <= wEnd; d = d.AddDays(1)) cell.Capacity += r.PersonCapacity.TryGetValue((p.Id, d), out var c) ? c : 0m;
                foreach (var it in r.Items.Where(i => i.Person != null && i.Person.Id == p.Id))
                {
                    var h = it.Days.Where(kv => kv.Key >= w && kv.Key <= wEnd).Sum(kv => kv.Value);
                    if (h > 0m) Add(cell, it, h);
                }
                cells.Add(cell);
            }
            foreach (var d in r.Disciplines)
            {
                var cell = new Cell { Discipline = d, WeekStart = w };
                foreach (var p in r.People.Where(p => Capacity.DisciplinesOf(p).Any(x => x.Id == d.Id)))
                    for (var day = w; day <= wEnd; day = day.AddDays(1)) cell.Capacity += r.PersonCapacity.TryGetValue((p.Id, day), out var c) ? c : 0m;
                foreach (var it in r.Items.Where(i => i.Discipline != null && i.Discipline.Id == d.Id))
                {
                    var h = it.Days.Where(kv => kv.Key >= w && kv.Key <= wEnd).Sum(kv => kv.Value);
                    if (h > 0m) Add(cell, it, h);
                }
                cells.Add(cell);
            }
        }
        return cells;
    }

    public static string Recompute(AppDatabase db, Tenant tenant, DateTime now)
    {
        var cz = Lang.CsOf(tenant);
        if (!TenantModules.On(tenant, TenantModule.Plan)) return $"{tenant?.Code}: the Plan module is off.";
        var today = now.Date;
        var r = Compute(db, tenant, today, Weeks, today);
        var cells = Cells(r);
        var tid = tenant?.Id;
        db.LoadCellSet.DeleteRange(db.LoadCellSet.Where(c => c.Tenant.Id == tid).ToList());
        foreach (var c in cells.Where(c => c.Hours > 0m || c.Capacity > 0m))
            db.LoadCellSet.Add(new LoadCell
            {
                Tenant = tenant, Discipline = c.Discipline, Employee = c.Person, IsoYear = PlanCalendar.IsoYear(c.WeekStart), IsoWeek = PlanCalendar.IsoWeek(c.WeekStart),
                WeekStart = c.WeekStart, Hours = Math.Round(c.Hours, 1), Capacity = Math.Round(c.Capacity, 1), Percent = c.Percent,
                Cases = string.Join(" + ", c.CaseNames), ComputedAt = now,
            });
        var run = db.LoadRunSet.Where(x => x.Tenant.Id == tid).FirstOrDefault();
        if (run == null) run = db.LoadRunSet.Add(new LoadRun { Tenant = tenant });
        run.ComputedAt = now;
        run.OverdueHours = Math.Round(r.Overdue, 1);
        run.UnscheduledHours = Math.Round(r.Unscheduled, 1);
        run.NoTaskHours = Math.Round(r.NoTask, 1);
        run.WithoutEstimate = r.WithoutEstimate;
        run.Text = $"overdue {run.OverdueHours:0.#} h · no due date {run.UnscheduledHours:0.#} h · time without a task {run.NoTaskHours:0.#} h · no estimate {run.WithoutEstimate}";
        var alerts = Overloads(db, tenant, r, cells, now);

        try { alerts += "; " + CapacityWatch.Run(db, tenant, now); }
        catch (Exception ex) { App.Log.Warning($"[Expert] capacity {tenant?.Code}: {ex.Message}"); }
        db.SaveChanges();
        return $"{tenant?.Code ?? "-"}: {cells.Count(c => c.Hours > 0)} cells with load; {run.Text}; {alerts}";
    }

    public static string Overloads(AppDatabase db, Tenant tenant, Result r, List<Cell> cells, DateTime now)
    {
        var limit = TenantModules.OverloadPercent(tenant);
        var cz = Lang.CsOf(tenant);
        var horizon = r.From.AddDays(28);
        var wanted = new Dictionary<string, WorkItemInbox.Spec>();
        foreach (var c in cells.Where(c => c.WeekStart < horizon && c.Capacity > 0m && c.Percent > limit))
        {

            var who = c.Discipline != null ? "d:" + (YamlIo.Has(c.Discipline.Code) ? c.Discipline.Code : c.Discipline.Name) : "p:" + c.Person.Id.ToString("N");
            var legacyWho = c.Discipline != null ? "d:" + c.Discipline.Id.ToString("N") : who;
            var name = c.Discipline?.Name ?? c.Person?.Name ?? "";
            var week = $"{PlanCalendar.IsoYear(c.WeekStart)}-{PlanCalendar.IsoWeek(c.WeekStart)}";
            var projectKeys = c.CaseIds.Select(id => RecordsFile.ProjectKey(r.Items.First(i => i.Case != null && i.Case.Id == id).Case)).OrderBy(x => x, StringComparer.Ordinal);
            var fingerprint = ProjectWatch.Fnv(string.Join("\n", projectKeys)).ToString("x8");
            var legacyFingerprint = string.Join(",", c.CaseIds.OrderBy(x => x).Select(x => x.ToString("N").Substring(0, 6)));
            var conflict = c.CaseIds.Count >= 2;
            foreach (var cid in c.CaseIds)
            {
                var cs = r.Items.First(i => i.Case != null && i.Case.Id == cid).Case;
                var kind = conflict ? "conflict" : "overload";
                var key = $"cap:{kind}:{who}:{week}:{fingerprint}:{cid:N}";
                wanted[key] = new WorkItemInbox.Spec
                {
                    Key = key, LegacyKey = $"cap:{kind}:{legacyWho}:{week}:{legacyFingerprint}:{cid:N}", Project = cs, Assignee = cs.Owner, Tenant = cs.Tenant, Due = now.Date.AddDays(2),
                    Kind = conflict ? WorkItemKind.CAPACITY_CONFLICT : WorkItemKind.CAPACITY_OVERLOAD,
                    Severity = c.Percent > limit + 20m ? Severity.CRITICAL : Severity.WARNING,
                    Title = conflict ? $"Conflict in {Lang.Week(false, c.WeekStart)}: {name} {c.Percent:0} % ({string.Join(" + ", c.CaseNames)})"
                                     : $"{name} overloaded in {Lang.Week(false, c.WeekStart)}: {c.Percent:0} %",
                    Body = ($"Planned {c.Hours:0.#} h for a capacity of {c.Capacity:0.#} h (threshold {limit:0} %). Projects: {string.Join(", ", c.CaseNames)}. "
                                      + (conflict ? "Agree with the leaders of the projects concerned what moves or who helps." : "Move tasks, add a person or outside help.")),
                };
            }
        }
        int raised = 0, closed = 0;
        foreach (var s in wanted.Values) { WorkItemInbox.Raise(db, s, out var created); if (created) raised++; }
        var tid = tenant?.Id; var open = WorkItemState.OPEN;
        var k1 = WorkItemKind.CAPACITY_CONFLICT; var k2 = WorkItemKind.CAPACITY_OVERLOAD;
        foreach (var item in db.WorkItemSet.Where(x => x.State == open && (x.Kind == k1 || x.Kind == k2) && x.Tenant.Id == tid).ToList().Where(x => !wanted.ContainsKey(x.Key)))
        {
            item.State = WorkItemState.DONE; item.Reason = "resolved: the overload is gone"; item.ClosedAt = now; item.ClosedBy = WorkItemInbox.SystemCloser; closed++;
        }
        return $"overloads/conflicts: {raised} new, {closed} resolved";
    }

    public static string RecomputeAfterChange(AppDatabase db, WorkItem w, DateTime changedAt)
    {
        if (w == null || w.Case == null || !WorkItems.IsWork(w)) return null;
        var c = w.Case;
        if (c.Status != CaseStatus.OPEN && c.Status != CaseStatus.TESTING) return null;
        var tenant = c.Tenant;
        if (tenant == null || !TenantModules.On(tenant, TenantModule.Plan)) return null;
        var tid = tenant?.Id;
        var last = db.LoadRunSet.Where(x => x.Tenant.Id == tid).Select(x => x.ComputedAt).FirstOrDefault();
        if (last >= changedAt) return null;
        return Recompute(db, tenant, DateTime.Now);
    }

    public static string RecomputeAfterAbsence(AppDatabase db, Employee e, DateTime changedAt)
    {
        if (e == null) return null;
        var tenants = new List<Tenant>();
        if (e.CurrentTenant != null) tenants.Add(e.CurrentTenant);
        if (e.Account != null)
        {
            var account = e.Account;
            var customer = TenantRole.CUSTOMER;
            tenants.AddRange(db.TenantMembershipSet.Where(m => m.Active && m.User == account && m.Role != customer).Select(m => m.Tenant).ToList());
        }
        var lines = new List<string>();
        foreach (var tenant in tenants.Where(t => t.Active).GroupBy(t => t.Id).Select(g => g.First()))
        {
            if (!TenantModules.On(tenant, TenantModule.Plan)) continue;
            var tid = tenant.Id;
            var last = db.LoadRunSet.Where(x => x.Tenant.Id == tid).Select(x => x.ComputedAt).FirstOrDefault();
            if (last >= changedAt) continue;
            lines.Add(Recompute(db, tenant, DateTime.Now));
        }
        return lines.Count == 0 ? null : string.Join(" | ", lines);
    }

    public static string RecomputeAll(AppDatabase db, DateTime now)
    {
        var tenants = db.TenantSet.Where(t => t.Active).ToList();
        var lines = new List<string>();
        foreach (var t in tenants)
        {
            try { lines.Add(Recompute(db, t, now)); }
            catch (Exception ex) { App.Log.Warning($"[Load] {t?.Code}: {ex.Message}"); lines.Add($"{t?.Code}: {ex.Message}"); }
        }
        return string.Join(" | ", lines);
    }
}
