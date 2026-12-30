namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public sealed class DataExportFilter
{

    public bool Projects = true;

    public bool ClosedProjects;
}

public static class DataExport
{

    public static DataFileDto Build(AppDatabase db, IBusinessContext ctx, DataExportFilter filter, DateTime now) =>
        Build(db, TenantContext.Current(db, ctx), Scope.Companies(db, ctx, db.CompanySet).ToList(),
            Scope.Applications(db, ctx, db.ProductSet).ToList(), Scope.Projects(db, ctx, db.CaseSet).ToList(), filter, now);

    public static DataFileDto BuildForTenant(AppDatabase db, Tenant tenant, DataExportFilter filter, DateTime now) =>
        Build(db, tenant, Scope.TenantCompanies(db, tenant, db.CompanySet).ToList(),
            Scope.TenantApplications(db, tenant, db.ProductSet).ToList(), Scope.TenantProjects(db, tenant, db.CaseSet).ToList(), filter, now);

    private static DataFileDto Build(AppDatabase db, Tenant tenant, List<Company> companyRows, List<Product> applicationRows,
        List<Case> projectRows, DataExportFilter filter, DateTime now)
    {
        filter ??= new DataExportFilter();
        var companies = companyRows.OrderBy(c => c.Name).ToList();
        var applications = applicationRows.OrderBy(a => a.Company?.Name).ThenBy(a => a.Name).ToList();
        var projects = !filter.Projects ? new List<Case>() : projectRows
            .Where(p => filter.ClosedProjects || !IsClosed(p))
            .OrderBy(p => p.Product?.Name).ThenBy(p => p.Number).ThenBy(p => p.Name).ToList();

        return new DataFileDto
        {
            Kind = YamlIo.DataKind,
            ExportedAt = now,
            Tenant = tenant?.Code,
            EnumOptions = EnumOptions(),
            Companies = companies.Select(c => new CompanyDto
            {
                Id = c.Id,
                Name = c.Name,
                Ico = c.ICO,
                Vat = c.VAT,
                PayVat = c.PayVAT,
                Street = c.Street,
                HomeNumber = c.HomeNumber,
                City = c.City,
                MunicipalDistrict = c.MunicipalDistrict,
                Zip = c.ZIP,
                Country = c.Country,
                Adress = c.Adress,
                CourtMark = c.CourtMark,
                ReferenceNumber = c.ReferenceNumber,
                Domain = c.Domain,
                BillingEmail = c.BillingEmail,
                Language = c.Language?.Code,
                CompanyStatus = c.CompanyStatus?.Code,
                ServiceProvider = c.ServiceProvider,
                InternalNote = YamlIo.Text(c.InternalNote),
                FlowErpId = c.FlowErpId,
                Relations = (c.Relations ?? new List<CompanyRelation>()).Select(r => r.Code).OrderBy(x => x).ToList(),
                ApprovalMode = c.ApprovalMode?.Code,
                Approver = ContactKey(c.Approver),
                Processes = (c.Processes ?? new List<CompanyProcess>()).Where(x => x.Process != null).OrderBy(x => x.Order)
                    .Select(x => YamlIo.Has(x.Process.Code) ? x.Process.Code : x.Process.Name).ToList() is var cp && cp.Count > 0 ? cp : null,
                Contacts = (c.Contacts ?? new List<Contact>()).OrderBy(x => x.Name).Select(x => new ContactDto
                {
                    Id = x.Id,
                    Name = x.Name,
                    Email = x.Email,
                    Phone = x.Phone,
                    Title = x.Title,
                    LinkedIn = x.LinkedIn,
                    Note = YamlIo.Text(x.Note),
                    ContactRole = x.ContactRole?.Code,
                    DailyActivityReport = x.DailyActivityReport,
                }).ToList(),
            }).ToList(),
            Applications = applications.Select(a => new ProductDto
            {
                Id = a.Id,
                Name = a.Name,
                Company = a.Company?.Name,
                Description = YamlIo.Text(a.Description),
                Goals = YamlIo.Text(a.Goals),
                RepoUrl = a.RepoUrl,
                AppStatus = a.AppStatus?.Code,
                Owner = a.Owner?.Name,
                BackupOwner = a.BackupOwner?.Name,
                Team = (a.Team ?? new List<Employee>()).Select(e => e.Name).OrderBy(n => n).ToList(),
                SlaLevel = a.SlaLevel?.Code,
                SlaValidTo = a.SlaValidTo,
                FlowErpSaleId = a.FlowErpSaleId,
                CrmId = a.CrmId,
                ApprovalMode = a.ApprovalMode?.Code,
                Approver = ContactKey(a.Approver),
                FlatRate = a.FlatRate ? true : (bool?)null,
                FlatRateValidTo = a.FlatRateValidTo,
            }).ToList(),
            Projects = projects.Select(p => new CaseDto
            {
                Id = p.Id,
                Number = p.Number,
                Name = p.Name,
                Company = p.Company?.Name,
                Application = p.Product?.Name,
                Owner = p.Owner?.Name,
                Deputy = p.Deputy?.Name,
                Team = (p.Team ?? new List<Employee>()).Select(e => e.Name).OrderBy(n => n).ToList(),
                ApprovalContact = ContactKey(p.ApprovalContact),
                TestingContact = ContactKey(p.TestingContact),
                ProjectStatus = p.Status?.Code,

                ProjectSource = p.ProjectSource == null ? null : YamlIo.Has(p.ProjectSource.Code) ? p.ProjectSource.Code : p.ProjectSource.Name,
                Billing = p.ProjectBilling?.Code,
                FinancialApproval = p.FinancialApproval?.Code,
                CustomerVisible = p.CustomerVisible,
                Type = p.Type?.Code,
                Priority = p.Priority?.Code,
                SlaLevel = p.SlaLevel?.Code,
                Kind = p.Kind?.Code,
                BacklogBand = p.BacklogBand?.Code,
                BacklogRank = p.BacklogRank,
                ChangeRequestOf = p.ChangeRequestOf == null ? null : (YamlIo.Has(p.ChangeRequestOf.Number) ? p.ChangeRequestOf.Number : p.ChangeRequestOf.Name),
                EstimatedHours = p.EstimatedHours,
                EstimatedHoursAnalysis = p.EstimatedHoursAnalysis,
                EstimatedHoursDevelopment = p.EstimatedHoursDevelopment,
                EstimatedHoursTesting = p.EstimatedHoursTesting,
                EstimatedHoursCommunication = p.EstimatedHoursCommunication,
                EstimatedHoursBugFixing = p.EstimatedHoursBugFixing,
                ActualHours = p.ActualHours,
                ActualCost = p.ActualCost,
                InvoicedHours = p.InvoicedHours,
                EstimatedStart = p.EstimatedStart,
                EstimatedFinish = p.EstimatedFinish,
                Goal = YamlIo.Text(p.Goal),
                Sponsor = p.Sponsor,
                PromisedDate = p.PromisedDate,
                Process = p.Process?.BasedOn?.Code ?? p.Process?.Code,
                ActualStart = p.ActualStart,
                ActualFinish = p.ActualFinish,
                ApprovedDate = p.ApprovedDate,
                RejectedDate = p.RejectedDate,
                TestingDate = p.TestingDate,
                ProjectClosedDate = p.ClosedDate,
                BilledDate = p.BilledDate,
                ResponseDue = p.ResponseDue,
                ResolutionDue = p.ResolutionDue,
                FirstResponseAt = p.FirstResponseAt,
                OriginalRequest = YamlIo.Text(p.OriginalRequest),
                Summary = YamlIo.Text(p.Summary),
                BusinessSummary = YamlIo.Text(p.BusinessSummary),
                AcceptanceCriteria = YamlIo.Text(p.AcceptanceCriteria),
                DeveloperNotes = YamlIo.Text(p.DeveloperNotes),
                ReasonRejected = YamlIo.Text(p.ReasonRejected),
                ReasonCanceled = YamlIo.Text(p.ReasonCanceled),
                RequestSource = p.RequestSource,
                ExternalRef = p.ExternalRef,
                FlowErpOrderId = p.FlowERPOrderID,
                FlowErpOfferId = p.FlowERPOfferID,
                ErpInvoiceNumber = p.ErpInvoiceNumber,
                ErpInvoiceStatus = p.ErpInvoiceStatus,
                ErpLineId = p.ErpLineId,
                DemoUrl = p.DemoUrl,
                CustomerRating = p.CustomerRating,
                CustomerRatingNote = p.CustomerRatingNote,
                WaitingForCustomerSince = p.WaitingForCustomerSince,
                ExcludeFromPlanning = p.ExcludeFromPlanning,
                CreatedAt = p.CreatedDate,
            }).ToList(),
        };
    }

    public static bool IsClosed(Case p) =>
        p.Status == CaseStatus.RESOLVED || p.Status == CaseStatus.CANCELED || p.Status == CaseStatus.REJECTED;

    private static string ContactKey(Contact c) => c == null ? null : (YamlIo.Has(c.Email) ? c.Email : c.Name);

    public static string Yaml(AppDatabase db, IBusinessContext ctx, DataExportFilter filter, DateTime now, out DataFileDto dto)
    {
        dto = Build(db, ctx, filter, now);
        return Yaml(dto, filter, now);
    }

    public static string Yaml(DataFileDto dto, DataExportFilter filter, DateTime now) => YamlIo.Serialize(dto, Header(dto, filter ?? new DataExportFilter(), now));

    public static string Summary(DataFileDto d) =>
        $"{d.Companies?.Count ?? 0} company(ies) with {d.Companies?.Sum(c => c.Contacts?.Count ?? 0) ?? 0} contact(s), " +
        $"{d.Applications?.Count ?? 0} application(s), {d.Projects?.Count ?? 0} project(s)";

    public static Dictionary<string, List<string>> EnumOptions() => new Dictionary<string, List<string>>
    {
        ["companyStatus"] = YamlIo.Codes<CompanyStatus>(),
        ["language"] = YamlIo.Codes<Language>(),
        ["contactRole"] = YamlIo.Codes<ContactRole>(),
        ["slaLevel"] = YamlIo.Codes<SlaLevel>(),
        ["appStatus"] = YamlIo.Codes<AppStatus>(),
        ["projectStatus"] = YamlIo.Codes<CaseStatus>(),
        ["projectType"] = YamlIo.Codes<CaseType>(),
        ["projectPriority"] = YamlIo.Codes<Priority>(),
        ["billing"] = YamlIo.Codes<ProjectBilling>(),
        ["financialApproval"] = YamlIo.Codes<FinancialApproval>(),
        ["requestKind"] = YamlIo.Codes<RequestKind>(),
        ["backlogBand"] = YamlIo.Codes<BacklogBand>(),
        ["approvalMode"] = YamlIo.Codes<ApprovalMode>(),
        ["companyRelation"] = YamlIo.Codes<CompanyRelation>(),
    };

    private static IEnumerable<string> Header(DataFileDto d, DataExportFilter f, DateTime now) => new[]
    {
        "Makej data export (Settings > Import & Export > Import data reads it back).",
        $"Exported {now:yyyy-MM-dd HH:mm} from the tenant {d.Tenant ?? "(none)"}: {Summary(d)}" + (f.Projects ? (f.ClosedProjects ? ", closed projects included." : ", open projects only.") : ", no projects."),
        "",
        "How the import reads this file (it never deletes anything and refuses the whole file on any error):",
        "  - it writes into the tenant the importing person works in (`_tenant` is information only);",
        "  - records match on `id`, then on their key: company ico, then name; contact e-mail, then name within the company;",
        "    application name within the company; release name within the application; project number, then name within",
        "    the application;",
        "  - references are names: company, application, people (name, short name or account e-mail - people come from the",
        "    settings import), contact (e-mail or name);",
        "  - a missing field leaves the stored value alone; team and skills replace the stored list when present;",
        "  - a new project without owner gets the application's owner, without number the next number of the tenant's series;",
        "  - an application's slaLevel is the SLA FlowERP sends (bugs and questions within it are offered at a 100 % discount);",
        "    its flatRate (and flatRateValidTo) the flat rate set by hand until FlowERP sends it;",
        "  - a company's processes are the codes of the process templates its new projects may have, the first the default",
        "    (settings, plan: processes); a project's projectSource is a code (or name) of the company's sources (plan:",
        "    projectSources), billing and financialApproval the codes in _enumOptions; a file of format 1",
        "    (projectBillingType) is converted as the migration converted the projects;",
        "  - a state (company, project status) is written when the record is created, never changed on an existing",
        "    one (a state change runs the workflow); an imported project gets no AI triage and no 'new project' mail.",
        "  - a project's process (`process:`, a template code from the settings) is given only to a project the import creates;",
        "  - for a move to another instance export with 'Closed projects too': the project management file covers closed",
        "    projects as well and refuses a file whose projects are missing.",
        "Not in this file: binary files (company logo, application knowledge bases, attachments). Milestones, tasks,",
        "meetings, proposals, documents and the history of a project are in the project management export (makej-pm);",
        "statements, mails, Inbox items, project messages and logged time in the records export (makej-records).",
    };
}
