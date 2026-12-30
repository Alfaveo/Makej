namespace AppNow.Platform.Packages.Makej.ai;

public static class WorkItemEstimate
{

    static TaskEstimateMode Mode(Case c) => (c?.Process?.BasedOn ?? c?.Process)?.TaskEstimate ?? TaskEstimateMode.ALL;

    public static bool Any(Case c) => Mode(c) != TaskEstimateMode.NONE;
    public static bool Hours(Case c) => Mode(c) == TaskEstimateMode.ALL || Mode(c) == TaskEstimateMode.HOURS;
    public static bool Days(Case c) => Mode(c) == TaskEstimateMode.ALL || Mode(c) == TaskEstimateMode.DAYS;
    public static bool Size(Case c) => Mode(c) == TaskEstimateMode.ALL || Mode(c) == TaskEstimateMode.SIZE;
}
