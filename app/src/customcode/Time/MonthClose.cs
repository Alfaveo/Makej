namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public static class MonthClose
{
    public const string KeyPrefix = "month0:";

    static bool Cs => false;
    static string L(string en, string cs) => en;
    static string D(DateTime d) => Lang.Date(Cs, d);
    static string DT(DateTime d) => Lang.Date(Cs, d) + d.ToString(" H:mm", System.Globalization.CultureInfo.InvariantCulture);
    public static string H(decimal h) => Math.Round(h, 2).ToString("0.##") + " h";
    static string Logs(int n, bool cs) => ((n == 1 ? "time log" : "time logs"));

    public static DateTime First(DateTime d) => new DateTime(d.Year, d.Month, 1);
    public static DateTime LastDay(DateTime month) => First(month).AddMonths(1).AddDays(-1);

    public static DateTime LastWorkday(DateTime month, ISet<DateTime> holidays)
    {
        var first = First(month);
        for (var d = LastDay(month); d >= first; d = d.AddDays(-1))
            if (PlanCalendar.IsWorkday(d, holidays)) return d;
        return LastDay(month);
    }

    public static bool Due(DateTime month, DateTime today, ISet<DateTime> holidays) => today.Date >= LastWorkday(month, holidays);

    public static bool Ended(DateTime month, DateTime today) => today.Date > LastDay(month);

    public static string Period(DateTime month) => First(month).ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static string MonthName(DateTime month, bool cs) =>
        First(month).ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    public static bool Touches(DateTime start, DateTime stop, ISet<DateTime> locked) =>
        locked != null && locked.Count > 0 && (locked.Contains(First(start)) || locked.Contains(First(stop)));

    public static string LockError(DateTime month, DateTime today, bool on, bool locked, int running)
    {
        if (!on) return "off";
        if (locked) return "locked";
        if (!Ended(month, today)) return "not-ended";
        if (running > 0) return "running";
        return null;
    }

    public static string AmendError(decimal hours, string reason, DateTime date, DateTime today, bool dateLocked, decimal total)
    {
        if (string.IsNullOrWhiteSpace(reason)) return "reason";
        if (hours == 0m || hours > 24m || hours < -24m) return "hours";
        if (date.Date > today.Date) return "future";
        if (dateLocked) return "locked";
        if (total + hours < 0m) return "negative";
        return null;
    }

    public static (DateTime Start, DateTime Stop) AmendTimes(DateTime day, decimal hours)
    {
        var d = day.Date;
        return hours >= 0m ? (d, d.AddHours((double)hours)) : (d.AddHours((double)-hours), d);
    }

    public static DateTime? MonthOfKey(string key)
    {
        if (string.IsNullOrEmpty(key) || !key.StartsWith(KeyPrefix)) return null;
        var parts = key.Split(':');
        return parts.Length >= 2 && DateTime.TryParseExact(parts[1], "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m) ? m : (DateTime?)null;
    }

    public static string Key(Tenant t, DateTime month, Employee person) => $"{KeyPrefix}{Period(month)}:{t?.Code ?? "-"}:{person.Id:N}";

    public static bool On(Tenant t) => t != null && t.TimeMonthClose && TenantModules.On(t, TenantModule.Time);
    public static bool OnCurrent(AppDatabase db, IBusinessContext ctx) => On(TenantContext.Current(db, ctx));
    public static string SwitchText(Tenant t) =>
        t != null && t.TimeMonthClose ? "Month close of time logs: on" : "Month close of time logs: off";

    static readonly object gate = new object();
    static readonly Dictionary<Guid, (DateTime At, HashSet<DateTime> Months)> locks = new Dictionary<Guid, (DateTime, HashSet<DateTime>)>();
    static readonly Dictionary<string, (DateTime At, Summary S)> summaries = new Dictionary<string, (DateTime, Summary)>();
    static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(10);

    public static void Forget() { lock (gate) { locks.Clear(); summaries.Clear(); } }

    public static HashSet<DateTime> LockedMonths(AppDatabase db, Tenant t)
    {
        if (t == null) return new HashSet<DateTime>();
        var id = t.Id;
        lock (gate)
            if (locks.TryGetValue(id, out var c) && DateTime.Now - c.At < CacheFor) return c.Months;
        var months = new HashSet<DateTime>(db.TimeMonthSet.Where(m => m.Tenant.Id == id && m.Locked).Select(m => m.Month).ToList().Select(d => d.Date));
        lock (gate) locks[id] = (DateTime.Now, months);
        return months;
    }

    public static Tenant TenantOf(AppDatabase db, Activity a) => a == null ? null : a.Tenant ?? TenantStamp.Derive(a);

    public static bool Locked(AppDatabase db, Activity a) => a != null && Touches(a.DateStart, a.DateStop, LockedMonths(db, TenantOf(db, a)));

    public static bool LockedAt(AppDatabase db, Tenant t, DateTime start, DateTime stop) => Touches(start, stop, LockedMonths(db, t));

    static bool StoredLocked(AppDatabase db, Activity a)
    {
        var months = LockedMonths(db, TenantOf(db, a));
        if (months.Count == 0) return false;
        var id = a.Id;
        var stored = db.ActivitySet.Where(x => x.Id == id).Select(x => new { x.DateStart, x.DateStop }).ToList().FirstOrDefault();
        return stored != null && Touches(stored.DateStart, stored.DateStop, months);
    }

    public static bool MayCreate(AppDatabase db, Activity a) =>
        a != null && !Locked(db, a) && (a.CorrectionOf == null || !string.IsNullOrWhiteSpace(a.CorrectionReason));

    public static bool MayChange(AppDatabase db, Activity a) => a != null && !Locked(db, a) && !StoredLocked(db, a);

    public static bool MayDeleteProject(AppDatabase db, Case c)
    {
        if (c == null) return true;
        var id = c.Id;
        var logs = db.ActivitySet.Where(a => a.Case.Id == id).ToList();
        return !logs.Any(a => Locked(db, a));
    }

    public static bool MayDeleteApplication(AppDatabase db, Product p)
    {
        if (p == null) return true;
        var id = p.Id;
        return db.CaseSet.Where(c => c.Product.Id == id).ToList().All(c => MayDeleteProject(db, c));
    }

    public static string LockedText(AppDatabase db, Activity a)
    {
        if (!Locked(db, a)) return "";
        var m = MonthName(First(a.DateStart), Cs);
        return $"This time log is in a locked month ({m}): it cannot be changed or deleted. Correct it by an amendment - a new time log in an open month with the difference in hours and the reason (Correct by an amendment).";
    }

    public static string CorrectionText(Activity a) =>
        a?.CorrectionOf == null ? ""
        : $"Amendment of the time log of {D(a.CorrectionOf.DateStart)} ({a.CorrectionOf.Name}, {H(a.CorrectionOf.Hours)}): {H(a.Hours)}. Reason: {a.CorrectionReason}";

    static TimeMonth Row(AppDatabase db, Tenant t, DateTime month)
    {
        if (t == null) return null;
        var m = First(month); var tid = t.Id;
        return db.TimeMonthSet.Where(x => x.Month == m && x.Tenant.Id == tid).ToList().FirstOrDefault();
    }

    static TimeMonth RowOrNew(AppDatabase db, Tenant t, DateTime month) =>
        Row(db, t, month) ?? db.TimeMonthSet.Add(new TimeMonth { Tenant = t, Month = First(month), Period = Period(month), Locked = false, LockedBy = "" });

    static List<Activity> MonthLogs(AppDatabase db, Tenant t, DateTime month, Guid? person = null)
    {
        var m = First(month); var next = m.AddMonths(1); var start = ActivityStatus.START;
        var q = Scope.TenantActivities(db, t, db.ActivitySet).Where(a => a.ActivityStatus != start && a.DateStart >= m && a.DateStart < next);
        if (person.HasValue) { var pid = person.Value; q = q.Where(a => a.Employee.Id == pid); }
        return q.ToList();
    }

    static int RunningIn(AppDatabase db, Tenant t, DateTime month)
    {
        var m = First(month); var next = m.AddMonths(1); var start = ActivityStatus.START;
        return Scope.TenantActivities(db, t, db.ActivitySet).Count(a => a.ActivityStatus == start && a.DateStart >= m && a.DateStart < next);
    }

    public sealed class PersonRow
    {
        public Employee Person;
        public int Logs;
        public decimal Hours;
        public TimeMonthConfirmation Confirmation;
    }

    public sealed class Summary
    {
        public Tenant Tenant;
        public DateTime Month;
        public TimeMonth Row;
        public List<PersonRow> People = new List<PersonRow>();
        public bool Locked => Row != null && Row.Locked;
    }

    public static bool Confirms(PersonRow r) => r?.Person != null && r.Person.Status == EmployeeStatus.ACTIVE && r.Person.Account != null && r.Logs > 0;

    public static bool Changed(PersonRow r) => r?.Confirmation != null && (r.Confirmation.Hours != r.Hours || r.Confirmation.Logs != r.Logs);

    public static Summary Compute(AppDatabase db, Tenant t, DateTime month)
    {
        var s = new Summary { Tenant = t, Month = First(month), Row = Row(db, t, month) };
        if (t == null) return s;
        var logs = MonthLogs(db, t, month);
        var rid = s.Row?.Id;
        var confirmations = rid == null ? new List<TimeMonthConfirmation>() : db.TimeMonthConfirmationSet.Where(c => c.TimeMonth.Id == rid).ToList();
        var byPerson = logs.Where(a => a.Employee != null).GroupBy(a => a.Employee.Id).ToDictionary(g => g.Key, g => g.ToList());
        var people = byPerson.Values.Select(g => g[0].Employee).ToList();
        people.AddRange(confirmations.Where(c => c.Employee != null && !byPerson.ContainsKey(c.Employee.Id)).Select(c => c.Employee));
        foreach (var p in people.GroupBy(p => p.Id).Select(g => g.First()).OrderBy(p => p.Name))
        {
            var list = byPerson.TryGetValue(p.Id, out var l) ? l : new List<Activity>();
            s.People.Add(new PersonRow
            {
                Person = p, Logs = list.Count, Hours = list.Sum(a => a.Hours),
                Confirmation = confirmations.Where(c => c.Employee != null && c.Employee.Id == p.Id).OrderByDescending(c => c.ConfirmedAt).FirstOrDefault(),
            });
        }
        return s;
    }

    static Summary Cached(AppDatabase db, Tenant t, DateTime month)
    {
        var key = $"{t?.Id}:{Period(month)}";
        lock (gate)
            if (summaries.TryGetValue(key, out var c) && DateTime.Now - c.At < TimeSpan.FromSeconds(5)) return c.S;
        var s = Compute(db, t, month);
        lock (gate) summaries[key] = (DateTime.Now, s);
        return s;
    }

    public static DateTime ToClose(AppDatabase db, Tenant t, DateTime today)
    {
        var m = First(today);
        return Due(m, today, PlanCalendar.Holidays(db, t, m, LastDay(m))) ? m : m.AddMonths(-1);
    }

    static List<WorkItem> OpenItems(AppDatabase db, Tenant t, DateTime month, Employee person)
    {
        var prefix = $"{KeyPrefix}{Period(month)}:{t?.Code ?? "-"}:";
        var open = WorkItemState.OPEN;
        var items = Scope.TenantWorkItems(db, t, db.WorkItemSet).Where(x => x.State == open && x.Key.StartsWith(prefix)).ToList();
        return person == null ? items : items.Where(x => x.Key == Key(t, month, person)).ToList();
    }

    public static string Run(AppDatabase db, Tenant tenant, DateTime now, DateTime? only = null)
    {

        var cz = ProjectWatch.Czech(tenant);
        var kind = WorkItemKind.TIME_MONTH_CONFIRM; var open = WorkItemState.OPEN; var tid = tenant?.Id;
        var existing = db.WorkItemSet.Where(x => x.State == open && x.Kind == kind).ToList()
            .Where(x => x.Tenant.Id == tid).ToList();
        var wanted = new Dictionary<string, WorkItemInbox.Spec>();
        var today = now.Date;
        if (On(tenant))
        {
            var months = new HashSet<DateTime>();

            var carried = new HashSet<DateTime>(existing.Select(x => MonthOfKey(x.Key)).Where(m => m.HasValue).Select(m => m.Value));
            if (only.HasValue) months.Add(First(only.Value));
            else
            {
                months.Add(First(today).AddMonths(-1));
                months.Add(First(today));
                months.UnionWith(carried);
            }
            foreach (var month in months)
            {
                var last = LastWorkday(month, PlanCalendar.Holidays(db, tenant, month, LastDay(month)));
                if (!only.HasValue && !carried.Contains(month) && today < last) continue;
                var s = Compute(db, tenant, month);
                if (s.Locked) continue;
                foreach (var r in s.People.Where(r => Confirms(r) && r.Confirmation == null))
                {
                    var key = Key(tenant, month, r.Person);
                    wanted[key] = new WorkItemInbox.Spec
                    {
                        Key = key, Kind = kind, Severity = Severity.INFO, Tenant = tenant, Assignee = r.Person, Due = last,
                        Title = $"Confirm your time logs for {MonthName(month, false)}",
                        Body = ($"In {MonthName(month, false)} you have {r.Logs} {Logs(r.Logs, false)} in {tenant.Name}, {H(r.Hours)} in total. Check them (Time and statements › My activities) "
                                 + "and confirm them with Confirm time logs (or Done). The managers then lock the month: a time log of a locked month can only be corrected by an amendment."),
                    };
                }
            }
        }
        int raised = 0, closed = 0;
        foreach (var s in wanted.Values) { WorkItemInbox.Raise(db, s, out var created); if (created) raised++; }
        foreach (var item in existing.Where(x => !wanted.ContainsKey(x.Key) && (!only.HasValue || MonthOfKey(x.Key) == First(only.Value))))
        {
            var m = MonthOfKey(item.Key);
            var row = m.HasValue ? Row(db, tenant, m.Value) : null;
            item.State = WorkItemState.DONE;
            item.Reason = !On(tenant) ? "resolved: month close is off"
                : row != null && row.Locked ? "resolved: the month is locked"
                : "resolved: the time logs are confirmed (or there are none)";
            item.ClosedAt = now; item.ClosedBy = WorkItemInbox.SystemCloser; closed++;
        }
        return $"month close: {raised} new, {closed} resolved";
    }

    public static string RunAll(AppDatabase db, DateTime now)
    {
        var tenants = db.TenantSet.Where(t => t.Active).ToList();
        var lines = new List<string>();
        foreach (var t in tenants.Where(t => On(t) || db.WorkItemSet.Any(x => x.State == WorkItemState.OPEN && x.Kind == WorkItemKind.TIME_MONTH_CONFIRM && x.Tenant.Id == t.Id)))
        {
            try { lines.Add($"{t.Code}: " + Run(db, t, now)); }
            catch (Exception ex) { App.Log.Warning($"[Month close] {t.Code}: {ex.Message}"); }
        }
        db.SaveChanges();
        return lines.Count == 0 ? "month close disabled" : string.Join(" | ", lines);
    }

    public static string RaiseNow(AppDatabase db, IBusinessContext ctx, DateTime? month)
    {
        var t = TenantContext.Current(db, ctx);
        RequireManager(db, ctx, t);
        var m = First(month ?? ToClose(db, t, DateTime.Today));
        var text = Run(db, t, DateTime.Now, m);
        db.SaveChanges();
        return $"{MonthName(m, Cs)}: {text}";
    }

    public static TimeMonthConfirmation Record(AppDatabase db, Tenant t, Employee person, DateTime month, string by, DateTime now)
    {
        var m = First(month);
        if (!On(t)) throw new BusinessException("Month close is off in this company (Settings › Modules › Time).");
        if (person == null) throw new BusinessException("Your account has no person in Makej.");
        var row = RowOrNew(db, t, m);
        if (row.Locked) throw new BusinessException($"{MonthName(m, false)} is locked already: the time logs cannot be confirmed or changed any more.");
        var logs = MonthLogs(db, t, m, person.Id);
        var pid = person.Id; var rid = row.Id;
        var c = db.TimeMonthConfirmationSet.Where(x => x.TimeMonth.Id == rid && x.Employee.Id == pid).ToList().FirstOrDefault()
                ?? db.TimeMonthConfirmationSet.Add(new TimeMonthConfirmation { TimeMonth = row, Employee = person });
        c.ConfirmedAt = now;
        c.ConfirmedBy = by ?? "";
        c.Hours = logs.Sum(a => a.Hours);
        c.Logs = logs.Count;
        App.Log.Info($"[Month close] {t.Code} {Period(m)}: {person.Name} confirmed {c.Logs} log(s), {c.Hours:0.##} h ({by}).");
        return c;
    }

    public static string Confirm(AppDatabase db, IBusinessContext ctx, WorkItem item, DateTime? month)
    {
        var me = TenantContext.EmployeeOf(db, ctx);
        Tenant t; DateTime m;
        if (item != null)
        {
            var km = MonthOfKey(item.Key);
            if (item.Kind != WorkItemKind.TIME_MONTH_CONFIRM || !km.HasValue)
                throw new BusinessException("This item is not a confirmation of time logs.");
            if (me == null || item.Assignee == null || item.Assignee.Id != me.Id || !WorkItemInbox.CanAct(db, ctx, item))
                throw new BusinessException("This item is not yours: everybody confirms their own time logs.");
            t = item.Tenant; m = km.Value;
        }
        else
        {
            t = TenantContext.Current(db, ctx);
            m = First(month ?? ToClose(db, t, DateTime.Today));
        }
        if (!Access.CanWrite(db, ctx)) throw new BusinessException("You may not change data in this company.");
        var now = DateTime.Now;
        var c = Record(db, t, me, m, ctx.User?.Name ?? me?.Name, now);
        foreach (var x in OpenItems(db, t, m, me))
        {
            x.State = WorkItemState.DONE; x.Reason = "confirmed"; x.ClosedAt = now; x.ClosedBy = ctx.User?.Name ?? "";
        }
        db.SaveChanges();
        Forget();
        return $"Time logs for {MonthName(m, false)} confirmed: {c.Logs} {Logs((int)c.Logs, false)}, {H(c.Hours)}.";
    }

    public static void OnDone(AppDatabase db, IBusinessContext ctx, WorkItem item)
    {
        var m = MonthOfKey(item?.Key);
        if (!m.HasValue || item.Assignee == null || !On(item.Tenant)) return;
        var row = Row(db, item.Tenant, m.Value);
        if (row != null && row.Locked) return;
        Record(db, item.Tenant, item.Assignee, m.Value, ctx?.User?.Name ?? item.Assignee.Name, DateTime.Now);
        Forget();
    }

    static bool IsManager(AppDatabase db, IBusinessContext ctx) => Access.IsManager(db, ctx) && Access.CanWrite(db, ctx);

    static void RequireManager(AppDatabase db, IBusinessContext ctx, Tenant t)
    {
        if (t == null) throw new BusinessException("Choose a company.");
        if (!IsManager(db, ctx)) throw new BusinessException("Only a manager of the company (owner or administrator) locks and unlocks a month.");
    }

    static string LockMessage(string err, DateTime m) => err switch
    {
        "off" => "Month close is off in this company (Settings › Modules › Time).",
        "locked" => $"{MonthName(m, false)} is locked already.",
        "not-ended" => $"{MonthName(m, false)} has not ended yet: a month is locked from its next day on.",
        "running" => $"A timer started in {MonthName(m, false)} still runs: stop it first.",
        _ => err,
    };

    public static string Lock(AppDatabase db, IBusinessContext ctx, DateTime? month, string note)
    {
        var t = TenantContext.Current(db, ctx);
        RequireManager(db, ctx, t);
        var m = First(month ?? ToClose(db, t, DateTime.Today));
        var row = Row(db, t, m);
        var err = LockError(m, DateTime.Today, On(t), row != null && row.Locked, RunningIn(db, t, m));
        if (err != null) throw new BusinessException(LockMessage(err, m));
        row ??= RowOrNew(db, t, m);
        var now = DateTime.Now; var by = ctx.User?.Name ?? "";
        row.Locked = true; row.LockedAt = now; row.LockedBy = by;
        db.TimeMonthEventSet.Add(new TimeMonthEvent { TimeMonth = row, At = now, By = by, Locked = true, Reason = (note ?? "").Trim() });
        foreach (var x in OpenItems(db, t, m, null))
        {
            x.State = WorkItemState.DONE; x.Reason = "resolved: the month is locked"; x.ClosedAt = now; x.ClosedBy = WorkItemInbox.SystemCloser;
        }
        db.SaveChanges();
        Forget();
        var s = Compute(db, t, m);
        var missing = s.People.Count(r => Confirms(r) && r.Confirmation == null);
        App.Log.Info($"[Month close] {t.Code} {Period(m)} locked by {by}; {missing} person(s) had not confirmed.");
        return $"{MonthName(m, false)} is locked. Its time logs cannot be changed any more; correct them by an amendment.{(missing > 0 ? $" Not confirmed by {missing} of them." : "")}";
    }

    public static string Unlock(AppDatabase db, IBusinessContext ctx, DateTime? month, string reason)
    {
        var t = TenantContext.Current(db, ctx);
        RequireManager(db, ctx, t);
        var m = First(month ?? ToClose(db, t, DateTime.Today));
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Say why the month is unlocked.");
        var row = Row(db, t, m);
        if (row == null || !row.Locked) throw new BusinessException($"{MonthName(m, false)} is not locked.");
        var now = DateTime.Now; var by = ctx.User?.Name ?? "";
        row.Locked = false;
        db.TimeMonthEventSet.Add(new TimeMonthEvent { TimeMonth = row, At = now, By = by, Locked = false, Reason = reason.Trim() });
        db.SaveChanges();
        Forget();
        App.Log.Info($"[Month close] {t.Code} {Period(m)} unlocked by {by}: {reason.Trim()}");
        return $"{MonthName(m, false)} is unlocked: its time logs can be changed again. The reason is in the history.";
    }

    public static List<DateTime> StatementDates(AppDatabase db, Tenant t, DateTime billingDate)
    {
        var locked = LockedMonths(db, t);
        var dates = new List<DateTime>();
        var prev = First(billingDate).AddMonths(-1);
        if (locked.Contains(prev)) dates.Add(LastDay(prev));
        if (locked.Contains(First(billingDate))) dates.Add(billingDate.Date);
        foreach (var m in new[] { prev, First(billingDate) }.Where(m => !locked.Contains(m)))
            App.Log.Info($"[Statement] {t?.Code}: month close is on and {Period(m)} is not locked - no statements from it yet.");
        return dates;
    }

    public static decimal HoursBetween(DateTime start, DateTime stop)
    {
        var minutes = stop.Ticks / TimeSpan.TicksPerMinute - start.Ticks / TimeSpan.TicksPerMinute;
        return Math.Round(minutes / 60m, 2);
    }

    public static bool MayAmend(AppDatabase db, IBusinessContext ctx, Activity a) =>
        a != null && Locked(db, a) && Access.CanWrite(db, ctx) && Scope.CanView(db, ctx, a)
        && (Access.IsManager(db, ctx) || (a.Employee != null && a.Employee.Account == ctx.User));

    static decimal TotalOf(AppDatabase db, Activity a)
    {
        var id = a.Id;
        return a.Hours + (db.ActivitySet.Where(x => x.CorrectionOf.Id == id).Sum(x => (decimal?)x.Hours) ?? 0m);
    }

    public static bool AmendDateOk(AppDatabase db, Activity a, DateTime? date, decimal hours)
    {
        if (a == null) return true;
        var day = (date ?? DateTime.Today).Date;
        var (start, stop) = AmendTimes(day, hours);
        return day <= DateTime.Today && !LockedAt(db, TenantOf(db, a), start, stop);
    }

    public static bool AmendHoursOk(AppDatabase db, Activity a, decimal hours) =>
        a == null || (hours != 0m && hours >= -24m && hours <= 24m && TotalOf(db, a) + hours >= 0m);

    public static string Amend(AppDatabase db, IBusinessContext ctx, Activity a, DateTime? date, decimal hours, string reason, string name)
    {
        if (!MayAmend(db, ctx, a))
            throw new BusinessException("Only a time log of a locked month is corrected by an amendment, by its person or a manager.");
        var t = TenantOf(db, a);
        var day = (date ?? DateTime.Today).Date;
        var (start, stop) = AmendTimes(day, hours);
        var total = TotalOf(db, a);
        var err = AmendError(hours, reason, day, DateTime.Today, LockedAt(db, t, start, stop), total);
        if (err != null)
            throw new BusinessException(err switch
            {
                "reason" => "Say why the time log is corrected.",
                "hours" => "The amendment's hours: the difference, not 0, at most 24 up or down (e.g. -1.5).",
                "future" => "The amendment's date cannot be in the future.",
                "locked" => $"The date {D(day)} is in a locked month: an amendment goes to an open month (e.g. today).",
                "negative" => $"The time log would go below zero: it has {H(total)} with its amendments.",
                _ => err,
            });
        var text = string.IsNullOrWhiteSpace(name)
            ? $"Correction of {D(a.DateStart)}: {a.Name}"
            : name.Trim();
        if (text.Length > 250) text = text.Substring(0, 250);
        var row = db.ActivitySet.Add(new Activity
        {
            Case = a.Case, Employee = a.Employee, Product = a.Product, Company = a.Company, Tenant = a.Tenant ?? t, WorkItem = a.WorkItem,
            ActivityStatus = ActivityStatus.STOP, Name = text, DateStart = start, DateStop = stop, Hours = hours,
            Week = Utils.GetWeekNumber(day), ProjectStatus = a.Case?.Status ?? a.ProjectStatus,
            CostRate = a.CostRate, CostCurrency = a.CostCurrency ?? Currency.CZK,
            CorrectionOf = a, CorrectionReason = reason.Trim(),
        });

        row.DateStart = start; row.DateStop = stop; row.Hours = hours;
        App.Log.Info($"[Month close] amendment {hours:0.##} h of {a.Employee?.Name}'s log of {a.DateStart:yyyy-MM-dd} by {ctx.User?.Name}: {reason.Trim()}");
        return $"The amendment is logged on {D(day)}: {H(hours)}. The locked time log stays as it was.";
    }

    public static bool ShowPage(AppDatabase db, IBusinessContext ctx)
    {
        if (Access.IsCustomer(db, ctx)) return false;
        var t = TenantContext.Current(db, ctx);
        if (t == null || !TenantModules.On(t, TenantModule.Time)) return false;
        if (On(t)) return true;

        var tid = t.Id;
        return Access.IsManager(db, ctx) && db.TimeMonthSet.Any(m => m.Tenant.Id == tid && m.Locked);
    }

    static Tenant Cur(AppDatabase db, IBusinessContext ctx) => TenantContext.Current(db, ctx);
    public static DateTime MonthOf(AppDatabase db, IBusinessContext ctx, DateTime? month) => First(month ?? ToClose(db, Cur(db, ctx), DateTime.Today));
    static Summary S(AppDatabase db, IBusinessContext ctx, DateTime? month) => Cached(db, Cur(db, ctx), MonthOf(db, ctx, month));

    public static string Subtitle(AppDatabase db, IBusinessContext ctx, DateTime? month)
    {
        var s = S(db, ctx, month);
        var name = MonthName(s.Month, Cs);
        if (s.Locked) return $"{name} – locked";
        var to = s.People.Count(Confirms);
        var done = s.People.Count(r => Confirms(r) && r.Confirmation != null);
        return $"{name} – open, confirmed {done} of {to}";
    }

    public static string StateText(AppDatabase db, IBusinessContext ctx, DateTime? month)
    {
        var s = S(db, ctx, month);
        var name = MonthName(s.Month, Cs);
        if (s.Locked)
            return $"{name} was locked on {DT(s.Row.LockedAt ?? DateTime.Now)} by {s.Row.LockedBy}. Its time logs cannot be changed, deleted or added; a correction is an amendment in an open month (on the time log: Correct by an amendment). Only a manager unlocks the month, with a reason.";
        var last = LastWorkday(s.Month, PlanCalendar.Holidays(db, s.Tenant, s.Month, LastDay(s.Month)));
        return $"{name} is open. On its last working day ({D(last)}) everybody with a time log gets the item \"Confirm your time logs\" in My day. After the month ends, a manager locks it.";
    }

    public static bool IsLocked(AppDatabase db, IBusinessContext ctx, DateTime? month) => S(db, ctx, month).Locked;

    public static bool CanLock(AppDatabase db, IBusinessContext ctx, DateTime? month)
    {
        if (!IsManager(db, ctx)) return false;
        var s = S(db, ctx, month);
        return LockError(s.Month, DateTime.Today, On(s.Tenant), s.Locked, 0) == null;
    }

    public static bool CanUnlock(AppDatabase db, IBusinessContext ctx, DateTime? month) => IsManager(db, ctx) && S(db, ctx, month).Locked;

    public static bool CanGenerate(AppDatabase db, IBusinessContext ctx, DateTime? month) =>
        IsManager(db, ctx) && Access.Can(ctx, db, Permission.InvoiceIssue) && TenantModules.OnCurrent(db, ctx, TenantModule.Time) && S(db, ctx, month).Locked;

    public static bool CanRaise(AppDatabase db, IBusinessContext ctx, DateTime? month) => IsManager(db, ctx) && OnCurrent(db, ctx) && !S(db, ctx, month).Locked;

    static PersonRow Mine(AppDatabase db, IBusinessContext ctx, DateTime? month)
    {
        var me = TenantContext.EmployeeOf(db, ctx);
        return me == null ? null : S(db, ctx, month).People.FirstOrDefault(r => r.Person.Id == me.Id);
    }

    public static bool CanConfirm(AppDatabase db, IBusinessContext ctx, DateTime? month)
    {
        if (!OnCurrent(db, ctx) || !Access.CanWrite(db, ctx)) return false;
        var s = S(db, ctx, month);
        var mine = Mine(db, ctx, month);
        return !s.Locked && s.Month <= First(DateTime.Today) && mine != null && mine.Logs > 0 && (mine.Confirmation == null || Changed(mine));
    }

    public static IQueryable<Employee> People(AppDatabase db, IBusinessContext ctx, IQueryable<Employee> set, DateTime? month)
    {
        var s = S(db, ctx, month);
        var me = TenantContext.EmployeeOf(db, ctx);
        var ids = s.People.Select(r => r.Person.Id).Where(id => Access.IsManager(db, ctx) || (me != null && id == me.Id)).ToList();

        return set.Where(e => ids.Contains(e.Id)).ToList().AsQueryable();
    }

    static PersonRow RowOf(AppDatabase db, IBusinessContext ctx, Employee e, DateTime? month) =>
        e == null ? null : S(db, ctx, month).People.FirstOrDefault(r => r.Person.Id == e.Id);

    public static long LogsOf(AppDatabase db, IBusinessContext ctx, Employee e, DateTime? month) => RowOf(db, ctx, e, month)?.Logs ?? 0;
    public static decimal HoursOf(AppDatabase db, IBusinessContext ctx, Employee e, DateTime? month) => RowOf(db, ctx, e, month)?.Hours ?? 0m;

    public static string ConfirmationText(AppDatabase db, IBusinessContext ctx, Employee e, DateTime? month)
    {
        var r = RowOf(db, ctx, e, month);
        if (r == null) return "";
        if (r.Confirmation == null)
            return !Confirms(r) ? "does not confirm (no account or not active)" : "not confirmed";
        var when = DT(r.Confirmation.ConfirmedAt);
        return Changed(r)
            ? $"confirmed {when}, changed since ({H(r.Confirmation.Hours)} → {H(r.Hours)})"
            : $"confirmed {when}";
    }

    public static bool NotConfirmed(AppDatabase db, IBusinessContext ctx, Employee e, DateTime? month)
    {
        var r = RowOf(db, ctx, e, month);
        return r != null && Confirms(r) && (r.Confirmation == null || Changed(r));
    }

    public static string LockSummary(AppDatabase db, IBusinessContext ctx, DateTime? month)
    {
        var s = S(db, ctx, month);
        var name = MonthName(s.Month, Cs);
        var missing = s.People.Where(r => Confirms(r) && r.Confirmation == null).Select(r => r.Person.Name).ToList();
        var changed = s.People.Where(r => Changed(r)).Select(r => r.Person.Name).ToList();
        var text = $"Lock {name}: its time logs ({s.People.Sum(r => r.Logs)}, {H(s.People.Sum(r => r.Hours))}) cannot be changed afterwards; corrections only by an amendment.";
        if (missing.Count > 0) text += " " + $"Not confirmed: {string.Join(", ", missing)}.";
        if (changed.Count > 0) text += " " + $"Changed after the confirmation: {string.Join(", ", changed)}.";
        if (missing.Count == 0 && changed.Count == 0) text += " " + "Everybody has confirmed.";
        return text;
    }

    public static string UnlockText(AppDatabase db, IBusinessContext ctx, DateTime? month)
    {
        var name = MonthName(MonthOf(db, ctx, month), Cs);
        return $"Unlock {name}: its time logs can be changed again until it is locked again. The reason is written to the month's history.";
    }

    public static string AmendHeader(Activity a) =>
        a == null ? ""
        : $"Corrected time log: {D(a.DateStart)}, {a.Name}, {H(a.Hours)} ({a.Employee?.Name}). It stays as it is; the amendment is a new time log with the difference in hours in an open month.";

    public static IQueryable<TimeMonthEvent> Events(AppDatabase db, IBusinessContext ctx, IQueryable<TimeMonthEvent> set, DateTime? month)
    {
        var rid = S(db, ctx, month).Row?.Id;
        return rid == null ? set.Where(x => false) : set.Where(x => x.TimeMonth.Id == rid);
    }

    public static string EventText(TimeMonthEvent e) => e == null ? "" : e.Locked ? "locked" : "unlocked";
}
