namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

public class SettingsFileDto
{
    [YamlMember(Alias = "_kind", ApplyNamingConventions = false, Order = -3)]
    public string Kind { get; set; }
    [YamlMember(Alias = "_exportedAt", ApplyNamingConventions = false, Order = -2)]
    public DateTime? ExportedAt { get; set; }
    [YamlMember(Alias = "_enumOptions", ApplyNamingConventions = false, Order = -1)]
    public Dictionary<string, List<string>> EnumOptions { get; set; }

    public List<TenantSettingsDto> Tenants { get; set; }
    public List<ProviderDto> Providers { get; set; }
    public List<PersonDto> People { get; set; }
    public List<SlaTargetDto> SlaTargets { get; set; }
    public List<AiModelDto> AiModels { get; set; }
    public List<AiPromptDto> AiPrompts { get; set; }
    public List<MailboxDto> Mailboxes { get; set; }

    public PlanSettingsDto Plan { get; set; }
}

public class TenantSettingsDto
{
    public string Code { get; set; }
    public string Name { get; set; }
    public string IdentificationNumber { get; set; }
    public string VatIdentificationNumber { get; set; }
    public string Street { get; set; }
    public string City { get; set; }
    public string PostalCode { get; set; }
    public string Country { get; set; }
    public string BankAccount { get; set; }
    public string DefaultLanguage { get; set; }
    public string DefaultCurrency { get; set; }
    public bool? Active { get; set; }

    public string SmtpServer { get; set; }
    public long? SmtpPort { get; set; }

    public string SmtpSecurity { get; set; }
    public string SmtpLogin { get; set; }

    public string SmtpPassword { get; set; }
    public string MailFromEmail { get; set; }
    public string MailFromName { get; set; }

    public bool? ReportDailyActivity { get; set; }
    public bool? ReportOpenProjects { get; set; }

    public string DocLogo { get; set; }
    public string DocAccentColor { get; set; }
    public string DocTextColor { get; set; }
    public string DocCss { get; set; }

    public bool? DailySummary { get; set; }

    public long? DailySummaryHour { get; set; }

    public bool? DailySummaryPrivateEmail { get; set; }

    public bool? DailySummaryTaskLinks { get; set; }

    public bool? TaskChangeMail { get; set; }
    public bool? AutoSendStatus { get; set; }
    public List<NumberSeriesDto> NumberSeries { get; set; }
    public List<RoleDto> Roles { get; set; }
    public List<IntegrationDto> Integrations { get; set; }

    public List<MemberDto> Members { get; set; }
}

public class MemberDto
{

    public string User { get; set; }

    public string Role { get; set; }
    public bool? Active { get; set; }

    public decimal? Rate { get; set; }
    public bool? RateMonthly { get; set; }
    public string RateCurrency { get; set; }
    public DateTime? RateValidFrom { get; set; }

    public string Payer { get; set; }

    public List<string> Roles { get; set; }
}

public class NumberSeriesDto
{

    public string DocType { get; set; }
    public string Prefix { get; set; }

    public string Pattern { get; set; }

    public long? Counter { get; set; }
    public bool? YearReset { get; set; }
}

public class RoleDto
{
    public string Code { get; set; }
    public string Name { get; set; }

    public List<string> Permissions { get; set; }
}

public class IntegrationDto
{

    public string Partner { get; set; }
    public string Url { get; set; }
    public string RemoteTenantCode { get; set; }
    public bool? Enabled { get; set; }
    public string Note { get; set; }

    public string ApiKey { get; set; }
}

public class ProviderDto
{
    public Guid? Id { get; set; }

    public string Tenant { get; set; }
    public string Name { get; set; }
    public string Ico { get; set; }
    public string Vat { get; set; }
    public bool? PayVat { get; set; }
    public string Street { get; set; }
    public string City { get; set; }
    public string Zip { get; set; }
    public string Country { get; set; }
    public string Domain { get; set; }
    public string BillingEmail { get; set; }
    public string Language { get; set; }
    public string CompanyStatus { get; set; }
}

public class PersonDto
{
    public Guid? Id { get; set; }
    public string Name { get; set; }
    public string ShortName { get; set; }

    public string AccountEmail { get; set; }
    public string Color { get; set; }
    public string Status { get; set; }
    public string EmployeeType { get; set; }
    public decimal? WeeklyHours { get; set; }
    public bool? Notifications { get; set; }

    public bool? DailySummaryOff { get; set; }
    public string PrivateEmail { get; set; }
    public string Ico { get; set; }
    public string Vat { get; set; }
    public bool? PayVat { get; set; }
    public string InvoicingApp { get; set; }

    public string CurrentTenant { get; set; }

    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public string Discipline { get; set; }
    public decimal? DailyProjectHours { get; set; }
}

public class SlaTargetDto
{
    public Guid? Id { get; set; }

    public string Tenant { get; set; }

    public string Level { get; set; }
    public decimal? ResponseHours { get; set; }
    public decimal? ResolutionHours { get; set; }
    public decimal? AtRiskHours { get; set; }
    public bool? BusinessHours { get; set; }
    public string Note { get; set; }
}

public class AiModelDto
{
    public Guid? Id { get; set; }
    public string Tenant { get; set; }
    public string Name { get; set; }

    public string Provider { get; set; }
    public string Endpoint { get; set; }
    public string Model { get; set; }
    public long? MaxTokens { get; set; }
    public bool? Active { get; set; }

    public string ApiKey { get; set; }

    public string BackupModel { get; set; }
}

public class AiPromptDto
{
    public Guid? Id { get; set; }
    public string Tenant { get; set; }
    public string Code { get; set; }
    public string Name { get; set; }

    public string Model { get; set; }
    public bool? Active { get; set; }
    [YamlMember(Alias = "system", ScalarStyle = ScalarStyle.Literal)]
    public string SystemPrompt { get; set; }
    [YamlMember(Alias = "user", ScalarStyle = ScalarStyle.Literal)]
    public string UserTemplate { get; set; }
}

public class MailboxDto
{
    public Guid? Id { get; set; }
    public string Name { get; set; }

    public string Tenant { get; set; }
    public string Server { get; set; }

    public string SmtpServer { get; set; }
    public string Email { get; set; }
    public string MailboxType { get; set; }
    public bool? Autoprocessing { get; set; }
    public long? TimeIntervalCheckInMinutes { get; set; }

    public string Password { get; set; }
}

public class DataFileDto
{
    [YamlMember(Alias = "_kind", ApplyNamingConventions = false, Order = -4)]
    public string Kind { get; set; }
    [YamlMember(Alias = "_exportedAt", ApplyNamingConventions = false, Order = -3)]
    public DateTime? ExportedAt { get; set; }

    [YamlMember(Alias = "_tenant", ApplyNamingConventions = false, Order = -2)]
    public string Tenant { get; set; }
    [YamlMember(Alias = "_enumOptions", ApplyNamingConventions = false, Order = -1)]
    public Dictionary<string, List<string>> EnumOptions { get; set; }

    public List<CompanyDto> Companies { get; set; }
    public List<ProductDto> Applications { get; set; }
    public List<CaseDto> Projects { get; set; }
}

public class CompanyDto
{
    public Guid? Id { get; set; }
    public string Name { get; set; }
    public string Ico { get; set; }
    public string Vat { get; set; }
    public bool? PayVat { get; set; }
    public string Street { get; set; }
    public string HomeNumber { get; set; }
    public string City { get; set; }
    public string MunicipalDistrict { get; set; }
    public string Zip { get; set; }
    public string Country { get; set; }
    public string Adress { get; set; }
    public string CourtMark { get; set; }
    public string ReferenceNumber { get; set; }
    public string Domain { get; set; }
    public string BillingEmail { get; set; }
    public string Language { get; set; }
    public string CompanyStatus { get; set; }
    public bool? ServiceProvider { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string InternalNote { get; set; }
    public string FlowErpId { get; set; }
    public List<ContactDto> Contacts { get; set; }

    public List<string> Relations { get; set; }

    public string ApprovalMode { get; set; }
    public string Approver { get; set; }

    public List<string> Processes { get; set; }
}

public class ContactDto
{
    public Guid? Id { get; set; }
    public string Name { get; set; }
    public string Email { get; set; }
    public string Phone { get; set; }
    public string Title { get; set; }
    public string LinkedIn { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Note { get; set; }
    public string ContactRole { get; set; }
    public bool? DailyActivityReport { get; set; }
}

public class ProductDto
{
    public Guid? Id { get; set; }
    public string Name { get; set; }
    public string Company { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Description { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Goals { get; set; }
    public string RepoUrl { get; set; }
    public string AppStatus { get; set; }
    public string Owner { get; set; }
    public string BackupOwner { get; set; }
    public List<string> Team { get; set; }

    public string SlaLevel { get; set; }
    public DateTime? SlaValidTo { get; set; }
    public string FlowErpSaleId { get; set; }
    public string CrmId { get; set; }

    public string ApprovalMode { get; set; }
    public string Approver { get; set; }

    public bool? FlatRate { get; set; }
    public DateTime? FlatRateValidTo { get; set; }
}

public class CaseDto
{
    public Guid? Id { get; set; }
    public string Number { get; set; }
    public string Name { get; set; }
    public string Company { get; set; }
    public string Application { get; set; }

    public string Owner { get; set; }

    public string Deputy { get; set; }
    public List<string> Team { get; set; }

    public string ApprovalContact { get; set; }
    public string TestingContact { get; set; }
    public string ProjectStatus { get; set; }

    public string ProjectSource { get; set; }
    public string Billing { get; set; }
    public string FinancialApproval { get; set; }
    public bool? CustomerVisible { get; set; }

    public string Type { get; set; }
    public string Priority { get; set; }
    public string ProjectBillingType { get; set; }
    public string SlaLevel { get; set; }
    public string Kind { get; set; }

    public string ChangeRequestOf { get; set; }

    public string BacklogBand { get; set; }
    public long? BacklogRank { get; set; }

    public decimal? EstimatedHours { get; set; }
    public decimal? EstimatedHoursAnalysis { get; set; }
    public decimal? EstimatedHoursDevelopment { get; set; }
    public decimal? EstimatedHoursTesting { get; set; }
    public decimal? EstimatedHoursCommunication { get; set; }
    public decimal? EstimatedHoursBugFixing { get; set; }
    public decimal? ActualHours { get; set; }

    public decimal? ActualCost { get; set; }
    public decimal? InvoicedHours { get; set; }

    public DateTime? EstimatedStart { get; set; }
    public DateTime? EstimatedFinish { get; set; }

    public string Goal { get; set; }
    public string Sponsor { get; set; }
    public DateTime? PromisedDate { get; set; }
    public string Process { get; set; }
    public DateTime? ActualStart { get; set; }
    public DateTime? ActualFinish { get; set; }
    public DateTime? ApprovedDate { get; set; }
    public DateTime? RejectedDate { get; set; }
    public DateTime? TestingDate { get; set; }
    public DateTime? ProjectClosedDate { get; set; }
    public DateTime? BilledDate { get; set; }
    public DateTime? ResponseDue { get; set; }
    public DateTime? ResolutionDue { get; set; }
    public DateTime? FirstResponseAt { get; set; }

    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string OriginalRequest { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Summary { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string BusinessSummary { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string AcceptanceCriteria { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string DeveloperNotes { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string ReasonRejected { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string ReasonCanceled { get; set; }
    public string RequestSource { get; set; }
    public string ExternalRef { get; set; }
    public string FlowErpOrderId { get; set; }
    public string FlowErpOfferId { get; set; }
    public string ErpInvoiceNumber { get; set; }
    public string ErpInvoiceStatus { get; set; }
    public string ErpLineId { get; set; }
    public string DemoUrl { get; set; }
    public decimal? CustomerRating { get; set; }
    public string CustomerRatingNote { get; set; }
    public DateTime? WaitingForCustomerSince { get; set; }
    public bool? ExcludeFromPlanning { get; set; }

    public DateTime? CreatedAt { get; set; }
}
