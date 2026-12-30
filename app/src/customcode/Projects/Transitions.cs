namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;
using System.Runtime.CompilerServices;

public static class SystemState
{

    private static readonly ConditionalWeakTable<object, object> marked = new ConditionalWeakTable<object, object>();
    private static readonly object Mark_ = new object();

    public static bool Has(object entity) => entity != null && marked.TryGetValue(entity, out _);

    public static T Mark<T>(T entity) where T : class
    {
        if (entity != null) marked.AddOrUpdate(entity, Mark_);
        return entity;
    }
}

public static class StateChange
{

    public static bool ByPerson(object entity, IBusinessContext ctx) =>
        entity != null && !StateImport.Has(entity) && !SystemState.Has(entity) && ctx?.User != null && !TenantContext.IsTechnical(ctx);
}

public static class CaseTransitions
{

    public static bool LeadsManaged(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && CaseProcesses.ProjectManagement(c) && Access.LeadsProject(db, ctx, c);

    public static bool CanStart(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && (Access.Can(ctx, db, Permission.EstimateApprove)
            || (MyDayFocus.Full(db, ctx) && (Access.IsManager(db, ctx) || (c.Owner != null && c.Owner.Account == ctx.User))));

    public static bool ShowsStart(AppDatabase db, IBusinessContext ctx, Case c) =>
        CanStart(db, ctx, c) && (!MyDayFocus.Full(db, ctx) || Approval.NotNeeded(c));

    public static bool CanSend(AppDatabase db, IBusinessContext ctx, Case c) =>
        !Access.IsCustomer(db, ctx) && (!MyDayFocus.Full(db, ctx) || (c != null && !Approval.NotNeeded(c)));

    public static bool CanReject(AppDatabase db, IBusinessContext ctx, Case c) => false;

    public static bool CanApprove(AppDatabase db, IBusinessContext ctx, Case c) => Access.Can(ctx, db, Permission.EstimateApprove);

    public static bool CanTest(AppDatabase db, IBusinessContext ctx, Case c) =>
        !Access.IsCustomer(db, ctx) && Access.CanChangeProjectState(db, ctx, c, true) && !MyDayFocus.Full(db, ctx);

    public static bool MayClose(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && (Access.Can(ctx, db, Permission.ProjectClose) || (c.Owner != null && c.Owner.Account == ctx.User)
            || (c.Team != null && c.Team.Any(t => t != null && t.Account == ctx.User)));

    public static bool ShowsClose(AppDatabase db, IBusinessContext ctx, Case c) =>
        Access.WorkflowButton(db, ctx, c, MayClose(db, ctx, c));

    public static bool MayCloseOld(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && (Access.Can(ctx, db, Permission.ProjectClose) || (c.Owner != null && c.Owner.Account == ctx.User));
}

public static class CaseDocumentTransitions
{
    public static bool CanFinalize(AppDatabase db, IBusinessContext ctx, CaseDocument d) =>
        d != null && d.SentAt == null && CaseDocuments.CanChangeState(db, ctx, d);
}

public static class EmployeeTransitions
{
    public static bool CanChange(AppDatabase db, IBusinessContext ctx) => Access.IsManager(db, ctx);
}

public static class ActivityTransitions
{
    public static bool CanClose(AppDatabase db, IBusinessContext ctx, Activity a) => false;

    public static bool CanReopen(AppDatabase db, IBusinessContext ctx) => Access.IsManager(db, ctx);
}

public static class InvoiceTransitions
{
    public static bool Own(IBusinessContext ctx, Invoice i) =>
        i?.EmployeeGet != null && ctx?.User != null && i.EmployeeGet.Account == ctx.User;

    public static bool CanIssue(AppDatabase db, IBusinessContext ctx, Invoice i) =>
        i != null && Scope.CanView(db, ctx, i) && Access.CanWrite(db, ctx) && (Access.IsManager(db, ctx) || Own(ctx, i));

    public static bool CanChange(AppDatabase db, IBusinessContext ctx, Invoice i) =>
        i != null && Scope.CanView(db, ctx, i) && Access.CanWrite(db, ctx) && Access.IsManager(db, ctx);
}

public static class InvoiceRules
{

    public static bool SeesInvoiceOf(AppDatabase db, IBusinessContext ctx, Activity a) =>
        a != null && (Access.SeesAll(db, ctx) || (a.Employee != null && ctx?.User != null && a.Employee.Account == ctx.User));
}
