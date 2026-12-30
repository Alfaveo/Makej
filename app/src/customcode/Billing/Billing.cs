namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class Billing
{
    public static bool Is(Case project, ProjectBilling kind) =>
        project?.ProjectBilling != null && kind != null && project.ProjectBilling.Id == kind.Id;

    public static bool IsBillable(Case project) => Is(project, ProjectBilling.ERP_ORDER) || Is(project, ProjectBilling.ESTIMATE);

    public static bool IsWithinSla(Case project) => Is(project, ProjectBilling.SLA) || Is(project, ProjectBilling.FLAT_RATE);
    public static bool IsInternal(Case project) => Is(project, ProjectBilling.INTERNAL_COST);

    public static bool HasErpOrder(Case project) =>
        project != null && (!string.IsNullOrWhiteSpace(project.FlowERPOrderID) || Guid.TryParse((project.ErpLineId ?? "").Trim(), out _));

    public static string LegacyCode(Case project) => ProjectSettings.ToLegacy(project?.ProjectBilling).Code;

    public static bool HasFlatRate(Product application) =>
        application != null && application.FlatRate && (!application.FlatRateValidTo.HasValue || application.FlatRateValidTo.Value.Date >= DateTime.Today);

    public static bool IsOwnApplication(Product application) => application?.Company != null && application.Company.ServiceProvider;

    public static bool IsOwnWork(Case p) => p != null && IsOwnWork(p.Product, p.Company);

    public static bool IsOwnWork(Product application, Company company) =>
        IsOwnApplication(application) || (company != null && company.ServiceProvider);

    public static IEnumerable<ProjectBilling> Choices(Product application, Company company, ProjectBilling current) =>
        ProjectBilling.AllEntries.Where(x => (current != null && current.Id == x.Id)
            || (IsOwnWork(application, company) ? x.Id == ProjectBilling.INTERNAL_COST.Id
                : x.Id != ProjectBilling.INTERNAL_COST.Id
                  && (x.Id != ProjectBilling.SLA.Id || Sla.LevelOf(application) != SlaLevel.NONE)
                  && (x.Id != ProjectBilling.FLAT_RATE.Id || HasFlatRate(application))));

    public static BillingType Resolve(Product application, RequestKind kind)
    {
        if (IsOwnApplication(application)) return BillingType.INTERNAL;
        var support = kind != null && kind.Id != RequestKind.CHANGE.Id;
        if (support && Sla.LevelOf(application) != SlaLevel.NONE) return BillingType.NONBILLABLE;
        return BillingType.BILLABLE;
    }

    public static bool IsMadeByHand(Case project) =>
        project != null && (string.IsNullOrWhiteSpace(project.RequestSource) || project.RequestSource == Intake.SourceManual)
        && string.IsNullOrWhiteSpace(project.FlowERPOrderID) && string.IsNullOrWhiteSpace(project.ErpLineId)
        && string.IsNullOrWhiteSpace(project.ExternalRef);

    public static void OnCreated(AppDatabase db, Case project) => ProjectSettings.OnCreated(db, project);

    public static bool CanChange(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null) return false;
        var isNew = project.Status == CaseStatus.NEW;
        if ((isNew || project.Status == CaseStatus.SENT) && Access.IsManager(db, ctx) && Access.Can(ctx, db, Permission.PricesView))
            return true;
        if (!isNew || !Access.CanWrite(db, ctx) || Access.IsExternal(db, ctx)) return false;
        var user = ctx.User;
        var app = project.Product;
        return (project.Owner != null && project.Owner.Account == user)
            || (app != null && ((app.Owner != null && app.Owner.Account == user) || (app.BackupOwner != null && app.BackupOwner.Account == user)));
    }

    public static void Sync(AppDatabase db, Case project)
    {
        if (project?.Product == null) return;
        if (Is(project, ProjectBilling.SLA) && (project.SlaLevel == null || project.SlaLevel == SlaLevel.NONE))
            project.SlaLevel = Sla.LevelOf(project.Product);
    }

    public static string WhyNotSend(Case project)
    {
        if (project == null) return App.Translations.SendBlockedNoProject;

        if (IsInternal(project) || IsOwnWork(project))
        {
            if (Approval.IsInternal(Approval.ModeOf(project))) return null;

            return IsOwnWork(project) ? App.Translations.SendBlockedInternalOwn : App.Translations.SendBlockedInternalCustomer;
        }
        if (Is(project, ProjectBilling.SLA) && Sla.LevelOf(project.Product) == SlaLevel.NONE)
            return string.Format(App.Translations.SendBlockedNoSla, project.Product?.Name);
        if (Is(project, ProjectBilling.FLAT_RATE) && !HasFlatRate(project.Product))
            return $"Billing is the flat rate, but {project.Product?.Name} has no valid flat rate - change the billing.";
        return null;
    }

    public static string Describe(AppDatabase db, Case project)
    {
        if (project == null) return "";
        if (IsInternal(project) || IsOwnWork(project))
            return "Internal work: no offer and no invoice to the customer - only the developers' cost.";
        if (Is(project, ProjectBilling.FLAT_RATE))
            return HasFlatRate(project.Product)
                ? "Flat rate: FlowERP invoices the application's flat rate, Makej sends the hours worked."
                : "Flat rate, but the application has no valid flat rate - change the billing.";
        if (IsWithinSla(project))
        {
            var level = Sla.LevelOf(project.Product);
            if (level == SlaLevel.NONE)
                return "SLA, but the product has no active SLA - the work is billable: switch Billing to By estimate.";
            return $"Within SLA {level.Name}: FlowERP invoices the contract, Makej sends the hours worked (an offer only with a 100 % discount).";
        }
        if (Guid.TryParse(project.ErpLineId, out _))
            return "From ERP order: ordered in FlowERP (the order line is the price); FlowERP invoices the ordered quantity when the project is resolved.";
        if (Is(project, ProjectBilling.ERP_ORDER))
            return "From ERP order: sold in the CRM; without a FlowERP order invoice it in FlowERP when the project is resolved.";
        return $"By estimate: the estimate goes to FlowERP as an offer, FlowERP prices it; once approved, FlowERP invoices the approved estimate ({project.EstimatedHours:0.##} h) when the project is resolved.";
    }

    public static string DescribeNew(AppDatabase db, Product application)
    {

        if (application == null) return "";
        var kind = Resolve(application, RequestKind.CHANGE);
        if (kind.Id == BillingType.INTERNAL.Id)
            return "Internal work (our own product): no offer and no invoice - only the developers' cost.";
        return "Billable: estimate the work and send it for approval - FlowERP prices it and invoices the approved estimate.";
    }
}
