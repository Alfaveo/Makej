namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public static class Approval
{

    public static Company CompanyOf(Case project) => project?.Product?.Company ?? project?.Company;

    public static ApprovalMode ModeOf(Product application, Company company)
    {
        var own = application?.ApprovalMode;
        if (own != null && own.Id != ApprovalMode.INHERIT.Id) return own;
        var inherited = company?.ApprovalMode;
        return inherited == null || inherited.Id == ApprovalMode.INHERIT.Id ? ApprovalMode.CUSTOMER : inherited;
    }

    public static ApprovalMode ModeOf(Case project)
    {
        var a = project?.FinancialApproval;
        if (a != null && a.Id == FinancialApproval.INTERNAL.Id) return ApprovalMode.INTERNAL;
        if (a != null && a.Id == FinancialApproval.CUSTOMER.Id) return ApprovalMode.CUSTOMER;
        return ModeOf(project?.Product, CompanyOf(project));
    }

    public static bool NotNeeded(Case project) => project?.FinancialApproval != null && project.FinancialApproval.Id == FinancialApproval.NONE.Id;

    public static bool IsInternal(ApprovalMode mode) => mode != null && mode.Id == ApprovalMode.INTERNAL.Id;

    public static Contact ApproverOf(Product application, Company company) => application?.Approver ?? company?.Approver;

    public static Contact ApproverOf(Case project) => ApproverOf(project?.Product, CompanyOf(project));

    public static Employee ApproverEmployee(AppDatabase db, Case project)
    {
        var email = ApproverOf(project)?.Email;
        return string.IsNullOrWhiteSpace(email) ? null : CloseveoCases.EmployeeByEmail(db, project.Tenant, email);
    }

    public static bool ShowsContact(Case project) => project != null && !NotNeeded(project);

    public static bool ContactEditable(AppDatabase db, IBusinessContext ctx, Case project) =>
        project != null && (project.Status == CaseStatus.NEW || project.Status == CaseStatus.SENT) && DbHelper.CanEditProject(db, ctx, project);

    public static bool InternalApproval(Case project) => project != null && !NotNeeded(project) && IsInternal(ModeOf(project));

    public static bool IsOwnContact(AppDatabase db, Case project, Contact contact)
    {
        var company = contact?.Company;
        if (project == null || company == null || !company.ServiceProvider) return false;
        var tenant = Scope.TenantOf(db, project);
        var companyTenant = Scope.TenantOf(db, company);
        return tenant != null && companyTenant != null && tenant.Id == companyTenant.Id;
    }

    static IQueryable<Company> OwnCompanies(AppDatabase db, Case project)
    {
        return Scope.TenantCompanies(db, Scope.TenantOf(db, project), db.CompanySet).Where(c => c.ServiceProvider);
    }

    public static Contact InternalApproverOf(AppDatabase db, Case project)
    {
        var approver = ApproverOf(project);
        if (IsOwnContact(db, project, approver)) return approver;
        var own = OwnCompanies(db, project).Where(c => c.Approver != null).OrderBy(c => c.Name).ToList();
        return own.Select(c => c.Approver).FirstOrDefault(a => IsOwnContact(db, project, a));
    }

    public static void EnsureInternalContact(AppDatabase db, Case project)
    {
        if (!InternalApproval(project) || IsOwnContact(db, project, project.ApprovalContact)) return;
        var approver = InternalApproverOf(db, project);
        if (approver != null) project.ApprovalContact = approver;
    }

    public static IQueryable<Contact> ContactOptions(AppDatabase db, IBusinessContext ctx, Case project)
    {
        var all = Scope.Contacts(db, ctx, db.ContactSet);
        var companyId = project?.Company?.Id;
        var currentId = project?.ApprovalContact?.Id;
        var test = ContactRole.TEST;
        if (InternalApproval(project))
        {
            var ownIds = OwnCompanies(db, project).Select(c => c.Id).ToList();
            return all.Where(x => (x.Company != null && ownIds.Contains(x.Company.Id) && x.ContactRole != test)
                || (currentId != null && x.Id == currentId));
        }
        return all.Where(x => (companyId != null && x.Company != null && x.Company.Id == companyId && x.ContactRole != test)
            || (currentId != null && x.Id == currentId));
    }

    public static Contact DefaultContact(AppDatabase db, Case project)
    {
        if (InternalApproval(project)) return InternalApproverOf(db, project);
        var company = project?.Company;
        if (company == null) return null;
        var companyId = company.Id;
        var approver = ApproverOf(project);
        if (approver?.Company != null && approver.Company.Id == companyId && approver.ContactRole != ContactRole.TEST) return approver;
        var product = ContactRole.PRODUCT;
        return db.ContactSet.Where(x => x.Company != null && x.Company.Id == companyId && x.ContactRole == product).OrderBy(x => x.Name).FirstOrDefault();
    }

    public static Contact ContactOrDefault(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null) return null;
        if (project.ApprovalContact != null) return project.ApprovalContact;
        var d = DefaultContact(db, project);
        return d != null && Scope.CanViewContact(db, ctx, d) ? d : null;
    }

    public static void PrefillContact(AppDatabase db, Case project)
    {
        if (project == null || NotNeeded(project) || !TenantModules.On(db, project, TenantModule.Billing)) return;
        EnsureInternalContact(db, project);
        if (project.ApprovalContact == null) project.ApprovalContact = DefaultContact(db, project);
    }

    public static bool HasContact(Case project) => !string.IsNullOrWhiteSpace(project?.ApprovalContact?.Email);

    public static Employee ContactEmployee(AppDatabase db, Case project)
    {
        var email = (project?.ApprovalContact?.Email ?? "").Trim();
        if (email == "") return null;
        var people = Scope.PeopleOf(db, Scope.TenantOf(db, project), db.EmployeeSet.Where(e => e.Account != null).ToList());
        return people.Where(e => e.Account != null && (SameAddress(e.Account.Email, email) || SameAddress(e.Account.Login, email)))
            .OrderBy(e => e.Status == EmployeeStatus.ACTIVE ? 0 : 1).FirstOrDefault();
    }

    public static bool IsApprover(IBusinessContext ctx, Case project)
    {
        var email = (project?.ApprovalContact?.Email ?? "").Trim();
        var user = ctx?.User;
        return email != "" && user != null && (SameAddress(user.Email, email) || SameAddress(user.Login, email));
    }

    static bool SameAddress(string a, string b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

    public static Contact DefaultTester(Case project) =>
        project != null && WorkItemInbox.IsInternal(project) && !CustomerComms.IsProductRequest(project) ? ApproverOf(project) : null;

    public static string WhyNotSend(Case project)
    {
        if (project == null) return App.Translations.SendBlockedNoProject;
        if (NotNeeded(project))
            return "The project needs no approval (Approval: None) - start it, or change the setting.";
        if (Billing.HasErpOrder(project))
            return "The project is ordered in the ERP already.";

        var billing = Billing.WhyNotSend(project);
        if (billing != null) return billing;

        if (IsInternal(ModeOf(project))) return null;
        if (!FlowErpApiClient.IsEnabledFor(project.Tenant))
            return App.Translations.SendBlockedNoFlowErp;
        return null;
    }

    public static bool CanSend(Case project) => WhyNotSend(project) == null;

    public static string WhyNotSendNote(Case project)
    {
        if (project == null || (project.Status != CaseStatus.NEW && project.Status != CaseStatus.SENT)) return "";
        var why = WhyNotSend(project);
        return why == null ? "" : string.Format(App.Translations.SendBlockedTitle, why);
    }

    public static string WhyNotDecideInMakej(Case project)
    {
        if (project == null) return "No project.";
        if (Billing.IsInternal(project) || Billing.IsOwnWork(project) || Billing.IsWithinSla(project) || IsInternal(ModeOf(project)) || NotNeeded(project)) return null;
        if (!string.IsNullOrWhiteSpace(project.FlowERPOrderID) || Guid.TryParse(project.ErpLineId, out _)) return null;
        return "The customer approves this estimate in FlowERP: Send Approval Again creates or resends the offer.";
    }

    public static bool CanDecideInMakej(Case project) => WhyNotDecideInMakej(project) == null;

    public static bool CanStartBeforeApproval(AppDatabase db, IBusinessContext ctx, Case project) =>
        project != null && !string.IsNullOrWhiteSpace(project.FlowERPOfferID)
        && Access.IsManager(db, ctx) && Access.Can(ctx, db, Permission.OrderConfirm);

    public static void OnStartFromSent(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null || CanDecideInMakej(project)) return;
        var who = ctx?.User?.Name ?? "Makej";

        CustomerComms.AddInternalNote(db, project, TenantContext.EmployeeOf(db, ctx), who,
            $"<p>Started before the customer's approval: {System.Net.WebUtility.HtmlEncode(who)} started the work before the customer confirmed the offer in FlowERP (offer {project.FlowERPOfferID}).</p>");
        App.Log.Warning($"[Approval] {project.Name}: started by {who} before the customer's approval (offer {project.FlowERPOfferID}).");
    }

    public static void Send(AppDatabase db, Case project, bool again)
    {
        var why = WhyNotSend(project);
        if (why != null) throw new BusinessException(why);

        Billing.Sync(db, project);
        if (IsInternal(ModeOf(project)))
        {
            if (!HasContact(project))
                throw new BusinessException(project.ApprovalContact == null
                    ? "Fill in the approval contact."
                    : $"The approval contact {project.ApprovalContact.Name} has no e-mail.");

            if (!IsOwnContact(db, project, project.ApprovalContact))
                throw new BusinessException("The approval contact of an internal approval must be one of our people.");
            App.Log.Debug($"Project {project.Name} of {project.Product?.Name}: internal approval by {project.ApprovalContact.Email}{(again ? " (again)" : "")}.");
            Utils.SendProjectApproval(db, project);
            var approver = ContactEmployee(db, project);
            if (approver != null) WorkItemInbox.Raise(db, ManagementApproval.Spec(project, approver));
            Sent(db, project, again, "INTERNAL");
            return;
        }
        if (again && FlowErpDispatcher.ResendOffer(db, project))
        {
            Sent(db, project, again, "FLOWERP");
            return;
        }

        FlowErpDispatcher.SendOffer(project);
        Sent(db, project, again, "FLOWERP");
        App.Log.Debug($"Project {project.Name} of {project.Product?.Name}: offer created in FlowERP{(again ? " (sent again without an offer)" : "")}.");
    }

    private static void Sent(AppDatabase db, Case project, bool again, string how) =>
        CaseEvents.Record(db, project, CaseEventKind.APPROVAL_SENT, "", how, again ? "again" : "", "HUMAN");

    public static string Describe(Product application, Company company)
    {
        var mode = ModeOf(application, company);
        var inherited = application != null && (application.ApprovalMode == null || application.ApprovalMode.Id == ApprovalMode.INHERIT.Id);
        var from = inherited ? " (as the company)" : "";
        if (!IsInternal(mode))
            return $"Estimates go for approval to the customer as an offer in FlowERP{from}.";
        var approver = ApproverOf(application, company);
        if (approver == null)
            return $"Internal approval{from}, but no approver is set - estimates cannot be sent for approval.";
        var whose = application != null && application.Approver == null ? " (the company's approver)" : "";
        return $"Internal approval in Makej{from}: the approval mail goes to {approver.Name} <{approver.Email}>{whose}.";
    }
}
