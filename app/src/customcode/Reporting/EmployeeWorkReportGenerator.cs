namespace AppNow.Platform.Packages.Makej.ai;

public static class EmployeeWorkReportGenerator
{

    public static IEnumerable<GenericReportData> ForDailyWork(IQueryable<Activity> activities)
    {
        var monthStarts = ReportGenerationUtils.GeneratePastMonthStartsInclCurrentMonth(3).ToArray();

        foreach (var month in monthStarts)
        {
            yield return GenerateDayLabelsRow(month);

            var start = ReportGenerationUtils.GetFirstDayOfMonth(month);
            var end = ReportGenerationUtils.GetLastDayOfMonth(month).AddDays(1).AddSeconds(-1);

            var activityGroups = activities
                .Where(a => a.DateStart >= start && a.DateStart <= end)
                .ToArray()
                .GroupBy(a => a.Employee);

            foreach (var g in activityGroups)
            {
                yield return GenerateEmployeeDailyRow(month, g.Key, g);
            }
        }
    }

    public static IEnumerable<GenericReportData> ForEmployeeDailyWork(IQueryable<Activity> activitySet, Employee? employee, int months)
    {
        if (employee == null)
            yield break;

        var monthStarts = ReportGenerationUtils.GeneratePastMonthStartsInclCurrentMonth(months).Reverse().ToArray();

        foreach (var month in monthStarts)
        {
            yield return GenerateDayLabelsRow(month);

            var start = ReportGenerationUtils.GetFirstDayOfMonth(month);
            var end = ReportGenerationUtils.GetLastDayOfMonth(month).AddDays(1).AddSeconds(-1);

            var activities = activitySet
                .Where(a => a.Employee == employee)
                .Where(a => a.DateStart >= start && a.DateStart <= end)
                .ToArray();

            yield return GenerateEmployeeDailyRow(month, employee, activities);
        }
    }

    private static GenericReportData GenerateDayLabelsRow(DateTime monthStart)
    {
        var result = new GenericReportData()
        {
            Description = "### " + monthStart.ToString("MM/yyyy"),
            CustomOrder = "_________",
            MonthDate = monthStart
        };

        foreach (var day in ReportGenerationUtils.GenerateDaysForMonth(monthStart))
            result.SetDayLabel(day.Day, day.ToString("ddd").ToUpper());

        return result;
    }

    private static GenericReportData GenerateEmployeeDailyRow(DateTime monthStart, Employee employee, IEnumerable<Activity> activities)
    {
        var daysOff = 0;

        var result = new GenericReportData()
        {
            Employee = employee,
            CustomOrder = employee.Name,
            MonthDate = monthStart
        };

        foreach (var day in ReportGenerationUtils.GenerateDaysForMonth(monthStart))
        {
            var start = day;
            var end = day.AddDays(1).AddSeconds(-1);

            var hours = activities
                .Where(a => a.DateStart >= start && a.DateStart <= end)
                .Sum(a => a.Hours);

            result.SetDayValue(day.Day, hours);
            if (hours > 0)
            {
                result.SetDayLabel(day.Day, PrintHours(hours));
            }

            else if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                result.SetDayLabel(day.Day, "");
            }
            else if (day < DateTime.Today)
            {
                result.SetDayLabel(day.Day, "–");
                daysOff++;
            }
        }

        result.Description = $"""
        |              |        |
        |--------------|--------|
        | Total        | {PrintHours(activities.Sum(a => a.Hours))}   |
        | Days off     | {daysOff} days |
        """;
        return result;
    }

    private static string PrintHours(decimal hours)
        => Math.Round(hours, 1) + "h";

}
