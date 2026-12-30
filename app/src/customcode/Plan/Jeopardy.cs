namespace AppNow.Platform.Packages.Makej.ai;

using System;

public static class Jeopardy
{

    public const int TightSlackDays = 5;

    public enum Level { Ok, Tight, Late }

    public static Level Milestone(DateTime? due, DateTime? forecast, long? slack, DateTime today)
    {
        if (due.HasValue && due.Value.Date < today.Date) return Level.Late;
        if (due.HasValue && forecast.HasValue && forecast.Value.Date > due.Value.Date) return Level.Late;
        if (slack.HasValue && slack.Value < 0) return Level.Late;
        if (IsTight(slack)) return Level.Tight;
        return Level.Ok;
    }

    public static Level Of(Milestone m, DateTime today) =>
        m == null || m.ReachedAt != null || m.CancelledAt != null ? Level.Ok : Milestone(m.DueDate, m.Forecast, m.SlackDays, today);

    public static bool IsTight(long? slack) => slack.HasValue && slack.Value <= TightSlackDays;
}
