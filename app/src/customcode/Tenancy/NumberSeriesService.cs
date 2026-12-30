namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;
using System.Text.RegularExpressions;

public static class NumberSeriesService
{
    public const string Project = "PROJECT";
    public const string Invoice = "INVOICE";

    public static NumberSeries SeriesOf(AppDatabase db, Tenant tenant, string docType)
    {
        if (tenant == null) return null;
        var id = tenant.Id;
        return db.NumberSeriesSet.FirstOrDefault(s => s.Tenant.Id == id && s.DocType == docType);
    }

    public static string Next(AppDatabase db, Tenant tenant, string docType, DateTime? on = null)
    {
        var series = SeriesOf(db, tenant, docType);
        if (series == null) return null;
        var date = on ?? DateTime.Today;
        if (series.YearReset && series.LastYear != date.Year)
        {
            series.Counter = 0;
            series.LastYear = date.Year;
        }
        series.Counter += 1;
        if (series.LastYear == 0) series.LastYear = date.Year;
        return Format(series.Pattern, series.Prefix, series.Counter, date);
    }

    public static string AssignProjectNumber(AppDatabase db, Case project)
    {
        if (project == null || !string.IsNullOrWhiteSpace(project.Number)) return project?.Number;
        var number = Next(db, Scope.TenantOf(db, project), Project);
        if (number != null) project.Number = number;
        return project.Number;
    }

    public static string Format(string pattern, string prefix, long counter, DateTime date)
    {
        var p = string.IsNullOrWhiteSpace(pattern) ? "{prefix}{yyyy}{seq:4}" : pattern;
        p = p.Replace("{prefix}", prefix ?? "").Replace("{yyyy}", date.Year.ToString("D4")).Replace("{yy}", (date.Year % 100).ToString("D2")).Replace("{mm}", date.Month.ToString("D2"));
        return Regex.Replace(p, "\\{seq(?::(\\d+))?\\}", m => counter.ToString("D" + (m.Groups[1].Success ? m.Groups[1].Value : "1")));
    }
}
