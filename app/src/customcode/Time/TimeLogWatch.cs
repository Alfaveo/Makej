namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class TimeLogWatch
{
    public const string KeyPrefix = "time0:";

    public const int PersonAfter = 2;
    public const int ManagersAfter = 5;

    public const int LookbackDays = 60;

    static string D(DateTime d) => d.ToString("d. M. yyyy");
    public static string Days(int n) => n == 1 ? "working day" : "working days";

    public static int Missed(DateTime lastLog, DateTime today, Func<DateTime, bool> works, int lookback)
    {
        var from = lastLog.Date.AddDays(1);
        var limit = today.Date.AddDays(-lookback);
        if (from < limit) from = limit;
        var n = 0;
        for (var d = from; d < today.Date; d = d.AddDays(1))
            if (works(d)) n++;
        return n;
    }

    public static (bool Person, bool Managers) Levels(int missed) => (missed >= PersonAfter, missed >= ManagersAfter);

    public static Employee PersonOf(AppDatabase db, WorkItem item)
    {
        var key = item?.Key ?? "";
        if (!key.StartsWith(KeyPrefix)) return null;
        var parts = key.Split(':');
        if (parts.Length < 2 || !Guid.TryParse(parts[1], out var id)) return null;
        return db.EmployeeSet.FirstOrDefault(e => e.Id == id);
    }

    static DateTime? LastLog(AppDatabase db, Employee e, Tenant tenant, DateTime today)
    {
        var eid = e.Id; var end = today.Date.AddDays(1);
        var tid = tenant.Id;
        return db.ActivitySet.Where(a => a.Employee.Id == eid && a.DateStart < end && a.Tenant.Id == tid).Select(a => (DateTime?)a.DateStart).Max();
    }

    public static string Run(AppDatabase db, Tenant tenant, DateTime now)
    {
        if (tenant == null) return "";

        var tid = tenant.Id; var open = WorkItemState.OPEN; var kind = WorkItemKind.TIME_NOT_LOGGED;
        var wanted = new Dictionary<string, WorkItemInbox.Spec>();
        if (TenantModules.On(tenant, TenantModule.Time))
        {
            var today = now.Date;
            var people = Load.PeopleOf(db, tenant);
            var holidays = PlanCalendar.Holidays(db, tenant, today.AddDays(-LookbackDays - 7), today);
            List<Employee> managers = null;
            foreach (var p in people.Where(e => e.Status == EmployeeStatus.ACTIVE && e.WeeklyHours > 0m && e.Account != null))
            {
                var last = LastLog(db, p, tenant, today);
                if (!last.HasValue || last.Value.Date >= today.AddDays(-1)) continue;
                var eid = p.Id; var from = today.AddDays(-LookbackDays);
                var absences = db.VacationSet.Where(v => v.Employee.Id == eid && v.DateTo >= from && v.DateFrom <= today).ToList();
                bool Works(DateTime d)
                {
                    var away = absences.Sum(a => Capacity.AbsenceFraction(d, a.DateFrom, a.DateTo, a.Days, holidays));
                    return away < 1m && Capacity.HoursOn(d, p.WeeklyHours, null, null, holidays.Contains(d), 0m, p.StartDate, p.EndDate) > 0m;
                }
                var missed = Missed(last.Value, today, Works, LookbackDays);
                var (toPerson, toManagers) = Levels(missed);
                if (!toPerson) continue;
                var gap = last.Value.Date.AddDays(1);
                var many = last.Value.Date < today.AddDays(-LookbackDays) ? "+" : "";
                var key0 = $"{KeyPrefix}{p.Id:N}:{gap:yyyyMMdd}:";
                wanted[key0 + p.Id.ToString("N")] = new WorkItemInbox.Spec
                {
                    Key = key0 + p.Id.ToString("N"), Kind = kind, Severity = Severity.WARNING, Tenant = tenant, Assignee = p, Due = today,
                    Title = $"You have not logged any work for {missed}{many} working day{(missed == 1 ? "" : "s")}",
                    Body = ($"Your last time log is from {Lang.Date(false, last.Value)}; since then {missed}{many} of your working days have no log (holidays, absences and days off do not count). "
                             + "Log the work you did (Log time on the task or in Time logs). The alert resolves itself when you log time."),
                };
                if (!toManagers) continue;
                managers ??= CapacityWatch.Managers(db, tenant, people);
                foreach (var m in managers.Where(m => m.Id != p.Id))
                    wanted[key0 + m.Id.ToString("N")] = new WorkItemInbox.Spec
                    {
                        Key = key0 + m.Id.ToString("N"), Kind = kind, Severity = Severity.WARNING, Tenant = tenant, Assignee = m, Due = today,
                        Title = $"{p.Name} has not logged any work for {missed}{many} working days",
                        Body = ($"The last time log of {p.Name} is from {Lang.Date(false, last.Value)}; since then {missed}{many} of their working days have no log (holidays, absences and days off do not count). "
                                 + "Ask them to log their work, or record their absence. The alert resolves itself when they log time."),
                    };
            }
        }
        int raised = 0, closed = 0;
        foreach (var s in wanted.Values) { WorkItemInbox.Raise(db, s, out var created); if (created) raised++; }
        foreach (var item in db.WorkItemSet.Where(x => x.State == open && x.Kind == kind && x.Tenant.Id == tid).ToList().Where(x => !wanted.ContainsKey(x.Key)))
        {
            item.State = WorkItemState.DONE;
            item.Reason = "resolved: time is logged (or the person is not watched any more)";
            item.ClosedAt = now; item.ClosedBy = WorkItemInbox.SystemCloser; closed++;
        }
        return $"no time log: {raised} new, {closed} resolved";
    }

    public static string RunAll(AppDatabase db, DateTime now)
    {
        var tenants = db.TenantSet.Where(t => t.Active).ToList();
        var lines = new List<string>();
        foreach (var t in tenants)
        {
            try { lines.Add($"{t?.Code ?? "-"}: " + Run(db, t, now)); }
            catch (Exception ex) { App.Log.Warning($"[Expert] time logs {t?.Code}: {ex.Message}"); }
        }
        db.SaveChanges();
        return string.Join(" | ", lines);
    }

    public static int AfterLog(AppDatabase db, Activity a)
    {
        if (a?.Employee == null) return 0;
        var prefix = KeyPrefix + a.Employee.Id.ToString("N") + ":";
        var open = WorkItemState.OPEN;

        var tid = MonthClose.TenantOf(db, a)?.Id;
        var items = db.WorkItemSet.Where(x => x.State == open && x.Key.StartsWith(prefix) && x.Tenant.Id == tid).ToList();
        foreach (var item in items)
        {
            item.State = WorkItemState.DONE;
            item.Reason = "resolved: time is logged";
            item.ClosedAt = DateTime.Now;
            item.ClosedBy = WorkItemInbox.SystemCloser;
        }
        return items.Count;
    }
}
