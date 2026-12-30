namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public static class PlanCalendar
{
    public static bool IsWeekend(DateTime d) => d.DayOfWeek == DayOfWeek.Saturday || d.DayOfWeek == DayOfWeek.Sunday;

    public static bool IsWorkday(DateTime d, ISet<DateTime> holidays) => !IsWeekend(d) && (holidays == null || !holidays.Contains(d.Date));

    public static HashSet<DateTime> Holidays(AppDatabase db, Tenant tenant, DateTime from, DateTime to)
    {
        var f = from.Date; var t = to.Date;
        return new HashSet<DateTime>(TenantConfig.Of(tenant, db.HolidaySet).Where(h => h.Date >= f && h.Date <= t)
            .Select(h => h.Date).ToList().Select(d => d.Date));
    }

    public static IEnumerable<DateTime> Workdays(DateTime from, DateTime to, ISet<DateTime> holidays)
    {
        for (var d = from.Date; d <= to.Date; d = d.AddDays(1))
            if (IsWorkday(d, holidays)) yield return d;
    }

    public static int CountWorkdays(DateTime from, DateTime to, ISet<DateTime> holidays) => Workdays(from, to, holidays).Count();

    public static DateTime AddWorkdays(DateTime d, int n, ISet<DateTime> holidays)
    {
        var step = n >= 0 ? 1 : -1; var left = Math.Abs(n); var x = d.Date;
        while (left > 0) { x = x.AddDays(step); if (IsWorkday(x, holidays)) left--; }
        return x;
    }

    public static int IsoWeek(DateTime d) => ISOWeek.GetWeekOfYear(d);
    public static int IsoYear(DateTime d) => ISOWeek.GetYear(d);
    public static DateTime IsoMonday(int year, int week) => ISOWeek.ToDateTime(year, week, DayOfWeek.Monday);

    public static string WeekLabel(DateTime d) => Lang.WeekYear(true, d);

    public static DateTime ShiftWeeks(DateTime d, int weeks) => d.Date.AddDays(7 * weeks);

    public static DateTime EasterSunday(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30, i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7;
        int m = (a + 11 * h + 22 * l) / 451, month = (h + l - 7 * m + 114) / 31, day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateTime(year, month, day);
    }

    public static List<(DateTime Date, string Name)> CzechHolidays(int year)
    {
        var easter = EasterSunday(year);
        return new List<(DateTime, string)>
        {
            (new DateTime(year, 1, 1), "New Year’s Day and Restoration Day"),
            (easter.AddDays(-2), "Good Friday"),
            (easter.AddDays(1), "Easter Monday"),
            (new DateTime(year, 5, 1), "Labour Day"),
            (new DateTime(year, 5, 8), "Victory Day"),
            (new DateTime(year, 7, 5), "Saints Cyril and Methodius Day"),
            (new DateTime(year, 7, 6), "Jan Hus Day"),
            (new DateTime(year, 9, 28), "Statehood Day"),
            (new DateTime(year, 10, 28), "Independence Day"),
            (new DateTime(year, 11, 17), "Struggle for Freedom and Democracy Day"),
            (new DateTime(year, 12, 24), "Christmas Eve"),
            (new DateTime(year, 12, 25), "Christmas Day"),
            (new DateTime(year, 12, 26), "St Stephen’s Day"),
        }.OrderBy(x => x.Item1).ToList();
    }

    public static string ImportCzech(AppDatabase db, Tenant tenant, int year, bool dryRun)
    {
        var have = Holidays(db, tenant, new DateTime(year, 1, 1), new DateTime(year, 12, 31));
        var add = CzechHolidays(year).Where(h => !have.Contains(h.Date)).ToList();
        if (!dryRun)
            foreach (var h in add) db.HolidaySet.Add(new Holiday { Date = h.Date, Name = h.Name, Tenant = tenant });
        return $"{(dryRun ? "[Dry run] " : "")}{year}: {add.Count} new holidays ({have.Count} there already).";
    }
}

public static class Capacity
{
    public const decimal FallbackDailyProjectHours = 6m;

    public static decimal HoursOn(DateTime day, decimal weeklyHours, decimal? ownDaily, decimal? disciplineDaily,
        bool holiday, decimal absenceFraction, DateTime? start, DateTime? end)
    {
        if (PlanCalendar.IsWeekend(day) || holiday) return 0m;
        if (start.HasValue && day.Date < start.Value.Date) return 0m;
        if (end.HasValue && day.Date > end.Value.Date) return 0m;
        var cap = weeklyHours > 0m ? weeklyHours / 5m : 8m;
        var project = ownDaily ?? disciplineDaily ?? FallbackDailyProjectHours;
        var hours = Math.Min(project, cap);
        var away = Math.Max(0m, Math.Min(1m, absenceFraction));
        return Math.Round(hours * (1m - away), 2);
    }

    public static decimal AbsenceFraction(DateTime day, DateTime from, DateTime to, decimal days, ISet<DateTime> holidays)
    {
        if (day.Date < from.Date || day.Date > to.Date || !PlanCalendar.IsWorkday(day, holidays)) return 0m;
        var n = PlanCalendar.CountWorkdays(from, to, holidays);
        if (n <= 0) return 0m;
        if (days <= 0m) return 1m;
        return Math.Min(1m, days / n);
    }

    public static decimal WeeklyHoursOf(Employee e, Tenant tenant) => e.WeeklyHours > 0m ? e.WeeklyHours : TenantModules.DefaultWeeklyHours(tenant);

    public static bool WeeklyHoursMissing(Employee e) => e.WeeklyHours <= 0m;

    public static Dictionary<DateTime, decimal> ForPerson(AppDatabase db, Employee e, Tenant tenant, DateTime from, DateTime to, ISet<DateTime> holidays = null)
    {
        holidays ??= PlanCalendar.Holidays(db, tenant, from, to);
        var eid = e.Id; var f = from.Date; var t = to.Date;
        var absences = db.VacationSet.Where(v => v.Employee.Id == eid && v.DateFrom <= t && v.DateTo >= f).ToList();
        var weekly = WeeklyHoursOf(e, tenant);
        var res = new Dictionary<DateTime, decimal>();
        for (var d = f; d <= t; d = d.AddDays(1))
        {
            var away = absences.Sum(a => AbsenceFraction(d, a.DateFrom, a.DateTo, a.Days, holidays));
            res[d] = HoursOn(d, weekly, e.DailyProjectHours, e.Discipline?.DailyProjectHours, holidays.Contains(d), away, e.StartDate, e.EndDate);
        }
        return res;
    }

    public static IEnumerable<Discipline> DisciplinesOf(Employee e) => e?.Discipline == null ? Enumerable.Empty<Discipline>() : new[] { e.Discipline };
}

public static class CompanyRelations
{
    public static IEnumerable<CompanyRelation> Of(Company c)
    {
        if (c == null) return Enumerable.Empty<CompanyRelation>();
        if (c.Relations != null && c.Relations.Any()) return c.Relations;
        return new[] { c.ServiceProvider ? CompanyRelation.OWN : CompanyRelation.CUSTOMER };
    }

    public static bool Is(Company c, CompanyRelation r) => Of(c).Any(x => x.Id == r.Id);
}
