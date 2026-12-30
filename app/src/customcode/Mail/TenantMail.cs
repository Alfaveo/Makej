namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;
using System.Net;

public static class TenantMail
{

    public static bool CanView(AppDatabase db, IBusinessContext ctx) =>
        TenantContext.Current(db, ctx) != null && (Access.IsManager(db, ctx) || TenancyUi.CanEditTenant(db, ctx));

    public static bool CanEdit(AppDatabase db, IBusinessContext ctx) => TenancyUi.CanEditTenant(db, ctx);

    public static string OverrideInfo()
    {
        var address = OutgoingEmailOverride.Address;
        return address == "" ? App.Translations.MailOverrideOff : string.Format(App.Translations.MailOverrideOn, address);
    }

    public static bool IsConfigured(AppDatabase db, IBusinessContext ctx) => Util.SmtpMailer.IsConfigured(TenantContext.Current(db, ctx));

    public static IQueryable<Mailbox> Mailboxes(AppDatabase db, IBusinessContext ctx, IQueryable<Mailbox> set)
    {
        var tenant = TenantContext.Current(db, ctx);
        if (tenant == null) return set.Where(m => false);
        var tid = tenant.Id;
        return set.Where(m => m.Tenant.Id == tid);
    }

    public static IQueryable<Tenant> MailboxTenants(AppDatabase db, IBusinessContext ctx) => Scope.ManagedTenants(db, ctx, db.TenantSet);

    static void Remember(Tenant tenant, bool ok, string error)
    {
        tenant.MailTestAt = DateTime.Now;
        tenant.MailTestOk = ok;
        tenant.MailTestError = ok ? "" : Cut(error, 1000);
    }

    static string Cut(string s, int max) => string.IsNullOrEmpty(s) || s.Length <= max ? s ?? "" : s.Substring(0, max);

    public static string SendTest(AppDatabase db, IBusinessContext ctx, Tenant tenant)
    {
        if (tenant == null) throw new BusinessException("Choose a tenant.");
        if (!Scope.CanManage(db, ctx, tenant) || !Access.Can(ctx, db, Permission.TenantManage)) throw new BusinessException("You do not manage this tenant.");
        var to = (ctx?.User?.Email ?? "").Trim();
        if (!to.Contains('@')) throw new BusinessException(App.Translations.MailTestNoEmail);
        var mailer = Util.SmtpMailer.Require(tenant);
        try
        {
            mailer.SendHtmlEmail(to, $"Makej: {App.Translations.MailTestSubject} ({tenant.Name})",
                AppTemplates.MasterTemplate.Render($"<p>{WebUtility.HtmlEncode(string.Format(App.Translations.MailTestBody, tenant.Name, Lang.Stamp(DateTime.Now)))}</p>"),
                null, null, null);
            App.Log.Info($"[Mail] {tenant.Code}: test mail sent from {mailer.FromAddress} to {to} by {ctx?.User?.Name}.");
            Remember(tenant, true, "");
            var redirect = OutgoingEmailOverride.Address;
            return string.Format(App.Translations.MailTestSent, mailer.FromAddress, redirect == "" ? to : redirect);
        }
        catch (Exception ex)
        {
            var why = ex.InnerException?.Message ?? ex.Message;
            App.Log.Warning($"[Mail] {tenant.Code}: the test mail failed - {ex.Message} {why}");
            Remember(tenant, false, ex.Message + (why == ex.Message ? "" : " - " + why));
            return string.Format(App.Translations.MailTestFailed, ex.Message + (why == ex.Message ? "" : " - " + why));
        }
    }
}
