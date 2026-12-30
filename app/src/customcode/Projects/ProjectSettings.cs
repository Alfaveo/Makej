namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class ProjectSettings
{

    public const string ProcessesSupport = "PODPORA,HELPDESK,SUPPORT", ProcessesDev = "VYVOJ,ZAKAZKA,CUSTOM_DEV,DEV_HOURS",
        ProcessesFlatRate = "VYVOJ_PAUSAL,DEV_SUBSCRIPTION", ProcessesInternal = "INTERNI,INTERNAL";

    public static bool HasCode(CaseProcess p, string codes)
    {
        var code = (TemplateOf(p)?.Code ?? "").Trim();
        return code != "" && codes.Split(',').Any(k => string.Equals(k.Trim(), code, StringComparison.OrdinalIgnoreCase));
    }

    public static CaseProcess ProcessForBilling(AppDatabase db, Tenant t, ProjectBilling b)
    {
        if (b == null || t == null) return null;
        var codes = FillCodes(b);
        var key = b.Id == ProjectBilling.ERP_ORDER.Id ? ProjectBilling.ESTIMATE : b;
        var templates = TenantConfig.Templates(t, db.CaseProcessSet).ToList();
        var byBilling = templates.Where(p => p.DefaultBilling != null && p.DefaultBilling.Id == key.Id)
            .OrderBy(p => codes != "" && HasCode(p, codes) ? 0 : 1).ThenBy(p => p.Name).FirstOrDefault();
        if (byBilling != null) return byBilling;
        foreach (var code in codes.Split(',').Select(x => x.Trim()).Where(x => x != ""))
        {
            var p = templates.FirstOrDefault(x => string.Equals((x.Code ?? "").Trim(), code, StringComparison.OrdinalIgnoreCase));
            if (p != null) return p;
        }
        return null;
    }

    public static CaseProcess ProcessOfKind(AppDatabase db, Tenant t, RequestKind kind) =>
        kind == null ? null : ProcessForBilling(db, t, kind.Id == RequestKind.CHANGE.Id ? ProjectBilling.ESTIMATE : ProjectBilling.SLA);

    public static bool IsDevelopment(CaseProcess p)
    {
        var t = TemplateOf(p);
        if (t == null || IsSupport(t)) return false;
        var b = t.DefaultBilling;
        return b != null
            ? b.Id == ProjectBilling.ESTIMATE.Id || b.Id == ProjectBilling.FLAT_RATE.Id || b.Id == ProjectBilling.ERP_ORDER.Id
            : HasCode(t, ProcessesDev + "," + ProcessesFlatRate);
    }

    public sealed class ProcessDefault
    {
        public string Codes; public ProjectBilling Billing; public FinancialApproval Approval; public bool Visible;
    }

    public static List<ProcessDefault> DefaultProcesses() => new List<ProcessDefault>
    {
        new ProcessDefault { Codes = ProcessesSupport, Billing = ProjectBilling.SLA, Approval = FinancialApproval.NONE, Visible = true },
        new ProcessDefault { Codes = ProcessesDev, Billing = ProjectBilling.ESTIMATE, Approval = FinancialApproval.CUSTOMER, Visible = true },
        new ProcessDefault { Codes = ProcessesFlatRate, Billing = ProjectBilling.FLAT_RATE, Approval = FinancialApproval.NONE, Visible = true },
        new ProcessDefault { Codes = "ANALYZA", Billing = ProjectBilling.ESTIMATE, Approval = FinancialApproval.CUSTOMER, Visible = true },
        new ProcessDefault { Codes = ProcessesInternal, Billing = ProjectBilling.INTERNAL_COST, Approval = FinancialApproval.INTERNAL, Visible = false },
    };

    public static List<(string Code, string Cs, string En, long Order, string Process)> DefaultSources() => new List<(string, string, string, long, string)>
    {
        (Intake.SourceManual, "By hand", "By hand", 10, ""),
        (Intake.SourceMail, "E-mail", "E-mail", 20, ProcessesSupport),
        (Intake.SourcePortal, "Support portal", "Support portal", 30, ProcessesSupport),
        (CustomerComms.SourceProduct, "The customer in the application", "The customer in the application", 40, ProcessesSupport),
        (CloseveoCases.Source, "Closeveo", "Closeveo", 50, ProcessesDev),
        (FlowErpResolver.SourceErp, "FlowERP", "FlowERP", 60, ProcessesDev),
        (SourceMeeting, "Meeting", "Meeting", 70, ""),
        (AgentApi.Source, "Agent API", "Agent API", 80, ""),
        (SourceFollowUp, "Follow-up project", "Follow-up project", 90, ""),
    };

    public const string SourceMeeting = "MEETING";
    public const string SourceFollowUp = "FOLLOW_UP";

    public static bool Shown(AppDatabase db, IBusinessContext ctx) => MyDayFocus.Full(db, ctx);

    public static bool FullCompany(Tenant t) =>
        TenantModules.On(t, TenantModule.Time) || TenantModules.On(t, TenantModule.Helpdesk) || TenantModules.On(t, TenantModule.Billing);

    public static int EnsureDefaults(AppDatabase db, Tenant t)
    {
        if (t == null) return 0;
        if (TenantConfig.Of(t, db.ProjectSourceSet).Any() || db.ProjectSourceSet.Local.Any(x => x.Tenant == t)) return 0;
        var made = 0;
        var cs = Lang.CsOf(t);
        foreach (var p in TenantConfig.Templates(t, db.CaseProcessSet).ToList())
        {
            var d = DefaultProcesses().FirstOrDefault(x => x.Codes.Split(',').Any(code => string.Equals(code.Trim(), (p.Code ?? "").Trim(), StringComparison.OrdinalIgnoreCase)));
            if (d == null) continue;
            p.DefaultBilling = d.Billing; p.DefaultApproval = d.Approval; p.CustomerVisible = d.Visible;
            made++;
        }
        foreach (var s in DefaultSources())
        {
            db.ProjectSourceSet.Add(new ProjectSource { Tenant = t, Code = s.Code, Name = s.En, Active = true, Order = s.Order, DefaultProcess = s.Process == "" ? null : ProcessOf(db, t, s.Process) });
            made++;
        }
        return made;
    }

    public static CaseProcess ProcessOf(AppDatabase db, Tenant t, string key)
    {
        foreach (var part in (key ?? "").Split(','))
        {
            var k = part.Trim();
            if (k == "") continue;
            var p = db.CaseProcessSet.Local.FirstOrDefault(x => x.Tenant == t && x.IsTemplate && x.BasedOn == null && (string.Equals(x.Code, k, StringComparison.OrdinalIgnoreCase) || x.Name == k))
                ?? TenantConfig.Templates(t, db.CaseProcessSet).ToList().FirstOrDefault(x => string.Equals(x.Code, k, StringComparison.OrdinalIgnoreCase))
                ?? TenantConfig.Templates(t, db.CaseProcessSet).ToList().FirstOrDefault(x => x.Name == k);
            if (p != null) return p;
        }
        return null;
    }

    public static ProjectSource SourceOf(AppDatabase db, Tenant t, string key)
    {
        var k = CaseProcesses.SourceCode(key);
        if (k == "") return null;
        return db.ProjectSourceSet.Local.FirstOrDefault(x => x.Tenant == t && (string.Equals(x.Code, k, StringComparison.OrdinalIgnoreCase) || x.Name == k))
            ?? TenantConfig.Of(t, db.ProjectSourceSet).ToList().FirstOrDefault(x => string.Equals(x.Code, k, StringComparison.OrdinalIgnoreCase))
            ?? TenantConfig.Of(t, db.ProjectSourceSet).ToList().FirstOrDefault(x => x.Name == k);
    }

    public static CaseProcess TemplateOf(CaseProcess p) => p?.BasedOn ?? p;

    public static bool IsSupport(CaseProcess p)
    {
        var t = TemplateOf(p);
        if (t == null) return false;
        return ProcessesSupport.Split(',').Any(code => string.Equals(code, (t.Code ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
            || (t.DefaultBilling != null && t.DefaultBilling.Id == ProjectBilling.SLA.Id);
    }

    public static RequestKind KindOf(CaseProcess process, RequestKind current = null) =>
        process == null ? null
            : IsSupport(process) ? (current != null && current.Id != RequestKind.CHANGE.Id ? current : RequestKind.BUG)
            : RequestKind.CHANGE;

    public static bool HasOrder(string flowErpOrderId, string erpLineId, string externalRef) =>
        !string.IsNullOrWhiteSpace(flowErpOrderId) || Guid.TryParse((erpLineId ?? "").Trim(), out _)
        || (externalRef ?? "").Trim().StartsWith(CloseveoCases.ActivityPrefix, StringComparison.OrdinalIgnoreCase);

    public static ProjectBilling BillingByCode(string code) =>
        string.Equals((code ?? "").Trim(), "CLOSEVEO", StringComparison.OrdinalIgnoreCase) ? ProjectBilling.ERP_ORDER : YamlIo.Code<ProjectBilling>(code);

    public static bool IsOrdered(ProjectBilling b) => b != null && b.Id == ProjectBilling.ERP_ORDER.Id;

    public static IEnumerable<FinancialApproval> ApprovalChoices(ProjectBilling b) =>
        FinancialApproval.AllEntries.Where(x => !IsOrdered(b) || x.Id == FinancialApproval.NONE.Id);

    public static ProjectBilling FromLegacy(string legacyCode, bool hasOrder)
    {
        switch ((legacyCode ?? "").Trim().ToUpperInvariant())
        {
            case "INTERNAL": return ProjectBilling.INTERNAL_COST;
            case "NONBILLABLE": return ProjectBilling.SLA;
            case "BILLABLE": return hasOrder ? ProjectBilling.ERP_ORDER : ProjectBilling.ESTIMATE;
            default: return null;
        }
    }

    public static ProjectBilling FromLegacy(Case c) =>
        c == null ? null : FromLegacy(c.BillingType?.Code ?? "BILLABLE", HasOrder(c.FlowERPOrderID, c.ErpLineId, c.ExternalRef)) ?? ProjectBilling.ESTIMATE;

    public static BillingType ToLegacy(ProjectBilling b) =>
        b == null ? BillingType.BILLABLE : b.Id == ProjectBilling.INTERNAL_COST.Id ? BillingType.INTERNAL
            : b.Id == ProjectBilling.SLA.Id || b.Id == ProjectBilling.FLAT_RATE.Id ? BillingType.NONBILLABLE : BillingType.BILLABLE;

    public static FinancialApproval DefaultApproval(ProjectBilling b, Product application, Company company)
    {
        if (b == null) return FinancialApproval.CUSTOMER;
        if (b.Id == ProjectBilling.INTERNAL_COST.Id) return FinancialApproval.INTERNAL;
        if (b.Id == ProjectBilling.ESTIMATE.Id)
            return Approval.IsInternal(Approval.ModeOf(application, application?.Company ?? company)) ? FinancialApproval.INTERNAL : FinancialApproval.CUSTOMER;
        return FinancialApproval.NONE;
    }

    public static void FromLegacy(AppDatabase db, Case c)
    {
        if (c == null) return;
        var t = Scope.TenantOf(db, c);
        c.ProjectBilling = FromLegacy(c);
        c.FinancialApproval = DefaultApproval(c.ProjectBilling, c.Product, c.Company);
        c.ProjectSource ??= SourceOf(db, t, c.RequestSource);
        if (FullCompany(t)) c.Process ??= ProcessForNew(db, c);
        c.CustomerVisible = TemplateOf(c.Process) == null || !FullCompany(t) ? true : TemplateOf(c.Process).CustomerVisible;
    }

    public static ProjectBilling BillingFor(CaseProcess process, Case c) =>
        c != null && Billing.IsOwnWork(c) ? ProjectBilling.INTERNAL_COST : BillingFor(process, c?.Product, c?.Company, true);

    public static ProjectBilling BillingFor(CaseProcess process, Product application, Company company, bool chosen)
    {
        if (Billing.IsOwnWork(application, company ?? application?.Company)) return ProjectBilling.INTERNAL_COST;
        var b = TemplateOf(process)?.DefaultBilling ?? ProjectBilling.ESTIMATE;
        if (!chosen) return b;
        if (b.Id == ProjectBilling.SLA.Id && Sla.LevelOf(application) == SlaLevel.NONE) return ProjectBilling.ESTIMATE;
        if (b.Id == ProjectBilling.FLAT_RATE.Id && !Billing.HasFlatRate(application)) return ProjectBilling.ESTIMATE;
        return b;
    }

    public static string BillingNote(CaseProcess process, Product application, Company company)
    {
        var p = TemplateOf(process);
        if (p?.DefaultBilling == null || application == null || Billing.IsOwnWork(application, company ?? application.Company)) return "";
        var b = p.DefaultBilling;
        var missing = b.Id == ProjectBilling.SLA.Id && Sla.LevelOf(application) == SlaLevel.NONE
            ? "has no active SLA"
            : b.Id == ProjectBilling.FLAT_RATE.Id && !Billing.HasFlatRate(application) ? "has no valid flat rate" : "";
        if (missing == "") return "";
        return $"{application.Name} {missing}: the billing is {ProjectBilling.ESTIMATE.Name} instead of {b.Name} of the process {p.Name}.";
    }

    public static FinancialApproval ApprovalFor(CaseProcess process, ProjectBilling billing, Product application, Company company)
    {
        if (IsOrdered(billing)) return FinancialApproval.NONE;
        var p = TemplateOf(process);
        return billing != null && p?.DefaultBilling != null && billing.Id == p.DefaultBilling.Id && p.DefaultApproval != null
            ? p.DefaultApproval : DefaultApproval(billing, application, company);
    }

    public static void ApplyProcess(Case c, CaseProcess process)
    {
        if (c == null || TemplateOf(process) == null) return;
        var billing = BillingFor(process, c);
        c.ProjectBilling = billing;
        c.FinancialApproval = ApprovalFor(process, billing, c.Product, c.Company);
        c.CustomerVisible = TemplateOf(process).CustomerVisible;
        c.BillingType = ToLegacy(billing);
        c.Kind = KindOf(process, c.Kind) ?? c.Kind;
    }

    public static string ChangePreview(AppDatabase db, IBusinessContext ctx, Case c, CaseProcess process)
    {
        if (c == null || TemplateOf(process) == null || !Shown(db, ctx)) return "";
        var billing = BillingFor(process, c);
        var approval = ApprovalFor(process, billing, c.Product, c.Company);
        var visible = TemplateOf(process).CustomerVisible;
        var lines = new List<string>();
        var withBilling = TenantModules.On(db, c, TenantModule.Billing);
        if (withBilling && c.ProjectBilling?.Id != billing.Id)
            lines.Add("Billing" + ": " + (c.ProjectBilling?.Name ?? "–") + " → " + billing.Name);
        if (withBilling && c.FinancialApproval?.Id != approval?.Id)
            lines.Add("Approval" + ": " + (c.FinancialApproval?.Name ?? "–") + " → " + (approval?.Name ?? "–"));
        if (c.CustomerVisible != visible)
            lines.Add("Visible to the customer" + ": " + YesNo(c.CustomerVisible) + " → " + YesNo(visible));
        if (lines.Count == 0) return "";
        return "The project takes the settings of the new process: " + string.Join("; ", lines) + ".";
    }

    static string YesNo(bool v) => v ? "yes" : "no";

    public static bool HasEstimate(CaseProcess process)
    {
        var p = TemplateOf(process);
        return p == null || p.EstimateMode == null || p.EstimateMode.Id != EstimateMode.NONE.Id;
    }

    public static bool ByCustomer(FinancialApproval a) => a != null && a.Id == FinancialApproval.CUSTOMER.Id;

    public static bool ShowsEstimate(Case c) => c != null && (HasEstimate(c.Process) || ByCustomer(c.FinancialApproval));

    public static bool EstimateRequired(AppDatabase db, Case c) =>
        c == null || !FullCompany(Scope.TenantOf(db, c)) || ShowsEstimate(c);

    public static string LimitsLine(Case c)
    {
        if (c?.Process == null || !Limits.Watched(c)) return "";
        return $"Limit before approval {c.Process.LimitBeforeApprovalHours:0.##} h · tolerance over the estimate {c.Process.LimitOverEstimatePercent:0.##} % (from the process)";
    }

    public static bool SameProcess(Case c, CaseProcess p) =>
        c?.Process != null && p != null && (c.Process.Id == p.Id || (c.Process.BasedOn != null && c.Process.BasedOn.Id == p.Id));

    static bool Keeps(Case c, CaseProcess p) => p == null || SameProcess(c, p);

    public static ProjectBilling EditBilling(Case c, CaseProcess p) => c == null ? null : Keeps(c, p) ? c.ProjectBilling : BillingFor(p, c);

    public static string EditBillingNote(Case c, CaseProcess p, ProjectBilling b)
    {
        var app = c?.Product;
        if (app == null || Billing.IsOwnWork(app, c.Company ?? app.Company)) return "";
        b ??= EditBilling(c, p);
        if (b != null && b.Id == ProjectBilling.SLA.Id && Sla.LevelOf(app) == SlaLevel.NONE)
            return $"{app.Name} has no active SLA: billing SLA will not work (no SLA level, it cannot be sent for approval). Choose {ProjectBilling.ESTIMATE.Name}, or set the SLA on the application.";
        if (b != null && b.Id == ProjectBilling.FLAT_RATE.Id && !Billing.HasFlatRate(app))
            return $"{app.Name} has no valid flat rate: choose {ProjectBilling.ESTIMATE.Name}, or set the flat rate on the application.";
        return Keeps(c, p) ? "" : BillingNote(p, app, c.Company);
    }

    public static FinancialApproval EditApproval(Case c, CaseProcess p, ProjectBilling b)
    {
        if (c == null) return null;
        if (Keeps(c, p) && (b == null || (c.ProjectBilling != null && b.Id == c.ProjectBilling.Id))) return c.FinancialApproval;
        return ApprovalFor(Keeps(c, p) ? c.Process : p, b ?? c.ProjectBilling, c.Product, c.Company);
    }

    public static bool EditVisible(Case c, CaseProcess p) => c == null || (Keeps(c, p) ? c.CustomerVisible : TemplateOf(p).CustomerVisible);

    public static IEnumerable<ProjectBilling> EditBillingChoices(Case c, ProjectBilling chosen) =>
        Billing.Choices(c?.Product, c?.Company, chosen ?? c?.ProjectBilling);

    public static bool EditShowsEstimate(CaseProcess p, FinancialApproval a) => HasEstimate(p) || ByCustomer(a);

    public static bool EstimateEditable(Case c) => c != null && (c.Status == CaseStatus.NEW || c.Status == CaseStatus.SENT);

    public static string EditPreview(AppDatabase db, IBusinessContext ctx, Case c, CaseProcess p, ProjectBilling b, FinancialApproval a, bool? visible, decimal? estimate)
    {
        if (c == null) return "";
        var lines = EditChanges(db, c, p, b, a, visible, estimate);
        return lines.Count == 0 ? "" : "Changes: " + string.Join("; ", lines) + ".";
    }

    static List<string> EditChanges(AppDatabase db, Case c, CaseProcess p, ProjectBilling b, FinancialApproval a, bool? visible, decimal? estimate)
    {
        var lines = new List<string>();
        var withBilling = TenantModules.On(db, c, TenantModule.Billing);
        var newProcess = p != null && !SameProcess(c, p);
        if (newProcess) lines.Add("Process" + ": " + (c.Process?.Name ?? "–") + " → " + p.Name);
        var billing = b ?? (newProcess ? BillingFor(p, c) : c.ProjectBilling);
        var approval = a ?? (newProcess || (b != null && b.Id != c.ProjectBilling?.Id) ? ApprovalFor(newProcess ? p : c.Process, billing, c.Product, c.Company) : c.FinancialApproval);
        var vis = visible ?? (newProcess ? TemplateOf(p).CustomerVisible : c.CustomerVisible);
        if (withBilling && billing != null && c.ProjectBilling?.Id != billing.Id)
            lines.Add("Billing" + ": " + (c.ProjectBilling?.Name ?? "–") + " → " + billing.Name);
        if (withBilling && approval != null && c.FinancialApproval?.Id != approval.Id)
            lines.Add("Approval" + ": " + (c.FinancialApproval?.Name ?? "–") + " → " + approval.Name);
        if (c.CustomerVisible != vis)
            lines.Add("Visible to the customer" + ": " + YesNo(c.CustomerVisible) + " → " + YesNo(vis));
        if (estimate.HasValue && estimate.Value != c.EstimatedHours && EditShowsEstimate(newProcess ? p : c.Process, approval))
            lines.Add("Estimated hours" + $": {c.EstimatedHours:0.##} h → {estimate.Value:0.##} h");
        return lines;
    }

    public static string Edit(AppDatabase db, IBusinessContext ctx, Case c, CaseProcess p, ProjectBilling b, FinancialApproval a, bool? visible, decimal? estimate, string reason)
    {
        if (c == null) throw new BusinessException("No project.");
        if (!CaseProcesses.MayChange(db, ctx, c))
            throw new BusinessException("You cannot change the process of this project (a new project its leader, later the management).");
        var changes = EditChanges(db, c, p, b, a, visible, estimate);
        if (changes.Count == 0) return "Nothing changes.";
        var why = (reason ?? "").Trim();
        if (why == "" && c.Status != CaseStatus.NEW)
            throw new BusinessException("Write why it changes.");
        var newProcess = p != null && !SameProcess(c, p);
        if (newProcess) CaseProcesses.Switch(db, ctx, c, p, why);
        var withBilling = TenantModules.On(db, c, TenantModule.Billing);
        if (withBilling && b != null && c.ProjectBilling?.Id != b.Id)
        {
            c.ProjectBilling = b;
            c.BillingType = ToLegacy(b);
            if (a == null) c.FinancialApproval = ApprovalFor(c.Process, b, c.Product, c.Company);
        }
        if (withBilling && a != null) c.FinancialApproval = a;
        if (withBilling && IsOrdered(c.ProjectBilling)) c.FinancialApproval = FinancialApproval.NONE;
        if (visible.HasValue) c.CustomerVisible = visible.Value;
        if (estimate.HasValue && estimate.Value != c.EstimatedHours && ShowsEstimate(c))
        {
            CaseEvents.Record(db, c, CaseEventKind.ESTIMATE, $"{c.EstimatedHours:0.##}", $"{estimate.Value:0.##}", why, "HUMAN");
            c.EstimatedHours = estimate.Value;
        }
        Billing.Sync(db, c);
        var settings = changes.Where(l => !l.StartsWith("Process" + ":")).ToList();
        if (settings.Count > 0)
            CaseEvents.Record(db, c, CaseEventKind.NOTE, "", "Settings: " + string.Join("; ", settings), why, "HUMAN");
        db.SaveChanges();
        return "Saved: " + string.Join("; ", changes) + ".";
    }

    public static void SetBilling(Case c, ProjectBilling billing)
    {
        if (c == null || billing == null) return;
        c.ProjectBilling = billing;
        c.FinancialApproval = DefaultApproval(billing, c.Product, c.Company);
        c.BillingType = ToLegacy(billing);
    }

    public static void OnCreated(AppDatabase db, Case c)
    {
        if (c == null) return;
        var t = Scope.TenantOf(db, c);
        if (Billing.IsMadeByHand(c))
        {
            c.ProjectSource ??= SourceOf(db, t, Intake.SourceManual);
            var process = FullCompany(t) ? c.Process ?? ProcessForNew(db, c) : null;
            if (process != null && c.Product != null)
            {
                c.Process ??= process;
                ApplyProcess(c, process);
                Billing.Sync(db, c);
                return;
            }
            if (c.Product == null) return;

            if (c.BillingType == null || c.BillingType.Id == BillingType.BILLABLE.Id)
            {
                var kind = Billing.IsOwnWork(c) ? BillingType.INTERNAL : Billing.Resolve(c.Product, c.Kind);
                if (c.BillingType == null || c.BillingType.Id != kind.Id)
                    App.Log.Info($"Project {c.Name}: billing {c.BillingType?.Code} -> {kind.Code} ({(Billing.IsOwnApplication(c.Product) ? "own application" : "from the application")}).");
                c.BillingType = kind;
            }
            FromLegacy(db, c);
            Billing.Sync(db, c);
            return;
        }

        if (c.ProjectSource == null && Billing.Is(c, ProjectBilling.ESTIMATE)
            && c.FinancialApproval != null && c.FinancialApproval.Id == FinancialApproval.CUSTOMER.Id)
            FromLegacy(db, c);
    }

    public static CaseProcess ProcessForNew(AppDatabase db, Case c)
    {
        if (c == null) return null;
        var t = Scope.TenantOf(db, c);
        var company = Approval.CompanyOf(c) ?? c.Company;
        var byKind = Billing.IsMadeByHand(c) ? null : ProcessOfKind(db, t, c.Kind);
        return Proposed(db, t, company, byKind ?? c.ProjectSource?.DefaultProcess, "");
    }

    public static CaseProcess Proposed(AppDatabase db, Tenant t, Company company, CaseProcess preferred, string codes)
    {
        var allowed = Allowed(db, company);
        bool Ok(CaseProcess p) => p != null && (allowed.Count == 0 || allowed.Any(a => a.Id == p.Id));
        if (Ok(preferred)) return preferred;
        if (allowed.Count > 0) return allowed[0];
        return preferred ?? ProcessOf(db, t, codes);
    }

    public static List<CaseProcess> Allowed(AppDatabase db, Company company)
    {
        if (company == null) return new List<CaseProcess>();
        var cid = company.Id;
        return db.CompanyProcessSet.Where(x => x.Company.Id == cid).OrderBy(x => x.Order).Select(x => x.Process).ToList()
            .Where(p => p != null).ToList();
    }

    public static CaseProcess FirstProcess(AppDatabase db, IBusinessContext ctx, Company company) =>
        company == null || !Shown(db, ctx) ? null : Allowed(db, company).FirstOrDefault();

    public static long NextCompanyProcessOrder(AppDatabase db, Company company)
    {
        if (company == null) return 10;
        var cid = company.Id;
        var orders = db.CompanyProcessSet.Where(x => x.Company.Id == cid).Select(x => x.Order).ToList();
        return orders.Count == 0 ? 10 : orders.Max() + 10;
    }

    public static void Inherit(WorkItem w)
    {
        if (w?.Case != null && !w.Case.CustomerVisible) w.CustomerVisible = false;
    }

    public static string FillCodes(ProjectBilling b)
    {
        if (b == null) return "";
        if (b.Id == ProjectBilling.SLA.Id) return ProcessesSupport;
        if (b.Id == ProjectBilling.FLAT_RATE.Id) return ProcessesFlatRate;
        if (b.Id == ProjectBilling.ESTIMATE.Id || b.Id == ProjectBilling.ERP_ORDER.Id) return ProcessesDev;
        if (b.Id == ProjectBilling.INTERNAL_COST.Id) return ProcessesInternal;
        return "";
    }

    public sealed class FillPlan
    {
        public List<(Case Project, CaseProcess Process)> Assign = new List<(Case, CaseProcess)>();

        public Dictionary<string, int> ByProcess = new Dictionary<string, int>();

        public Dictionary<string, (int Count, string Codes)> Missing = new Dictionary<string, (int, string)>();
        public int Total;
    }

    public static FillPlan PlanFill(AppDatabase db, IBusinessContext ctx)
    {
        var plan = new FillPlan();
        var t = TenantContext.RequireCurrent(db, ctx);
        var projects = Scope.TenantProjects(db, t, db.CaseSet).Where(c => c.Process == null).ToList();
        plan.Total = projects.Count;
        var byBilling = new Dictionary<Guid, CaseProcess>();
        foreach (var c in projects)
        {
            var billing = c.ProjectBilling ?? FromLegacy(c);
            CaseProcess process = null;
            if (billing != null && !byBilling.TryGetValue(billing.Id, out process))
            {
                process = ProcessForBilling(db, t, billing);
                byBilling[billing.Id] = process;
            }
            if (process == null)
            {
                var key = billing?.Name ?? "–";
                plan.Missing[key] = (plan.Missing.TryGetValue(key, out var m) ? m.Count + 1 : 1, FillCodes(billing));
                continue;
            }
            plan.Assign.Add((c, process));
            plan.ByProcess[process.Name] = plan.ByProcess.TryGetValue(process.Name, out var n) ? n + 1 : 1;
        }
        return plan;
    }

    public static List<string> FillPreview(FillPlan plan)
    {
        var lines = new List<string>();
        if (plan.Total == 0)
        {
            lines.Add("Every project of the company has a process. Nothing to fill in.");
            return lines;
        }
        lines.Add($"Projects without a process (every state): {plan.Total}.");
        foreach (var kv in plan.ByProcess.OrderBy(x => x.Key))
            lines.Add($"{kv.Key}: {kv.Value} projects get it.");
        foreach (var kv in plan.Missing.OrderBy(x => x.Key))
            lines.Add(kv.Value.Codes == ""
                ? $"Billing {kv.Key}: {kv.Value.Count} projects stay without a process (no process for this billing)."
                : $"Billing {kv.Key}: {kv.Value.Count} projects stay without a process (the company has no process with the default billing {kv.Key}).");
        return lines;
    }

    sealed class FillView { public List<string> Lines; public int Assign; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AppDatabase, FillView> FillPreviews = new();

    static FillView ViewOfFill(AppDatabase db, IBusinessContext ctx)
    {
        if (FillPreviews.TryGetValue(db, out var view)) return view;
        var plan = PlanFill(db, ctx);
        view = new FillView { Lines = FillPreview(plan), Assign = plan.Assign.Count };
        FillPreviews.AddOrUpdate(db, view);
        return view;
    }

    public static bool FillsAny(AppDatabase db, IBusinessContext ctx) => ViewOfFill(db, ctx).Assign > 0;

    public static string FillPreviewLine(AppDatabase db, IBusinessContext ctx, int index)
    {
        var lines = ViewOfFill(db, ctx).Lines;
        return index >= 0 && index < lines.Count ? lines[index] : "";
    }

    public static bool MayFill(AppDatabase db, IBusinessContext ctx) =>
        Shown(db, ctx) && !Access.IsCustomer(db, ctx) && (Access.IsManager(db, ctx) || Access.Can(ctx, db, Permission.ProcessManage));

    public static string Fill(AppDatabase db, IBusinessContext ctx)
    {
        if (!MayFill(db, ctx))
            throw new BusinessException("You cannot fill in the processes of projects.");
        var plan = PlanFill(db, ctx);
        foreach (var (c, process) in plan.Assign)
        {
            c.Process = process;
            CaseEvents.Record(db, c, CaseEventKind.PROCESS, "", process.Name,
                "filled in by the billing (Settings › Projects)", "IMPORT");
        }
        if (plan.Assign.Count > 0) db.SaveChanges();
        var missing = plan.Missing.Values.Sum(x => x.Count);
        var counts = string.Join(", ", plan.ByProcess.OrderBy(x => x.Key).Select(kv => $"{kv.Key} {kv.Value}"));
        App.Log.Info($"[Project processes] {TenantContext.RequireCurrent(db, ctx).Code}: without a process {plan.Total}, filled in {plan.Assign.Count} ({counts}), left without a match {missing}.");
        if (plan.Total == 0) return "Every project of the company has a process.";
        return $"Processes filled in for {plan.Assign.Count} projects"
            + (counts == "" ? "" : $" ({counts})")
            + (missing > 0 ? $"; {missing} without a match stay without a process." : ".");
    }

    public static bool MayDelete(AppDatabase db, ProjectSource x)
    {
        if (x == null) return false;
        var id = x.Id;
        return !db.CaseSet.Any(c => c.ProjectSource != null && c.ProjectSource.Id == id)
            && !db.RequestSet.Any(r => r.ProjectSource != null && r.ProjectSource.Id == id);
    }

    public static IQueryable<CaseProcess> Processes(AppDatabase db, IBusinessContext ctx, Company company = null, CaseProcess current = null)
    {
        var cur = TemplateOf(current);
        var cid = cur?.Id;
        var all = TenantConfig.CurrentTemplates(db, ctx, db.CaseProcessSet);
        if (company != null)
        {
            var coid = company.Id;
            if (db.CompanyProcessSet.Any(x => x.Company.Id == coid))
                all = all.Where(p => db.CompanyProcessSet.Any(x => x.Company.Id == coid && x.Process.Id == p.Id) || (cid != null && p.Id == cid));
        }
        return all.OrderBy(p => p.Name);
    }

    public static IQueryable<ProjectSource> Sources(AppDatabase db, IBusinessContext ctx, ProjectSource current = null)
    {
        var cid = current?.Id;
        return TenantConfig.Current(db, ctx, db.ProjectSourceSet).Where(x => x.Active || (cid != null && x.Id == cid)).OrderBy(x => x.Name);
    }

    public static IEnumerable<ProjectBilling> BillingChoices(Case c) => Billing.Choices(c?.Product, c?.Company, c?.ProjectBilling);
}
