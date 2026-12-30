namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public partial class SlaTarget : ITenantOwned { }

public static class HelpdeskModule
{
    public static bool? Override;

    public static bool IsOnFor(AppDatabase db, ITenantOwned record) => Override ?? TenantModules.On(db, record, TenantModule.Helpdesk);

    public static bool IsOnCurrent(AppDatabase db, IBusinessContext ctx) => Override ?? TenantModules.OnCurrent(db, ctx, TenantModule.Helpdesk);
}

public static class Sla
{
    public const decimal DefaultAtRiskHours = 4m;
    public const int BusinessDayStart = 8;
    public const int BusinessDayEnd = 16;

    public static SlaLevel LevelOf(Product application)
    {
        if (application?.SlaLevel == null) return SlaLevel.NONE;
        if (application.SlaValidTo.HasValue && application.SlaValidTo.Value.Date < DateTime.Today) return SlaLevel.NONE;
        return application.SlaLevel;
    }

    public static string Describe(Product application)
    {
        var level = LevelOf(application);
        if (level == SlaLevel.NONE)
            return application?.SlaLevel != null && application.SlaLevel != SlaLevel.NONE && application.SlaValidTo.HasValue
                ? $"SLA {application.SlaLevel.Name} ended on {Lang.Date(application.SlaValidTo.Value)}: bugs and questions are billable."
                : "No SLA: bugs and questions are billable.";
        return $"SLA {level.Name}{(application.SlaValidTo.HasValue ? $" until {Lang.Date(application.SlaValidTo.Value)}" : "")}: bugs and questions are within the SLA (100 % discount in FlowERP).";
    }

    public static SlaTarget TargetOf(AppDatabase db, Tenant tenant, SlaLevel level)
    {
        if (level == null || level == SlaLevel.NONE || tenant == null) return null;
        var levelId = level.Id;
        return db.SlaTargetSet.ToList().FirstOrDefault(t => t.Level != null && t.Level.Id == levelId && t.Tenant.Id == tenant.Id);
    }

    public static void Apply(AppDatabase db, Case project, DateTime received)
    {
        var level = LevelOf(project.Product);
        project.SlaLevel = level;
        var target = TargetOf(db, Scope.TenantOf(db, project), level);
        if (target == null) return;
        if (!project.ResponseDue.HasValue) project.ResponseDue = AddHours(received, target.ResponseHours, target.BusinessHours);
        if (!project.ResolutionDue.HasValue) project.ResolutionDue = AddHours(received, target.ResolutionHours, target.BusinessHours);
    }

    public static DateTime AddHours(DateTime from, decimal hours, bool business)
    {
        if (hours <= 0m) return from;
        if (!business) return from.AddHours((double)hours);
        var t = from;
        var left = (double)hours;
        var guard = 0;
        while (left > 1e-9 && guard++ < 10000)
        {
            if (t.DayOfWeek == DayOfWeek.Saturday || t.DayOfWeek == DayOfWeek.Sunday || t.Hour >= BusinessDayEnd)
            {
                t = t.Date.AddDays(1).AddHours(BusinessDayStart);
                continue;
            }
            if (t.Hour < BusinessDayStart) t = t.Date.AddHours(BusinessDayStart);
            var endOfDay = t.Date.AddHours(BusinessDayEnd);
            var available = (endOfDay - t).TotalHours;
            if (left <= available) return t.AddHours(left);
            left -= available;
            t = endOfDay;
        }
        return t;
    }

    public static bool IsOpen(Case p) =>
        p.Status != CaseStatus.RESOLVED && p.Status != CaseStatus.CANCELED && p.Status != CaseStatus.REJECTED;

    public static void MarkResponded(Case project, DateTime at)
    {
        if (project != null && !project.FirstResponseAt.HasValue && (project.ResponseDue.HasValue || project.SlaLevel != SlaLevel.NONE))
            project.FirstResponseAt = at;
    }

    public static bool ResponseMet(Case p) => p.ResponseDue.HasValue && p.FirstResponseAt.HasValue && p.FirstResponseAt.Value <= p.ResponseDue.Value;

    public static (string Which, DateTime Due)? AtRisk(AppDatabase db, Case p, DateTime now)
    {
        if (!Sla.IsOpen(p)) return null;

        if (p.WaitingForCustomerSince.HasValue) return null;
        var target = TargetOf(db, Scope.TenantOf(db, p), p.SlaLevel);
        var window = target != null && target.AtRiskHours > 0m ? (double)target.AtRiskHours : (double)DefaultAtRiskHours;
        if (!p.FirstResponseAt.HasValue && p.ResponseDue.HasValue && (p.ResponseDue.Value - now).TotalHours <= window)
            return ("response", p.ResponseDue.Value);
        if (p.ResolutionDue.HasValue && (p.ResolutionDue.Value - now).TotalHours <= window)
            return ("resolution", p.ResolutionDue.Value);
        return null;
    }

    public static string DueText(bool cs, DateTime due, DateTime now)
    {
        var hours = (due - now).TotalHours;
        if (hours < 0) return $"overdue by {Hours(-hours)}";
        return $"due in {Hours(hours)} ({Lang.Day(cs, due)} {due:HH:mm})";
    }

    private static string Hours(double h) => h >= 48 ? $"{h / 24:0.#} days" : $"{h:0.#} h";

    public static string Describe(Case p, DateTime now)
    {
        if (p == null || p.SlaLevel == null || p.SlaLevel == SlaLevel.NONE) return "No SLA";
        var parts = new List<string> { "SLA " + p.SlaLevel.Name };
        if (p.ResponseDue.HasValue)
            parts.Add(p.FirstResponseAt.HasValue ? (ResponseMet(p) ? "response met" : "response late") : "response " + DueText(Lang.CsOf(p.Tenant), p.ResponseDue.Value, now));
        if (p.ResolutionDue.HasValue && IsOpen(p)) parts.Add("resolution " + DueText(Lang.CsOf(p.Tenant), p.ResolutionDue.Value, now));
        if (p.WaitingForCustomerSince.HasValue && IsOpen(p)) parts.Add($"waiting for the customer since {Lang.Day(Lang.CsOf(p.Tenant), p.WaitingForCustomerSince.Value)} {p.WaitingForCustomerSince.Value:HH:mm}");
        return string.Join(", ", parts);
    }

    public static void Restart(AppDatabase db, Case project, DateTime at)
    {
        var target = TargetOf(db, Scope.TenantOf(db, project), project.SlaLevel);
        project.ResolutionDue = target == null ? (DateTime?)null : AddHours(at, target.ResolutionHours, target.BusinessHours);
    }
}
