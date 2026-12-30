namespace AppNow.Platform.Packages.Makej.ai;

public class DbHelper
{
    public static IQueryable<Employee> GetActiveUsers(AppDatabase db, IBusinessContext ctx) => Scope.ActiveEmployees(db, ctx, db.EmployeeSet);

    public static bool CanEditApplications(AppDatabase db, IBusinessContext ctx, Product application)
    {
        if (application == null || !Access.CanWrite(db, ctx) || Access.IsExternal(db, ctx) || !Scope.CanView(db, ctx, application)) return false;
        if (Access.IsManager(db, ctx)) return true;
        var user = ctx.User;
        return application.Company.CompanyStatus == CompanyStatus.ACTIVE && application.AppStatus != AppStatus.CLOSED &&
            ((application.Owner != null && application.Owner.Account == user) || (application.BackupOwner != null && application.BackupOwner.Account == user) || application.Team.Any(t => t.Account == user));
    }

    public static bool CanEditProject(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null || !Access.CanWrite(db, ctx) || Access.IsExternal(db, ctx) || !Scope.CanView(db, ctx, project)) return false;
        if (Access.IsManager(db, ctx)) return true;
        var user = ctx.User;
        return project.Company.CompanyStatus == CompanyStatus.ACTIVE && project.Product.AppStatus == AppStatus.ACTIVE &&
            (project.Status == CaseStatus.NEW || project.Status == CaseStatus.SENT

             || (CaseProcesses.ProjectManagement(project) && project.Status == CaseStatus.OPEN && Access.Can(ctx, db, Permission.PlanWrite))) &&
            ((project.Product.Owner != null && project.Product.Owner.Account == user) || (project.Product.BackupOwner != null && project.Product.BackupOwner.Account == user) ||
             project.Product.Team.Any(t => t.Account == user) || (project.Owner != null && project.Owner.Account == user));
    }

    public static bool CanEditActivity(AppDatabase db, IBusinessContext ctx, Activity activity)
    {
        if (activity == null || !Access.CanWrite(db, ctx) || !Scope.CanView(db, ctx, activity)) return false;
        if (Access.IsManager(db, ctx)) return true;

        if (MyDayFocus.Full(db, ctx))
            return activity.Employee != null && activity.Employee.Account == ctx.User && MonthClose.MayChange(db, activity);

        return activity.ActivityStatus != ActivityStatus.CLOSE && !activity.EmployeeInvoiced && activity.Employee != null && activity.Employee.Account == ctx.User &&
            activity.Case != null && activity.Case.Status == CaseStatus.OPEN && activity.Product != null && activity.Product.AppStatus == AppStatus.ACTIVE &&
            activity.Company != null && activity.Company.CompanyStatus == CompanyStatus.ACTIVE;
    }

    public static bool CanAddApplications(AppDatabase db, IBusinessContext ctx, Company company) =>
        Access.CanWrite(db, ctx) && Access.IsManager(db, ctx);

    public static bool CanAddProject(AppDatabase db, IBusinessContext ctx, Product application)
    {
        if (application == null || !Access.CanWrite(db, ctx) || Access.IsExternal(db, ctx) || !Scope.CanView(db, ctx, application)) return false;
        if (Access.IsManager(db, ctx)) return true;
        if (application.Company.CompanyStatus != CompanyStatus.ACTIVE || application.AppStatus != AppStatus.ACTIVE) return false;

        if (!TenantModules.SimpleOnCurrent(db, ctx)) return true;
        var user = ctx.User;
        return ((application.Owner != null && application.Owner.Account == user) || (application.BackupOwner != null && application.BackupOwner.Account == user) || application.Team.Any(t => t.Account == user));
    }

    public static bool CanAddActivity(AppDatabase db, IBusinessContext ctx, Case project) => ActivityRules.WhyNotAdd(db, ctx, project) == null;

    public const decimal MaxHoursUnapprovedProject = CaseProcesses.DefaultHoursBeforeApproval;
    public const decimal EstimateOverrunTolerance = 1m + CaseProcesses.DefaultTolerancePercent / 100m;

    public static bool IsWithinHoursLimit(Case project) => Limits.WithinHours(project);
}
