namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public static class Attachments
{

    public static Case ProjectOf(Attachment a)
    {
        if (a == null) return null;
        return a.WorkItem?.Case ?? MeetingCases.First(a.Meeting) ?? a.Milestone?.Case ?? a.Case;
    }

    public static AttachmentTarget Target(Attachment a)
    {
        if (a == null) return AttachmentTarget.OTHER;
        if (a.WorkItem != null) return AttachmentTarget.TASK;
        if (a.Meeting != null) return AttachmentTarget.MEETING;
        if (a.Milestone != null) return AttachmentTarget.MILESTONE;
        if (a.Case != null && a.ProjectMessage == null && a.Communication == null) return AttachmentTarget.PROJECT;
        return AttachmentTarget.OTHER;
    }

    public static string TargetText(Attachment a)
    {
        if (a == null) return "";
        if (a.WorkItem != null)
            return string.Format(App.Translations.UiAttachmentOnTask, ((a.WorkItem.Code ?? "") + " " + (a.WorkItem.Name ?? a.WorkItem.Title ?? "")).Trim());
        if (a.Meeting != null)
            return string.Format(App.Translations.UiAttachmentOnMeeting, ((a.Meeting.Name ?? "") + " " + Lang.Date(a.Meeting.Date)).Trim());
        if (a.Milestone != null)
            return string.Format(App.Translations.UiAttachmentOnMilestone, ((a.Milestone.Code ?? "") + " " + (a.Milestone.Name ?? "")).Trim());
        if (a.ProjectMessage != null) return App.Translations.UiAttachmentOnMessage;
        if (a.Communication != null) return App.Translations.UiAttachmentOnMail;
        return App.Translations.UiAttachmentOnProject;
    }

    public static string FileName(Attachment a)
    {
        if (a == null) return "";
        if (!string.IsNullOrWhiteSpace(a.Name)) return a.Name;
        return UploadedFileName(a);
    }

    public static string UploadedFileName(Attachment a)
    {
        if (a == null) return "";
        try { return a.File != null && a.File.HasAnyRevision() ? a.File.GetLatestRevision().FileName : ""; }
        catch { return ""; }
    }

    public static IQueryable<Attachment> OfCase(AppDatabase db, Case project)
    {
        if (project == null) return db.AttachmentSet.Where(a => false);
        var id = project.Id;
        return db.AttachmentSet.Where(a => (a.Case != null && a.Case.Id == id)
            || (a.WorkItem != null && a.WorkItem.Case != null && a.WorkItem.Case.Id == id)
            || (a.Meeting != null && a.Meeting.Projects.Any(c => c.Id == id))
            || (a.Milestone != null && a.Milestone.Case.Id == id));
    }

    public static IQueryable<Attachment> OfCompany(AppDatabase db, IBusinessContext ctx, Company company, IQueryable<Attachment> set)
    {
        if (company == null || set == null) return Enumerable.Empty<Attachment>().AsQueryable();
        var id = company.Id;
        return set.Where(a => (a.Company != null && a.Company.Id == id)
                || (a.Product != null && a.Product.Company != null && a.Product.Company.Id == id)
                || (a.Case != null && ((a.Case.Company != null && a.Case.Company.Id == id) || (a.Case.Product != null && a.Case.Product.Company != null && a.Case.Product.Company.Id == id)))
                || (a.WorkItem != null && a.WorkItem.Case != null && ((a.WorkItem.Case.Company != null && a.WorkItem.Case.Company.Id == id) || (a.WorkItem.Case.Product != null && a.WorkItem.Case.Product.Company != null && a.WorkItem.Case.Product.Company.Id == id)))
                || (a.Meeting != null && a.Meeting.Projects.Any(c => (c.Company != null && c.Company.Id == id) || (c.Product != null && c.Product.Company != null && c.Product.Company.Id == id)))
                || (a.Milestone != null && ((a.Milestone.Case.Company != null && a.Milestone.Case.Company.Id == id) || (a.Milestone.Case.Product != null && a.Milestone.Case.Product.Company != null && a.Milestone.Case.Product.Company.Id == id))))

            .ToList().Where(a => CanView(db, ctx, a) && (a.Communication == null || Scope.CanViewMail(db, ctx, a.Communication))).AsQueryable();
    }

    public static string CompanyTargetText(Attachment a)
    {
        if (a == null) return "";
        var project = ProjectOf(a);
        if (project != null)
        {
            var name = string.Format(App.Translations.UiAttachmentOnProjectNamed, project.Name ?? "");
            return Target(a) == AttachmentTarget.PROJECT ? name : name + " · " + TargetText(a);
        }
        if (a.Meeting != null) return TargetText(a);
        if (a.Product != null) return string.Format(App.Translations.UiAttachmentOnApplication, a.Product.Name ?? "");
        if (a.Communication != null) return App.Translations.UiAttachmentOnMail;
        return App.Translations.UiAttachmentOnCompany;
    }

    public static Case SeenProject(AppDatabase db, IBusinessContext ctx, Attachment a)
    {
        var project = ProjectOf(a);
        return project != null && Scope.CanView(db, ctx, project) ? project : null!;
    }

    public static void FillFromParent(Attachment a)
    {
        if (a == null) return;
        if (a.Case == null)
        {
            var project = ProjectOf(a);
            if (project != null) a.Case = project;
        }
    }

    public static bool CanAddTo(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w == null || ctx?.User == null) return false;
        if (!WorkItems.IsWork(w)) return WorkItems.CanUpdate(db, ctx, w);
        if (!Access.CanWrite(db, ctx) || Access.IsExternal(db, ctx)) return false;
        if (TenantContext.IsTechnical(ctx)) return true;
        if (!WorkItemInbox.CanOpen(db, ctx, w)) return false;
        var user = ctx.User;
        return (w.Assignee != null && w.Assignee.Account == user) || (w.CoOwnerPeople != null && w.CoOwnerPeople.Any(e => e != null && e.Account == user))
            || Access.Can(ctx, db, Permission.PlanWrite);
    }

    public static bool CanAddTo(AppDatabase db, IBusinessContext ctx, Meeting m) =>
        m != null && Access.CanWrite(db, ctx) && !Access.IsExternal(db, ctx) && Scope.CanView(db, ctx, m);

    public static bool CanAddTo(AppDatabase db, IBusinessContext ctx, Milestone m) =>
        m != null && Access.Can(ctx, db, Permission.PlanWrite) && m.Case != null && Scope.CanView(db, ctx, m.Case);

    public static bool CanAddTo(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && Scope.CanView(db, ctx, c) && Access.CanWrite(db, ctx) && !Access.IsExternal(db, ctx);

    public static bool CanEdit(AppDatabase db, IBusinessContext ctx, Attachment a)
    {
        if (a == null) return false;
        if (a.WorkItem != null) return CanAddTo(db, ctx, a.WorkItem);
        if (a.Meeting != null) return CanAddTo(db, ctx, a.Meeting);
        if (a.Milestone != null) return CanAddTo(db, ctx, a.Milestone);
        if (a.Case != null) return CanAddTo(db, ctx, a.Case);
        if (a.Company != null && !Scope.CanView(db, ctx, a.Company)) return false;
        if (a.Product != null) return DbHelper.CanEditApplications(db, ctx, a.Product);
        return Access.IsManager(db, ctx);
    }

    public static bool CanView(AppDatabase db, IBusinessContext ctx, Attachment a)
    {
        if (a == null) return false;
        if (a.WorkItem != null) return WorkItemInbox.CanOpen(db, ctx, a.WorkItem);
        if (a.Meeting != null) return Scope.CanView(db, ctx, a.Meeting);
        if (a.Milestone != null) return Scope.CanView(db, ctx, a.Milestone);
        if (a.Case != null) return Scope.CanView(db, ctx, a.Case);

        if (a.ProjectMessage != null && a.ProjectMessage.Request != null) return Requests.CanView(db, ctx, a.ProjectMessage);
        if (a.Product != null) return Scope.CanView(db, ctx, a.Product);
        if (a.Company != null) return Scope.CanView(db, ctx, a.Company);
        if (a.Communication != null) return Scope.CanViewMail(db, ctx, a.Communication);
        return Access.IsManager(db, ctx);
    }
}
