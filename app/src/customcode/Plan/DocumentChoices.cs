namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public static class DocumentChoices
{
    public const string SummaryEn = "SUMMARY_EN";

    public static bool IsSummaryEn(DocumentTemplate t) => t != null && string.Equals((t.Kind ?? "").Trim(), SummaryEn, StringComparison.OrdinalIgnoreCase);

    public static DocumentTemplate EnsureSummaryEn(AppDatabase db, Tenant tenant)
    {
        if (tenant == null) return null!;
        var tid = tenant.Id;
        var kind = SummaryEn;
        var row = db.DocumentTemplateSet.FirstOrDefault(t => t.Tenant != null && t.Tenant.Id == tid && t.Kind == kind);
        if (row != null) return row;
        return db.DocumentTemplateSet.Add(new DocumentTemplate
        {
            Tenant = tenant,
            Code = SummaryEn,
            Kind = SummaryEn,
            Name = "English summary (AI)",
            NumberPrefix = "MS",
            Body = "",
        });
    }

    public static IQueryable<DocumentTemplate> Options(AppDatabase db, IBusinessContext ctx, Case c)
    {
        var tenant = TenantContext.Current(db, ctx);
        var kind = SummaryEn;
        var pm = c != null && CaseProcesses.ProjectManagement(c);
        return TenantConfig.Of(tenant, db.DocumentTemplateSet)
            .Where(t => pm || t.Kind != kind)
            .OrderBy(t => t.Kind == kind ? 0 : 1).ThenBy(t => t.Name);
    }
}
