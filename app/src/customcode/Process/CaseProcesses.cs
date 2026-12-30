namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class CaseProcesses
{
    public const decimal DefaultHoursBeforeApproval = 2m;
    public const decimal DefaultTolerancePercent = 20m;

    public static CaseProcess Of(Case c) => c?.Process;

    public static bool Testing(Case c) { var p = Of(c); return p == null ? true : p.BasedOn != null ? p.BasedOn.Testing : p.Testing; }

    public static bool ProjectManagement(Case c) => Of(c)?.ProjectManagement ?? false;

    public static bool DeadlineRequired(Case c) => Of(c)?.DeadlineRequired ?? false;

    public sealed class Facts
    {
        public string WorkKind = "";
        public string CaseType = "";
        public bool OwnCompany;
        public bool FromErp;
        public string Source = "";
    }

    public static Facts FactsOf(Case c) => new Facts
    {

        WorkKind = c == null ? "" : Billing.LegacyCode(c),
        CaseType = c?.Type?.Code ?? "",
        OwnCompany = c != null && Billing.IsOwnWork(c),
        FromErp = c != null && (!string.IsNullOrWhiteSpace(c.FlowERPOrderID) || Guid.TryParse(c.ErpLineId, out _)),
        Source = (c?.RequestSource ?? "").Trim().ToUpperInvariant(),
    };

    public static bool? Flag(AnyYesNo v) => v == null || v == AnyYesNo.ANY ? null : v == AnyYesNo.YES;

    public static AnyYesNo Condition(bool? v) => v == null ? AnyYesNo.ANY : v.Value ? AnyYesNo.YES : AnyYesNo.NO;

    public static string SourceCode(string source)
    {
        var s = (source ?? "").Trim();
        if (s == "") return s;
        switch (s.ToLowerInvariant())
        {
            case "e-mail": case "email": case "mail": return "MAIL";
            case "portal": case "support portal": return "PORTAL";
            case "by hand": case "manual": return "MANUAL";
            case "flowerp": case "erp": return "ERP";
            case "closeveo": case "crm": return "CLOSEVEO";
            case "agent": case "api agenta": case "agent api": case "the agent api": return "AGENT";
            case "aplikace": case "produkt": case "application": case "an application": case "product": return "PRODUCT";
            case "follow-up project": case "a follow-up project": case "follow-up": case "follow_up": return "FOLLOW_UP";
            default: return s;
        }
    }

    public static bool Matches(string workKind, string caseType, bool? ownCompany, bool? fromErp, string source, Facts f)
    {
        bool Eq(string rule, string value) => string.IsNullOrWhiteSpace(rule) || string.Equals(rule.Trim(), value ?? "", StringComparison.OrdinalIgnoreCase);
        return Eq(workKind, f.WorkKind) && Eq(caseType, f.CaseType) && Eq(SourceCode(source), f.Source)
            && (!ownCompany.HasValue || ownCompany.Value == f.OwnCompany)
            && (!fromErp.HasValue || fromErp.Value == f.FromErp);
    }

    public static CaseProcess TemplateFor(AppDatabase db, Case c)
    {
        var tenant = Scope.TenantOf(db, c);
        var rules = TenantConfig.Of(tenant, db.ProcessRuleSet).ToList().OrderBy(r => r.Order).ToList();
        var facts = FactsOf(c);
        var rule = rules.FirstOrDefault(r => Matches(r.WorkKind, r.CaseType, Flag(r.OwnCompany), Flag(r.FromErp), r.Source, facts));
        return rule?.Template;
    }

    public static CaseProcess Ensure(AppDatabase db, Case c, string source = "SYSTEM")
    {
        if (c == null) return null;

        if (c.Process != null && c.Process.IsTemplate && c.Process.BasedOn == null && c.Process.ProjectManagement)
        {
            var chosen = c.Process;
            c.Process = CopyFor(db, c, chosen);
            CaseEvents.Record(db, c, CaseEventKind.PROCESS, "", c.Process.Name, "chosen for the new project", source);
            db.SaveChanges(); Gates.EnsureFromProcess(db, c);
            return c.Process;
        }
        if (c.Process != null) return c.Process;

        var full = ProjectSettings.FullCompany(Scope.TenantOf(db, c));
        var template = full ? ProjectSettings.ProcessForNew(db, c) : TemplateFor(db, c);
        if (template == null) return null;
        c.Process = template.ProjectManagement ? CopyFor(db, c, template) : template;
        CaseEvents.Record(db, c, CaseEventKind.PROCESS, "", c.Process.Name, full ? "for the new project"
            : "assigned by the company's rules", source);

        if (template.ProjectManagement) { db.SaveChanges(); Gates.EnsureFromProcess(db, c); }
        return c.Process;
    }

    public static int Normalize(AppDatabase db)
    {
        var n = 0;
        foreach (var p in db.CaseProcessSet.Where(x => x.BasedOn != null).ToList())
        {
            if (p.IsTemplate) { p.IsTemplate = false; n++; }
            if (p.BasedOn != null && p.Testing != p.BasedOn.Testing) { p.Testing = p.BasedOn.Testing; n++; }
        }
        return n;
    }

    public static CaseProcess CopyFor(AppDatabase db, Case c, CaseProcess template)
    {
        var copy = new CaseProcess
        {
            Name = template.Name,
            Code = template.Code,
            Description = template.Description,
            IsTemplate = false,
            BasedOn = template,
            Testing = template.Testing,
            LimitBeforeApprovalHours = template.LimitBeforeApprovalHours,
            LimitOverEstimatePercent = template.LimitOverEstimatePercent,
            DeadlineRequired = template.DeadlineRequired,
            ProjectManagement = template.ProjectManagement,
            EstimateMode = template.EstimateMode,
            TaskEstimate = template.TaskEstimate,
            DefaultBilling = template.DefaultBilling,
            DefaultApproval = template.DefaultApproval,
            CustomerVisible = template.CustomerVisible,
            Order = template.Order,
            Tenant = template.Tenant ?? c.Tenant,
        };
        db.CaseProcessSet.Add(copy);
        foreach (var g in (template.Gates ?? new List<ProcessGate>()).OrderBy(g => g.Order).ToList())
            db.ProcessGateSet.Add(new ProcessGate { Process = copy, Code = g.Code, Name = g.Name, Order = g.Order, Criteria = g.Criteria });
        return copy;
    }

    public static bool MayChange(AppDatabase db, IBusinessContext ctx, Case c)
    {
        if (ProjectSettings.Shown(db, ctx))
            return c != null && !Access.IsCustomer(db, ctx)
                && (Access.IsManager(db, ctx) || (c.Status == CaseStatus.NEW && Access.LeadsProject(db, ctx, c)));
        return Access.Can(ctx, db, Permission.ProcessManage) || Access.IsManager(db, ctx);
    }

    public static IQueryable<CaseProcess> ChangeChoices(AppDatabase db, IBusinessContext ctx, Case c) =>
        ProjectSettings.Shown(db, ctx) ? ProjectSettings.Processes(db, ctx, c?.Company, c?.Process)
            : TenantConfig.CurrentTemplates(db, ctx, db.CaseProcessSet).OrderBy(p => p.Name);

    public static string Change(AppDatabase db, IBusinessContext ctx, Case c, CaseProcess template, string reason)
    {
        if (c == null) throw new BusinessException("No case.");
        if (template == null) throw new BusinessException("Choose a process.");
        if (!MayChange(db, ctx, c)) throw new BusinessException("You can't change the process.");

        if (c.Process != null && (c.Process.Id == template.Id || (c.Process.BasedOn != null && c.Process.BasedOn.Id == template.Id)))
            return $"The project has the process {c.Process.Name} already.";
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Write why the process changes.");
        var settings = ProjectSettings.ChangePreview(db, ctx, c, template);
        var text = Switch(db, ctx, c, template, reason.Trim());
        return settings == "" ? text : text + " " + settings;
    }

    public static string Switch(AppDatabase db, IBusinessContext ctx, Case c, CaseProcess template, string reason)
    {
        var before = c.Process?.Name ?? "";
        c.Process = template.ProjectManagement && template.IsTemplate && template.BasedOn == null ? CopyFor(db, c, template) : template;
        CaseEvents.Record(db, c, CaseEventKind.PROCESS, before, c.Process.Name, reason ?? "", "HUMAN");
        if (ProjectSettings.Shown(db, ctx))
        {
            ProjectSettings.ApplyProcess(c, template);
            Billing.Sync(db, c);
        }
        if (c.Process.ProjectManagement) { db.SaveChanges(); Gates.EnsureFromProcess(db, c); }
        return string.IsNullOrEmpty(before)
            ? $"The project's process set to {c.Process.Name}."
            : $"The project's process changed from {before} to {c.Process.Name}.";
    }

    public static List<string> SeedTenant(AppDatabase db, Tenant tenant, bool dryRun)
    {
        var log = new List<string>();
        var tid = tenant?.Id;
        var mine = db.CaseProcessSet.Where(p => p.IsTemplate && p.BasedOn == null && p.Tenant.Id == tid).ToList();
        CaseProcess Get(string code, string name, Action<CaseProcess> set)
        {
            var p = mine.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));
            if (p != null) return p;
            log.Add($"{tenant?.Code ?? "-"}: template {code} ({name})");
            p = new CaseProcess { Code = code, Name = name, IsTemplate = true, Tenant = tenant, EstimateMode = EstimateMode.HOURS, Testing = true, LimitBeforeApprovalHours = DefaultHoursBeforeApproval, LimitOverEstimatePercent = DefaultTolerancePercent };
            set(p);
            if (!dryRun) db.CaseProcessSet.Add(p);
            mine.Add(p);
            return p;
        }

        var dev = Get("CUSTOM_DEV", "Custom development", p => { p.Order = 10; p.Description = "Work for a customer: estimate, approval (by the kind of work), development, testing, hand-over."; });
        var help = Get("HELPDESK", "Helpdesk", p => { p.Order = 20; p.Testing = false; p.Description = "A request from the mail or the portal. A paid change goes for approval by the kind of work as before."; });
        var internalP = Get("INTERNAL", "Internal", p => { p.Order = 30; p.Description = "Own work: an internal approver and a check after the release as before."; });

        var rules = db.ProcessRuleSet.Where(r => r.Tenant.Id == tid).ToList();
        if (!rules.Any())
        {
            void Rule(long order, string workKind, string source, CaseProcess t)
            {
                log.Add($"{tenant?.Code ?? "-"}: rule {order} {(string.IsNullOrEmpty(workKind) ? "" : "kind " + workKind)}{(string.IsNullOrEmpty(source) ? "" : " source " + source)} → {t.Code}");
                if (!dryRun) db.ProcessRuleSet.Add(new ProcessRule { Tenant = tenant, Order = order, WorkKind = workKind ?? "", Source = source ?? "", CaseType = "", Template = t });
            }
            Rule(10, BillingType.INTERNAL.Code, "", internalP);
            Rule(20, "", Intake.SourceMail, help);
            Rule(30, "", Intake.SourcePortal, help);
            Rule(40, "", "PRODUCT", help);
            Rule(1000, "", "", dev);
        }
        return log;
    }

    public static string ConvertAll(AppDatabase db, bool dryRun, Tenant only = null)
    {
        var log = new List<string>();
        var tenants = only != null ? new List<Tenant> { only } : db.TenantSet.ToList();

        var skipped = tenants.Where(t => t != null && ProjectSettings.FullCompany(t)).ToList();
        foreach (var t in skipped) log.Add($"{t.Code}: skipped (the full Makej has its own processes)");
        tenants = tenants.Where(t => !skipped.Contains(t)).ToList();
        foreach (var t in tenants) log.AddRange(SeedTenant(db, t, dryRun));
        if (!dryRun) db.SaveChanges();
        var cases = (only == null ? db.CaseSet : Scope.TenantProjects(db, only, db.CaseSet)).Where(c => c.Process == null).ToList()
            .Where(c => !skipped.Any(t => t.Id == Scope.TenantOf(db, c)?.Id)).ToList();
        var counts = new Dictionary<string, int>();
        var none = 0;
        foreach (var c in cases)
        {
            var template = dryRun ? TemplateFor(db, c) : Ensure(db, c, "IMPORT");
            var key = template?.Code ?? "(none)";
            if (template == null) none++;
            counts[key] = counts.TryGetValue(key, out var n) ? n + 1 : 1;
        }
        if (!dryRun) db.SaveChanges();
        log.Add($"cases without a process: {cases.Count} → " + string.Join(", ", counts.Select(kv => $"{kv.Key} {kv.Value}")));
        if (none > 0) log.Add($"WARNING: {none} cases match no rule (they keep the old behaviour).");
        return (dryRun ? "[Dry run] " : "") + string.Join("\n", log);
    }
}

public static class Limits
{

    public static decimal HoursBeforeApproval(Case c) => c?.Process != null ? c.Process.LimitBeforeApprovalHours : CaseProcesses.DefaultHoursBeforeApproval;

    public static decimal OverEstimateFactor(Case c) => 1m + (c?.Process != null ? c.Process.LimitOverEstimatePercent : CaseProcesses.DefaultTolerancePercent) / 100m;

    public static string OverEstimateText(Case c) => (OverEstimateFactor(c) * 100m).ToString("0") + " %";

    public static bool NotApproved(Case c) => c != null && (c.Status == CaseStatus.NEW || c.Status == CaseStatus.SENT);

    public static bool Watched(Case c) => c?.Process == null || c.Process.EstimateMode != EstimateMode.NONE;

    public static bool WithinHours(Case c)
    {
        if (c == null) return false;
        if (!Watched(c)) return true;
        if (NotApproved(c)) return c.ActualHours < HoursBeforeApproval(c);
        if (CaseProcesses.ProjectManagement(c) && c.EstimatedHours <= 0m) return true;
        return Check(c.ActualHours, c.EstimatedHours, OverEstimateFactor(c));
    }

    public static bool Check(decimal actual, decimal estimate, decimal factor) => actual <= estimate * factor;
}

public static class CaseEvents
{
    public static CaseEvent Record(AppDatabase db, Case c, CaseEventKind kind, string from, string to, string reason, string source = "HUMAN")
    {
        if (c == null) return null;
        var ev = new CaseEvent { Case = c, Kind = kind, From = from ?? "", To = to ?? "", Reason = reason ?? "", Source = source ?? "", Tenant = c.Tenant };
        db.CaseEventSet.Add(ev);
        return ev;
    }

    public static void State(AppDatabase db, Case c, CaseStatus previous)
    {
        Record(db, c, CaseEventKind.STATE, previous?.Code ?? "", c?.Status?.Code ?? "", "", "HUMAN");

        ApprovalWatch.AfterState(db, c, previous);

        PublicPortal.AfterState(db, c, previous);
    }
}
