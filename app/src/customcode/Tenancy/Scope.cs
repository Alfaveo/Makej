namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class Scope
{
    public sealed class View
    {
        public Tenant Tenant;

        public bool Legacy;
        public bool None;
        public bool Technical;
        public bool External;
        public bool All;

        public bool Customer;
        public BusinessUser User;
    }

    private static View Resolve(AppDatabase db, IBusinessContext ctx)
    {
        var v = new View { User = ctx?.User };
        if (ctx?.User == null) { v.None = true; return v; }

        if (TenantContext.IsTechnical(ctx) && TenantContext.PayloadOf(ctx) == null)
        {
            v.Legacy = true;
            v.Technical = true;
            v.All = true;
            return v;
        }
        var tenant = TenantContext.Current(db, ctx);
        if (tenant == null) { v.None = true; return v; }
        v.Tenant = tenant;
        if (TenantContext.IsTechnical(ctx)) { v.Technical = true; v.All = true; return v; }
        var membership = TenantContext.Membership(db, ctx, tenant);
        if (membership == null) { v.None = true; return v; }
        var role = membership.Role ?? TenantRole.MEMBER;

        if (role == TenantRole.CUSTOMER) { v.Customer = true; v.None = true; return v; }
        v.External = role == TenantRole.EXTERNAL;

        v.All = !v.External && Access.SeesAll(db, ctx);
        return v;
    }

    private static IQueryable<Company> InTenant(IQueryable<Company> s, View v) { if (v.Legacy) return s; if (v.None) return s.Where(x => false); var t = v.Tenant; return s.Where(x => x.Tenant == t); }
    private static IQueryable<Product> InTenant(IQueryable<Product> s, View v) { if (v.Legacy) return s; if (v.None) return s.Where(x => false); var t = v.Tenant; return s.Where(x => x.Tenant == t); }
    private static IQueryable<Case> InTenant(IQueryable<Case> s, View v) { if (v.Legacy) return s; if (v.None) return s.Where(x => false); var t = v.Tenant; return s.Where(x => x.Tenant == t); }
    private static IQueryable<Invoice> InTenant(IQueryable<Invoice> s, View v) { if (v.Legacy) return s; if (v.None) return s.Where(x => false); var t = v.Tenant; return s.Where(x => x.Tenant == t); }
    private static IQueryable<Request> InTenant(IQueryable<Request> s, View v) { if (v.Legacy) return s; if (v.None) return s.Where(x => false); var t = v.Tenant; return s.Where(x => x.Tenant == t); }
    private static IQueryable<Activity> InTenant(IQueryable<Activity> s, View v) { if (v.Legacy) return s; if (v.None) return s.Where(x => false); var t = v.Tenant; return s.Where(x => x.Tenant == t); }

    public static IQueryable<Company> TenantCompanies(AppDatabase db, Tenant tenant, IQueryable<Company> set) => InTenant(set, ViewOf(db, tenant));
    public static IQueryable<Product> TenantApplications(AppDatabase db, Tenant tenant, IQueryable<Product> set) => InTenant(set, ViewOf(db, tenant));
    public static IQueryable<Case> TenantProjects(AppDatabase db, Tenant tenant, IQueryable<Case> set) => InTenant(set, ViewOf(db, tenant));
    public static IQueryable<Activity> TenantActivities(AppDatabase db, Tenant tenant, IQueryable<Activity> set) => InTenant(set, ViewOf(db, tenant));
    public static IQueryable<Invoice> TenantInvoices(AppDatabase db, Tenant tenant, IQueryable<Invoice> set) => InTenant(set, ViewOf(db, tenant));
    public static IQueryable<Request> TenantRequests(AppDatabase db, Tenant tenant, IQueryable<Request> set) => InTenant(set, ViewOf(db, tenant));

    public static IQueryable<WorkItem> TenantWorkItems(AppDatabase db, Tenant tenant, IQueryable<WorkItem> set)
    {
        if (tenant == null) return set.Where(x => false);
        var t = tenant;
        return set.Where(x => x.Tenant == t);
    }

    public static IQueryable<WorkItem> TasksOf(IQueryable<Case> projects, IQueryable<WorkItem> set)
    {
        var ids = projects.Select(c => c.Id).ToList();
        return set.Where(w => w.Case != null && ids.Contains(w.Case.Id));
    }
    private static View ViewOf(AppDatabase db, Tenant tenant) => tenant == null ? new View { None = true } : new View { Tenant = tenant, All = true };

    public static List<Guid> MyTenantIds(AppDatabase db, BusinessUser user)
    {
        if (user == null) return new List<Guid>();
        var customer = TenantRole.CUSTOMER;
        return db.TenantMembershipSet.Where(m => m.Active && m.User == user && m.Tenant.Active && m.Role != customer).Select(m => m.Tenant.Id).ToList();
    }

    private static IQueryable<Case> InMyTenants(AppDatabase db, View v, IQueryable<Case> s)
    {
        if (v.Legacy || v.Technical) return InTenant(s, v);
        var ids = MyTenantIds(db, v.User);
        return s.Where(x => ids.Contains(x.Tenant.Id));
    }

    private static IQueryable<Activity> InMyTenants(AppDatabase db, View v, IQueryable<Activity> s)
    {
        if (v.Legacy || v.Technical) return InTenant(s, v);
        var ids = MyTenantIds(db, v.User);
        return s.Where(x => ids.Contains(x.Tenant.Id));
    }

    public static Tenant TenantOf(AppDatabase db, ITenantOwned record) => record?.Tenant;

    public static IQueryable<Company> Companies(AppDatabase db, IBusinessContext ctx, IQueryable<Company> set)
    {
        var v = Resolve(db, ctx);
        if (v.None || v.External) return set.Where(x => false);
        var q = InTenant(set, v);
        if (v.All) return q;
        var user = v.User;
        return q.Where(x => x.CompanyStatus == CompanyStatus.ACTIVE &&
            x.Applications.Any(a => a.Owner.Account == user || a.BackupOwner.Account == user || a.Team.Any(t => t.Account == user) ||
                a.Projects.Any(p => p.Owner.Account == user || p.Deputy.Account == user || p.Team.Any(t => t.Account == user))));
    }

    public static IQueryable<Company> Providers(AppDatabase db, IBusinessContext ctx, IQueryable<Company> set)
    {
        var v = Resolve(db, ctx);
        if (v.None) return set.Where(x => false);
        return InTenant(set, v).Where(x => x.ServiceProvider);
    }

    public static IQueryable<Contact> Contacts(AppDatabase db, IBusinessContext ctx, IQueryable<Contact> set)
    {
        var v = Resolve(db, ctx);
        if (v.None || v.External) return set.Where(x => false);
        if (v.Legacy) return set;
        var t = v.Tenant;
        var q = set.Where(x => x.Company != null && x.Company.Tenant == t);
        if (v.All) return q;
        var ids = ContactCompanyIds(db, ctx);
        return q.Where(x => ids.Contains(x.Company.Id));
    }

    private static List<Guid> ContactCompanyIds(AppDatabase db, IBusinessContext ctx)
    {
        var ids = Companies(db, ctx, db.CompanySet).Select(x => x.Id).ToList();
        ids.AddRange(Providers(db, ctx, db.CompanySet).Select(x => x.Id).ToList());
        var projects = Projects(db, ctx, db.CaseSet);
        ids.AddRange(projects.Where(c => c.Company != null).Select(c => c.Company.Id).ToList());
        ids.AddRange(projects.Where(c => c.Product != null && c.Product.Company != null).Select(c => c.Product.Company.Id).ToList());
        var pids = projects.Select(c => c.Id).ToList();
        ids.AddRange(db.WorkItemSet.Where(w => w.Case != null && pids.Contains(w.Case.Id) && w.WaitingForCompany != null).Select(w => w.WaitingForCompany.Id).ToList());
        return ids.Distinct().ToList();
    }

    public static IQueryable<Contact> CompanyContacts(AppDatabase db, IBusinessContext ctx, IQueryable<Contact> set, Company company) =>
        Contacts(db, ctx, set).Where(x => x.Company == company);

    public static IQueryable<MailCommunication> MailCommunications(AppDatabase db, IBusinessContext ctx, IQueryable<MailCommunication> set)
    {
        var v = Resolve(db, ctx);
        if (v.None || v.External) return set.Where(x => false);
        if (v.Legacy) return set;
        var t = v.Tenant;

        var q = set.Where(x => (x.Case != null && x.Case.Tenant == t)
            || (x.Case == null && x.Request != null && x.Request.Tenant == t)
            || (x.Case == null && x.Request == null && x.Contact != null && x.Contact.Company != null && x.Contact.Company.Tenant == t)
            || (x.Case == null && x.Request == null && (x.Contact == null || x.Contact.Company == null) && x.Mailbox.Tenant == t));
        if (v.All) return q;
        var projects = Projects(db, ctx, db.CaseSet).Select(c => c.Id).ToList();
        var companies = ContactCompanyIds(db, ctx);
        var seen = Requests(db, ctx, db.RequestSet);
        var requestMails = seen.Where(r => r.Mail != null).Select(r => r.Mail.Id).ToList();
        var requests = seen.Select(r => r.Id).ToList();
        return q.Where(x => (x.Case != null && projects.Contains(x.Case.Id))
            || (x.Case == null && x.Request == null && (x.Contact == null || x.Contact.Company == null || companies.Contains(x.Contact.Company.Id)))
            || (x.Request != null && requests.Contains(x.Request.Id))
            || requestMails.Contains(x.Id));
    }

    public static IQueryable<Product> Applications(AppDatabase db, IBusinessContext ctx, IQueryable<Product> set)
    {
        var v = Resolve(db, ctx);
        if (v.None || v.External) return set.Where(x => false);
        var q = InTenant(set, v);
        if (v.All) return q;
        var user = v.User;
        return q.Where(x => x.Company.CompanyStatus == CompanyStatus.ACTIVE && x.AppStatus != AppStatus.CLOSED &&
            (x.Owner.Account == user || x.BackupOwner.Account == user || x.Team.Any(t => t.Account == user) ||
             x.Projects.Any(p => p.Owner.Account == user || p.Deputy.Account == user || p.Team.Any(t => t.Account == user))));
    }

    public static IQueryable<Product> CompanyApplications(AppDatabase db, IBusinessContext ctx, IQueryable<Product> set, Company company) =>
        Applications(db, ctx, set.Where(x => x.Company == company));

    public static IQueryable<Product> EmployeeApplications(AppDatabase db, IBusinessContext ctx, IQueryable<Product> set, Employee employee)
    {
        var v = Resolve(db, ctx);
        if (v.None || v.External) return set.Where(x => false);
        return InTenant(set, v).Where(x => x.Company.CompanyStatus == CompanyStatus.ACTIVE && x.AppStatus != AppStatus.CLOSED &&
            (x.Owner == employee || x.BackupOwner == employee || x.Team.Any(t => t == employee) ||
             x.Projects.Any(p => p.Owner == employee || p.Team.Any(t => t == employee))));
    }

    public static IQueryable<Case> Projects(AppDatabase db, IBusinessContext ctx, IQueryable<Case> set)
    {
        var v = Resolve(db, ctx);
        if (v.None) return set.Where(x => false);
        var q = InTenant(set, v);
        var user = v.User;
        if (v.External) return q.Where(x => x.Owner.Account == user || x.Deputy.Account == user || x.Team.Any(t => t.Account == user));
        if (v.All) return q;
        return q.Where(x => x.Company.CompanyStatus == CompanyStatus.ACTIVE &&
            (x.Owner.Account == user || x.Deputy.Account == user || x.Product.Owner.Account == user || x.Product.BackupOwner.Account == user ||
             x.Team.Any(t => t.Account == user) || x.Product.Team.Any(t => t.Account == user)));
    }

    public static IQueryable<Case> CompanyProjects(AppDatabase db, IBusinessContext ctx, IQueryable<Case> set, Company company)
    {
        var v = Resolve(db, ctx);
        if (v.None) return set.Where(x => false);
        if (v.All) return InTenant(set, v).Where(x => x.Company == company);
        return Projects(db, ctx, set).Where(x => x.Company == company && (x.Company.CompanyStatus == CompanyStatus.ACTIVE || x.Company.CompanyStatus == CompanyStatus.NEW));
    }

    public static IQueryable<Case> ApplicationProjects(AppDatabase db, IBusinessContext ctx, IQueryable<Case> set, Product application)
    {
        var v = Resolve(db, ctx);
        if (v.None) return set.Where(x => false);
        if (v.All) return InTenant(set, v).Where(x => x.Product == application);
        return Projects(db, ctx, set).Where(x => x.Product == application);
    }

    public static IQueryable<Case> EmployeeProjects(AppDatabase db, IBusinessContext ctx, IQueryable<Case> set, Employee employee) =>
        Projects(db, ctx, set).Where(x => (x.Company.CompanyStatus == CompanyStatus.ACTIVE || x.Company.CompanyStatus == CompanyStatus.NEW) &&
            (x.Owner == employee || x.Product.Owner == employee || x.Product.BackupOwner == employee || x.Team.Any(t => t == employee) || x.Product.Team.Any(t => t == employee)));

    public static IQueryable<Case> ActiveProjects(AppDatabase db, IBusinessContext ctx, IQueryable<Case> set)
    {
        var v = Resolve(db, ctx);
        if (v.None) return set.Where(x => false);
        var user = v.User;

        var q = InMyTenants(db, v, set).Where(x => (x.Company.CompanyStatus == CompanyStatus.ACTIVE || x.Company.CompanyStatus == CompanyStatus.NEW)
            && (x.Status == CaseStatus.NEW || x.Status == CaseStatus.OPEN || x.Status == CaseStatus.SENT || x.Status == CaseStatus.TESTING || x.Status == CaseStatus.APPROVED_x));
        q = v.External
            ? q.Where(x => x.Owner.Account == user || x.Deputy.Account == user || x.Team.Any(t => t.Account == user))
            : q.Where(x => x.Owner.Account == user || x.Deputy.Account == user || x.Product.Owner.Account == user || x.Product.BackupOwner.Account == user || x.Team.Any(t => t.Account == user) || x.Product.Team.Any(t => t.Account == user));
        return q.OrderByDescending(p => p.Activities.Where(a => a.Employee.Account == user).Max(a => a.DateStart));
    }

    public static IQueryable<Meeting> Meetings(AppDatabase db, IBusinessContext ctx, IQueryable<Meeting> set)
    {
        var v = Resolve(db, ctx);
        if (v.None) return set.Where(x => false);
        var q = set;
        if (!v.Legacy)
        {
            var t = v.Tenant;
            q = q.Where(x => x.Tenant == t);
        }
        if (v.All) return q;
        var user = v.User;
        var ids = Projects(db, ctx, db.CaseSet).Select(c => c.Id).ToList();
        if (v.External)
            return q.Where(x => x.Projects.Any(c => ids.Contains(c.Id)) || x.Participants.Any(e => e.Account == user));
        return q.Where(x => x.Projects.Any(c => ids.Contains(c.Id)) || x.Participants.Any(e => e.Account == user) || x.CreatedBy == user);
    }

    public static IQueryable<Activity> Activities(AppDatabase db, IBusinessContext ctx, IQueryable<Activity> set)
    {
        var v = Resolve(db, ctx);
        if (v.None) return set.Where(x => false);
        var q = InTenant(set, v);
        var user = v.User;
        if (v.External) return q.Where(x => x.Employee.Account == user);
        if (v.All) return q;
        return q.Where(x => x.Employee.Account == user || x.Product.Owner.Account == user || x.Product.BackupOwner.Account == user || x.Product.Projects.Any(p => p.Owner.Account == user));
    }

    public static IQueryable<Activity> ProjectActivities(AppDatabase db, IBusinessContext ctx, IQueryable<Activity> set, Case project)
    {
        var v = Resolve(db, ctx);
        if (v.None || project == null || !CanView(db, ctx, project)) return set.Where(x => false);
        var id = project.Id;
        var q = InTenant(set, v).Where(x => x.Case.Id == id);
        var user = v.User;
        return v.External ? q.Where(x => x.Employee.Account == user) : q;
    }

    public static IQueryable<Activity> ProductActivities(AppDatabase db, IBusinessContext ctx, IQueryable<Activity> set, Product product)
    {
        var v = Resolve(db, ctx);
        if (v.None || product == null || !CanView(db, ctx, product)) return set.Where(x => false);
        var id = product.Id;
        var q = InTenant(set, v).Where(x => x.Product != null && x.Product.Id == id);
        var user = v.User;
        if (v.External) return q.Where(x => x.Employee.Account == user);
        if (v.All) return q;
        var team = db.ProductSet.Any(p => p.Id == id && (p.Owner.Account == user || p.Team.Any(t => t.Account == user)));
        return team ? q : q.Where(x => x.Employee.Account == user);
    }

    public static IQueryable<Activity> CompanyActivities(AppDatabase db, IBusinessContext ctx, IQueryable<Activity> set, Company company)
    {
        var v = Resolve(db, ctx);
        if (v.None || company == null || !CanView(db, ctx, company)) return set.Where(x => false);
        var cid = company.Id;
        var ids = Projects(db, ctx, db.CaseSet).Where(c => (c.Company != null && c.Company.Id == cid) || (c.Product != null && c.Product.Company.Id == cid)).Select(c => c.Id).ToList();
        var q = InTenant(set, v).Where(x => x.Case != null && ids.Contains(x.Case.Id));
        var user = v.User;
        return v.External ? q.Where(x => x.Employee.Account == user) : q;
    }

    public static IQueryable<Request> Requests(AppDatabase db, IBusinessContext ctx, IQueryable<Request> set)
    {
        var v = Resolve(db, ctx);
        if (v.None || v.External) return set.Where(x => false);
        var q = InTenant(set, v);
        if (v.All || Access.IsManager(db, ctx) || WorkItemInbox.IsDesk(db, ctx)) return q;
        var me = TenantContext.EmployeeOf(db, ctx);
        if (me == null) return set.Where(x => false);
        var mid = me.Id;

        return q.Where(x => (x.Owner != null && x.Owner.Id == mid) || (x.Assignee != null && x.Assignee.Id == mid) || x.Product == null
            || (x.Product.Owner != null && x.Product.Owner.Id == mid) || (x.Product.BackupOwner != null && x.Product.BackupOwner.Id == mid)
            || x.Product.Team.Any(t => t.Id == mid));
    }

    public static IQueryable<Activity> MyActivities(AppDatabase db, IBusinessContext ctx, IQueryable<Activity> set)
    {
        var v = Resolve(db, ctx);
        if (v.None) return set.Where(x => false);
        var user = v.User;
        return InMyTenants(db, v, set).Where(x => x.Employee.Account == user);
    }

    public static IQueryable<Activity> EmployeeActivities(AppDatabase db, IBusinessContext ctx, IQueryable<Activity> set, Employee employee) =>
        Activities(db, ctx, set).Where(x => x.Employee == employee);

    public static IQueryable<Invoice> Invoices(AppDatabase db, IBusinessContext ctx, IQueryable<Invoice> set)
    {
        var v = Resolve(db, ctx);
        if (v.None) return set.Where(x => false);
        var q = InTenant(set, v);
        var user = v.User;
        if (!v.External && v.All) return q;
        return q.Where(x => x.EmployeeGet != null && x.EmployeeGet.Account == user);
    }

    public static IQueryable<Employee> Employees(AppDatabase db, IBusinessContext ctx, IQueryable<Employee> set)
    {
        var v = Resolve(db, ctx);
        if (v.None) return set.Where(x => false);
        var user = v.User;
        if (v.External) return set.Where(x => x.Account == user);
        if (v.Legacy) return set;
        var t = v.Tenant;

        var customer = TenantRole.CUSTOMER;
        var people = set.Where(x => (x.Account == null && x.CurrentTenant == t)
            || db.TenantMembershipSet.Any(m => m.Tenant == t && m.Active && m.User == x.Account && m.Role != customer));

        if (HidesPlatformAdmins(db, ctx))
        {
            var admins = PlatformAdminIds();
            if (admins.Count > 0) people = people.Where(x => x.Account == null || !admins.Contains(x.Account.Id));
        }
        return people;
    }

    public static bool HidesPlatformAdmins(AppDatabase db, IBusinessContext ctx) =>
        TenantModules.SimpleOnCurrent(db, ctx) && !TenancyUi.IsDeveloperAdmin(ctx);

    public static List<Guid> PlatformAdminIds()
    {
        try
        {
            return App.Security.Users.ToList()
                .Where(u => u.HasClaim(App.Security.Claims.Developer) && u.HasClaim(App.Security.Claims.Admin))
                .Select(u => u.Id).ToList();
        }
        catch (Exception) { return new List<Guid>(); }
    }

    public static bool OwnsPerson(Tenant tenant, Employee person, ISet<Guid> members)
    {
        if (tenant == null || person == null) return false;
        if (person.Account != null) return members != null && members.Contains(person.Account.Id);
        return person.CurrentTenant != null && person.CurrentTenant.Id == tenant.Id;
    }

    public static HashSet<Guid> MemberAccounts(AppDatabase db, Tenant tenant, bool inactiveToo = false)
    {
        if (tenant == null) return new HashSet<Guid>();
        var tid = tenant.Id;
        var customer = TenantRole.CUSTOMER;
        return new HashSet<Guid>(db.TenantMembershipSet.Where(m => m.Tenant.Id == tid && m.User != null && (inactiveToo || m.Active) && m.Role != customer).ToList().Select(m => m.User.Id));
    }

    public static List<Employee> PeopleOf(AppDatabase db, Tenant tenant, IEnumerable<Employee> people, bool inactiveMembersToo = false)
    {
        if (tenant == null) return new List<Employee>();
        var members = MemberAccounts(db, tenant, inactiveMembersToo);
        return people.Where(e => OwnsPerson(tenant, e, members)).ToList();
    }

    public static IQueryable<Employee> ActiveEmployees(AppDatabase db, IBusinessContext ctx, IQueryable<Employee> set) =>
        Employees(db, ctx, set).Where(x => x.Status == EmployeeStatus.ACTIVE);

    public static IQueryable<Vacation> Vacations(AppDatabase db, IBusinessContext ctx, IQueryable<Vacation> set)
    {
        var v = Resolve(db, ctx);
        if (v.None) return set.Where(x => false);
        var user = v.User;
        if (v.Legacy) return set;
        if (v.External || !v.All) return set.Where(x => x.Employee.Account == user);
        var t = v.Tenant;
        var customer = TenantRole.CUSTOMER;
        var vacations = set.Where(x => (x.Employee.Account == null && x.Employee.CurrentTenant == t)
            || db.TenantMembershipSet.Any(m => m.Tenant == t && m.Active && m.User == x.Employee.Account && m.Role != customer));

        if (HidesPlatformAdmins(db, ctx))
        {
            var admins = PlatformAdminIds();
            if (admins.Count > 0) vacations = vacations.Where(x => x.Employee.Account == null || !admins.Contains(x.Employee.Account.Id));
        }
        return vacations;
    }

    public static IQueryable<Tenant> ManagedTenants(AppDatabase db, IBusinessContext ctx, IQueryable<Tenant> set)
    {
        if (ctx?.User == null || TenantContext.IsTechnical(ctx) || Access.IsCustomer(db, ctx)) return set.Where(x => false);
        var user = ctx.User;

        if (user.HasClaim(App.Security.Claims.Developer)) return set;
        if (!user.HasClaim(App.Security.Claims.Manager) && !user.HasClaim(App.Security.Claims.Owner) && !user.HasClaim(App.Security.Claims.Admin))
            return set.Where(x => false);
        return set.Where(t => db.TenantMembershipSet.Any(m => m.Tenant == t && m.Active && m.User == user && (m.Role == TenantRole.OWNER || m.Role == TenantRole.ADMIN)));
    }

    public static IQueryable<TenantMembership> Memberships(AppDatabase db, IBusinessContext ctx, IQueryable<TenantMembership> set)
    {
        var managed = ManagedTenants(db, ctx, db.TenantSet).Select(t => t.Id).ToList();
        return set.Where(m => managed.Contains(m.Tenant.Id));
    }

    public static IQueryable<TenantIntegration> Integrations(AppDatabase db, IBusinessContext ctx, IQueryable<TenantIntegration> set)
    {
        var managed = ManagedTenants(db, ctx, db.TenantSet).Select(t => t.Id).ToList();
        return set.Where(m => managed.Contains(m.Tenant.Id));
    }

    public static IQueryable<ApiToken> Tokens(AppDatabase db, IBusinessContext ctx, IQueryable<ApiToken> set)
    {
        var managed = ManagedTenants(db, ctx, db.TenantSet).Select(t => t.Id).ToList();
        return set.Where(m => managed.Contains(m.Tenant.Id));
    }

    public static IQueryable<NumberSeries> Series(AppDatabase db, IBusinessContext ctx, IQueryable<NumberSeries> set)
    {
        var managed = ManagedTenants(db, ctx, db.TenantSet).Select(t => t.Id).ToList();
        return set.Where(m => managed.Contains(m.Tenant.Id));
    }

    public static bool CanManage(AppDatabase db, IBusinessContext ctx, Tenant tenant)
    {
        if (tenant == null) return false;
        var id = tenant.Id;
        return ManagedTenants(db, ctx, db.TenantSet).Any(t => t.Id == id);
    }

    public static bool CanView(AppDatabase db, IBusinessContext ctx, ITenantOwned record)
    {
        if (record == null) return false;
        var id = record.Id;
        switch (record)
        {
            case Company _: return Companies(db, ctx, db.CompanySet).Any(x => x.Id == id) || Providers(db, ctx, db.CompanySet).Any(x => x.Id == id);
            case Product _: return Applications(db, ctx, db.ProductSet).Any(x => x.Id == id);
            case Case p: return Projects(db, ctx, db.CaseSet).Any(x => x.Id == id) || CompanyProjects(db, ctx, db.CaseSet, p.Company).Any(x => x.Id == id);
            case Invoice _: return Invoices(db, ctx, db.InvoiceSet).Any(x => x.Id == id);
            case Activity _: return Activities(db, ctx, db.ActivitySet).Any(x => x.Id == id);

            case Meeting _: return Meetings(db, ctx, db.MeetingSet).Any(x => x.Id == id);
            case Milestone x: return x.Case != null ? CanView(db, ctx, x.Case) : InCurrentTenant(db, ctx, x);
            case Risk x: return x.Case != null ? CanView(db, ctx, x.Case) : InCurrentTenant(db, ctx, x);
            case ActionWeek x: return x.Case != null ? CanView(db, ctx, x.Case) : InCurrentTenant(db, ctx, x);

            case Proposal x: return x.Case != null ? CanView(db, ctx, x.Case)
                : InCurrentTenant(db, ctx, x) && (x.Meeting == null || CanView(db, ctx, x.Meeting)) && MeetingProposals.CanCreateProjects(db, ctx);
            case PlanUpdate x: return x.Case != null ? CanView(db, ctx, x.Case) : InCurrentTenant(db, ctx, x);
            case Request _: return Requests(db, ctx, db.RequestSet).Any(x => x.Id == id);

            case CaseDocument x when MeetingScript.IsScriptKind(x.Kind) && x.Meeting != null: return MeetingScript.CanSee(db, ctx, x.Meeting);

            case CaseDocument x: return x.Case != null ? CanView(db, ctx, x.Case) : x.Meeting != null ? CanView(db, ctx, x.Meeting) : InCurrentTenant(db, ctx, x) && Access.IsManager(db, ctx);
            case CaseEvent x: return x.Case != null ? CanView(db, ctx, x.Case) : InCurrentTenant(db, ctx, x);

            case ProductApproval x: return x.Case != null ? CanView(db, ctx, x.Case) : InCurrentTenant(db, ctx, x);
            case WorkItemShift x: return x.WorkItem?.Case != null ? CanView(db, ctx, x.WorkItem.Case) : InCurrentTenant(db, ctx, x);

            default: return InCurrentTenant(db, ctx, record);
        }
    }

    public static bool InCurrentTenant(AppDatabase db, IBusinessContext ctx, ITenantOwned record)
    {
        if (record == null) return false;
        if (TenantContext.IsTechnical(ctx) && TenantContext.PayloadOf(ctx) == null) return true;
        var current = TenantContext.Current(db, ctx);
        if (current == null || record.Tenant == null) return false;

        if (Access.IsCustomer(db, ctx)) return false;
        return current.Id == record.Tenant.Id;
    }

    public static bool CanOpen(AppDatabase db, IBusinessContext ctx, ITenantOwned record)
    {
        if (CanView(db, ctx, record)) return true;
        if (Access.IsCustomer(db, ctx)) return false;
        if (record?.Tenant == null || ctx?.User == null || TenantContext.IsTechnical(ctx) || !TenantContext.IsMember(db, ctx.User, record.Tenant)) return false;
        var user = ctx.User;
        var id = record.Id;
        var mine = record switch
        {
            Case _ => db.CaseSet.Any(x => x.Id == id && (x.Owner.Account == user || x.Deputy.Account == user || x.Product.Owner.Account == user || x.Product.BackupOwner.Account == user ||
                x.Team.Any(t => t.Account == user) || x.Product.Team.Any(t => t.Account == user))),
            Activity _ => db.ActivitySet.Any(x => x.Id == id && x.Employee.Account == user),
            _ => false,
        };
        if (!mine) return false;
        TenantContext.OpenIn(db, ctx, record.Tenant);
        return CanView(db, ctx, record);
    }

    public static bool CanViewContact(AppDatabase db, IBusinessContext ctx, Contact contact)
    {
        if (contact == null) return false;
        var id = contact.Id;
        return Contacts(db, ctx, db.ContactSet).Any(x => x.Id == id);
    }

    public static bool CanViewMail(AppDatabase db, IBusinessContext ctx, MailCommunication mail)
    {
        if (mail == null) return false;
        var id = mail.Id;
        return MailCommunications(db, ctx, db.MailCommunicationSet).Any(x => x.Id == id);
    }

    public static bool CanViewVacation(AppDatabase db, IBusinessContext ctx, Vacation vacation)
    {
        if (vacation == null || ctx?.User == null) return false;
        var id = vacation.Id;
        return Vacations(db, ctx, db.VacationSet).Any(x => x.Id == id);
    }

    public static bool IsCurrentTenant(AppDatabase db, IBusinessContext ctx, Tenant tenant)
    {
        if (Access.IsCustomer(db, ctx) || tenant == null) return false;
        if (TenantContext.IsTechnical(ctx) && TenantContext.PayloadOf(ctx) == null) return true;
        var current = TenantContext.Current(db, ctx);
        return current != null && current.Id == tenant.Id;
    }

    public static bool CanViewEmployee(AppDatabase db, IBusinessContext ctx, Employee employee)
    {
        if (employee == null || ctx?.User == null || Access.IsCustomer(db, ctx)) return false;
        if (employee.Account == ctx.User) return true;
        if (!Access.IsManager(db, ctx)) return false;
        var id = employee.Id;
        return Employees(db, ctx, db.EmployeeSet).Any(x => x.Id == id);
    }
}
