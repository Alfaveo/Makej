namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Globalization;

public static class Lang
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static bool Cs => false;

    public static bool CsOf(Tenant t) => ProjectWatch.Czech(t);

    public static string L(string en, string cs) => en;

    public static string L(bool cs, string en, string cs2) => en;

    public static string Date(bool cs, DateTime d) => d.ToString("d MMM yyyy", Inv);

    public static string Date(bool cs, DateTime? d) => d.HasValue ? Date(cs, d.Value) : "";

    public static string Day(bool cs, DateTime d) => d.ToString("d MMM", Inv);

    public static string Day(bool cs, DateTime? d) => d.HasValue ? Day(cs, d.Value) : "";

    public static string Stamp(bool cs, DateTime d) => d.ToString("d MMM yyyy HH:mm", Inv);

    public static string Stamp(bool cs, DateTime? d) => d.HasValue ? Stamp(cs, d.Value) : "";

    public static string Month(bool cs, DateTime d) => d.ToString("MMM", Inv);

    public static string WeekDay(bool cs, DateTime d) => d.ToString("ddd d MMM", Inv);

    public static string WeekMark(bool cs) => "CW";

    public static string Week(bool cs, int week) => WeekMark(cs) + week;

    public static string Week(bool cs, DateTime d) => Week(cs, PlanCalendar.IsoWeek(d));

    public static string WeekYear(bool cs, int week, int year) => $"CW {week}/{year}";

    public static string WeekYear(bool cs, DateTime d) => WeekYear(cs, PlanCalendar.IsoWeek(d), PlanCalendar.IsoYear(d));

    public static string Date(DateTime d) => Date(Cs, d);

    public static string Date(DateTime? d) => Date(Cs, d);

    public static string Day(DateTime d) => Day(Cs, d);

    public static string Day(DateTime? d) => Day(Cs, d);

    public static string Stamp(DateTime d) => Stamp(Cs, d);

    public static string Stamp(DateTime? d) => Stamp(Cs, d);

    public static string Week(int week) => Week(Cs, week);

    public static string Week(DateTime d) => Week(Cs, d);

    public static string WeekYear(int week, int year) => WeekYear(Cs, week, year);

    public static string WeekYear(DateTime d) => WeekYear(Cs, d);

    public static string Yes(bool v) => v ? "yes" : "";
}
