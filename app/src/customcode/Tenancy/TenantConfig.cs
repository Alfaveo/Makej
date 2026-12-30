namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public static class TenantConfig
{

    public static bool Mine(Tenant row, Tenant t) => t != null && row != null && row.Id == t.Id;

    public static IQueryable<Discipline> Of(Tenant t, IQueryable<Discipline> set)
    { if (t == null) return set.Where(x => false); var id = t.Id; return set.Where(x => x.Tenant.Id == id); }

    public static IQueryable<Holiday> Of(Tenant t, IQueryable<Holiday> set)
    { if (t == null) return set.Where(x => false); var id = t.Id; return set.Where(x => x.Tenant.Id == id); }

    public static IQueryable<PriorityLabel> Of(Tenant t, IQueryable<PriorityLabel> set)
    { if (t == null) return set.Where(x => false); var id = t.Id; return set.Where(x => x.Tenant.Id == id); }

    public static IQueryable<DocumentTemplate> Of(Tenant t, IQueryable<DocumentTemplate> set)
    { if (t == null) return set.Where(x => false); var id = t.Id; return set.Where(x => x.Tenant.Id == id); }

    public static IQueryable<CaseProcess> Of(Tenant t, IQueryable<CaseProcess> set)
    { if (t == null) return set.Where(x => false); var id = t.Id; return set.Where(x => x.Tenant.Id == id); }

    public static IQueryable<ProcessRule> Of(Tenant t, IQueryable<ProcessRule> set)
    { if (t == null) return set.Where(x => false); var id = t.Id; return set.Where(x => x.Tenant.Id == id); }

    public static IQueryable<ProjectSource> Of(Tenant t, IQueryable<ProjectSource> set)
    { if (t == null) return set.Where(x => false); var id = t.Id; return set.Where(x => x.Tenant.Id == id); }

    public static IQueryable<CaseProcess> Templates(Tenant t, IQueryable<CaseProcess> set) => Of(t, set).Where(p => p.IsTemplate && p.BasedOn == null);

    public static IQueryable<Discipline> Current(AppDatabase db, IBusinessContext ctx, IQueryable<Discipline> set) => Of(TenantContext.Current(db, ctx), set);
    public static IQueryable<Holiday> Current(AppDatabase db, IBusinessContext ctx, IQueryable<Holiday> set) => Of(TenantContext.Current(db, ctx), set);
    public static IQueryable<PriorityLabel> Current(AppDatabase db, IBusinessContext ctx, IQueryable<PriorityLabel> set) => Of(TenantContext.Current(db, ctx), set);
    public static IQueryable<DocumentTemplate> Current(AppDatabase db, IBusinessContext ctx, IQueryable<DocumentTemplate> set) => Of(TenantContext.Current(db, ctx), set);
    public static IQueryable<ProcessRule> Current(AppDatabase db, IBusinessContext ctx, IQueryable<ProcessRule> set) => Of(TenantContext.Current(db, ctx), set);
    public static IQueryable<ProjectSource> Current(AppDatabase db, IBusinessContext ctx, IQueryable<ProjectSource> set) => Of(TenantContext.Current(db, ctx), set);
    public static IQueryable<CaseProcess> CurrentTemplates(AppDatabase db, IBusinessContext ctx, IQueryable<CaseProcess> set) => Templates(TenantContext.Current(db, ctx), set);
}
