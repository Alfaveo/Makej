namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

// The standalone edition has no proprietary billing or partner clients.
// Reject partner writes explicitly. Never acknowledge or mark a document as sent.
public static class FlowErpApiClient
{
    public static (bool Enabled, string Url, string Key) Target(Tenant tenant) => Target();
    public static bool IsEnabledFor(Tenant tenant) => false;
    public static (bool Enabled, string Url, string Key) Target() => (false, "", "");
}
public static class ErpCases
{
    public static string LinkApplication(AppDatabase db, Product application, string saleKey) =>
        throw new BusinessException("FlowERP is not available in the standalone edition.");
    public static System.Collections.Generic.List<Case> CreateFromOrders(AppDatabase db, Product application, string orderKey) =>
        throw new BusinessException("FlowERP is not available in the standalone edition.");
}
public static class FlowErpDispatcher
{
    public static bool IsEnabled => false;
    public static bool ResendOffer(AppDatabase db, Case project) => false;
    public static bool SendOffer(Case project) => throw new BusinessException("FlowERP is not available in the standalone edition.");
    public static void SendProjectStatusUpdate(Case project) { }
}
public static class FlowErpResolver
{
    public const string SourceErp = "ERP";
    static BusinessException Unavailable() => new BusinessException("FlowERP is not available in the standalone edition.");
    public static Product ResolveSaleData(AppDatabase db, IBusinessContext ctx, string data) => throw Unavailable();
    public static Product ResolveServiceUpsert(AppDatabase db, IBusinessContext ctx, string data) => throw Unavailable();
    public static Case ResolveOfferStatusUpdate(AppDatabase db, IBusinessContext ctx, string data) => throw Unavailable();
    public static Case ResolveOrderInvoiced(AppDatabase db, IBusinessContext ctx, string data) => throw Unavailable();
    public static Company ResolveCompanyData(AppDatabase db, IBusinessContext ctx, string data) => throw Unavailable();

    public static Employee DefaultOwner(AppDatabase db, Tenant tenant)
    {
        if (tenant == null) return null;
        var t = tenant;
        var customer = TenantRole.CUSTOMER;
        return db.EmployeeSet.FirstOrDefault(e => e.Status == EmployeeStatus.ACTIVE && db.TenantMembershipSet.Any(m => m.Tenant == t && m.Active && m.User == e.Account && m.Role != customer))
            ?? db.EmployeeSet.FirstOrDefault(e => e.Status == EmployeeStatus.ACTIVE && e.Account == null && e.CurrentTenant == t);
    }
}
public static class CloseveoCases
{
    public const string Source = "CLOSEVEO";
    public const string ActivityPrefix = "closeveo:activity:";
    public static Case ResolveProjectCreate(AppDatabase db, IBusinessContext ctx, string data) => throw new BusinessException("The CRM connector is not available in the standalone edition.");
    public static void ReportClosed(AppDatabase db, Case project) { }
    private static bool Same(string a, string b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
    public static Employee EmployeeByEmail(AppDatabase db, Tenant tenant, string email)
    {
        var key = (email ?? "").Trim();
        if (key == "") return null;
        var people = Scope.PeopleOf(db, tenant, db.EmployeeSet.Where(e => e.Account != null).ToList());
        return people.Where(e => e.Status == EmployeeStatus.ACTIVE).FirstOrDefault(e => Same(e.Account.Email, key) || Same(e.Account.Login, key))
            ?? people.FirstOrDefault(e => Same(e.Account.Email, key) || Same(e.Account.Login, key));
    }
}
public static class FaktAppSetup
{
    public static System.Threading.Tasks.Task<string> CreateInvoiceAsync(string baseUrl, string apiKey, Invoice invoice) =>
        throw new BusinessException("The FaktApp connector is not available in the standalone edition.");
}
