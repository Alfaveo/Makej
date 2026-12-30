namespace AppNow.Platform.Packages.Makej.ai;

public static class ReportGenerationUtils
{

    public static IEnumerable<DateTime> GeneratePastMonthStartsInclCurrentMonth(int monthsBackwards)
    {
        var firstDay = GetFirstDayOfMonth(DateTime.Today);
        for (var i = 0; i < monthsBackwards; i++)
        {
            yield return firstDay.AddMonths(-1 * i);
        }
    }

    public static DateTime GetFirstDayOfMonth(DateTime date)
        => date.Date.AddDays(-1 * date.Day).AddDays(1);

    public static DateTime GetLastDayOfMonth(DateTime date)
        => GetFirstDayOfMonth(date).AddMonths(1).AddDays(-1);

    public static IEnumerable<DateTime> GenerateDaysForMonth(DateTime monthDate)
    {
        var start = GetFirstDayOfMonth(monthDate);
        var end = GetLastDayOfMonth(monthDate);
        return GenerateDays(start, end);
    }

    public static IEnumerable<DateTime> GenerateDays(DateTime start, DateTime end)
    {
        var current = start;
        while (current < end)
        {
            yield return current;

            current = current.AddDays(1);
        }
        yield return end;
    }

}
