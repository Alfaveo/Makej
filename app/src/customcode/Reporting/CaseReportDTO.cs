namespace AppNow.Platform.Packages.Makej.ai;

public class CaseReportDTO
{
    public string ProjectName { get; set; }
    public string CompanyName { get; set; }
    public decimal EstimatedHours { get; set; }
    public decimal ActualHours { get; set; }
    public DateTime? ActualStart { get; set; }
    public DateTime? EstimatedFinish { get; set; }
    public string DetailUrl { get; set; }

    public Guid OwnerId { get; set; }
    public string OwnerName { get; set; }
    public string OwnerEmail { get; set; }

    public Guid? TenantId { get; set; }
}

public static class CaseToReportDTOMapper
{
    public static CaseReportDTO ToDto(Case project)
    {
        return new CaseReportDTO
        {
            ProjectName = project.Name,
            CompanyName = project.Company?.Name,
            EstimatedHours = project.EstimatedHours,
            ActualHours = project.ActualHours,
            ActualStart = project.ActualStart,
            EstimatedFinish = project.EstimatedFinish,
            DetailUrl = App.Urls.Pages.Case_detail.Generate(project),

            OwnerId = project.Owner?.Id ?? Guid.Empty,
            OwnerName = project.Owner?.Name,
            OwnerEmail = project.Owner?.Account?.Email,
            TenantId = project.Tenant?.Id,
        };
    }
}
