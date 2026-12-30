namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using YamlDotNet.Serialization;

public class PlanSettingsDto
{
    public Dictionary<string, bool> Modules { get; set; }
    public decimal? DefaultWeeklyHours { get; set; }
    public decimal? OverloadPercent { get; set; }

    public decimal? SizeHoursS { get; set; }
    public decimal? SizeHoursM { get; set; }
    public decimal? SizeHoursL { get; set; }

    public long? ApprovalStaleDays { get; set; }

    public bool? HelpdeskAiTriage { get; set; }

    public bool? TimeMonthClose { get; set; }

    public bool? MeetingFeedback { get; set; }

    public bool? ProjectOverview { get; set; }
    public bool? ProjectCapacities { get; set; }
    public List<PmProcessDto> Processes { get; set; }
    public List<PmProcessRuleDto> ProcessRules { get; set; }
    public List<PmDisciplineDto> Disciplines { get; set; }
    public List<PmHolidayDto> Holidays { get; set; }
    public Dictionary<string, string> PriorityLabels { get; set; }
    public List<PmDocumentTemplateDto> DocumentTemplates { get; set; }

    public List<PmProjectSourceDto> ProjectSources { get; set; }
}

public class PmProjectSourceDto
{
    public string Code { get; set; } public string Name { get; set; } public string Process { get; set; } public bool? Active { get; set; } public long? Order { get; set; }
}

public class PmProcessDto
{
    public string Code { get; set; }
    public string Name { get; set; }
    public string Kind { get; set; }
    public string Description { get; set; }

    public string EstimateMode { get; set; }
    public string TaskEstimate { get; set; }
    public bool? Testing { get; set; }
    public decimal? LimitBeforeApprovalHours { get; set; }
    public decimal? LimitOverEstimatePercent { get; set; }
    public bool? DeadlineRequired { get; set; }
    public bool? ProjectManagement { get; set; }

    public long? Order { get; set; }

    public string Billing { get; set; }
    public string Approval { get; set; }
    public bool? CustomerVisible { get; set; }
    public List<PmGateDto> Gates { get; set; }
}

public class PmGateDto { public string Code { get; set; } public string Name { get; set; } public long? Order { get; set; } public string Criteria { get; set; } }

public class PmProcessRuleDto
{
    public long? Order { get; set; }
    public string WorkKind { get; set; }
    public string CaseType { get; set; }
    public bool? OwnCompany { get; set; }
    public bool? FromErp { get; set; }
    public string Source { get; set; }
    public string Template { get; set; }
}

public class PmDisciplineDto { public string Code { get; set; } public string Name { get; set; } public string Color { get; set; } public decimal? DailyHours { get; set; } public long? Order { get; set; } }

public class PmHolidayDto { public DateTime Date { get; set; } public string Name { get; set; } }

public class PmDocumentTemplateDto { public string Code { get; set; } public string Name { get; set; } public string Kind { get; set; } public string Process { get; set; } public string NumberPrefix { get; set; } public string Body { get; set; } }

public class PmPersonDto { public string Name { get; set; } public string Discipline { get; set; } public DateTime? StartDate { get; set; } public decimal? DailyProjectHours { get; set; } }

public class PmFileDto
{
    [YamlMember(Alias = "_kind", ApplyNamingConventions = false)]
    public string Kind { get; set; }
    public List<PmProcessDto> Processes { get; set; }
    public List<PmDisciplineDto> Disciplines { get; set; }
    public List<PmHolidayDto> Holidays { get; set; }
    public List<PmProcessRuleDto> ProcessRules { get; set; }
    public Dictionary<string, string> PriorityLabels { get; set; }
    public List<PmPersonDto> People { get; set; }
    public List<PmDocumentTemplateDto> DocumentTemplates { get; set; }
    public List<PmProjectDto> Projects { get; set; }

    public List<PmVacationDto> Vacations { get; set; }

    public List<PmMeetingDto> Meetings { get; set; }
    public List<PmProposalDto> Proposals { get; set; }

    public List<PmDocumentDto> Documents { get; set; }
}

public class PmProjectDto
{

    public string Number { get; set; }
    public string Name { get; set; }
    public string Process { get; set; }

    public List<PmGateDto> ProcessGates { get; set; }

    public string Deputy { get; set; }
    public string Goal { get; set; }
    public string Sponsor { get; set; }

    public string MyNote { get; set; }
    public DateTime? PromisedDate { get; set; }
    public List<PmMilestoneDto> Milestones { get; set; }
    public List<PmTaskDto> Tasks { get; set; }
    public List<PmRiskDto> Risks { get; set; }
    public List<PmWeekDto> Weeks { get; set; }
    public List<PmAbsenceDto> Absences { get; set; }
    public PmReportingDto Reporting { get; set; }
    public List<PmMeetingDto> Meetings { get; set; }
    public List<PmProposalDto> Proposals { get; set; }
    public List<PmDocumentDto> Documents { get; set; }

    public List<PmEventDto> Events { get; set; }
}

public class PmMilestoneDto
{
    public string Code { get; set; } public string Name { get; set; } public string Kind { get; set; } public DateTime? Due { get; set; }
    public long? Order { get; set; } public DateTime? ReachedAt { get; set; } public string Criteria { get; set; } public string Harmonogram { get; set; }
    public DateTime? TargetDate { get; set; } public string ReachedBy { get; set; } public string ReservationNote { get; set; }

    public DateTime? CancelledAt { get; set; } public string CancelledBy { get; set; } public string CancelReason { get; set; }

    public List<PmGateItemDto> Items { get; set; }
}

public class PmGateItemDto { public long? Order { get; set; } public string Text { get; set; } public bool? Done { get; set; } public string DoneBy { get; set; } public DateTime? DoneAt { get; set; } }

public class PmTaskDto
{
    public string Key { get; set; } public string Name { get; set; } public string Priority { get; set; } public string Owner { get; set; }
    public List<string> CoOwners { get; set; } public string Discipline { get; set; } public string Milestone { get; set; }
    public DateTime? Start { get; set; } public DateTime? Due { get; set; } public DateTime? OriginalDue { get; set; } public decimal? Hours { get; set; } public decimal? Days { get; set; } public string Size { get; set; }
    public string Status { get; set; } public string StatusNote { get; set; } public string Description { get; set; } public string Deliverable { get; set; }
    public List<string> DependsOn { get; set; } public List<PmShiftDto> Shifts { get; set; }

    public List<PmStateEventDto> History { get; set; }
    public long? Order { get; set; } public DateTime? ClosedAt { get; set; } public string ClosedBy { get; set; } public string Source { get; set; } public string Reason { get; set; }

    public bool? Unseen { get; set; }

    public string MyNote { get; set; }

    public string WaitingKind { get; set; } public DateTime? WaitingUntil { get; set; } public string WaitingNote { get; set; }
    public string WaitingFor { get; set; } public string WaitingForCompany { get; set; } public string WaitingForTask { get; set; }
}

public class PmStateEventDto { public DateTime? At { get; set; } public string By { get; set; } public string From { get; set; } public string To { get; set; } public string Note { get; set; } public string Source { get; set; } }

public class PmShiftDto { public int Week { get; set; } public int? Year { get; set; } public DateTime? From { get; set; } public DateTime? To { get; set; } public string Reason { get; set; } public string Source { get; set; } }

public class PmRiskDto { public string Title { get; set; } public string Description { get; set; } public string Level { get; set; } public string Mitigation { get; set; } public string State { get; set; } public string Owner { get; set; } public string Source { get; set; } public string Reason { get; set; } }

public class PmWeekDto
{
    public int Week { get; set; } public int? Year { get; set; } public DateTime? Date { get; set; } public bool? Missing { get; set; } public string Note { get; set; }
    public List<string> Team { get; set; } public List<PmWeekRowDto> Rows { get; set; } public List<PmWeekRowDto> Precert { get; set; }
}

public class PmWeekRowDto
{
    public string Key { get; set; } public string Name { get; set; } public string Priority { get; set; } public string Responsible { get; set; }
    public string Term { get; set; } public string NewTerm { get; set; } public string Status { get; set; } public string Mark { get; set; }
    public string Reason { get; set; } public string StartWeek { get; set; } public string DueWeek { get; set; } public long? Shifts { get; set; }
}

public class PmAbsenceDto { public string Person { get; set; } public int Week { get; set; } public int? Year { get; set; } public string Kind { get; set; } }

public static class PlanImport
{
    public const string PmKind = "makej-pm";

    static bool Mine(Tenant row, Tenant t) => TenantConfig.Mine(row, t);

    public static Discipline DisciplineOf(AppDatabase db, Tenant t, string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var x = code.Trim();

        return TenantConfig.Of(t, db.DisciplineSet).Where(d => d.Code == x || d.Name == x).ToList()
            .OrderBy(d => d.Code == x ? 0 : 1).FirstOrDefault();
    }

    public static Case ProjectOf(AppDatabase db, Tenant t, PmProjectDto p)
    {
        var number = (p.Number ?? "").Trim(); var name = (p.Name ?? "").Trim();
        var all = Scope.TenantProjects(db, t, db.CaseSet);
        return (number != "" ? all.FirstOrDefault(c => c.Number == number) : null) ?? (name != "" ? all.FirstOrDefault(c => c.Name == name) : null);
    }

    static void ImportNote(AppDatabase db, Case c, WorkItem w, Employee who, string text)
    {
        var eid = who.Id;
        if (w != null)
        {

            var wid = w.Id;
            var p = db.WorkItemPersonalSet.Local.FirstOrDefault(x => x.WorkItem == w && x.Employee == who)
                ?? db.WorkItemPersonalSet.FirstOrDefault(x => x.WorkItem.Id == wid && x.Employee.Id == eid)
                ?? db.WorkItemPersonalSet.Add(new WorkItemPersonal { WorkItem = w, Employee = who, Tenant = w.Tenant, State = w.State ?? WorkItemState.OPEN, Progress = w.Progress, DueDate = w.DueDate?.Date, MyNote = "" });
            p.MyNote = YamlIo.Text(text).Trim();
            return;
        }
        var n = db.PersonalNoteSet.FirstOrDefault(x => x.Case != null && x.Case.Id == c.Id && x.Employee.Id == eid && x.AboutEmployee == null && x.AboutContact == null);
        n ??= db.PersonalNoteSet.Add(new PersonalNote { Case = c, Employee = who, Tenant = c?.Tenant, Text = "", Briefing = "" });
        n.Text = YamlIo.Text(text).Trim();
    }

    public static string TaskKey(WorkItem w) => string.IsNullOrEmpty(w.Code) ? w.Name : w.Code;

    internal static Employee PersonOf(AppDatabase db, Tenant t, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = name.Trim();
        Guid? id = t?.Id;
        var customer = TenantRole.CUSTOMER;
        return db.EmployeeSet.Where(e => (e.Name == n || e.ShortName == n) && (id == null || (e.Account == null
                ? (e.CurrentTenant != null && e.CurrentTenant.Id == id)
                : db.TenantMembershipSet.Any(m => m.Tenant.Id == id && m.User == e.Account && m.Role != customer))))
            .ToList().OrderBy(e => e.Name == n ? 0 : 1).FirstOrDefault();
    }

    public static CaseProcess TemplateOf(AppDatabase db, Tenant t, string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var x = code.Trim();

        return db.CaseProcessSet.Local.Concat(TenantConfig.Templates(t, db.CaseProcessSet).Where(p => p.Code == x || p.Name == x).ToList())
            .Where(p => p.IsTemplate && p.BasedOn == null && (p.Code == x || p.Name == x) && Mine(p.Tenant, t)).Distinct()
            .OrderBy(p => p.Code == x ? 0 : 1).FirstOrDefault();
    }

    public static Priority PriorityOf(string s)
    {
        switch ((s ?? "").Trim().ToUpperInvariant())
        {
            case "1*": case "CRITICAL": return Priority.CRITICAL;
            case "1": case "HIGH": return Priority.HIGH;
            case "2": case "MID": case "MEDIUM": return Priority.MID;
            case "3": case "LOW": return Priority.LOW;
            default: return Priority.NONE;
        }
    }

    public static WorkItemState StateOf(string s)
    {
        switch ((s ?? "").Trim().ToUpperInvariant())
        {
            case "IN_PROGRESS": return WorkItemState.IN_PROGRESS;
            case "WAITING": return WorkItemState.WAITING;
            case "DONE": return WorkItemState.DONE;
            case "CANCELED": case "CANCELLED": case "DISMISSED": return WorkItemState.DISMISSED;
            default: return WorkItemState.OPEN;
        }
    }

    public static int YearOfWeek(int week, DateTime reference)
    {
        var best = reference.Year; var bestDist = double.MaxValue;
        foreach (var y in new[] { reference.Year - 1, reference.Year, reference.Year + 1 })
        {
            if (week < 1 || week > ISOWeek.GetWeeksInYear(y)) continue;
            var dist = Math.Abs((ISOWeek.ToDateTime(y, week, DayOfWeek.Monday) - reference).TotalDays);
            if (dist < bestDist) { best = y; bestDist = dist; }
        }
        return best;
    }

    static string WeekText(string s) => string.IsNullOrWhiteSpace(s) ? "" : (s.Trim().StartsWith("KT", StringComparison.OrdinalIgnoreCase) ? s.Trim() : "KT" + s.Trim());

    public static void Settings(AppDatabase db, Tenant t, PlanSettingsDto d, ImportReport r, bool dry)
    {
        if (d == null) return;
        if (d.Modules != null && t != null)
        {
            r.Of("modules").InFile += d.Modules.Count;
            if (!dry) TenantModules.Initialize(t);
            foreach (var kv in d.Modules)
            {
                var key = kv.Key.Trim().ToLowerInvariant();
                if (!dry)
                {
                    if (key == "time") t.ModuleTime = kv.Value; else if (key == "helpdesk") t.ModuleHelpdesk = kv.Value;
                    else if (key == "billing") t.ModuleBilling = kv.Value; else if (key == "reports") t.ModuleReports = kv.Value;
                    else if (key == "plan") t.ModulePlan = kv.Value; else if (key == "meetings") t.ModuleMeetings = kv.Value;
                    else { r.Warnings.Add($"unknown module '{kv.Key}'"); continue; }
                }
                r.Count("modules", false);
            }
        }
        if (t != null && !dry)
        {
            if (d.DefaultWeeklyHours > 0) t.DefaultWeeklyHours = d.DefaultWeeklyHours; if (d.OverloadPercent > 0) t.OverloadPercent = d.OverloadPercent;
            if (d.SizeHoursS > 0) t.SizeHoursS = d.SizeHoursS; if (d.SizeHoursM > 0) t.SizeHoursM = d.SizeHoursM; if (d.SizeHoursL > 0) t.SizeHoursL = d.SizeHoursL;
            if (d.ApprovalStaleDays > 0) t.ApprovalStaleDays = d.ApprovalStaleDays;
            if (d.HelpdeskAiTriage.HasValue) t.TriageAutoOff = !d.HelpdeskAiTriage.Value;
            if (d.TimeMonthClose.HasValue) t.TimeMonthClose = d.TimeMonthClose.Value;
            if (d.MeetingFeedback.HasValue) t.MeetingFeedbackOff = !d.MeetingFeedback.Value;
            if (d.ProjectOverview.HasValue) t.PlanProjectOverview = d.ProjectOverview.Value;
            if (d.ProjectCapacities.HasValue) t.PlanProjectCapacities = d.ProjectCapacities.Value;
        }
        Disciplines(db, t, d.Disciplines, r, dry);
        Holidays(db, t, d.Holidays, r, dry);
        Processes(db, t, d.Processes, r, dry);
        if (!dry) db.SaveChanges();
        if (!dry)
        {

            foreach (var x in d.Processes ?? new List<PmProcessDto>())
            {
                var row = string.IsNullOrWhiteSpace(x.Code) ? null : TemplateOf(db, t, x.Code);
                if (row == null) continue;
                if (x.Testing.HasValue) row.Testing = x.Testing.Value;
                else if (string.Equals(x.Kind, "PRODUCT_DEV", StringComparison.OrdinalIgnoreCase)) row.Testing = false;
                if (x.CustomerVisible.HasValue) row.CustomerVisible = x.CustomerVisible.Value;
            }
            CaseProcesses.Normalize(db);
            db.SaveChanges();
        }
        Rules(db, t, d.ProcessRules, r, dry);
        PriorityLabels(db, t, d.PriorityLabels, r, dry);
        Templates(db, t, d.DocumentTemplates, r, dry);
        ProjectSources(db, t, d.ProjectSources, r, dry);
        if (!dry) db.SaveChanges();
    }

    static void ProjectSources(AppDatabase db, Tenant t, List<PmProjectSourceDto> list, ImportReport r, bool dry)
    {
        var made = new Dictionary<string, ProjectSource>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in list ?? new List<PmProjectSourceDto>())
        {
            r.Of("projectSources").InFile++;
            if (string.IsNullOrWhiteSpace(x.Code)) { r.Warnings.Add("a project source without a code"); continue; }
            var key = x.Code.Trim();
            var seen = made.TryGetValue(key, out var row);
            row ??= TenantConfig.Of(t, db.ProjectSourceSet).ToList().FirstOrDefault(p => string.Equals(p.Code, key, StringComparison.OrdinalIgnoreCase));
            r.Count("projectSources", row == null && !seen);
            if (dry) { made[key] = row; continue; }
            if (row == null) row = db.ProjectSourceSet.Add(new ProjectSource { Code = key, Tenant = t, Name = x.Name ?? key, Active = true });
            made[key] = row;
            if (x.Name != null) row.Name = x.Name;
            if (x.Active.HasValue) row.Active = x.Active.Value;
            if (x.Order.HasValue) row.Order = x.Order.Value;
            if (x.Process != null)
            {
                var process = YamlIo.Has(x.Process) ? TemplateOf(db, t, x.Process) : null;
                if (YamlIo.Has(x.Process) && process == null) r.Warnings.Add($"project source {key}: process '{x.Process}' is not among the process templates - left out");
                row.DefaultProcess = process;
            }
        }
    }

    static void Disciplines(AppDatabase db, Tenant t, List<PmDisciplineDto> list, ImportReport r, bool dry)
    {
        var made = new Dictionary<string, Discipline>();
        foreach (var x in list ?? new List<PmDisciplineDto>())
        {
            r.Of("disciplines").InFile++;
            if (string.IsNullOrWhiteSpace(x.Code)) { r.Warnings.Add("a discipline without a code"); continue; }
            var key = x.Code.Trim();
            var seen = made.TryGetValue(key, out var row);
            row ??= DisciplineOf(db, t, key);
            r.Count("disciplines", row == null && !seen);
            if (dry) { made[key] = row; continue; }
            if (row == null) row = db.DisciplineSet.Add(new Discipline { Code = key, Tenant = t, Name = x.Name ?? x.Code, Color = "" });
            made[key] = row;
            if (x.Name != null) row.Name = x.Name;
            if (x.Color != null) row.Color = x.Color;
            if (x.DailyHours.HasValue) row.DailyProjectHours = x.DailyHours.Value;
            if (x.Order.HasValue) row.Order = x.Order.Value;
        }
    }

    static void Holidays(AppDatabase db, Tenant t, List<PmHolidayDto> list, ImportReport r, bool dry)
    {
        var made = new Dictionary<DateTime, Holiday>();
        foreach (var x in list ?? new List<PmHolidayDto>())
        {
            r.Of("holidays").InFile++;
            var day = x.Date.Date;
            var seen = made.TryGetValue(day, out var row);
            row ??= TenantConfig.Of(t, db.HolidaySet).Where(h => h.Date == day).FirstOrDefault();
            r.Count("holidays", row == null && !seen);
            if (dry) { made[day] = row; continue; }
            if (row == null) made[day] = db.HolidaySet.Add(new Holiday { Date = day, Name = x.Name ?? "", Tenant = t });
            else { made[day] = row; if (x.Name != null) row.Name = x.Name; }
        }
    }

    static void Processes(AppDatabase db, Tenant t, List<PmProcessDto> list, ImportReport r, bool dry)
    {
        foreach (var x in list ?? new List<PmProcessDto>())
        {
            r.Of("processes").InFile++;
            if (string.IsNullOrWhiteSpace(x.Code)) { r.Warnings.Add("a process without a code"); continue; }
            var row = TemplateOf(db, t, x.Code);
            r.Count("processes", row == null);
            if (dry) continue;

            var pd = string.Equals(x.Kind, "PRODUCT_DEV", StringComparison.OrdinalIgnoreCase);
            if (row == null)
                row = db.CaseProcessSet.Add(new CaseProcess
                {
                    Code = x.Code.Trim(), Name = x.Name ?? x.Code, IsTemplate = true, Tenant = t, Description = "",
                    EstimateMode = EstimateMode.HOURS, Testing = !pd,
                    LimitBeforeApprovalHours = CaseProcesses.DefaultHoursBeforeApproval, LimitOverEstimatePercent = CaseProcesses.DefaultTolerancePercent,
                    DeadlineRequired = pd, ProjectManagement = pd,
                });
            if (x.Name != null) row.Name = x.Name;
            if (x.Description != null) row.Description = YamlIo.Text(x.Description);
            if (YamlIo.Has(x.EstimateMode)) row.EstimateMode = YamlIo.Code<EstimateMode>(x.EstimateMode) ?? row.EstimateMode;
            if (YamlIo.Has(x.TaskEstimate)) row.TaskEstimate = YamlIo.Code<TaskEstimateMode>(x.TaskEstimate) ?? row.TaskEstimate;
            if (x.Testing.HasValue) row.Testing = x.Testing.Value;
            if (x.LimitBeforeApprovalHours.HasValue) row.LimitBeforeApprovalHours = x.LimitBeforeApprovalHours.Value;
            if (x.LimitOverEstimatePercent.HasValue) row.LimitOverEstimatePercent = x.LimitOverEstimatePercent.Value;
            if (x.DeadlineRequired.HasValue) row.DeadlineRequired = x.DeadlineRequired.Value;
            if (x.ProjectManagement.HasValue) row.ProjectManagement = x.ProjectManagement.Value;
            if (x.Order.HasValue) row.Order = x.Order.Value;

            if (YamlIo.Has(x.Billing))
            {
                var billing = ProjectSettings.BillingByCode(x.Billing);
                if (billing == null) r.Warnings.Add($"process {x.Code}: unknown billing '{x.Billing}'");
                else { row.DefaultBilling = billing; if (!YamlIo.Has(x.Approval)) row.DefaultApproval = ProjectSettings.DefaultApproval(billing, null, null); }
            }
            if (YamlIo.Has(x.Approval))
            {
                var approval = YamlIo.Code<FinancialApproval>(x.Approval);
                if (approval == null) r.Warnings.Add($"process {x.Code}: unknown approval '{x.Approval}'"); else row.DefaultApproval = approval;
            }
            if (x.CustomerVisible.HasValue) row.CustomerVisible = x.CustomerVisible.Value;
            foreach (var g in x.Gates ?? new List<PmGateDto>())
            {
                var gate = row.Gates?.FirstOrDefault(y => y.Code == g.Code);
                if (gate == null) db.ProcessGateSet.Add(new ProcessGate { Process = row, Code = g.Code ?? "", Name = g.Name ?? "", Order = g.Order ?? 0, Criteria = YamlIo.Text(g.Criteria) ?? "" });
                else { if (g.Name != null) gate.Name = g.Name; if (g.Order.HasValue) gate.Order = g.Order.Value; if (g.Criteria != null) gate.Criteria = YamlIo.Text(g.Criteria); }
            }
        }
    }

    static void Rules(AppDatabase db, Tenant t, List<PmProcessRuleDto> list, ImportReport r, bool dry)
    {
        foreach (var x in list ?? new List<PmProcessRuleDto>())
        {
            r.Of("process rules").InFile++;
            var template = TemplateOf(db, t, x.Template);
            if (template == null && !dry) { r.Warnings.Add($"rule {x.Order}: template '{x.Template}' not found"); continue; }
            var order = x.Order ?? 0;
            var row = db.ProcessRuleSet.Local.Concat(TenantConfig.Of(t, db.ProcessRuleSet).Where(y => y.Order == order).ToList()).Distinct()
                .FirstOrDefault(y => y.Order == order && Mine(y.Tenant, t));
            r.Count("process rules", row == null);
            if (dry) continue;
            if (row == null) row = db.ProcessRuleSet.Add(new ProcessRule { Order = order, Tenant = t, WorkKind = "", CaseType = "", Source = "", Template = template });
            row.Template = template;
            if (x.WorkKind != null) row.WorkKind = x.WorkKind;
            if (x.CaseType != null) row.CaseType = x.CaseType;
            if (x.Source != null) row.Source = x.Source;
            row.OwnCompany = CaseProcesses.Condition(x.OwnCompany); row.FromErp = CaseProcesses.Condition(x.FromErp);
        }
    }

    static void PriorityLabels(AppDatabase db, Tenant t, Dictionary<string, string> labels, ImportReport r, bool dry)
    {
        foreach (var kv in labels ?? new Dictionary<string, string>())
        {
            r.Of("priority labels").InFile++;
            var p = PriorityOf(kv.Key) is var mappedPriority && mappedPriority != Priority.NONE ? mappedPriority : YamlIo.Code<Priority>(kv.Key);
            if (p == null) { r.Warnings.Add($"unknown priority '{kv.Key}'"); continue; }
            var pid = p.Id;
            var row = db.PriorityLabelSet.Local.Concat(TenantConfig.Of(t, db.PriorityLabelSet).Where(x => x.Priority.Id == pid).ToList()).Distinct()
                .FirstOrDefault(x => x.Priority != null && x.Priority.Id == pid && Mine(x.Tenant, t));
            r.Count("priority labels", row == null);
            if (dry) continue;
            if (row == null) db.PriorityLabelSet.Add(new PriorityLabel { Priority = p, Label = kv.Value ?? "", Tenant = t });
            else row.Label = kv.Value ?? "";
        }
    }

    static void Templates(AppDatabase db, Tenant t, List<PmDocumentTemplateDto> list, ImportReport r, bool dry)
    {
        foreach (var x in list ?? new List<PmDocumentTemplateDto>())
        {
            r.Of("document templates").InFile++;
            var key = YamlIo.Has(x.Code) ? x.Code.Trim() : (x.Name ?? "").Trim();
            if (key == "") continue;
            var row = db.DocumentTemplateSet.Local.Concat(TenantConfig.Of(t, db.DocumentTemplateSet).Where(d => d.Code == key || d.Name == key).ToList()).Distinct()
                .FirstOrDefault(d => (d.Code == key || d.Name == key) && Mine(d.Tenant, t));
            r.Count("document templates", row == null);
            if (dry) continue;
            if (row == null) row = db.DocumentTemplateSet.Add(new DocumentTemplate { Code = key, Name = x.Name ?? key, Tenant = t, Kind = "", NumberPrefix = "", Body = "" });
            if (x.Name != null) row.Name = x.Name;
            if (x.Kind != null) row.Kind = x.Kind;
            if (x.NumberPrefix != null) row.NumberPrefix = x.NumberPrefix;
            if (x.Body != null) row.Body = YamlIo.Text(x.Body);
            if (YamlIo.Has(x.Process)) row.Process = TemplateOf(db, t, x.Process);
        }
    }

    public static PlanSettingsDto ExportSettings(AppDatabase db, Tenant t)
    {
        var processes = TenantConfig.Templates(t, db.CaseProcessSet).ToList()
            .OrderBy(p => p.Order).ToList();
        var dto = new PlanSettingsDto
        {
            Modules = new Dictionary<string, bool>
            {
                ["time"] = TenantModules.On(t, TenantModule.Time), ["helpdesk"] = TenantModules.On(t, TenantModule.Helpdesk),
                ["billing"] = TenantModules.On(t, TenantModule.Billing), ["reports"] = TenantModules.On(t, TenantModule.Reports),
                ["plan"] = TenantModules.On(t, TenantModule.Plan), ["meetings"] = TenantModules.On(t, TenantModule.Meetings),
            },
            DefaultWeeklyHours = t?.DefaultWeeklyHours, OverloadPercent = t?.OverloadPercent,
            SizeHoursS = t?.SizeHoursS, SizeHoursM = t?.SizeHoursM, SizeHoursL = t?.SizeHoursL,
            ApprovalStaleDays = t?.ApprovalStaleDays,
            HelpdeskAiTriage = t == null ? (bool?)null : !t.TriageAutoOff,
            TimeMonthClose = t?.TimeMonthClose,
            MeetingFeedback = t == null ? (bool?)null : !t.MeetingFeedbackOff,
            ProjectOverview = t?.PlanProjectOverview,
            ProjectCapacities = t?.PlanProjectCapacities,
            Processes = processes.Select(p => new PmProcessDto
            {
                Code = p.Code, Name = p.Name, Description = p.Description, EstimateMode = p.EstimateMode?.Code, TaskEstimate = p.TaskEstimate?.Code, Testing = p.Testing,
                LimitBeforeApprovalHours = p.LimitBeforeApprovalHours, LimitOverEstimatePercent = p.LimitOverEstimatePercent, DeadlineRequired = p.DeadlineRequired,
                ProjectManagement = p.ProjectManagement, Order = p.Order != 0 ? p.Order : (long?)null,
                Billing = p.DefaultBilling?.Code, Approval = p.DefaultApproval?.Code, CustomerVisible = p.CustomerVisible,
                Gates = (p.Gates ?? new List<ProcessGate>()).OrderBy(g => g.Order).Select(g => new PmGateDto { Code = g.Code, Name = g.Name, Order = g.Order, Criteria = g.Criteria }).ToList(),
            }).ToList(),
            ProcessRules = TenantConfig.Of(t, db.ProcessRuleSet).ToList().OrderBy(r => r.Order).Select(r => new PmProcessRuleDto
                { Order = r.Order, WorkKind = r.WorkKind, CaseType = r.CaseType, OwnCompany = CaseProcesses.Flag(r.OwnCompany), FromErp = CaseProcesses.Flag(r.FromErp), Source = r.Source, Template = r.Template?.Code }).ToList(),
            Disciplines = TenantConfig.Of(t, db.DisciplineSet).ToList().OrderBy(d => d.Order).Select(d => new PmDisciplineDto { Code = d.Code, Name = d.Name, Color = d.Color, DailyHours = d.DailyProjectHours, Order = d.Order }).ToList(),
            Holidays = TenantConfig.Of(t, db.HolidaySet).ToList().OrderBy(h => h.Date).Select(h => new PmHolidayDto { Date = h.Date, Name = h.Name }).ToList(),
            PriorityLabels = TenantConfig.Of(t, db.PriorityLabelSet).ToList().GroupBy(x => x.Priority.Code).ToDictionary(g => g.Key, g => g.First().Label),
            DocumentTemplates = TenantConfig.Of(t, db.DocumentTemplateSet).ToList().Select(x => new PmDocumentTemplateDto { Code = x.Code, Name = x.Name, Kind = x.Kind, NumberPrefix = x.NumberPrefix, Process = x.Process?.Code, Body = x.Body }).ToList(),

            ProjectSources = TenantConfig.Of(t, db.ProjectSourceSet).ToList().OrderBy(x => x.Order).Select(x => new PmProjectSourceDto
                { Code = x.Code, Name = x.Name, Process = x.DefaultProcess?.Code, Active = x.Active, Order = x.Order }).ToList(),
        };
        if (dto.ProjectSources.Count == 0) dto.ProjectSources = null;

        dto.DocumentTemplates = dto.DocumentTemplates.Where(x => x.Kind != DocumentChoices.SummaryEn).ToList();
        return dto;
    }

    public sealed class Options { public string FileName = ""; public bool DryRun; public DateTime Reference = DateTime.Today; }

    public static ImportReport Run(AppDatabase db, Tenant t, string yaml, Options o = null)
    {
        o ??= new Options();
        var r = new ImportReport { DryRun = o.DryRun, FileName = o.FileName ?? "" };
        var d = YamlIo.Parse<PmFileDto>(yaml, PmKind, "Settings go through Import settings, customers and projects through Import data.", out var error);
        if (d == null) { r.Refused = true; r.Errors.Add(error); return r; }
        d.Projects ??= new List<PmProjectDto>();
        foreach (var p in d.Projects)
        {
            var name = (p.Name ?? "").Trim();
            if (name == "" && string.IsNullOrWhiteSpace(p.Number)) { r.Errors.Add("a project without a name"); continue; }
            if (ProjectOf(db, t, p) == null)
                r.Errors.Add($"project '{p.Number} {name}' not found - import the data (customers, products, projects; closed projects too) first");
            foreach (var x in p.Tasks ?? new List<PmTaskDto>()) if (string.IsNullOrWhiteSpace(x.Key) && string.IsNullOrWhiteSpace(x.Name)) r.Errors.Add($"{name}: a task without a key and a name");
        }
        if (r.Errors.Count > 0) { r.Refused = true; return r; }

        WorkItems.Importing = true;
        var touched = new List<Case>();
        try
        {
            Settings(db, t, new PlanSettingsDto { Processes = d.Processes, ProcessRules = d.ProcessRules, Disciplines = d.Disciplines, Holidays = d.Holidays, PriorityLabels = d.PriorityLabels, DocumentTemplates = d.DocumentTemplates }, r, o.DryRun);
            foreach (var x in d.People ?? new List<PmPersonDto>())
            {
                r.Of("people").InFile++;
                var person = PersonOf(db, t, x.Name);
                if (person == null) { r.Warnings.Add($"person '{x.Name}' not found (import settings first)"); continue; }
                r.Count("people", false);
                if (o.DryRun) continue;
                if (YamlIo.Has(x.Discipline)) person.Discipline = DisciplineOf(db, t, x.Discipline) ?? person.Discipline;
                if (x.StartDate.HasValue) person.StartDate = x.StartDate.Value.Date;
                if (x.DailyProjectHours.HasValue) person.DailyProjectHours = x.DailyProjectHours.Value;
                if (person.CurrentTenant == null && person.Account == null && t != null) person.CurrentTenant = t;
            }
            if (!o.DryRun) db.SaveChanges();
            ProjectRecords.Vacations(db, t, d.Vacations, r, o.DryRun);

            ProjectRecords.Meetings(db, t, null, d.Meetings, r, o.DryRun);

            foreach (var p in d.Projects) ProjectRecords.Meetings(db, t, ProjectOf(db, t, p), p.Meetings, r, o.DryRun);
            if (!o.DryRun) db.SaveChanges();
            foreach (var p in d.Projects)
            {
                var c = ProjectOf(db, t, p);
                touched.Add(c);
                Project(db, t, c, p, r, o);
                if (!o.DryRun) db.SaveChanges();
                ProjectRecords.Import(db, t, c, p, r, o.DryRun);
            }
            ProjectRecords.ProposalsOf(db, t, null, d.Proposals, r, o.DryRun);
            ProjectRecords.Documents(db, t, null, d.Documents, r, o.DryRun);
        }
        finally { WorkItems.Importing = false; }
        if (!o.DryRun && CaseProcesses.Normalize(db) > 0) db.SaveChanges();

        if (!o.DryRun)
            foreach (var c in touched.Where(x => x.Process != null && x.Process.ProjectManagement))
            {
                try { ProjectPlan.Recalculate(db, c, DateTime.Today); db.SaveChanges(); r.Notes.Add(ProjectWatch.Run(db, c, DateTime.Now)); }
                catch (Exception ex) { r.Warnings.Add($"{c.Name}: plan not recalculated - {ex.Message}"); }
            }
        App.Log.Info($"Plan import ({r.FileName}): " + r.Message("Plan", SettingsImport.Label(t)));
        return r;
    }

    static void Project(AppDatabase db, Tenant t, Case c, PmProjectDto p, ImportReport r, Options o)
    {
        var dry = o.DryRun;

        var template = TemplateOf(db, t, p.Process);
        if (template != null && !dry)
        {

            if (c.Process == null || (template.ProjectManagement && c.Process.IsTemplate && c.Process.BasedOn == null && c.Process.Id == template.Id))
            { c.Process = template.ProjectManagement ? CaseProcesses.CopyFor(db, c, template) : template; CaseEvents.Record(db, c, CaseEventKind.PROCESS, "", c.Process.Name, "import", "IMPORT"); }

            var tid = template.Id;
            if (!db.ProcessRuleSet.Any(x => x.Template.Id == tid))
                db.ProcessRuleSet.Add(new ProcessRule { Tenant = t, Order = 1, Template = template, WorkKind = "", CaseType = "", Source = "" });
        }
        if (!dry)
        {
            if (p.Goal != null) c.Goal = YamlIo.Text(p.Goal).Trim();
            if (p.Sponsor != null) c.Sponsor = p.Sponsor;
            if (YamlIo.Has(p.MyNote) && c.Owner != null) ImportNote(db, c, null, c.Owner, p.MyNote);
            if (p.PromisedDate.HasValue) c.PromisedDate = p.PromisedDate.Value.Date;
            if (YamlIo.Has(p.Deputy)) { var deputy = PersonOf(db, t, p.Deputy); if (deputy != null) c.Deputy = deputy; else r.Warnings.Add($"{c.Name}: deputy '{p.Deputy}' not found"); }
        }

        if (p.ProcessGates != null)
        {
            if (!dry) db.SaveChanges();
            var own = c.Process != null && !c.Process.IsTemplate && c.Process.BasedOn != null ? c.Process : null;
            if (own == null && p.ProcessGates.Count > 0) r.Warnings.Add($"{c.Name}: processGates left out - the project has no own process");
            else if (own != null)
                foreach (var g in p.ProcessGates)
                {
                    r.Of("project gates").InFile++;
                    var gate = (own.Gates ?? new List<ProcessGate>()).FirstOrDefault(y => y.Code == g.Code);
                    r.Count("project gates", gate == null);
                    if (dry) continue;
                    if (gate == null) db.ProcessGateSet.Add(new ProcessGate { Process = own, Code = g.Code ?? "", Name = g.Name ?? "", Order = g.Order ?? 0, Criteria = YamlIo.Text(g.Criteria) ?? "" });
                    else { if (g.Name != null) gate.Name = g.Name; if (g.Order.HasValue) gate.Order = g.Order.Value; if (g.Criteria != null) gate.Criteria = YamlIo.Text(g.Criteria); }
                }
        }

        var cid = c.Id;
        var milestones = db.MilestoneSet.Where(m => m.Case.Id == cid).ToList();
        foreach (var x in p.Milestones ?? new List<PmMilestoneDto>())
        {
            r.Of("milestones").InFile++;
            var m = milestones.FirstOrDefault(y => y.Code == x.Code);
            r.Count("milestones", m == null);
            if (dry) continue;
            if (m == null) { m = db.MilestoneSet.Add(new Milestone { Case = c, Tenant = c.Tenant, Code = x.Code ?? "", Name = x.Name ?? "", ReachedBy = "", ReservationNote = "", Criteria = "", Schedule = "", CancelledBy = "", CancelReason = "" }); milestones.Add(m); }
            if (x.Name != null) m.Name = x.Name;
            m.Kind = string.Equals(x.Kind, "GATE", StringComparison.OrdinalIgnoreCase) ? MilestoneKind.GATE : string.Equals(x.Kind, "EVENT", StringComparison.OrdinalIgnoreCase) ? MilestoneKind.EVENT : MilestoneKind.MILESTONE;
            if (x.Due.HasValue) m.DueDate = x.Due.Value.Date;
            if (x.Order.HasValue) m.Order = x.Order.Value;
            if (x.ReachedAt.HasValue && !m.ReachedAt.HasValue) { m.ReachedAt = x.ReachedAt.Value; m.ReachedBy = YamlIo.Has(x.ReachedBy) ? x.ReachedBy : "import"; }
            if (x.TargetDate.HasValue) m.TargetDate = x.TargetDate.Value.Date;
            if (x.ReservationNote != null) m.ReservationNote = YamlIo.Text(x.ReservationNote);

            if (x.CancelledAt.HasValue)
            {
                m.CancelledAt = x.CancelledAt.Value;
                m.CancelledBy = YamlIo.Has(x.CancelledBy) ? x.CancelledBy : "import";
                m.CancelReason = YamlIo.Text(x.CancelReason) ?? "";
            }
            if (x.Criteria != null)
            {
                m.Criteria = YamlIo.Text(x.Criteria);

                if (x.Items == null && m.Kind == MilestoneKind.GATE && (m.Items == null || m.Items.Count == 0))
                {
                    var order = 0;
                    foreach (var line in Gates.CriteriaLines(m.Criteria))
                        db.GateItemSet.Add(new GateItem { Milestone = m, Text = line, Order = ++order, Done = m.ReachedAt.HasValue, DoneBy = m.ReachedAt.HasValue ? "import" : "", DoneAt = m.ReachedAt });
                }
            }
            if (x.Harmonogram != null) m.Schedule = YamlIo.Text(x.Harmonogram);
        }
        if (!dry) db.SaveChanges();

        var tasks = db.WorkItemSet.Where(w => w.Case.Id == cid && w.Kind == WorkItemKind.WORK).ToList();
        var byCode = new Dictionary<string, WorkItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var w in tasks.Where(w => !string.IsNullOrEmpty(w.Name) && string.IsNullOrEmpty(w.Code))) byCode[w.Name] = w;
        foreach (var w in tasks.Where(w => !string.IsNullOrEmpty(w.Code))) byCode[w.Code] = w;
        string KeyOf(PmTaskDto x) => (YamlIo.Has(x.Key) ? x.Key : x.Name).Trim();
        foreach (var x in p.Tasks ?? new List<PmTaskDto>())
        {
            r.Of("tasks").InFile++;
            var key = KeyOf(x);
            byCode.TryGetValue(key, out var w);
            r.Count("tasks", w == null);
            if (dry) continue;
            if (w == null)
            {
                w = db.WorkItemSet.Add(new WorkItem
                {
                    Kind = WorkItemKind.WORK, State = WorkItemState.OPEN, Case = c, Tenant = c.Tenant, Product = c.Product, Company = c.Company, Code = YamlIo.Has(x.Key) ? key : "",
                    Name = x.Name ?? key, Title = x.Name ?? key, Key = "", Source = "IMPORT", Reason = "", ClosedBy = "", Subject = "", Message = "", SenderEmail = "", Body = "",
                    Priority = Priority.NONE, WaitingKind = WaitingKind.NONE, Severity = Severity.INFO,
                });
                byCode[key] = w;
            }
            if (x.Name != null) { w.Name = x.Name; w.Title = x.Name; }
            if (x.Priority != null) w.Priority = PriorityOf(x.Priority);
            if (x.Owner != null) w.Assignee = PersonOf(db, t, x.Owner);
            if (x.Discipline != null) w.Discipline = DisciplineOf(db, t, x.Discipline);
            if (x.Milestone != null) w.Milestone = milestones.FirstOrDefault(m => m.Code == x.Milestone);
            if (x.Start.HasValue) w.StartDate = x.Start.Value.Date;
            if (x.Due.HasValue) w.DueDate = x.Due.Value.Date;
            if (x.OriginalDue.HasValue) w.OriginalDueDate = x.OriginalDue.Value.Date;
            if (x.Hours.HasValue) w.EstimatedHours = x.Hours.Value;
            if (x.Days.HasValue) w.EstimateDays = x.Days.Value;
            if (YamlIo.Has(x.Size)) w.EstimateSize = YamlIo.Code<TaskSize>(x.Size) ?? w.EstimateSize;
            if (x.Status != null)
            {
                var st = StateOf(x.Status);
                if (w.State != st)
                {
                    var was = w.State;
                    w.State = st; WorkItems.StateSetByImport(w); if (!WorkItems.IsOpen(st)) { w.ClosedAt = w.ClosedAt ?? w.DueDate ?? DateTime.Now; w.ClosedBy = "import"; }

                    if (x.History == null) WorkItemHistory.Imported(db, w, was, st, YamlIo.Text(x.StatusNote));
                }
            }
            if (x.StatusNote != null) w.StatusNote = YamlIo.Text(x.StatusNote);
            if (x.Description != null) w.Body = YamlIo.Text(x.Description);
            if (x.Deliverable != null) w.Deliverable = x.Deliverable;
            if (x.Order.HasValue) w.Order = x.Order.Value;
            if (x.ClosedAt.HasValue) w.ClosedAt = x.ClosedAt;
            if (x.ClosedBy != null) w.ClosedBy = x.ClosedBy;
            if (YamlIo.Has(x.Source)) w.Source = x.Source;
            if (x.Reason != null) w.Reason = x.Reason;

            if (x.Unseen == true) w.SeenAt = null; else if (!w.SeenAt.HasValue) w.SeenAt = DateTime.Now;
            if (YamlIo.Has(x.MyNote) && w.Assignee != null) ImportNote(db, w.Case, w, w.Assignee, x.MyNote);
            if (YamlIo.Has(x.WaitingKind)) w.WaitingKind = YamlIo.Code<WaitingKind>(x.WaitingKind) ?? w.WaitingKind;
            if (x.WaitingUntil.HasValue) w.WaitingUntil = x.WaitingUntil.Value.Date;
            if (x.WaitingNote != null) w.WaitingNote = YamlIo.Text(x.WaitingNote);
            if (YamlIo.Has(x.WaitingFor)) w.WaitingForEmployee = PersonOf(db, t, x.WaitingFor);
            if (YamlIo.Has(x.WaitingForCompany))
            {
                var wc = x.WaitingForCompany.Trim();
                w.WaitingForCompany = Scope.TenantCompanies(db, t, db.CompanySet).FirstOrDefault(y => y.Name == wc);
                if (w.WaitingForCompany == null) r.Warnings.Add($"{key}: waiting for company '{wc}' not found");
            }
        }
        if (!dry) db.SaveChanges();
        if (!dry)
            foreach (var x in p.Tasks ?? new List<PmTaskDto>())
            {
                var w = byCode[KeyOf(x)];
                if (YamlIo.Has(x.WaitingForTask) && byCode.TryGetValue(x.WaitingForTask.Trim(), out var waitingFor)) w.WaitingForItem = waitingFor;
                if (x.DependsOn != null)
                {
                    w.DependsOn ??= new List<WorkItem>();
                    foreach (var k in x.DependsOn) if (byCode.TryGetValue(k.Trim(), out var dep) && !w.DependsOn.Any(y => y.Id == dep.Id)) w.DependsOn.Add(dep);
                }
                if (x.CoOwners != null)
                {

                    w.CoOwnerPeople ??= new List<Employee>();
                    foreach (var n in x.CoOwners)
                    {
                        r.Of("co-owners").InFile++;
                        var e = PersonOf(db, t, n);
                        if (e == null) { r.Warnings.Add($"{w.Code}: co-owner '{n}' not found"); continue; }
                        var isNew = !w.CoOwnerPeople.Any(y => y.Id == e.Id);
                        if (isNew) w.CoOwnerPeople.Add(e);
                        r.Count("co-owners", isNew);
                    }
                    w.CoOwnersNotified = WorkItems.CoOwnerIds(w);
                }
                foreach (var s in x.Shifts ?? new List<PmShiftDto>())
                {
                    r.Of("shifts").InFile++;
                    var from = s.From?.Date; var to = s.To?.Date;
                    var year = s.Year ?? YearOfWeek(s.Week, from ?? to ?? o.Reference);
                    var wid = w.Id;
                    var exists = db.WorkItemShiftSet.Any(y => y.WorkItem.Id == wid && y.IsoWeek == s.Week && y.FromDate == from && y.ToDate == to);
                    r.Count("shifts", !exists);
                    if (exists) continue;
                    db.WorkItemShiftSet.Add(new WorkItemShift { WorkItem = w, Tenant = c.Tenant, IsoWeek = s.Week, IsoYear = year, FromDate = from, ToDate = to, Reason = YamlIo.Text(s.Reason) ?? "", Source = YamlIo.Has(s.Source) ? s.Source : "IMPORT" });
                    if (!w.OriginalDueDate.HasValue && from.HasValue) w.OriginalDueDate = from;
                }
                WorkItemHistory.Import(db, w, x.History, r, false);
            }
        else foreach (var x in p.Tasks ?? new List<PmTaskDto>()) { r.Of("shifts").InFile += x.Shifts?.Count ?? 0; r.Of("task history").InFile += x.History?.Count ?? 0; }

        var risks = db.RiskSet.Where(x => x.Case.Id == cid).ToList();
        foreach (var x in p.Risks ?? new List<PmRiskDto>())
        {
            r.Of("risks").InFile++;
            var row = risks.FirstOrDefault(y => y.Title == x.Title);
            r.Count("risks", row == null);
            if (dry) continue;
            if (row == null) { row = db.RiskSet.Add(new Risk { Case = c, Tenant = c.Tenant, Title = x.Title ?? "", Description = "", Mitigation = "", Source = "IMPORT", Reason = "", State = RiskState.OPEN }); risks.Add(row); }
            if (x.Description != null) row.Description = YamlIo.Text(x.Description);
            if (x.Mitigation != null) row.Mitigation = YamlIo.Text(x.Mitigation);
            var lv = (x.Level ?? "").Trim().ToUpperInvariant();
            row.Level = lv == "CRITICAL" ? RiskLevel.CRITICAL : lv == "HIGH" ? RiskLevel.HIGH : lv == "LOW" ? RiskLevel.LOW : RiskLevel.MEDIUM;
            if (YamlIo.Has(x.State)) row.State = YamlIo.Code<RiskState>(x.State) ?? row.State;
            if (x.Owner != null) row.Owner = PersonOf(db, t, x.Owner);
            if (YamlIo.Has(x.Source)) row.Source = x.Source;
            if (x.Reason != null) row.Reason = YamlIo.Text(x.Reason);
        }

        foreach (var x in p.Weeks ?? new List<PmWeekDto>())
        {
            r.Of("weeks").InFile++;
            var year = x.Year ?? YearOfWeek(x.Week, o.Reference);
            var week = db.ActionWeekSet.Where(y => y.Case.Id == cid && y.IsoYear == year && y.IsoWeek == x.Week).FirstOrDefault();
            r.Count("weeks", week == null);
            if (dry) { r.Of("week rows").InFile += (x.Rows?.Count ?? 0) + (x.Precert?.Count ?? 0); continue; }
            if (week != null) continue;
            week = db.ActionWeekSet.Add(new ActionWeek
            {
                Case = c, Tenant = c.Tenant, IsoYear = year, IsoWeek = x.Week, Date = x.Date ?? PlanCalendar.IsoMonday(year, x.Week).AddDays(4),
                Missing = x.Missing ?? false, Note = YamlIo.Text(x.Note) ?? "", Team = string.Join("\n", (x.Team ?? new List<string>()).Select(s => s.Replace("|", " · ").Trim(' ', '·'))),
            });
            var order = 0;
            void Row(PmWeekRowDto y, ActionRowKind kind)
            {
                r.Of("week rows").InFile++; r.Count("week rows", true);
                db.ActionWeekRowSet.Add(new ActionWeekRow
                {
                    Week = week, Order = ++order, Kind = kind, Code = y.Key ?? "", Name = y.Name ?? "", Priority = y.Priority ?? "", Responsible = y.Responsible ?? "",
                    Term = WeekText(y.Term), NewTerm = WeekText(y.NewTerm), Status = YamlIo.Text(y.Status) ?? "", Mark = y.Mark ?? "", Reason = YamlIo.Text(y.Reason) ?? "",
                    StartWeek = WeekText(y.StartWeek), DueWeek = WeekText(y.DueWeek), Shifts = y.Shifts ?? 0,
                });
            }
            foreach (var y in x.Rows ?? new List<PmWeekRowDto>()) Row(y, ActionRowKind.NORMAL);
            foreach (var y in x.Precert ?? new List<PmWeekRowDto>()) Row(y, ActionRowKind.PRECERT);
        }

        foreach (var x in p.Absences ?? new List<PmAbsenceDto>())
        {
            r.Of("absences").InFile++;
            var e = PersonOf(db, t, x.Person);
            if (e == null) { r.Warnings.Add($"absence: person '{x.Person}' not found"); continue; }
            var year = x.Year ?? YearOfWeek(x.Week, o.Reference);
            var monday = PlanCalendar.IsoMonday(year, x.Week); var friday = monday.AddDays(4);
            var eid = e.Id;
            var exists = db.VacationSet.Any(v => v.Employee.Id == eid && v.DateFrom == monday);
            r.Count("absences", !exists);
            if (dry || exists) continue;
            var kind = (x.Kind ?? "").Trim().ToUpperInvariant();
            db.VacationSet.Add(new Vacation { Employee = e, DateFrom = monday, DateTo = friday, Days = 5, Hours = 40, Name = $"KT{x.Week}/{year}",
                Kind = kind == "SICK" ? AbsenceKind.SICK : kind == "OTHER" ? AbsenceKind.OTHER : AbsenceKind.VACATION });
        }
    }
}

public static class PlanExport
{
    static string P(Priority p) => p == Priority.CRITICAL ? "1*" : p == Priority.HIGH ? "1" : p == Priority.MID ? "2" : p == Priority.LOW ? "3" : null;

    static string S(WorkItemState s) => s == WorkItemState.DISMISSED ? "CANCELED" : s == WorkItemState.OPEN ? "TODO" : s?.Code;

    static string Null(string s) => string.IsNullOrEmpty(s) ? null : s;

    public static string Run(AppDatabase db, IBusinessContext ctx) =>
        Run(db, TenantContext.Current(db, ctx), Scope.Projects(db, ctx, db.CaseSet).ToList());

    public static string RunForTenant(AppDatabase db, Tenant tenant) => Run(db, tenant, Scope.TenantProjects(db, tenant, db.CaseSet).ToList());

    static string Run(AppDatabase db, Tenant tenant, List<Case> scoped)
    {
        var cases = Cases(db, scoped);

        var settings = PlanImport.ExportSettings(db, tenant);
        var file = new PmFileDto
        {
            Kind = PlanImport.PmKind, Projects = new List<PmProjectDto>(),
            Processes = settings.Processes, ProcessRules = settings.ProcessRules, Disciplines = settings.Disciplines, Holidays = settings.Holidays,
            PriorityLabels = settings.PriorityLabels, DocumentTemplates = settings.DocumentTemplates,
        };
        var people = new Dictionary<Guid, Employee>();
        foreach (var c in cases)
        {
            var cid = c.Id;
            var work = WorkItemKind.WORK;
            var tasks = db.WorkItemSet.Where(w => w.Case.Id == cid && w.Kind == work).ToList().OrderBy(w => w.Code).ThenBy(w => w.Name).ToList();
            foreach (var w in tasks)
            {
                if (w.Assignee != null) people[w.Assignee.Id] = w.Assignee;
                foreach (var e in w.CoOwnerPeople ?? new List<Employee>())
                    if (e != null) people[e.Id] = e;
            }
            var own = c.Process != null && !c.Process.IsTemplate && c.Process.BasedOn != null ? c.Process : null;
            var dto = new PmProjectDto
            {
                Number = Null(c.Number), Name = c.Name, Process = c.Process?.BasedOn?.Code ?? c.Process?.Code, Goal = c.Goal, Sponsor = c.Sponsor, PromisedDate = c.PromisedDate,
                Deputy = c.Deputy?.Name,
                ProcessGates = own == null ? null : (own.Gates ?? new List<ProcessGate>()).OrderBy(g => g.Order).Select(g => new PmGateDto { Code = g.Code, Name = g.Name, Order = g.Order, Criteria = g.Criteria }).ToList(),
                Milestones = db.MilestoneSet.Where(m => m.Case.Id == cid).ToList().OrderBy(m => m.Order).ThenBy(m => m.DueDate).Select(m => new PmMilestoneDto
                {
                    Code = m.Code, Name = m.Name, Kind = m.Kind?.Code, Due = m.DueDate, Order = m.Order, ReachedAt = m.ReachedAt, Criteria = m.Criteria, Harmonogram = m.Schedule,
                    TargetDate = m.TargetDate, ReachedBy = Null(m.ReachedBy), ReservationNote = Null(m.ReservationNote),
                    CancelledAt = m.CancelledAt, CancelledBy = m.CancelledAt.HasValue ? Null(m.CancelledBy) : null, CancelReason = m.CancelledAt.HasValue ? Null(m.CancelReason) : null,
                    Items = ProjectRecords.GateItems(db, m),
                }).ToList(),
                Tasks = tasks.Select(w => new PmTaskDto
                {
                    Key = Null(w.Code), Name = w.Name, Priority = P(w.Priority), Owner = w.Assignee?.Name,
                    CoOwners = (w.CoOwnerPeople ?? new List<Employee>()).Where(e => e != null).Select(e => e.Name).OrderBy(n => n).ToList(),
                    Discipline = w.Discipline?.Code, Milestone = w.Milestone?.Code, Start = w.StartDate, Due = w.DueDate, OriginalDue = w.OriginalDueDate,
                    Hours = w.EstimatedHours, Days = w.EstimateDays > 0 ? w.EstimateDays : (decimal?)null, Size = w.EstimateSize == null || w.EstimateSize == TaskSize.NONE ? null : w.EstimateSize.Code, Status = S(w.State), StatusNote = w.StatusNote, Description = w.Body, Deliverable = w.Deliverable,
                    DependsOn = (w.DependsOn ?? new List<WorkItem>()).Select(PlanImport.TaskKey).OrderBy(k => k).ToList(),
                    Shifts = db.WorkItemShiftSet.Where(s => s.WorkItem.Id == w.Id).OrderBy(s => s.CreatedDate).ToList()
                        .Select(s => new PmShiftDto { Week = (int)s.IsoWeek, Year = (int)s.IsoYear, From = s.FromDate, To = s.ToDate, Reason = s.Reason, Source = Null(s.Source) }).ToList(),
                    History = WorkItemHistory.Export(db, w),
                    Order = w.Order != 0 ? w.Order : (long?)null, ClosedAt = w.ClosedAt, ClosedBy = Null(w.ClosedBy), Source = Null(w.Source), Reason = Null(w.Reason),
                    WaitingKind = w.WaitingKind == null || w.WaitingKind == WaitingKind.NONE ? null : w.WaitingKind.Code, WaitingUntil = w.WaitingUntil, WaitingNote = Null(w.WaitingNote),
                    WaitingFor = w.WaitingForEmployee?.Name, WaitingForCompany = w.WaitingForCompany?.Name, WaitingForTask = w.WaitingForItem == null ? null : PlanImport.TaskKey(w.WaitingForItem),
                }).ToList(),
                Risks = db.RiskSet.Where(r => r.Case.Id == cid).ToList().OrderBy(r => r.CreatedDate).Select(r => new PmRiskDto { Title = r.Title, Description = r.Description, Level = r.Level?.Code, Mitigation = r.Mitigation, State = r.State?.Code, Owner = r.Owner?.Name, Source = Null(r.Source), Reason = Null(r.Reason) }).ToList(),
                Weeks = db.ActionWeekSet.Where(w => w.Case.Id == cid).OrderBy(w => w.IsoYear).ThenBy(w => w.IsoWeek).ToList().Select(w =>
                {
                    var rows = db.ActionWeekRowSet.Where(x => x.Week.Id == w.Id).OrderBy(x => x.Order).ToList();
                    PmWeekRowDto R(ActionWeekRow x) => new PmWeekRowDto { Key = x.Code, Name = x.Name, Priority = x.Priority, Responsible = x.Responsible, Term = x.Term, NewTerm = x.NewTerm, Status = x.Status, Mark = x.Mark, Reason = x.Reason, StartWeek = x.StartWeek, DueWeek = x.DueWeek, Shifts = x.Shifts != 0 ? x.Shifts : (long?)null };
                    return new PmWeekDto { Week = (int)w.IsoWeek, Year = (int)w.IsoYear, Date = w.Date, Missing = w.Missing ? true : (bool?)null, Note = w.Note, Team = (w.Team ?? "").Split('\n').Where(s => s.Trim() != "").ToList(),
                        Rows = rows.Where(x => x.Kind != ActionRowKind.PRECERT).Select(R).ToList(), Precert = rows.Where(x => x.Kind == ActionRowKind.PRECERT).Select(R).ToList() };
                }).ToList(),
            };
            ProjectRecords.Export(db, c, dto);
            file.Projects.Add(dto);
        }
        file.People = people.Values.OrderBy(e => e.Name)
            .Select(e => new PmPersonDto { Name = e.Name, Discipline = e.Discipline?.Code, StartDate = e.StartDate, DailyProjectHours = e.DailyProjectHours }).ToList();
        file.Vacations = ProjectRecords.ExportVacations(db, tenant);
        file.Meetings = ProjectRecords.ExportMeetings(db, tenant, null);
        file.Proposals = ProjectRecords.ExportProposals(db, tenant, null);
        file.Documents = ProjectRecords.ExportDocuments(db, tenant, null);
        return YamlIo.Serialize(file, Header(tenant, file));
    }

    public static List<Case> Cases(AppDatabase db, List<Case> scoped)
    {
        var ids = new HashSet<Guid>();
        void Add(IEnumerable<Guid> list) { foreach (var x in list) ids.Add(x); }
        var work = WorkItemKind.WORK;
        Add(db.MilestoneSet.Select(x => x.Case.Id).Distinct().ToList());
        Add(db.WorkItemSet.Where(x => x.Case != null && x.Kind == work).Select(x => x.Case.Id).Distinct().ToList());
        Add(db.RiskSet.Select(x => x.Case.Id).Distinct().ToList());
        Add(db.ActionWeekSet.Select(x => x.Case.Id).Distinct().ToList());
        Add(db.MeetingSet.SelectMany(x => x.Projects).Select(c => c.Id).Distinct().ToList());
        Add(db.ProposalSet.Where(x => x.Case != null).Select(x => x.Case.Id).Distinct().ToList());
        Add(db.CaseDocumentSet.Where(x => x.Case != null).Select(x => x.Case.Id).Distinct().ToList());
        Add(db.CaseEventSet.Select(x => x.Case.Id).Distinct().ToList());
        Add(db.CaseReportingSet.Select(x => x.Case.Id).Distinct().ToList());
        return scoped
            .Where(c => ids.Contains(c.Id) || (c.Process != null && c.Process.ProjectManagement))
            .OrderBy(c => c.Number).ThenBy(c => c.Name).ToList();
    }

    static IEnumerable<string> Header(Tenant tenant, PmFileDto f) => new[]
    {
        "Makej 2.0 - project management (makej-pm); Settings > Import & Export > 3 Import project management reads it back.",
        $"exported {DateTime.Now:yyyy-MM-dd HH:mm}, tenant {tenant?.Code}: {f.Projects.Count} project(s), {f.Vacations?.Count ?? 0} absence(s), {f.Meetings?.Count ?? 0} meeting(s) of no project",
        "",
        "Import order on another instance: 1 settings, 2 data (with closed projects), 3 this file - its projects must exist,",
        "4 records (statements, mails, Inbox items, project messages, logged time).",
        "In the file: the plan settings of the tenant (processes, rules, disciplines, holidays, priority labels, document",
        "templates), people's discipline / start / project hours, people's absences (vacations) as they are; per project",
        "(matched by number, then name): goal, sponsor, promised date, deputy, the gates of its own process, milestones with",
        "their checklists, tasks (key = code, else name) with co-owners, dependencies, waiting, closing, shifts; risks,",
        "archived weeks, report settings, meetings (name + date; participants, contacts, transcript, summary), proposals",
        "(kind + title + quote place; state, decision, impact, meeting, task, milestone), documents (number, else name +",
        "createdAt; body, final, sent), the history (events: kind + from + to + at).",
        "The import never deletes, matches on those keys (a second import changes nothing), a missing field leaves the value.",
        "Not in this file: binary files (meeting audio recordings, the PDFs of documents - regenerate or upload them by",
        "hand), AI call logs, the computed plan (load, forecasts, slack, critical path - recalculated after the import);",
        "the Inbox items (alerts of the plan watch included) are in the records export (makej-records).",
        "Attachments (files of projects, tasks, meetings and milestones, with their kind and note) are not exported at all:",
        "without the file a re-import would create empty attachments; they need a separate files package (planned).",
    };
}
