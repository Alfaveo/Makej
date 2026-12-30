namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public enum TenantModule { Time, Helpdesk, Billing, Reports, Plan, Meetings }

public static class TenantModules
{

    public static Func<Tenant, TenantModule, bool> Override;

    public static bool Default(TenantModule m) =>
        m == TenantModule.Time || m == TenantModule.Helpdesk || m == TenantModule.Billing || m == TenantModule.Plan;

    public static bool On(Tenant tenant, TenantModule m)
    {
        if (Override != null) return Override(tenant, m);
        if (tenant == null || !tenant.ModulesInitialized) return Default(m);
        bool? v = m switch
        {
            TenantModule.Time => tenant.ModuleTime,
            TenantModule.Helpdesk => tenant.ModuleHelpdesk,
            TenantModule.Billing => tenant.ModuleBilling,
            TenantModule.Reports => tenant.ModuleReports,
            TenantModule.Plan => tenant.ModulePlan,
            TenantModule.Meetings => tenant.ModuleMeetings,
            _ => null,
        };
        return v ?? Default(m);
    }

    public static void Initialize(Tenant tenant)
    {
        if (tenant == null || tenant.ModulesInitialized) return;
        tenant.ModuleTime = Default(TenantModule.Time);
        tenant.ModuleHelpdesk = Default(TenantModule.Helpdesk);
        tenant.ModuleBilling = Default(TenantModule.Billing);
        tenant.ModuleReports = Default(TenantModule.Reports);
        tenant.ModulePlan = Default(TenantModule.Plan);
        tenant.ModuleMeetings = Default(TenantModule.Meetings);
        tenant.ModulesInitialized = true;
    }

    public static bool On(AppDatabase db, ITenantOwned record, TenantModule m) =>
        On(record?.Tenant, m);

    public static bool OnCurrent(AppDatabase db, IBusinessContext ctx, TenantModule m) =>
        On(TenantContext.Current(db, ctx), m);

    public static bool SoftwareOnCurrent(AppDatabase db, IBusinessContext ctx) =>
        OnCurrent(db, ctx, TenantModule.Helpdesk) || OnCurrent(db, ctx, TenantModule.Billing);

    public static bool Software(AppDatabase db, ITenantOwned record) =>
        On(db, record, TenantModule.Helpdesk) || On(db, record, TenantModule.Billing);

    public static bool SimpleOnCurrent(AppDatabase db, IBusinessContext ctx) =>
        !OnCurrent(db, ctx, TenantModule.Time) && !SoftwareOnCurrent(db, ctx);

    public static bool AssistantOnly(Tenant tenant) =>
        On(tenant, TenantModule.Meetings) && !On(tenant, TenantModule.Plan)
        && !On(tenant, TenantModule.Time) && !On(tenant, TenantModule.Helpdesk) && !On(tenant, TenantModule.Billing);

    public static bool AssistantOnlyOnCurrent(AppDatabase db, IBusinessContext ctx) =>
        ctx?.User != null && !TenantContext.IsTechnical(ctx)
        && AssistantOnly(TenantContext.Current(db, ctx));

    public static bool AssistantOnly(AppDatabase db, ITenantOwned record) =>
        AssistantOnly(record?.Tenant);

    public static bool ProjectOverview(AppDatabase db, ITenantOwned record) =>
        record?.Tenant?.PlanProjectOverview ?? true;

    public static bool ProjectCapacities(AppDatabase db, ITenantOwned record) =>
        record?.Tenant?.PlanProjectCapacities ?? true;

    public static decimal DefaultWeeklyHours(Tenant tenant) => tenant?.DefaultWeeklyHours is decimal h && h > 0 ? h : 40m;

    public static decimal SizeHours(Tenant tenant, TaskSize size)
    {
        if (size == null || size == TaskSize.NONE) return 0m;
        decimal? h = size == TaskSize.S ? tenant?.SizeHoursS : size == TaskSize.M ? tenant?.SizeHoursM : size == TaskSize.L ? tenant?.SizeHoursL : null;
        if (h is decimal x && x > 0) return x;
        return size == TaskSize.S ? 8m : size == TaskSize.M ? 24m : size == TaskSize.L ? 80m : 0m;
    }

    public static decimal OverloadPercent(Tenant tenant) => tenant?.OverloadPercent is decimal p && p > 0 ? p : 105m;

    public const int DefaultApprovalStaleDays = 14;
    public static int ApprovalStaleDays(Tenant tenant) => tenant?.ApprovalStaleDays is long d && d > 0 ? (int)Math.Min(d, 3650) : DefaultApprovalStaleDays;
}
