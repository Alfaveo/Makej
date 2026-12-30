namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

public static class HelpdeskSettings
{

    public static string Import(AppDatabase db, Tenant tenant, string yaml)
    {
        var report = SettingsImport.Run(db, tenant, yaml);
        var message = report.Message("Settings", SettingsImport.Label(tenant));
        if (report.Refused) throw new BusinessException(message);
        return message;
    }

    public static string Export(AppDatabase db, Tenant tenant) =>
        SettingsExport.Yaml(db, tenant == null ? new List<Tenant>() : new List<Tenant> { tenant }, DateTime.Now, out _);

    public static IQueryable<SlaTarget> SlaTargets(AppDatabase db, IBusinessContext ctx, IQueryable<SlaTarget> set)
    {
        var t = TenantContext.Current(db, ctx);
        return t == null ? set.Where(x => false) : set.Where(x => x.Tenant == t);
    }

    public static IQueryable<AiModel> AiModels(AppDatabase db, IBusinessContext ctx, IQueryable<AiModel> set)
    {
        var t = TenantContext.Current(db, ctx);
        return t == null ? set.Where(x => false) : set.Where(x => x.Tenant == t);
    }

    public static IQueryable<AiPrompt> AiPrompts(AppDatabase db, IBusinessContext ctx, IQueryable<AiPrompt> set)
    {
        var t = TenantContext.Current(db, ctx);
        return t == null ? set.Where(x => false) : set.Where(x => x.Tenant == t);
    }

    public static IQueryable<AiCallLog> AiCalls(AppDatabase db, IBusinessContext ctx, IQueryable<AiCallLog> set)
    {
        var t = TenantContext.Current(db, ctx);
        return (t == null ? set.Where(x => false) : set.Where(x => x.Tenant == t)).OrderByDescending(x => x.CreatedDate);
    }

}
