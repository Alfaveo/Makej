namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class SharedConfigSplit
{

    public static string CopyDefaults(AppDatabase db, Tenant tenant, Tenant source = null)
    {
        if (tenant == null || source == null || source.Id == tenant.Id) return "";
        var tid = tenant.Id;
        var sid = source.Id;
        var done = new List<string>();
        var processMap = new Dictionary<Guid, CaseProcess>();
        CaseProcess Process(CaseProcess p) => p == null ? null : processMap.TryGetValue(p.Id, out var c) ? c : null;

        var fix = new List<(CaseProcess Copy, CaseProcess From)>();
        if (!db.CaseProcessSet.Any(p => p.Tenant.Id == tid && p.IsTemplate && p.BasedOn == null))
        {
            var from = db.CaseProcessSet.Where(p => p.Tenant.Id == sid && p.IsTemplate && p.BasedOn == null).ToList();
            foreach (var s in from)
            {
                var c = db.CaseProcessSet.Add(new CaseProcess
                {
                    Tenant = tenant, Code = s.Code ?? "", Name = s.Name ?? "", Description = s.Description ?? "", IsTemplate = true, Testing = s.Testing,
                    LimitBeforeApprovalHours = s.LimitBeforeApprovalHours, LimitOverEstimatePercent = s.LimitOverEstimatePercent,
                    DeadlineRequired = s.DeadlineRequired, ProjectManagement = s.ProjectManagement, Order = s.Order,
                    EstimateMode = s.EstimateMode, TaskEstimate = s.TaskEstimate,
                    DefaultBilling = s.DefaultBilling, DefaultApproval = s.DefaultApproval, CustomerVisible = s.CustomerVisible,
                });
                foreach (var g in (s.Gates ?? new List<ProcessGate>()).OrderBy(g => g.Order))
                    db.ProcessGateSet.Add(new ProcessGate { Process = c, Code = g.Code ?? "", Name = g.Name ?? "", Order = g.Order, Criteria = g.Criteria ?? "" });
                processMap[s.Id] = c;
                fix.Add((c, s));
            }
            if (from.Count > 0) done.Add($"{from.Count} process template(s)");
            if (!db.ProcessRuleSet.Any(r => r.Tenant.Id == tid))
            {
                var rules = db.ProcessRuleSet.Where(r => r.Tenant.Id == sid).ToList().Where(r => Process(r.Template) != null).ToList();
                foreach (var s in rules)
                    db.ProcessRuleSet.Add(new ProcessRule { Tenant = tenant, Order = s.Order, WorkKind = s.WorkKind ?? "", CaseType = s.CaseType ?? "", Source = s.Source ?? "", OwnCompany = s.OwnCompany, FromErp = s.FromErp, Template = Process(s.Template) });
                if (rules.Count > 0) done.Add($"{rules.Count} process rule(s)");
            }
        }
        if (!db.DocumentTemplateSet.Any(d => d.Tenant.Id == tid))
        {
            var from = db.DocumentTemplateSet.Where(d => d.Tenant.Id == sid).ToList();
            foreach (var s in from)
                db.DocumentTemplateSet.Add(new DocumentTemplate { Tenant = tenant, Code = s.Code ?? "", Name = s.Name ?? "", Kind = s.Kind ?? "", NumberPrefix = s.NumberPrefix ?? "", Body = s.Body ?? "", Process = Process(s.Process) });
            if (from.Count > 0) done.Add($"{from.Count} document template(s)");
        }
        if (!db.DisciplineSet.Any(d => d.Tenant.Id == tid))
        {
            var from = db.DisciplineSet.Where(d => d.Tenant.Id == sid).ToList();
            foreach (var s in from)
                db.DisciplineSet.Add(new Discipline { Tenant = tenant, Code = s.Code ?? "", Name = s.Name ?? "", Color = s.Color ?? "", DailyProjectHours = s.DailyProjectHours, Order = s.Order });
            if (from.Count > 0) done.Add($"{from.Count} discipline(s)");
        }
        if (!db.HolidaySet.Any(h => h.Tenant.Id == tid))
        {
            var from = db.HolidaySet.Where(h => h.Tenant.Id == sid).ToList();
            foreach (var s in from) db.HolidaySet.Add(new Holiday { Tenant = tenant, Date = s.Date.Date, Name = s.Name ?? "" });
            if (from.Count > 0) done.Add($"{from.Count} holiday(s)");
        }
        if (!db.PriorityLabelSet.Any(x => x.Tenant.Id == tid))
        {
            var from = db.PriorityLabelSet.Where(x => x.Tenant.Id == sid).ToList();
            foreach (var s in from) db.PriorityLabelSet.Add(new PriorityLabel { Tenant = tenant, Priority = s.Priority, Label = s.Label ?? "" });
            if (from.Count > 0) done.Add($"{from.Count} priority label(s)");
        }
        if (!db.SlaTargetSet.Any(x => x.Tenant.Id == tid))
        {
            var from = db.SlaTargetSet.Where(x => x.Tenant.Id == sid).ToList();
            foreach (var s in from)
                db.SlaTargetSet.Add(new SlaTarget { Tenant = tenant, Level = s.Level, Name = s.Name ?? "", ResponseHours = s.ResponseHours, ResolutionHours = s.ResolutionHours, AtRiskHours = s.AtRiskHours, BusinessHours = s.BusinessHours, Note = s.Note ?? "" });
            if (from.Count > 0) done.Add($"{from.Count} SLA target(s)");
        }
        if (!db.AiModelSet.Any(x => x.Tenant.Id == tid))
        {
            var from = db.AiModelSet.Where(x => x.Tenant.Id == sid).ToList();
            var models = new Dictionary<Guid, AiModel>();
            foreach (var s in from)
            {
                var usable = Secrets.IsReference(s.ApiKey) || string.IsNullOrWhiteSpace(s.ApiKey);
                models[s.Id] = db.AiModelSet.Add(new AiModel
                {
                    Tenant = tenant, Name = s.Name ?? "", Provider = s.Provider ?? "", Endpoint = s.Endpoint ?? "", ModelName = s.ModelName ?? "",
                    ApiKey = usable ? s.ApiKey ?? "" : "", MaxTokens = s.MaxTokens, Active = s.Active && usable,
                });
            }
            foreach (var s in from.Where(s => s.BackupModel != null && models.ContainsKey(s.BackupModel.Id))) models[s.Id].BackupModel = models[s.BackupModel.Id];
            if (from.Count > 0) done.Add($"{from.Count} AI model(s)");
            if (!db.AiPromptSet.Any(x => x.Tenant.Id == tid))
            {
                var prompts = db.AiPromptSet.Where(x => x.Tenant.Id == sid).ToList();
                foreach (var s in prompts)
                    db.AiPromptSet.Add(new AiPrompt
                    {
                        Tenant = tenant, Code = s.Code ?? "", Name = s.Name ?? "", SystemPrompt = s.SystemPrompt ?? "", UserTemplate = s.UserTemplate ?? "", Active = s.Active,
                        Model = s.Model != null && models.TryGetValue(s.Model.Id, out var m) ? m : null,
                    });
                if (prompts.Count > 0) done.Add($"{prompts.Count} AI prompt(s)");
            }
        }
        if (!db.RoleSet.Any(x => x.Tenant.Id == tid))
        {
            var from = db.RoleSet.Where(x => x.Tenant.Id == sid).ToList();
            foreach (var s in from) RoleSplit.Copy(db, s, tenant, s.Code ?? "", s.Name ?? "");
            if (from.Count > 0) done.Add($"{from.Count} role(s)");
        }
        if (done.Count == 0) return "";
        db.SaveChanges();
        foreach (var (c, s) in fix) { c.IsTemplate = true; c.Testing = s.Testing; c.DeadlineRequired = s.DeadlineRequired; c.ProjectManagement = s.ProjectManagement; c.CustomerVisible = s.CustomerVisible; }
        if (fix.Count > 0) db.SaveChanges();
        return $"{tenant.Code}: the configuration of {source.Code} copied - " + string.Join(", ", done) + ".";
    }
}
