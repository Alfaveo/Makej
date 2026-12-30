namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class Access
{
    private static readonly Guid[] AdminClaims = { App.Security.Claims.Manager, App.Security.Claims.Owner, App.Security.Claims.Admin };

    private static Dictionary<Guid, (Guid[] Claims, TenantRole[] Roles)> matrix;
    private static Dictionary<Guid, (Guid[] Claims, TenantRole[] Roles)> Matrix => matrix ??= Build();

    private static Dictionary<Guid, (Guid[] Claims, TenantRole[] Roles)> Build()
    {
        var owners = new[] { TenantRole.OWNER, TenantRole.ADMIN };
        var staff = new[] { TenantRole.OWNER, TenantRole.ADMIN, TenantRole.MEMBER };
        var readers = new[] { TenantRole.OWNER, TenantRole.ADMIN, TenantRole.MEMBER, TenantRole.READONLY };
        var finance = new[] { App.Security.Claims.Manager, App.Security.Claims.Owner };
        var m = new Dictionary<Guid, (Guid[], TenantRole[])>
        {
            [Permission.TenantManage.Id] = (AdminClaims, owners),
            [Permission.MembersManage.Id] = (AdminClaims, owners),
            [Permission.IntegrationsManage.Id] = (AdminClaims, owners),
            [Permission.ConfigImport.Id] = (AdminClaims, owners),
            [Permission.SecretsView.Id] = (AdminClaims, owners),
            [Permission.InvoiceIssue.Id] = (finance, owners),
            [Permission.InvoiceCancel.Id] = (finance, owners),
            [Permission.ErpExport.Id] = (finance, owners),
            [Permission.OrderConfirm.Id] = (finance, owners),
            [Permission.OrderCancel.Id] = (finance, owners),
            [Permission.ApiStepConfirm.Id] = (finance, owners),
            [Permission.EstimateApprove.Id] = (new[] { App.Security.Claims.Manager, App.Security.Claims.Owner, App.Security.Claims.Admin }, staff),
            [Permission.ProjectClose.Id] = (new[] { App.Security.Claims.Manager, App.Security.Claims.Owner, App.Security.Claims.Admin }, staff),
            [Permission.OfferSend.Id] = (new Guid[0], staff),

            [Permission.PricesView.Id] = (new[] { App.Security.Claims.Manager, App.Security.Claims.Owner }, readers),
            [Permission.CostsView.Id] = (new[] { App.Security.Claims.Manager, App.Security.Claims.Owner }, readers),

            [Permission.ModulesManage.Id] = (AdminClaims, owners),
            [Permission.ProcessManage.Id] = (AdminClaims, owners),
            [Permission.PortfolioView.Id] = (new[] { App.Security.Claims.Manager, App.Security.Claims.Owner }, readers),
            [Permission.CapacityView.Id] = (new[] { App.Security.Claims.Manager, App.Security.Claims.Owner }, readers),

            [Permission.ReportsView.Id] = (new[] { App.Security.Claims.Manager, App.Security.Claims.Owner }, readers),
            [Permission.GatePass.Id] = (new[] { App.Security.Claims.Manager, App.Security.Claims.Owner, App.Security.Claims.Admin }, staff),

            [Permission.PlanWrite.Id] = (new[] { App.Security.Claims.Manager, App.Security.Claims.Owner, App.Security.Claims.Admin, App.Security.Claims.Developer }, staff),
        };
        return m;
    }

    private static readonly Guid[] NeverExternal =
    {
        Permission.PricesView.Id, Permission.CostsView.Id, Permission.SecretsView.Id, Permission.TenantManage.Id,
        Permission.MembersManage.Id, Permission.IntegrationsManage.Id, Permission.InvoiceIssue.Id, Permission.InvoiceCancel.Id,
        Permission.ModulesManage.Id, Permission.ProcessManage.Id, Permission.PortfolioView.Id, Permission.CapacityView.Id, Permission.ReportsView.Id,
    };

    public static bool SeesSecretsOf(IBusinessContext ctx, AppDatabase db, Tenant tenant)
    {
        if (!Can(ctx, db, Permission.SecretsView)) return false;
        if (TenantContext.IsTechnical(ctx)) return true;
        return tenant != null && Scope.IsCurrentTenant(db, ctx, tenant) && TenantContext.IsMember(db, ctx.User, tenant);
    }

    public static bool Can(IBusinessContext ctx, AppDatabase db, Permission p)
    {
        if (p == null || ctx?.User == null) return false;
        if (TenantContext.IsTechnical(ctx)) return TenantContext.PayloadOf(ctx) == null || TenantContext.Current(db, ctx) != null;
        var membership = TenantContext.CurrentMembership(db, ctx);
        if (membership == null && (p == Permission.TenantManage || p == Permission.ConfigImport)) return MaySetUp(db, ctx);
        return InMembership(ctx, p, membership);
    }

    public static bool MaySetUp(AppDatabase db, IBusinessContext ctx) =>
        ctx?.User != null && !TenantContext.IsTechnical(ctx) && ctx.User.HasClaim(App.Security.Claims.Manager) && !db.TenantSet.Any();

    public static bool CanIn(IBusinessContext ctx, AppDatabase db, Permission p, Tenant tenant)
    {
        if (p == null || ctx?.User == null || TenantContext.IsTechnical(ctx) || tenant == null) return false;
        return InMembership(ctx, p, TenantContext.Membership(db, ctx, tenant));
    }

    private static bool InMembership(IBusinessContext ctx, Permission p, TenantMembership membership)
    {
        if (membership == null) return false;
        var role = membership.Role ?? TenantRole.MEMBER;

        if (role == TenantRole.CUSTOMER) return false;
        if (role == TenantRole.EXTERNAL && NeverExternal.Contains(p.Id)) return false;
        if (!Matrix.TryGetValue(p.Id, out var rule)) return false;
        var claimOk = rule.Claims.Length == 0 || rule.Claims.Any(c => ctx.User.HasClaim(c));
        if (!claimOk) return false;
        if (rule.Roles.Contains(role)) return true;

        var pid = p.Id;
        return membership.Roles != null && membership.Roles.Any(r => r.Permissions != null && r.Permissions.Any(x => x.Id == pid));
    }

    public static void Require(IBusinessContext ctx, AppDatabase db, Permission p)
    {
        if (!Can(ctx, db, p))
            throw new BusinessException($"Not allowed: the permission {p?.Code} is needed in the current tenant ({TenantContext.Current(db, ctx)?.Code ?? "none"}).");
    }

    private static TenantRole RoleOf(AppDatabase db, IBusinessContext ctx) => TenantContext.CurrentMembership(db, ctx)?.Role;

    public static bool IsExternal(AppDatabase db, IBusinessContext ctx)
    {
        var role = RoleOf(db, ctx);
        return role == TenantRole.EXTERNAL || role == TenantRole.CUSTOMER;
    }

    public static bool IsCustomer(AppDatabase db, IBusinessContext ctx) =>
        ctx?.User != null && !TenantContext.IsTechnical(ctx) && RoleOf(db, ctx) == TenantRole.CUSTOMER;

    public static bool SeesAll(AppDatabase db, IBusinessContext ctx)
    {
        if (TenantContext.IsTechnical(ctx)) return true;
        if (!ctx.User.HasClaim(App.Security.Claims.Manager) && !ctx.User.HasClaim(App.Security.Claims.Owner) && !ctx.User.HasClaim(App.Security.Claims.Admin)) return false;
        var role = RoleOf(db, ctx);
        return role == TenantRole.OWNER || role == TenantRole.ADMIN || role == TenantRole.READONLY;
    }

    public static bool IsManager(AppDatabase db, IBusinessContext ctx)
    {
        if (TenantContext.IsTechnical(ctx)) return true;
        if (!ctx.User.HasClaim(App.Security.Claims.Manager)) return false;
        var role = RoleOf(db, ctx);
        return role == TenantRole.OWNER || role == TenantRole.ADMIN;
    }

    public static bool LeadsProject(AppDatabase db, IBusinessContext ctx, Case c)
    {
        if (c == null || ctx?.User == null) return false;
        if (TenantContext.IsTechnical(ctx)) return true;
        if (!CanWrite(db, ctx) || IsExternal(db, ctx)) return false;
        if (IsManager(db, ctx)) return true;
        var user = ctx.User;
        return (c.Owner != null && c.Owner.Account == user) || (c.Deputy != null && c.Deputy.Account == user);
    }

    public static bool MayChangeLead(AppDatabase db, IBusinessContext ctx, Case c)
    {
        if (c == null || TenantContext.IsTechnical(ctx)) return true;
        var stored = db.CaseSet.Where(x => x.Id == c.Id)
            .Select(x => new { O = x.Owner == null ? (Guid?)null : x.Owner.Id, D = x.Deputy == null ? (Guid?)null : x.Deputy.Id,
                PM = x.Process != null && x.Process.ProjectManagement })
            .FirstOrDefault();
        if (stored == null) return true;

        if (!stored.PM && !CaseProcesses.ProjectManagement(c)) return true;
        if (stored.O == c.Owner?.Id && stored.D == c.Deputy?.Id) return true;
        if (IsManager(db, ctx)) return true;
        var me = TenantContext.EmployeeOf(db, ctx);
        return me != null && (me.Id == stored.O || me.Id == stored.D);
    }

    public static bool MayChangeCompanyDetails(AppDatabase db, IBusinessContext ctx, Company c)
    {
        if (c == null || IsManager(db, ctx)) return true;
        var s = db.CompanySet.Where(x => x.Id == c.Id)
            .Select(x => new
            {
                x.Name, x.Country, x.Street, x.HomeNumber, x.ReferenceNumber, x.City, x.ZIP, x.MunicipalDistrict, x.Adress,
                x.ICO, x.VAT, x.PayVAT, x.BillingEmail, x.CourtMark,
                x.ServiceProvider, x.APIURL, x.APIKEY, x.Domain,
                Language = x.Language == null ? (Guid?)null : x.Language.Id,
                ApprovalMode = x.ApprovalMode == null ? (Guid?)null : x.ApprovalMode.Id,
                Approver = x.Approver == null ? (Guid?)null : x.Approver.Id,
                Tenant = x.Tenant == null ? (Guid?)null : x.Tenant.Id,
                Relations = x.Relations.Select(r => r.Id).ToList(),
            })
            .FirstOrDefault();
        if (s == null) return true;
        static bool Same(string a, string b) => (a ?? "") == (b ?? "");
        var relations = (c.Relations ?? new List<CompanyRelation>()).Select(r => r.Id).OrderBy(g => g).ToList();
        return Same(s.Name, c.Name) && Same(s.Country, c.Country) && Same(s.Street, c.Street)
            && Same(s.HomeNumber, c.HomeNumber) && Same(s.ReferenceNumber, c.ReferenceNumber) && Same(s.City, c.City)
            && Same(s.ZIP, c.ZIP) && Same(s.MunicipalDistrict, c.MunicipalDistrict) && Same(s.Adress, c.Adress)
            && Same(s.ICO, c.ICO) && Same(s.VAT, c.VAT) && s.PayVAT == c.PayVAT && Same(s.BillingEmail, c.BillingEmail)
            && Same(s.CourtMark, c.CourtMark) && s.ServiceProvider == c.ServiceProvider && Same(s.APIURL, c.APIURL)
            && Same(s.APIKEY, c.APIKEY) && Same(s.Domain, c.Domain)

            && s.Language == c.Language?.Id && s.ApprovalMode == c.ApprovalMode?.Id && s.Approver == c.Approver?.Id
            && s.Tenant == c.Tenant?.Id && s.Relations.OrderBy(g => g).SequenceEqual(relations);
    }

    public static bool WorkflowButton(AppDatabase db, IBusinessContext ctx, Case c, bool before) =>
        CaseProcesses.ProjectManagement(c) ? LeadsProject(db, ctx, c) : before;

    public static bool CanChangeProjectState(AppDatabase db, IBusinessContext ctx, Case c, bool before) =>
        CaseProcesses.ProjectManagement(c) ? LeadsProject(db, ctx, c) : before;

    public static bool CanWrite(AppDatabase db, IBusinessContext ctx)
    {
        if (TenantContext.IsTechnical(ctx)) return true;
        var role = RoleOf(db, ctx);

        return role != null && role != TenantRole.READONLY && role != TenantRole.CUSTOMER;
    }

    public static bool SeesHistory(AppDatabase db, IBusinessContext ctx)
    {
        if (ctx?.User == null) return false;
        if (TenantContext.IsTechnical(ctx)) return true;
        var role = RoleOf(db, ctx);
        return role != null && role != TenantRole.EXTERNAL && role != TenantRole.CUSTOMER;
    }

    public static bool SeesPrices(AppDatabase db, IBusinessContext ctx) => Can(ctx, db, Permission.PricesView);

    public static IQueryable<T> IfSeesPrices<T>(AppDatabase db, IBusinessContext ctx, IQueryable<T> set)
    {
        var sees = SeesPrices(db, ctx);
        return sees ? set : set.Where(x => false);
    }
}
