namespace AppNow.Platform.Packages.Makej.ai;
using System;

public static class SimpleStates
{
    public const string New = "new", Running = "running", Waiting = "waiting", Done = "done", Cancelled = "cancelled";

    public static string Of(Case c)
    {
        if (c == null || c.Status == null) return New;
        if (c.Status == CaseStatus.NEW) return New;
        if (c.Status == CaseStatus.RESOLVED) return Done;
        if (c.Status == CaseStatus.CANCELED || c.Status == CaseStatus.REJECTED) return Cancelled;
        return Running;
    }

    public static string Of(WorkItem w)
    {
        if (w == null || w.State == null || w.State == WorkItemState.OPEN) return New;
        if (w.State == WorkItemState.DONE) return Done;
        if (w.State == WorkItemState.DISMISSED) return Cancelled;

        if (w.State == WorkItemState.WAITING) return Waiting;
        return Running;
    }

    public static string Label(string state) => state switch
    {
        Running => "In progress",
        Waiting => "Waiting",
        Done => "Done",
        Cancelled => "Cancelled",
        _ => "New",
    };

    public static string Text(Case c) => Label(Of(c));
    public static string Text(WorkItem w) => Label(Of(w));

    public static string Origin(WorkItem w)
    {
        if (w == null) return "";
        var s = (w.Source ?? "").ToUpperInvariant();
        if (w.Mail != null || s == "HELPDESK" || s == "MAIL") return "Helpdesk";
        if (s == "MEETING") return "Meeting";
        if (s == "CLOSEVEO") return "Closeveo";
        if (s == "ERP") return "FlowERP";
        if (s == "AGENT") return "AI agent";
        return "By hand";
    }
}
