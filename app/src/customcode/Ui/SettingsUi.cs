namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public static class SettingsUi
{
    static bool Cs => false;
    static string T(string en, string cs) => en;

    public static string Join(params string[] parts) =>
        string.Join(" · ", (parts ?? new string[0]).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));

    public static string TemplateSubtitle(DocumentTemplate t) =>
        t == null ? "" : Join(TaskReports.KindLabel(t.Kind), t.NumberPrefix);

    public static string ProcessSubtitle(CaseProcess p) =>
        p == null ? "" : Join(p.Code,
            p.IsTemplate ? "template" : null,
            p.BasedOn == null ? null : "based on " + p.BasedOn.Name);

    static string When(DateTime? at) => at.HasValue ? Lang.Date(at.Value) + at.Value.ToString(" H:mm") : "";

    public static string PromptSubtitle(AiPrompt p) =>
        p == null ? "" : Join(p.Code, p.Model?.Name, p.Active ? null : "inactive");

    public static string AiCallTitle(AiCallLog c)
    {
        if (c == null) return "AI call";
        var prompt = !string.IsNullOrWhiteSpace(c.PromptCode) ? c.PromptCode.Trim() : c.Prompt?.Name ?? "";
        var model = !string.IsNullOrWhiteSpace(c.ModelName) ? c.ModelName.Trim() : c.Model?.Name ?? "";
        var title = prompt.Length > 0 && model.Length > 0 ? prompt + " → " + model : prompt + model;
        return title.Length > 0 ? title : "AI call";
    }

    public static string AiCallSubtitle(AiCallLog c) =>
        c == null ? "" : Join(c.Status, c.DurationMs > 0 ? c.DurationMs + " ms" : null,
            c.InputTokens + c.OutputTokens > 0 ? c.InputTokens + " / " + c.OutputTokens + " tokens" : null,
            c.Case?.Name, When(c.CreatedDate));

    public static string SeriesTitle(NumberSeries s) =>
        s == null ? "" : !string.IsNullOrWhiteSpace(s.Name) ? s.Name : !string.IsNullOrWhiteSpace(s.DocType) ? s.DocType : "Number series";

    public static string IntegrationTitle(TenantIntegration i) =>
        i?.Partner?.Name ?? (string.IsNullOrWhiteSpace(i?.Name) ? "Company integration" : i.Name);

    public static string SeriesSubtitle(NumberSeries s)
    {
        if (s == null) return "";
        var today = DateTime.Today;
        var counter = s.YearReset && s.LastYear != today.Year ? 1 : s.Counter + 1;
        string next;
        try { next = NumberSeriesService.Format(s.Pattern, s.Prefix, counter, today); } catch (Exception) { next = ""; }
        return Join(s.DocType, next.Length == 0 ? null : "next number " + next);
    }

    public static string TokenSubtitle(ApiToken t)
    {
        if (t == null) return "";
        var state = t.Active ? "active"
            : "revoked" + (t.RevokedAt.HasValue ? " " + When(t.RevokedAt) : "");
        return Join(t.Type?.Name, string.IsNullOrWhiteSpace(t.Prefix) ? null : t.Prefix.Trim() + "…", state,
            t.LastUsedAt.HasValue ? "last used " + When(t.LastUsedAt) : "never used",
            t.Tenant?.Name);
    }

    public static string IntegrationSubtitle(TenantIntegration i) =>
        i == null ? "" : Join(i.Tenant?.Name, i.Enabled ? "on" : "off",
            i.LastSyncAt.HasValue ? "last sync " + When(i.LastSyncAt) : null);

    public static string RoleSubtitle(Role r) =>
        r == null ? "" : Join(r.Code, r.Tenant?.Name);

    public static string MembershipTitle(TenantMembership m) =>
        m?.User?.Name ?? m?.Name ?? "Membership";

    public static string MembershipSubtitle(TenantMembership m) =>
        m?.Tenant == null ? "" : Join(m.Tenant.Name, m.Active ? "" : "inactive");

    public static string TenantSubtitle(Tenant t) =>
        t == null ? "" : Join(t.Code, t.Active ? null : "inactive");

    public static string CompanyIds(Tenant t) =>
        t == null ? "" : Join(t.Code,
            string.IsNullOrWhiteSpace(t.IdentificationNumber) ? null : "ID " + t.IdentificationNumber.Trim(),
            string.IsNullOrWhiteSpace(t.VatIdentificationNumber) ? null : "VAT " + t.VatIdentificationNumber.Trim());

    public static string CompanyAddress(Tenant t) =>
        t == null ? "" : string.Join(", ", new[] { t.Street, ((t.PostalCode ?? "").Trim() + " " + (t.City ?? "").Trim()).Trim(), t.Country }
            .Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));

    public static string CompanyBank(AppDatabase db, IBusinessContext ctx, Tenant t)
    {
        if (t == null || string.IsNullOrWhiteSpace(t.BankAccount)) return "";
        if (!Access.Can(ctx, db, Permission.SecretsView) || !TenantModules.OnCurrent(db, ctx, TenantModule.Billing)) return "";
        return "Bank account " + t.BankAccount.Trim();
    }

    public static string MailLine(AppDatabase db, IBusinessContext ctx)
    {
        var t = TenantContext.Current(db, ctx);
        if (t == null || !Util.SmtpMailer.IsConfigured(t)) return "Outgoing mail is not set up.";
        var server = (t.SmtpServer ?? "").Trim() + (t.SmtpPort is long port && port > 0 ? ":" + port : "");
        var name = (t.MailFromName ?? "").Trim();
        var email = (t.MailFromEmail ?? "").Trim();
        var sender = name.Length > 0 && email.Length > 0 ? name + " <" + email + ">" : name + email;
        var test = t.MailTestOk == true ? "test ok" : t.MailTestOk == false ? "test failed" : "";
        return Join(server, sender, test);
    }

    public static bool ShowsTenantField(AppDatabase db, IBusinessContext ctx, Tenant tenant) =>
        tenant == null || TenancyUi.ShowsExpertSettings(db, ctx);
}
