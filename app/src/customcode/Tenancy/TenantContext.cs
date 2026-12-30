namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Net;
using System.Text;

public sealed class TenantPayload
{
    public Guid TenantId { get; set; }
    public Guid? TokenId { get; set; }

    public string Source { get; set; } = "";
}

public static class TenantContext
{
    public static bool IsTechnical(IBusinessContext ctx) => ctx?.User != null && ctx.User.Type == BusinessUserType.TechnicalUser;

    public static TenantPayload PayloadOf(IBusinessContext ctx)
    {
        if (!IsTechnical(ctx)) return null;
        try { return ctx.User.Payload as TenantPayload; } catch { return null; }
    }

    public static Tenant Current(AppDatabase db, IBusinessContext ctx)
    {
        if (ctx?.User == null) return null;
        if (IsTechnical(ctx))
        {
            var payload = PayloadOf(ctx);
            if (payload != null)
            {
                var id = payload.TenantId;
                return db.TenantSet.FirstOrDefault(t => t.Id == id && t.Active);
            }
            return null;
        }

        TenancyUi.Remember(db);
        var user = ctx.User;
        var opened = OpenedTenant(db, user);
        if (opened != null) return opened;
        var employee = EmployeeOf(db, ctx);
        var current = employee?.CurrentTenant;
        if (current != null && current.Active && IsMember(db, user, current))
            return current;
        return ActiveMemberships(db, user).ToList()
            .Select(m => m.Tenant)
            .Where(t => t != null && t.Active)
            .OrderBy(t => t.Code)
            .FirstOrDefault();
    }

    public static Tenant RequireCurrent(AppDatabase db, IBusinessContext ctx) =>
        Current(db, ctx) ?? throw new BusinessException("Choose a tenant: you are not an active member of any tenant.");

    public static IQueryable<Tenant> MineQuery(AppDatabase db, IBusinessContext ctx, IQueryable<Tenant> set)
    {
        var user = ctx.User;
        return set.Where(t => t.Active && db.TenantMembershipSet.Any(m => m.Tenant == t && m.Active && m.User == user));
    }

    public static TenantMembership Membership(AppDatabase db, IBusinessContext ctx, Tenant tenant)
    {
        if (tenant == null || ctx?.User == null || IsTechnical(ctx)) return null;
        var user = ctx.User;
        var id = tenant.Id;
        return db.TenantMembershipSet.FirstOrDefault(m => m.Tenant.Id == id && m.Active && m.User == user);
    }

    public static TenantMembership CurrentMembership(AppDatabase db, IBusinessContext ctx) => Membership(db, ctx, Current(db, ctx));

    public static IQueryable<TenantMembership> ActiveMemberships(AppDatabase db, BusinessUser user) =>
        db.TenantMembershipSet.Where(m => m.Active && m.User == user);

    public static bool IsMember(AppDatabase db, BusinessUser user, Tenant tenant)
    {
        if (tenant == null) return false;
        var id = tenant.Id;
        return db.TenantMembershipSet.Any(m => m.Tenant.Id == id && m.Active && m.User == user);
    }

    public static Employee EmployeeOf(AppDatabase db, IBusinessContext ctx)
    {
        if (ctx?.User == null || IsTechnical(ctx)) return null;
        var user = ctx.User;
        return db.EmployeeSet.FirstOrDefault(e => e.Account == user);
    }

    public static string Describe(AppDatabase db, IBusinessContext ctx)
    {
        var tenant = Current(db, ctx);
        if (tenant == null) return "No tenant - you are not a member of any tenant.";
        var membership = Membership(db, ctx, tenant);
        return $"{tenant.Name} ({tenant.Code})" + (membership?.Role != null ? $" - {membership.Role.Name}" : "");
    }

    public static Tenant Switch(AppDatabase db, IBusinessContext ctx, Tenant tenant)
    {
        if (tenant == null) throw new BusinessException("Choose a company.");
        if (IsTechnical(ctx)) throw new BusinessException("A partner cannot switch companies: its token decides.");
        if (!tenant.Active || !IsMember(db, ctx.User, tenant))
            throw new BusinessException($"You are not an active member of {tenant.Code}.");

        var employee = EmployeeOf(db, ctx) ?? CreatePersonOf(db, ctx, tenant);
        employee.CurrentTenant = tenant;
        Opened.Remove(db);
        App.Log.Info($"Tenant switched to {tenant.Code} by {ctx.User.Name}.");
        return tenant;
    }

    static bool Cs => false;
    static string L(string en, string cs) => en;

    public static Employee CreatePersonOf(AppDatabase db, IBusinessContext ctx, Tenant tenant)
    {
        if (ctx?.User == null || IsTechnical(ctx)) throw new BusinessException("Only a signed-in user has a person.");
        var user = ctx.User;
        var name = !string.IsNullOrWhiteSpace(user.Name) ? user.Name.Trim()
            : !string.IsNullOrWhiteSpace(user.Email) ? user.Email.Trim() : (user.Login ?? "").Trim();
        if (name == "") throw new BusinessException("Your account has no name: ask an administrator to create your person.");
        var person = db.EmployeeSet.Add(new Employee
        {
            Name = name,
            ShortName = WorkItems.InitialsOf(name),
            Account = user,
            Status = EmployeeStatus.ACTIVE,
            EmployeeType = EmployeeType.EMPLOYEE,
            WeeklyHours = 0m,
            DailyProjectHours = 0m,
            Notifications = false,
            DailySummaryOff = true,
            InvoicingApp = "NONE",
            PrivateEmail = "",
            CurrentTenant = tenant,
        });
        App.Log.Info($"[Tenancy] the person of {user.Name} was created (no capacity) on switching to {tenant?.Code}.");
        return person;
    }

    private sealed class OpenedBox { public Guid User; public Guid Tenant; }
    private static readonly ConditionalWeakTable<AppDatabase, OpenedBox> Opened = new ConditionalWeakTable<AppDatabase, OpenedBox>();

    public static void OpenIn(AppDatabase db, IBusinessContext ctx, Tenant tenant)
    {
        if (tenant == null || ctx?.User == null || IsTechnical(ctx) || !tenant.Active || !IsMember(db, ctx.User, tenant)) return;
        Opened.AddOrUpdate(db, new OpenedBox { User = ctx.User.Id, Tenant = tenant.Id });
        try
        {
            var own = TenantIntegrations.OwnDb("TenantContext.OpenIn");
            try
            {
                var uid = ctx.User.Id;
                var tid = tenant.Id;
                var person = own.EmployeeSet.FirstOrDefault(e => e.Account.Id == uid);
                var target = own.TenantSet.FirstOrDefault(t => t.Id == tid);
                if (person != null && target != null) { person.CurrentTenant = target; own.SaveChanges(); }
            }
            finally { (own as IDisposable)?.Dispose(); }
        }
        catch (Exception ex) { App.Log.Warning($"[Tenancy] the switch to {tenant.Code} for {ctx.User.Name} was not saved: {ex.Message}"); }
        App.Log.Info($"Tenant switched to {tenant.Code} by {ctx.User.Name} (opened a record of that tenant).");
    }

    private static Tenant OpenedTenant(AppDatabase db, BusinessUser user)
    {
        if (user == null || !Opened.TryGetValue(db, out var o) || o.User != user.Id) return null;
        var id = o.Tenant;
        var tenant = db.TenantSet.FirstOrDefault(t => t.Id == id && t.Active);
        return tenant != null && IsMember(db, user, tenant) ? tenant : null;
    }
}

public static class TenancyUi
{
    public static IQueryable<TenantMembership> OtherCompanies(AppDatabase db, IBusinessContext ctx)
    {
        var current = TenantContext.Current(db, ctx);
        return TenantContext.ActiveMemberships(db, ctx.User)
            .Where(m => m.Tenant.Active && m.Tenant != current);
    }

    private static int activeTenants = -1;
    private static DateTime refreshedAt = DateTime.MinValue;

    public static void Remember(AppDatabase db, bool force = false)
    {
        try
        {
            if (!force && activeTenants >= 0 && (DateTime.UtcNow - refreshedAt).TotalSeconds < 60) return;
            activeTenants = db.TenantSet.Count(t => t.Active);
            refreshedAt = DateTime.UtcNow;
        }
        catch (Exception) { }
    }

    public static bool IsDeveloper(IBusinessContext ctx)
    {
        try { return ctx?.User != null && ctx.User.HasClaim(App.Security.Claims.Developer); }
        catch (Exception) { return false; }
    }

    public static bool IsDeveloperAdmin(IBusinessContext ctx)
    {
        try { return ctx?.User != null && ctx.User.HasClaim(App.Security.Claims.Developer) && ctx.User.HasClaim(App.Security.Claims.Admin); }
        catch (Exception) { return false; }
    }

    public static bool ShowsExpertSettings(AppDatabase db, IBusinessContext ctx) =>
        IsDeveloperAdmin(ctx) || !TenantModules.SimpleOnCurrent(db, ctx);

    public static bool ShowSettings(AppDatabase db, IBusinessContext ctx) =>
        CanOpenSettings(db, ctx) && (ctx.User.HasClaim(App.Security.Claims.Manager) || ctx.User.HasClaim(App.Security.Claims.Owner)
            || ctx.User.HasClaim(App.Security.Claims.Admin) || ctx.User.HasClaim(App.Security.Claims.Developer) || Access.Can(ctx, db, Permission.TenantManage));

    public static bool CanOpenSettings(AppDatabase db, IBusinessContext ctx)
    {
        if (ctx?.User == null || TenantContext.IsTechnical(ctx)) return false;
        if (IsDeveloper(ctx) || Access.MaySetUp(db, ctx)) return true;
        var membership = TenantContext.CurrentMembership(db, ctx);
        return membership != null && membership.Role != TenantRole.EXTERNAL && membership.Role != TenantRole.CUSTOMER;
    }

    public static bool CanEditTenant(AppDatabase db, IBusinessContext ctx)
    {
        var tenant = TenantContext.Current(db, ctx);
        return tenant != null && Access.Can(ctx, db, Permission.TenantManage) && Scope.CanManage(db, ctx, tenant);
    }

    public static bool CanSwitchTo(AppDatabase db, IBusinessContext ctx, Tenant tenant)
    {
        if (tenant == null || !tenant.Active || ctx?.User == null || TenantContext.IsTechnical(ctx)) return false;
        var current = TenantContext.Current(db, ctx);
        return (current == null || current.Id != tenant.Id) && TenantContext.IsMember(db, ctx.User, tenant);
    }

    private static Guid? CurrentId(AppDatabase db, IBusinessContext ctx) => TenantContext.Current(db, ctx)?.Id;

    public static IQueryable<TenantMembership> Members(AppDatabase db, IBusinessContext ctx, IQueryable<TenantMembership> set)
    {
        var id = CurrentId(db, ctx);
        if (id == null || !Access.Can(ctx, db, Permission.MembersManage)) return set.Where(x => false);
        var tid = id.Value;
        var members = Scope.Memberships(db, ctx, set).Where(x => x.Tenant.Id == tid);

        if (Scope.HidesPlatformAdmins(db, ctx))
        {
            var admins = Scope.PlatformAdminIds();
            if (admins.Count > 0) members = members.Where(x => !admins.Contains(x.User.Id));
        }
        return members;
    }

    public static IQueryable<Role> Roles(AppDatabase db, IBusinessContext ctx, IQueryable<Role> set)
    {
        if (!Access.Can(ctx, db, Permission.MembersManage)) return set.Where(x => false);
        var id = CurrentId(db, ctx);
        if (id == null) return set.Where(x => false);
        var tid = id.Value;
        return set.Where(x => x.Tenant.Id == tid);
    }

    public static IQueryable<TenantIntegration> Integrations(AppDatabase db, IBusinessContext ctx, IQueryable<TenantIntegration> set)
    {
        var id = CurrentId(db, ctx);
        if (id == null || !Access.Can(ctx, db, Permission.IntegrationsManage)) return set.Where(x => false);
        var tid = id.Value;
        return Scope.Integrations(db, ctx, set).Where(x => x.Tenant.Id == tid);
    }

    public static IQueryable<ApiToken> Tokens(AppDatabase db, IBusinessContext ctx, IQueryable<ApiToken> set)
    {
        var id = CurrentId(db, ctx);
        if (id == null || !Access.Can(ctx, db, Permission.IntegrationsManage)) return set.Where(x => false);
        var tid = id.Value;
        return Scope.Tokens(db, ctx, set).Where(x => x.Tenant.Id == tid);
    }

    public static IQueryable<NumberSeries> Series(AppDatabase db, IBusinessContext ctx, IQueryable<NumberSeries> set)
    {
        var id = CurrentId(db, ctx);
        if (id == null || !Access.Can(ctx, db, Permission.TenantManage)) return set.Where(x => false);
        var tid = id.Value;
        return Scope.Series(db, ctx, set).Where(x => x.Tenant.Id == tid);
    }

    public static string InstanceFeatures()
    {
        string State(bool on) => on ? App.Translations.FamilyOn : App.Translations.FamilyOff;
        return App.Translations.FamilyFeatureFlowErp + ": " + State(App.Features.FlowErpAPI.IsEnabled)
            + " · " + App.Translations.FamilyFeatureMailOverride + ": " + State(App.Features.OutgoingEmailOverride.IsEnabled);
    }

    private static string E(string s) => WebUtility.HtmlEncode(s ?? "");

    private static string Relative(string url) =>
        string.IsNullOrEmpty(url) ? "" : (Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.PathAndQuery : url);

    public const string BarCss = @"
.jv-tenant-bar{display:flex;flex-wrap:wrap;gap:4px 16px;align-items:center;padding:8px 12px;border:1px solid var(--jv-component-layout-borderColor,#e5e7eb);border-radius:8px;background:var(--jv-surface-secondary-main,#f9fafb);font-size:13px;color:var(--jv-surface-primary-primaryText,#374151)}
.jv-tenant-bar a{color:var(--jv-link-color,#2563eb)}
.jv-tenant-bar a.me{margin-left:auto}
";

    public static string Bar(AppDatabase db, IBusinessContext ctx)
    {
        Remember(db, true);
        var person = ctx?.User != null && !TenantContext.IsTechnical(ctx);
        var tenant = TenantContext.Current(db, ctx);
        var sb = new StringBuilder();
        sb.Append("<div class=\"jv-tenant-bar\">");
        sb.Append("<span>").Append(E(App.Translations.FamilyTenant)).Append(": ");
        if (tenant == null)
        {
            sb.Append("<b>").Append(E(App.Translations.FamilyNoTenant)).Append("</b>");
        }
        else
        {
            sb.Append("<b data-tenant-code=\"").Append(E(tenant.Code)).Append("\">").Append(E(tenant.Name)).Append(" (").Append(E(tenant.Code)).Append(")</b>");
            if (activeTenants > 1)
            {
                var membership = TenantContext.Membership(db, ctx, tenant);
                if (membership?.Role != null) sb.Append(" &middot; ").Append(E(membership.Role.Name));
            }
            if (person && OtherCompanies(db, ctx).Any())
                sb.Append(" &middot; <a href=\"").Append(E(Relative(App.Urls.Pages.MyCompanies.Generate()))).Append("\">").Append(E(App.Translations.FamilySwitchTenant)).Append("</a>");
        }
        sb.Append("</span>");
        if (person)
            sb.Append("<a href=\"").Append(E(Relative(App.Urls.Pages.My_Details.Generate()))).Append("\" class=\"me\">").Append(E(App.Translations.FamilyMyProfile)).Append("</a>");
        sb.Append("</div>");
        return sb.ToString();
    }
}
