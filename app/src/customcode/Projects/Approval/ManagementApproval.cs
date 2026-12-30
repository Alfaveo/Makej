namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

public static class ManagementApproval
{
    static string L(Case p, string en, string cs) => ProjectWatch.L(p?.Tenant, en, cs);

    public static string SummaryText(Case project, int max = 2000) => ProductApprovals.PlainText(project?.Summary, max);

    public static string HoursText(Case project) =>
        project != null && ProjectSettings.HasEstimate(project.Process) && project.EstimatedHours > 0
            ? project.EstimatedHours.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " h" : "";

    public static string ApproveIntro(Case project)
    {
        if (project == null) return "";
        var hours = HoursText(project);
        return "The project starts (In progress)." + (hours == "" ? "" : " " + "Estimate: " + hours);
    }

    public static bool Applies(Case project) =>
        project != null && !Approval.NotNeeded(project) && Approval.IsInternal(Approval.ModeOf(project));

    public static IEnumerable<WorkItemInbox.Spec> Specs(AppDatabase db, Case project)
    {
        if (project == null || project.Status != CaseStatus.SENT || !Applies(project) || ProductApprovals.Pending(db, project) != null) yield break;
        var approver = Approval.ContactEmployee(db, project);
        if (approver != null) yield return Spec(project, approver);
    }

    public static WorkItemInbox.Spec Spec(Case project, Employee approver)
    {
        var name = WorkItemInbox.ProjectLabel(project);
        var asks = project.Owner?.Name ?? "The leader of the project";
        var hours = HoursText(project) == "" ? "" : $" ({HoursText(project)})";
        return new WorkItemInbox.Spec
        {
            Key = Key(project, approver),
            Kind = WorkItemKind.ACTION_SEND,
            Title = "To approve: " + name,
            Body = $"{asks} asks to approve the project{hours}. Approve or reject it on My day, by the link of the mail or on the project.",
            Project = project,
            Assignee = approver,
        };
    }

    static string Key(Case project, Employee approver) => "act:mgmt:" + project.Id.ToString("N") + ":" + approver.Id.ToString("N");

    public static bool CanDecide(AppDatabase db, IBusinessContext ctx, Case project) =>
        project != null && project.Status == CaseStatus.SENT && Applies(project) && Approval.IsApprover(ctx, project)
        && ProductApprovals.Pending(db, project) == null && Scope.CanView(db, ctx, project) && Scope.InCurrentTenant(db, ctx, project)
        && Access.CanWrite(db, ctx);

    public static List<Case> Waiting(AppDatabase db, IBusinessContext ctx)
    {
        if (ctx?.User == null || Access.IsCustomer(db, ctx)) return new List<Case>();
        var sent = CaseStatus.SENT;
        return Scope.Projects(db, ctx, db.CaseSet).Where(c => c.Status == sent && c.ApprovalContact != null).ToList()
            .Where(c => CanDecide(db, ctx, c)).OrderBy(c => c.ModifiedDate).ToList();
    }

    public static string Approve(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (!CanDecide(db, ctx, project)) throw new BusinessException("You cannot approve this project.");
        SystemState.Mark(project);
        if (!project.CanChangeState(CaseStatus.OPEN))
            throw new BusinessException("The project cannot start now - check the conditions of In progress on the project.");
        project.Status = CaseStatus.OPEN;
        project.ApprovedDate = DateTime.Now;
        Decided(db, ctx, project, $"Approved in Makej by {ctx.User.Name}.");
        db.SaveChanges();
        return "The project is approved and started.";
    }

    public static string Reject(AppDatabase db, IBusinessContext ctx, Case project, string reason)
    {
        if (!CanDecide(db, ctx, project)) throw new BusinessException("You cannot reject this project.");
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Say why the project is rejected.");
        SystemState.Mark(project);
        if (!project.CanChangeState(CaseStatus.REJECTED)) throw new BusinessException("The project cannot be rejected now.");
        project.RejectedDate = DateTime.Now;
        project.ReasonRejected = reason.Trim();
        project.Status = CaseStatus.REJECTED;
        Decided(db, ctx, project, $"Rejected in Makej by {ctx.User.Name}: {reason.Trim()}");
        db.SaveChanges();
        return "The project is rejected; its leader gets it in My day.";
    }

    static void Decided(AppDatabase db, IBusinessContext ctx, Case project, string text)
    {
        CustomerComms.AddInternalNote(db, project, TenantContext.EmployeeOf(db, ctx), ctx.User.Name, "<p>" + WebUtility.HtmlEncode(text) + "</p>");
        WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = "cr:" + project.Id + ":" + project.Status?.Code,
            Kind = WorkItemKind.CHANGE_REQUEST_DECIDED,
            Title = (project.Status == CaseStatus.OPEN ? "Approved: " : "Rejected: ") + WorkItemInbox.ProjectLabel(project),
            Body = text,
            Project = project,
            Assignee = project.Owner,
            Source = WorkItemInbox.SourceHuman,
        });
        var prefix = "act:mgmt:" + project.Id.ToString("N") + ":";
        var open = WorkItemState.OPEN;
        foreach (var item in Scope.TenantWorkItems(db, Scope.TenantOf(db, project), db.WorkItemSet).Where(w => w.Key.StartsWith(prefix) && w.State == open).ToList())
        {
            item.State = WorkItemState.DONE;
            item.ClosedAt = DateTime.Now;
            item.ClosedBy = ctx.User.Name;
        }
        App.Log.Info($"[Approval] {project.Name}: {text}");
    }
}
