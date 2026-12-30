namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public static class CaseRules
{

    public static bool IsNew(AppDatabase db, Case c)
    {
        if (c == null) return false;
        var id = c.Id;
        return !db.CaseSet.Any(x => x.Id == id);
    }

    public static bool CanCreate(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && c.Product != null && DbHelper.CanAddProject(db, ctx, c.Product)
        && (c.Company == null || (c.Product.Company != null && c.Product.Company.Id == c.Company.Id));

    public static bool MayCreate(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && (c.Product == null ? Access.CanWrite(db, ctx) && !Access.IsExternal(db, ctx) : DbHelper.CanAddProject(db, ctx, c.Product));

    public static bool MaySaveSummary(AppDatabase db, IBusinessContext ctx, Case c)
    {
        if (c == null || TenantContext.IsTechnical(ctx)) return true;
        var id = c.Id;
        var stored = db.CaseSet.Where(x => x.Id == id).Select(x => new { x.Summary }).FirstOrDefault();
        if (stored == null || SameRichText(stored.Summary, c.Summary)) return true;
        return CanSetSummary(db, ctx, c);
    }

    public static bool SameRichText(string a, string b) => RichTextKey(a) == RichTextKey(b);

    static string RichTextKey(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var links = System.Text.RegularExpressions.Regex.Matches(html, @"(?:href|src)\s*=\s*[""']([^""']*)[""']", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value.Trim());
        var text = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(html, "<[^>]*>", " ")).Replace('\u00a0', ' ');
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
        return text + "\n" + string.Join("\n", links);
    }

    public static bool CanEdit(AppDatabase db, IBusinessContext ctx, Case c) => DbHelper.CanEditProject(db, ctx, c);

    public static bool CanSet(AppDatabase db, IBusinessContext ctx, Case c) => IsNew(db, c) || CanEdit(db, ctx, c);

    public static bool CanSetSummary(AppDatabase db, IBusinessContext ctx, Case c) =>
        IsNew(db, c) || (c != null && Scope.CanView(db, ctx, c) && Access.CanWrite(db, ctx) && !Access.IsExternal(db, ctx)
            && (!CaseProcesses.ProjectManagement(c) || (CanEdit(db, ctx, c) && Access.LeadsProject(db, ctx, c))));

    public static bool CanChangeStatus(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && !IsNew(db, c) && !TenantModules.AssistantOnly(db, c) && Scope.CanView(db, ctx, c) && Access.CanWrite(db, ctx)
        && !Access.IsExternal(db, ctx);

    public static bool CanChangeLead(AppDatabase db, IBusinessContext ctx, Case c) =>
        !CaseProcesses.ProjectManagement(c) || Access.LeadsProject(db, ctx, c);

    public static bool CanSetLead(AppDatabase db, IBusinessContext ctx, Case c) =>
        IsNew(db, c) || (CanEdit(db, ctx, c) && CanChangeLead(db, ctx, c));

    public static bool CanChangeEstimate(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && (c.Status == CaseStatus.NEW || c.Status == CaseStatus.SENT || Access.IsManager(db, ctx));

    public static bool SeesManagement(AppDatabase db, IBusinessContext ctx) =>
        Access.IsManager(db, ctx) && !TenantModules.SimpleOnCurrent(db, ctx);

    public static bool SeesBilling(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && SeesManagement(db, ctx) && TenantModules.On(db, c, TenantModule.Billing);

    public static bool ShowsDeveloperNotes(AppDatabase db, Case c) =>
        c != null && (c.Status == CaseStatus.TESTING || c.Status == CaseStatus.OPEN || c.Status == CaseStatus.ACCEPTED_x
            || c.Status == CaseStatus.RESOLVED || c.Status == CaseStatus.CANCELED) && TenantModules.Software(db, c);

    public static bool SeesHelpdesk(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && !TenantModules.SimpleOnCurrent(db, ctx) && HelpdeskModule.IsOnFor(db, c);
}

public static class WorkItemRules
{
    public static bool IsNew(AppDatabase db, WorkItem w)
    {
        if (w == null) return false;
        var id = w.Id;
        return !db.WorkItemSet.Any(x => x.Id == id);
    }

    public static bool CanCreate(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w != null && w.Case != null && WorkItems.CanCreate(db, ctx, w) && TargetsOk(w);

    public static bool CanUpdate(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w != null && WorkItems.IsWork(w) && WorkItems.CanEdit(db, ctx, w) && TargetsOk(w) && StateOk(w);

    public static bool CanSetState(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w != null && !IsNew(db, w) && WorkItems.IsWork(w) && WorkItems.CanEdit(db, ctx, w);

    public static bool StateOk(WorkItem w) => w != null && WorkItems.StatesInOrder().Contains(w.State);

    public static bool CanSet(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        IsNew(db, w) || (WorkItems.IsWork(w) && WorkItems.CanUpdate(db, ctx, w));

    public static bool CanSetPlanning(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        PlanRules.Module(db, ctx) && CanSet(db, ctx, w);

    public static bool CanSetWaiting(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w != null && w.State == WorkItemState.WAITING && !IsNew(db, w) && PlanRules.Module(db, ctx) && CanSet(db, ctx, w);

    public static bool CanSetDue(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w != null && !IsNew(db, w) && !PlanRules.Module(db, ctx) && CanSet(db, ctx, w);

    public static bool TargetsOk(WorkItem w) =>
        w != null && (w.Milestone == null || (w.Case != null && w.Milestone.Case != null && w.Milestone.Case.Id == w.Case.Id));
}

public static class ActivityRules
{

    public static bool TakesTime(Case c) =>
        c != null && (c.Status == CaseStatus.NEW || c.Status == CaseStatus.OPEN || c.Status == CaseStatus.SENT
            || c.Status == CaseStatus.TESTING || c.Status == CaseStatus.APPROVED_x);

    public static string WhyNotAdd(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null) return "Choose a project.";
        if (!Access.CanWrite(db, ctx) || !Scope.CanView(db, ctx, project))
            return $"You cannot log time on {project.Name}: you do not see the project or may only read.";
        if (!TakesTime(project))
            return $"{project.Name} is closed (resolved, cancelled or rejected): time is logged only on a project that is new, sent for approval, in progress or in testing.";
        if (Access.IsManager(db, ctx)) return null;
        if (project.Product == null || project.Product.AppStatus != AppStatus.ACTIVE)
            return $"The product of {project.Name} is not active: no time is logged on it.";
        if (project.Company == null || project.Company.CompanyStatus != CompanyStatus.ACTIVE)
            return $"The company of {project.Name} is not active: no time is logged on it.";
        var user = ctx.User;
        if (!db.EmployeeSet.Any(x => x.Account == user && x.Status == EmployeeStatus.ACTIVE))
            return "You are not an active person in Makej.";

        if (!MyDayFocus.Full(db, ctx) && !DbHelper.IsWithinHoursLimit(project))
            return Limits.NotApproved(project)
                ? $"{project.Name} is not approved yet and has its {Limits.HoursBeforeApproval(project):0.##} h before approval used up."
                : $"{project.Name} is over {Limits.OverEstimateText(project)} of its estimate ({project.EstimatedHours:0.##} h): no more time on it, a follow-up project needs approval.";
        return null;
    }

    public static string WhyNotEdit(AppDatabase db, IBusinessContext ctx, Activity a)
    {
        if (a == null) return "No time log.";
        if (!TenantModules.On(db, a, TenantModule.Time)) return "The company does not use the Time module.";
        if (MonthClose.Locked(db, a)) return MonthClose.LockedText(db, a);
        if (!DbHelper.CanEditActivity(db, ctx, a))
            return "Only its author or a manager changes a time log (a closed or invoiced one only a manager).";
        return null;
    }

    public static bool CanEdit(AppDatabase db, IBusinessContext ctx, Activity a) =>
        a != null && TenantModules.On(db, a, TenantModule.Time) && DbHelper.CanEditActivity(db, ctx, a);

    public static bool CanDelete(AppDatabase db, IBusinessContext ctx, Activity a) =>
        CanEdit(db, ctx, a) && MonthClose.MayChange(db, a);

    public static bool CanUpdate(AppDatabase db, IBusinessContext ctx, Activity a) =>
        CanEdit(db, ctx, a) && Consistent(a) && ProjectOk(db, a);

    public static bool ProjectOk(AppDatabase db, Activity a)
    {
        if (a?.Case == null) return true;
        if (TakesTime(a.Case)) return true;
        var id = a.Id; var cid = a.Case.Id;
        return db.ActivitySet.Any(x => x.Id == id && x.Case.Id == cid);
    }

    public static bool Consistent(Activity a) =>
        a != null
        && a.Hours == MonthClose.HoursBetween(a.DateStart, a.DateStop)
        && (a.Case == null || ((a.Case.Company == null || (a.Company != null && a.Company.Id == a.Case.Company.Id))
            && (a.Case.Product == null || (a.Product != null && a.Product.Id == a.Case.Product.Id))))
        && (a.WorkItem == null || (a.Case != null && a.WorkItem.Case != null && a.WorkItem.Case.Id == a.Case.Id));
}

public static class RequestRules
{

    public static bool TargetsOk(AppDatabase db, IBusinessContext ctx, Request r)
    {
        if (r == null) return false;
        if (r.Product != null && r.Company != null && (r.Product.Company == null || r.Product.Company.Id != r.Company.Id)) return false;
        if (r.Case == null) return true;
        var cid = r.Case.Id;
        return Requests.Projects(db, ctx, r).Any(c => c.Id == cid);
    }
}

public static class ContactRules
{

    public static bool CanManage(AppDatabase db, IBusinessContext ctx) =>
        Access.IsManager(db, ctx) || WorkItemInbox.IsDesk(db, ctx);

    public static bool CanOpen(AppDatabase db, IBusinessContext ctx, Contact c) => Scope.CanViewContact(db, ctx, c);

    public static bool MayCreate(AppDatabase db, IBusinessContext ctx, Contact c) =>
        c != null && (c.Company == null ? Access.CanWrite(db, ctx) && !Access.IsExternal(db, ctx) : CanWrite(db, ctx, c));

    public static bool CanWrite(AppDatabase db, IBusinessContext ctx, Contact c)
    {
        if (c?.Company == null || !Access.CanWrite(db, ctx) || Access.IsExternal(db, ctx)) return false;
        var cid = c.Company.Id;
        if (!Scope.TenantCompanies(db, TenantContext.Current(db, ctx), db.CompanySet).Any(x => x.Id == cid)) return false;
        return IsNew(db, c) || Scope.CanViewContact(db, ctx, c);
    }

    public static bool IsNew(AppDatabase db, Contact c)
    {
        if (c == null) return false;
        var id = c.Id;
        return !db.ContactSet.Any(x => x.Id == id);
    }
}

public static class AttachmentRules
{
    public static bool IsNew(AppDatabase db, Attachment a)
    {
        if (a == null) return false;
        var id = a.Id;
        return !db.AttachmentSet.Any(x => x.Id == id);
    }

    public static bool CanWrite(AppDatabase db, IBusinessContext ctx, Attachment a) =>
        a != null && Access.CanWrite(db, ctx) && a.Product == null && a.Company == null && a.Communication == null && a.ProjectMessage == null
        && (a.WorkItem != null || a.Meeting != null || a.Milestone != null || a.Case != null)
        && Attachments.CanEdit(db, ctx, a);
}

public static class RiskRules
{
    public static bool IsNew(AppDatabase db, Risk r)
    {
        if (r == null) return false;
        var id = r.Id;
        return !db.RiskSet.Any(x => x.Id == id);
    }

    public static bool CanCreate(AppDatabase db, IBusinessContext ctx, Risk r) =>
        r != null && r.Case != null && Access.Can(ctx, db, Permission.PlanWrite) && Scope.CanView(db, ctx, r.Case)
        && CaseProcesses.ProjectManagement(r.Case);

    public static bool CanChangeState(AppDatabase db, IBusinessContext ctx, Risk r) =>
        r != null && r.Case != null && Access.Can(ctx, db, Permission.PlanWrite) && Scope.CanView(db, ctx, r.Case);
}

public static class VacationRules
{
    public static bool IsNew(AppDatabase db, Vacation v)
    {
        if (v == null) return false;
        var id = v.Id;
        return !db.VacationSet.Any(x => x.Id == id);
    }

    public static bool Owns(AppDatabase db, IBusinessContext ctx, Vacation v) =>
        v != null && v.Employee != null && (Access.IsManager(db, ctx) || (ctx?.User != null && v.Employee.Account == ctx.User));

    public static bool DatesValid(Vacation v) => v != null && v.DateTo >= v.DateFrom;

    public static bool CanCreate(AppDatabase db, IBusinessContext ctx, Vacation v)
    {
        if (!Access.CanWrite(db, ctx) || !Owns(db, ctx, v) || !DatesValid(v)) return false;
        var pid = v.Employee.Id;
        return Scope.ActiveEmployees(db, ctx, db.EmployeeSet).Any(x => x.Id == pid);
    }

    public static bool MayCreate(AppDatabase db, IBusinessContext ctx, Vacation v) =>
        v != null && (v.Employee == null ? Access.CanWrite(db, ctx) : CanCreate(db, ctx, v));

    public static bool CanEdit(AppDatabase db, IBusinessContext ctx, Vacation v) =>
        Access.CanWrite(db, ctx) && Owns(db, ctx, v) && DatesValid(v) && Scope.CanViewEmployee(db, ctx, v.Employee) && StoredOwned(db, ctx, v);

    public static bool StoredOwned(AppDatabase db, IBusinessContext ctx, Vacation v)
    {
        if (v == null) return false;
        if (Access.IsManager(db, ctx) || IsNew(db, v)) return true;
        var id = v.Id; var user = ctx?.User;
        return user != null && db.VacationSet.Any(x => x.Id == id && x.Employee.Account == user);
    }

    public static bool CanSet(AppDatabase db, IBusinessContext ctx, Vacation v) => IsNew(db, v) || (Access.CanWrite(db, ctx) && Owns(db, ctx, v));

    public static bool CanSetPerson(AppDatabase db, IBusinessContext ctx, Vacation v) => IsNew(db, v) || Access.IsManager(db, ctx);

    public static IQueryable<Employee> PersonOptions(AppDatabase db, IBusinessContext ctx, Vacation v)
    {
        var people = Scope.ActiveEmployees(db, ctx, db.EmployeeSet);
        if (Access.IsManager(db, ctx)) return people;
        var user = ctx?.User;
        if (v?.Employee == null) return people.Where(x => x.Account == user);
        var pid = v.Employee.Id;
        return people.Where(x => x.Account == user || x.Id == pid);
    }

    public static Employee DefaultPerson(AppDatabase db, IBusinessContext ctx, Vacation v) =>
        v?.Employee != null || Access.IsManager(db, ctx) ? v?.Employee : TenantContext.EmployeeOf(db, ctx);
}

public static class EmployeeRules
{
    public static bool CanEdit(AppDatabase db, IBusinessContext ctx, Employee e)
    {
        if (e == null || ctx?.User == null) return false;
        var user = ctx.User; var id = e.Id;

        if (Access.IsManager(db, ctx) && Scope.Employees(db, ctx, db.EmployeeSet).Any(x => x.Id == id)) return true;

        return e.Account == user && Access.CanWrite(db, ctx) && db.EmployeeSet.Any(x => x.Id == id && x.Account == user);
    }
}

public static class MilestoneRules
{
    public static bool IsNew(AppDatabase db, Milestone m)
    {
        if (m == null) return false;
        var id = m.Id;
        return !db.MilestoneSet.Any(x => x.Id == id);
    }

    public static bool CanCreate(AppDatabase db, IBusinessContext ctx, Milestone m) =>
        m != null && m.Case != null && Access.Can(ctx, db, Permission.PlanWrite) && Scope.CanView(db, ctx, m.Case)
        && CaseProcesses.ProjectManagement(m.Case);
}

public static class PlanRules
{
    public static bool Module(AppDatabase db, IBusinessContext ctx) => TenantModules.OnCurrent(db, ctx, TenantModule.Plan);

    public static bool Proposals(AppDatabase db, IBusinessContext ctx) =>
        TenantModules.OnCurrent(db, ctx, TenantModule.Plan) || TenantModules.OnCurrent(db, ctx, TenantModule.Meetings);

    public static string WhyNotManaged(Case c) =>
        c == null ? "No project."
        : CaseProcesses.ProjectManagement(c) ? null
        : $"{c.Name} is not under project management: it has no plan, milestones or risks.";

    public static void RequireManaged(Case c)
    {
        var why = WhyNotManaged(c);
        if (why != null) throw new BusinessException(why);
    }
}
