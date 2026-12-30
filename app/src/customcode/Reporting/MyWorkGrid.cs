namespace AppNow.Platform.Packages.Makej.ai;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

public static class MyWorkGrid
{
    static readonly ConcurrentDictionary<string, (DateTime At, HashSet<DateTime> Days)> Cache = new();

    public static bool IsOff(AppDatabase db, IBusinessContext ctx, GenericReportData row, int day)
    {
        if (row == null) return false;
        var month = row.MonthDate;
        if (month == DateTime.MinValue || day < 1 || day > DateTime.DaysInMonth(month.Year, month.Month)) return false;
        var d = new DateTime(month.Year, month.Month, day);
        if (PlanCalendar.IsWeekend(d)) return true;
        return Holidays(db, ctx, month).Contains(d);
    }

    static HashSet<DateTime> Holidays(AppDatabase db, IBusinessContext ctx, DateTime month)
    {
        var tenant = TenantContext.Current(db, ctx);
        var key = $"{tenant?.Id}|{month:yyyy-MM}";
        var now = DateTime.Now;
        if (Cache.TryGetValue(key, out var hit) && now - hit.At < TimeSpan.FromMinutes(1)) return hit.Days;
        var first = new DateTime(month.Year, month.Month, 1);
        var days = PlanCalendar.Holidays(db, tenant, first, first.AddMonths(1).AddDays(-1));
        Cache[key] = (now, days);
        return days;
    }
}
