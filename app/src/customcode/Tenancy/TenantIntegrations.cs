namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public static class TenantIntegrations
{

    public static AppDatabase OwnDb(string purpose) =>
        ((Jetveo.Runtime.Api.Services.IJetveoDatabaseProvider<AppDatabase>)App.Services
            .GetService(typeof(Jetveo.Runtime.Api.Services.IJetveoDatabaseProvider<AppDatabase>)))
            .CreateDbContextForUser(App.Security.TechnicalUsers.Scheduler);

    public static (string Url, string Key, string RemoteTenantCode)? Of(Tenant tenant, IntegrationPartner partner)
    {
        if (tenant == null || partner == null) return null;
        try
        {
            var id = tenant.Id;
            var pid = partner.Id;
            var db = OwnDb("TenantIntegrations");
            try
            {
                var row = db.TenantIntegrationSet.Where(x => x.Tenant.Id == id && x.Enabled).ToList()
                    .FirstOrDefault(x => x.Partner != null && x.Partner.Id == pid && !string.IsNullOrWhiteSpace(x.Url));
                return row == null ? null : (row.Url, Secrets.Resolve(row.ApiKey ?? ""), row.RemoteTenantCode ?? "");
            }
            finally { (db as IDisposable)?.Dispose(); }
        }
        catch (Exception ex)
        {
            App.Log.Warning($"[Tenancy] integration {partner.Code} of {tenant.Code} not readable: {ex.Message}");
            return null;
        }
    }

    public static bool Any(IntegrationPartner partner)
    {
        try
        {
            var pid = partner.Id;
            var db = OwnDb("TenantIntegrations");
            try { return db.TenantIntegrationSet.Where(x => x.Enabled).ToList().Any(x => x.Partner != null && x.Partner.Id == pid && !string.IsNullOrWhiteSpace(x.Url)); }
            finally { (db as IDisposable)?.Dispose(); }
        }
        catch
        {
            return false;
        }
    }
}
