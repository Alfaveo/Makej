namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class SupportHours
{

    public static Case MakeChangeRequest(AppDatabase db, Case project, decimal estimateHours, string note, bool send)
    {
        if (project == null) throw new BusinessException("No project.");
        if (!Sla.IsOpen(project) || (project.Status != CaseStatus.NEW && project.Status != CaseStatus.OPEN))
            throw new BusinessException($"Only a new or open request can become a change request (the project is {project.Status?.Name}).");
        if (estimateHours <= 0m) throw new BusinessException("A change request needs an estimate (hours).");
        if (Billing.IsInternal(project)) throw new BusinessException("Internal work has no customer to approve a change request.");

        if (!string.IsNullOrWhiteSpace(project.FlowERPOfferID) || !string.IsNullOrWhiteSpace(project.FlowERPOrderID))
            throw new BusinessException("The request is approved within the SLA in FlowERP already - create a new billable project for the change.");

        ProjectSettings.SetBilling(project, ProjectBilling.ESTIMATE);
        project.Kind = RequestKind.CHANGE;
        project.EstimatedHours = estimateHours;
        if (!project.EstimatedStart.HasValue) project.EstimatedStart = DateTime.Today;
        if (!project.EstimatedFinish.HasValue || project.EstimatedFinish.Value < DateTime.Today)
            project.EstimatedFinish = DateTime.Today.AddDays(Math.Max(3, (int)Math.Ceiling(estimateHours / 6m) + 2));
        if (string.IsNullOrWhiteSpace(project.Summary)) project.Summary = project.Name;
        if (string.IsNullOrWhiteSpace(project.AcceptanceCriteria)) project.AcceptanceCriteria = "As described in the request.";
        if (project.ApprovalContact == null)
            project.ApprovalContact = db.ContactSet.Where(c => c.Company == project.Company).ToList().OrderBy(c => c.ContactRole == ContactRole.SIGNATURE ? 0 : 1).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(note))
            project.DeveloperNotes = ((project.DeveloperNotes ?? "") + $"<p>Change request: {System.Net.WebUtility.HtmlEncode(note)}</p>");
        db.CaseMessageSet.Add(new CaseMessage
        {
            Case = project,
            Subject = "Change request",
            Type = MessageType.SUPPORT,
            CreatedAt = DateTime.Now,
            SentBy = "Makej",
            Body = $"<p>The request becomes a change request (billable): estimate {estimateHours:0.##} h.</p>",
            ExternalId = "",
        });
        if (send)
        {
            if (project.Status != CaseStatus.NEW) throw new BusinessException("An open project cannot be sent for approval again - create a follow-up project.");
            SystemState.Mark(project).Status = CaseStatus.SENT;
        }
        App.Log.Info($"[Helpdesk] {project.Name}: change request {estimateHours:0.##} h{(send ? ", sent for approval" : "")}.");
        return project;
    }

    public static Case CreateFollowUp(AppDatabase db, Case original, decimal estimateHours, string name)
    {
        if (original == null) throw new BusinessException("No project.");
        if (estimateHours <= 0m) throw new BusinessException("The follow-up project needs an estimate (hours).");
        var tenant = Scope.TenantOf(db, original);
        var followUp = db.CaseSet.Add(new Case
        {
            Tenant = tenant,
            Number = NumberSeriesService.Next(db, tenant, NumberSeriesService.Project) ?? "",
            Name = string.IsNullOrWhiteSpace(name) ? "Follow-up: " + original.Name : name.Trim(),
            Product = original.Product,
            Company = original.Company,
            Owner = original.Owner,
            ApprovalContact = original.ApprovalContact,
            TestingContact = original.TestingContact,
            Type = original.Type,
            Kind = RequestKind.CHANGE,
            BillingType = original.BillingType,
            Priority = original.Priority,
            Status = CaseStatus.NEW,
            EstimatedHours = estimateHours,
            EstimatedStart = DateTime.Today,
            EstimatedFinish = DateTime.Today.AddDays(Math.Max(3, (int)Math.Ceiling(estimateHours / 6m) + 2)),
            Summary = $"<p>Follow-up of {WorkItemInbox.ProjectLabel(original)}: the original estimate of {original.EstimatedHours:0.##} h is exceeded ({original.ActualHours:0.##} h).</p>" + (original.Summary ?? ""),
            AcceptanceCriteria = string.IsNullOrWhiteSpace(original.AcceptanceCriteria) ? "As described." : original.AcceptanceCriteria,
            ChangeRequestOf = original,
            RequestSource = "FOLLOW_UP",
            SlaLevel = original.SlaLevel,
        });

        ProjectSettings.FromLegacy(db, followUp);

        if (ProjectSettings.FullCompany(Scope.TenantOf(db, original))) followUp.Process = ProjectSettings.TemplateOf(original.Process) ?? followUp.Process;

        if (original.ProjectBilling != null && original.ProjectBilling != ProjectBilling.ERP_ORDER)
        {
            followUp.ProjectBilling = original.ProjectBilling;
            followUp.FinancialApproval = original.FinancialApproval ?? followUp.FinancialApproval;
        }
        followUp.CustomerVisible = original.CustomerVisible;
        WorkItemInbox.Resolve(db, "est:120:" + original.Id, "follow-up project " + followUp.Name);
        App.Log.Info($"[Helpdesk] follow-up project of {original.Name}: {estimateHours:0.##} h for approval.");
        return followUp;
    }
}
