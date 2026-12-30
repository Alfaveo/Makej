namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public static class SecretFields
{
    static bool Cs => false;
    static string T(string en, string cs) => en;

    static bool Has(string stored) => !string.IsNullOrWhiteSpace(stored);

    public static bool IntegrationKeySet(AppDatabase db, Guid id) =>
        Has(db.TenantIntegrationSet.Where(x => x.Id == id).Select(x => x.ApiKey).FirstOrDefault());

    public static bool AiModelKeySet(AppDatabase db, Guid id) =>
        Has(db.AiModelSet.Where(x => x.Id == id).Select(x => x.ApiKey).FirstOrDefault());

    public static bool MailboxPasswordSet(AppDatabase db, Guid id) =>
        Has(db.MailboxSet.Where(x => x.Id == id).Select(x => x.Password).FirstOrDefault());

    public static bool EmployeeKeySet(AppDatabase db, Guid id) =>
        Has(db.EmployeeSet.Where(x => x.Id == id).Select(x => x.APIKEY).FirstOrDefault());

    public static bool CompanyKeySet(AppDatabase db, Guid id) =>
        Has(db.CompanySet.Where(x => x.Id == id).Select(x => x.APIKEY).FirstOrDefault());

    public static string KeyState(bool set) => "API key: " + (set ? "set" : "not set");

    public static string FaktAppKeyState(bool set) => "FaktApp " + KeyState(set);

    public static string PasswordState(bool set) => "Password: " + (set ? "set" : "not set");

    public static bool CanChange(AppDatabase db, IBusinessContext ctx, TenantIntegration i) =>
        i != null && i.Tenant != null && Scope.CanManage(db, ctx, i.Tenant) && Access.SeesSecretsOf(ctx, db, i.Tenant);

    public static bool CanChange(AppDatabase db, IBusinessContext ctx, AiModel m) =>
        m != null && Access.IsManager(db, ctx) && Scope.CanView(db, ctx, m) && Access.SeesSecretsOf(ctx, db, m.Tenant);

    public static bool CanChange(AppDatabase db, IBusinessContext ctx, Mailbox b) =>
        b != null && Access.IsManager(db, ctx) && Scope.IsCurrentTenant(db, ctx, b.Tenant) && Access.SeesSecretsOf(ctx, db, b.Tenant);

    public static bool CanChange(AppDatabase db, IBusinessContext ctx, Employee e) =>
        e != null && Scope.CanViewEmployee(db, ctx, e) && Access.Can(ctx, db, Permission.SecretsView)
        && (e.Account == ctx.User || Access.IsManager(db, ctx)) && e.EmployeeType == EmployeeType.CONTRACTOR
        && TenantModules.OnCurrent(db, ctx, TenantModule.Time) && EmployeeRules.CanEdit(db, ctx, e);

    public static bool CanChange(AppDatabase db, IBusinessContext ctx, Company c) =>
        c != null && c.ServiceProvider && Scope.CanView(db, ctx, c) && Access.Can(ctx, db, Permission.SecretsView)
        && Access.IsManager(db, ctx) && TenantModules.OnCurrent(db, ctx, TenantModule.Helpdesk)
        && Access.CanWrite(db, ctx) && !Access.IsExternal(db, ctx);

    public static bool MayChange(AppDatabase db, IBusinessContext ctx, TenantIntegration i, AiModel m, Mailbox b, Employee e, Company c)
    {
        var n = (i != null ? 1 : 0) + (m != null ? 1 : 0) + (b != null ? 1 : 0) + (e != null ? 1 : 0) + (c != null ? 1 : 0);
        if (n != 1) return false;
        if (i != null) return CanChange(db, ctx, i);
        if (m != null) return CanChange(db, ctx, m);
        if (b != null) return CanChange(db, ctx, b);
        if (e != null) return CanChange(db, ctx, e);
        return CanChange(db, ctx, c);
    }

    public static string Title(Mailbox b) => b != null ? "Change password" : "Change API key";

    public static string ValueLabel(Mailbox b) => b != null ? "New password" : "New API key";

    public static string Subtitle(AppDatabase db, IBusinessContext ctx, TenantIntegration i, AiModel m, Mailbox b, Employee e, Company c)
    {
        if (!MayChange(db, ctx, i, m, b, e, c)) return "";
        if (i != null) return SettingsUi.Join(SettingsUi.IntegrationTitle(i), i.Tenant?.Name);
        if (m != null) return SettingsUi.Join(m.Name, m.Tenant?.Name);
        if (b != null) return SettingsUi.Join(b.Name, b.Tenant?.Name);
        if (e != null) return SettingsUi.Join(e.Name, "FaktApp");
        return c.Name;
    }

    public static string Change(AppDatabase db, IBusinessContext ctx, TenantIntegration i, AiModel m, Mailbox b, Employee e, Company c, string value, bool remove)
    {
        if (!MayChange(db, ctx, i, m, b, e, c))
            throw new BusinessException("You may not change this secret: SecretsView in the record's own company is needed.");

        var v = remove ? "" : b != null ? (value ?? "") : (value ?? "").Trim();
        if (!remove && string.IsNullOrWhiteSpace(v))
            throw new BusinessException("Enter the new value, or tick Remove.");
        string what;
        if (i != null) { i.ApiKey = v; what = $"integration {SettingsUi.IntegrationTitle(i)} ({i.Tenant?.Code})"; }
        else if (m != null) { m.ApiKey = v; what = $"AI model {m.Name} ({m.Tenant?.Code})"; }
        else if (b != null) { b.Password = v; what = $"mailbox {b.Name} ({b.Tenant?.Code})"; }
        else if (e != null) { e.APIKEY = v; what = $"FaktApp of {e.Name}"; }
        else { c.APIKEY = v; what = $"service provider {c.Name}"; }

        App.Log.Info($"Secret of the {what} {(remove ? "removed" : "changed")} by {ctx.User?.Name}.");
        if (b != null) return remove ? "Password removed." : "Password saved.";
        return remove ? "API key removed." : "API key saved.";
    }
}
