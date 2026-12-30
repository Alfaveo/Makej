using System.Text.Json;
using System.Text.RegularExpressions;

namespace AppNow.Platform.Packages.Makej.ai;

public static class BillingTenantService
{
    private const string Product = "makej";
    private record Request(string action, string product, string orderId, string company, string ico, string email, string tenantId, string plan = null, string priceId = null);

    public static CommandResult Execute(AppDatabase db, string payload)
    {
        Request r;
        try { r = JsonSerializer.Deserialize<Request>(payload ?? ""); }
        catch (JsonException) { return new CommandResult(false, "Invalid JSON"); }
        if (r?.product != Product || r.action is not ("check" or "activate" or "suspend") ||
            !Guid.TryParse(r.orderId, out var order) || order == Guid.Empty ||
            string.IsNullOrWhiteSpace(r.company) || !Regex.IsMatch(r.ico ?? "", @"^[0-9]{8}$") ||
            !Regex.IsMatch(r.email ?? "", @"^[^\s@]+@[^\s@]+\.[^\s@]+$"))
            return new CommandResult(false, "Invalid request");

        var code = "SUB_" + order.ToString("N")[..16].ToUpperInvariant();
        var tenant = db.TenantSet.SingleOrDefault(x => x.Code == code);
        var admin = App.Security.UserAdministration;
        var actor = App.Security.TechnicalUsers.Subscriptions.Id;
        if (r.action == "check" || (tenant == null && r.action == "activate"))
        {
            var email = r.email.ToLowerInvariant();
            var ico = r.ico;
            var available = tenant == null && string.IsNullOrEmpty(r.tenantId) && admin.IsAvailable &&
                !db.TenantSet.Any(x => x.IdentificationNumber == ico) &&
                !App.Security.Users.Any(u => u.Email != null && u.Email.ToLower() == email);
            if (available) admin.Roles(actor);
            if (r.action == "check") return DataResult.CommandJson(new { product = Product, available });
            if (!available) return new CommandResult(false, "Account needs manual review");

            var created = admin.Create(actor, new NewManagedUser
            {
                Email = email, Name = r.company, Roles = [App.Security.Roles.Manager]
            }).GetAwaiter().GetResult();
            if (created.PasswordSetup?.Kind != PasswordSetupKind.EmailSent)
                return new CommandResult(false, "Invitation was not sent, review account");
            tenant = Provision(db, code, r.company, ico, email, created.User.Id);
        }
        else if (tenant == null)
        {

            if (!string.IsNullOrEmpty(r.tenantId)) return new CommandResult(false, "Tenant not found");
            return DataResult.CommandJson(new { product = Product, tenantId = "", active = false });
        }
        else
        {
            if (string.IsNullOrEmpty(r.tenantId))
            {

                var email = r.email;
                if (tenant.IdentificationNumber != r.ico ||
                    !db.TenantMembershipSet.Any(m => m.Tenant == tenant && m.Role == TenantRole.OWNER &&
                        m.User.Email == email))
                    return new CommandResult(false, "Incomplete activation");
            }
            else if (tenant.Id.ToString() != r.tenantId) return new CommandResult(false, "Tenant mismatch");
            tenant.Active = r.action == "activate";
            db.SaveChanges();
        }
        return DataResult.CommandJson(new { product = Product, tenantId = tenant.Id.ToString(), active = tenant.Active });
    }

    public static Tenant Provision(AppDatabase db, string code, string company, string ico, string email, Guid userId)
    {
        var user = App.Security.Users.Single(u => u.Id == userId);
        var tenant = TenantAdmin.Ensure(db, code, company);
        tenant.IdentificationNumber = ico;
        tenant.DefaultLanguage = "en";
        tenant.DefaultCurrency = "CZK";
        tenant.SetupCompleted = false;
        tenant.SetupStep = 1;
        TenantAdmin.Member(db, user, tenant, TenantRole.OWNER);
        db.SaveChanges();
        return tenant;
    }
}
