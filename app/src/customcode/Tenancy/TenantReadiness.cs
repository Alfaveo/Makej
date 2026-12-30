namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class TenantReadiness
{
    public const string Ok = "OK";
    public const string Warn = "WARN";
    public const string Missing = "MISSING";

    public const string FixProfile = "PROFILE";
    public const string FixModules = "MODULES";
    public const string FixSeries = "SERIES";
    public const string FixHolidays = "HOLIDAYS";
    public const string FixPeople = "PEOPLE";
    public const string FixMembers = "MEMBERS";
    public const string FixMail = "MAIL";
    public const string FixAiModel = "AI_MODEL";
    public const string FixAiPrompt = "AI_PROMPT";
    public const string FixPlanPrompts = "PLAN_PROMPTS";
    public const string FixMailbox = "MAILBOX";
    public const string FixSla = "SLA";
    public const string FixProcess = "PROCESS";
    public const string FixDiscipline = "DISCIPLINE";
    public const string FixPriority = "PRIORITY";
    public const string FixDocTemplate = "DOC_TEMPLATE";
    public const string FixDocLook = "DOC_LOOK";
    public const string FixIntegration = "INTEGRATION";

    public static readonly string[] MeetingPrompts = { PlanAi.MeetingDigest, MeetingAudio.Transcript };
    public static readonly string[] PlanPrompts = { PlanAi.PlanIngest, PlanAi.DocFill, ManagementSummary.PromptCode };

    static bool Cs => false;
    static string L(string en, string cs) => en;
    static string Names(IEnumerable<string> names, int max = 5)
    {
        var list = names.Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        return list.Count <= max ? string.Join(", ", list) : string.Join(", ", list.Take(max)) + $" and {list.Count - max} more";
    }

    static string Tab(string en, string cs) => ("Settings › " + en);

    sealed class Builder
    {
        public readonly List<ReadinessCheck> Rows = new List<ReadinessCheck>();
        string area = "";
        public void Area(string a) => area = a;
        public void Add(string item, string state, string detail, string where, string fix = "", string arg = "", bool blocking = true)
        {
            Rows.Add(new ReadinessCheck
            {
                Order = Rows.Count + 1,
                Area = area,
                Item = item,
                State = state,
                Blocking = state == Missing && blocking,
                Detail = detail,
                Where = where,
                Fix = state == Ok ? "" : fix,
                Arg = arg ?? "",
            });
        }
        public void Check(bool ok, string item, string okText, string missingText, string where, string fix = "", string arg = "", bool warnOnly = false) =>
            Add(item, ok ? Ok : warnOnly ? Warn : Missing, ok ? okText : missingText, where, fix, arg);
    }

    public static List<ReadinessCheck> Rows(AppDatabase db, IBusinessContext ctx)
    {
        if (ctx != null && Cache.TryGetValue(ctx, out var hit) && (DateTime.UtcNow - hit.At).TotalSeconds < 2) return hit.Rows;
        var rows = Of(db, TenantContext.Current(db, ctx), DateTime.Today);
        if (ctx != null) Cache.AddOrUpdate(ctx, new Cached { At = DateTime.UtcNow, Rows = rows });
        return rows;
    }

    sealed class Cached { public DateTime At; public List<ReadinessCheck> Rows; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IBusinessContext, Cached> Cache = new System.Runtime.CompilerServices.ConditionalWeakTable<IBusinessContext, Cached>();

    public static bool Needs(AppDatabase db, IBusinessContext ctx, string fix) => Rows(db, ctx).Any(r => r.Fix == fix);

    public static long HolidayYear(AppDatabase db, IBusinessContext ctx) =>
        Rows(db, ctx).Where(r => r.Fix == FixHolidays && long.TryParse(r.Arg, out _)).Select(r => long.Parse(r.Arg)).DefaultIfEmpty(DateTime.Today.Year).First();

    public static List<ReadinessCheck> Of(AppDatabase db, Tenant t, DateTime today)
    {
        var b = new Builder();
        if (t == null) return b.Rows;
        var tid = t.Id;
        bool time = TenantModules.On(t, TenantModule.Time), helpdesk = TenantModules.On(t, TenantModule.Helpdesk),
            billing = TenantModules.On(t, TenantModule.Billing), plan = TenantModules.On(t, TenantModule.Plan),
            meetings = TenantModules.On(t, TenantModule.Meetings);

        b.Area("Basics");
        var tabTenant = Tab("Company", "Company");
        b.Check(Has(t.Name), "Name", t.Name, "The company has no name.", tabTenant, FixProfile);
        b.Check(Has(t.IdentificationNumber), "Company ID", t.IdentificationNumber,
            "The company ID is empty - documents and invoices carry it.", tabTenant, FixProfile);
        b.Check(Has(t.DefaultLanguage), "Language", "English",
            "No language set - documents, reports and AI texts fall back to English.",
            tabTenant, FixProfile);
        b.Check(Has(t.Country), "Country", t.Country,
            "No country set - the holidays and the calendar follow the country.", tabTenant, FixProfile);
        var series = NumberSeriesService.SeriesOf(db, t, NumberSeriesService.Project);
        b.Check(series != null, "Case number series",
            series == null ? "" : "Next number: " + NumberSeriesService.Format(series.Pattern, series.Prefix, series.Counter + 1, today),
            "No PROJECT series - new cases get no number.", Tab("Number series", "Number series"), FixSeries);

        b.Area("Calendar");
        var tabPlan = Tab("Plan and calendar", "Plan and calendar");
        foreach (var year in new[] { today.Year, today.Year + 1 })
        {
            var n = PlanCalendar.Holidays(db, t, new DateTime(year, 1, 1), new DateTime(year, 12, 31)).Count;
            b.Check(n > 0, $"Holidays {year}", $"{n} holiday(s)",
                $"No holidays for {year} - capacities and SLA count them as working days.",
                tabPlan, FixHolidays, year.ToString());
        }
        b.Check(t.DefaultWeeklyHours > 0, "Default weekly hours", $"{t.DefaultWeeklyHours:0.##} h a week",
            "Not set - a person without their own hours counts with 40 h.",
            Tab("Modules", "Modules"), FixModules, warnOnly: true);

        b.Area("People");
        var tabPeople = Tab("Users and roles", "Users and roles");
        var customer = TenantRole.CUSTOMER;
        var members = db.TenantMembershipSet.Where(m => m.Tenant.Id == tid && m.Active && m.Role != customer).ToList();
        var memberUsers = new HashSet<Guid>(members.Where(m => m.User != null).Select(m => m.User.Id));
        var people = db.EmployeeSet.Where(e => e.Status == EmployeeStatus.ACTIVE).ToList()
            .Where(e => e.Account == null ? (e.CurrentTenant != null && e.CurrentTenant.Id == tid) : memberUsers.Contains(e.Account.Id))
            .OrderBy(e => e.Name).ToList();
        if (people.Count == 0)
            b.Add("Active people", Missing, "The company has no active person.", "People", FixPeople);
        else
        {
            var defaultHours = TenantModules.DefaultWeeklyHours(t);
            var noHours = people.Where(e => e.WeeklyHours <= 0).Select(e => e.Name).ToList();
            b.Add("Weekly hours", noHours.Count == 0 ? Ok : Warn,
                noHours.Count == 0 ? $"All {people.Count} people have their hours."
                    : $"{noHours.Count} of {people.Count} without hours, counted with the default {defaultHours:0.##} h: {Names(noHours)}. Leave 0 only knowingly.",
                "People", FixPeople);
            if (plan)
            {
                var noDiscipline = people.Where(e => e.Discipline == null).Select(e => e.Name).ToList();
                b.Add("Disciplines of people", noDiscipline.Count == 0 ? Ok : Warn,
                    noDiscipline.Count == 0 ? "Everybody has a discipline."
                        : $"Without a discipline (the plan cannot match their tasks): {Names(noDiscipline)}",
                    "People", FixPeople);
            }
            var noAccount = people.Where(e => e.Account == null).Select(e => e.Name).ToList();
            b.Add("User accounts", noAccount.Count == 0 ? Ok : Warn,
                noAccount.Count == 0 ? "Everybody can sign in."
                    : $"Without an account (cannot sign in, log time or get tasks by mail): {Names(noAccount)}",
                "People", FixPeople);
        }
        var noRole = members.Where(m => m.Role == null).Select(m => m.Name ?? m.User?.Name).ToList();
        b.Add("Roles of members", members.Count == 0 ? Missing : noRole.Count == 0 ? Ok : Warn,
            members.Count == 0 ? "The company has no member."
                : noRole.Count == 0 ? $"{members.Count} member(s), each with a role."
                : $"Without a role (they get Member): {Names(noRole)}",
            tabPeople, FixMembers);

        b.Area("Mail");
        var tabMail = Tab("Modules › Mail", "Modules › Mail");
        var smtp = Util.SmtpMailer.IsConfigured(t);
        if (!smtp)
            b.Add("Company SMTP", Missing,
                "Not set - the company sends no mail (customers, tasks, reports).", tabMail, FixMail);
        else if (t.MailTestOk == true && t.MailTestAt.HasValue)
            b.Add("Company SMTP", Ok,
                $"{t.SmtpServer}, sender {t.MailFromEmail}: verified {Lang.Stamp(false, t.MailTestAt)}.", tabMail);
        else if (t.MailTestOk == false && t.MailTestAt.HasValue)
            b.Add("Company SMTP", Warn,
                $"The test mail of {Lang.Stamp(false, t.MailTestAt)} failed: {t.MailTestError}", tabMail, FixMail);
        else
            b.Add("Company SMTP", Warn,
                $"Set ({t.SmtpServer}, sender {t.MailFromEmail}) but not verified - use Send a test mail on Settings › Modules › Mail.", tabMail);
        var redirect = OutgoingEmailOverride.Address;
        b.Add("Outgoing mail redirect", redirect == "" ? Ok : Warn,
            redirect == "" ? "Off: mail goes to its real recipients."
                : $"On: all mail of this instance goes to {redirect}. Expected on a test instance; turn it off before going live.",
            "Instance setting (administrator)");

        var needed = new List<(string Code, bool Required)>();
        if (meetings) needed.AddRange(MeetingPrompts.Select(c => (c, true)));
        if (plan) needed.AddRange(PlanPrompts.Select(c => (c, false)));
        if (needed.Count > 0)
        {
            b.Area("AI");
            var tabAi = Tab("AI", "AI");
            var model = AiService.ModelOf(db, t, null);
            var anyRequired = needed.Any(n => n.Required);
            b.Add("AI model", model != null ? Ok : anyRequired ? Missing : Warn,
                model != null ? $"{model.Name} ({model.Provider} {model.ModelName})"
                    : ("No active AI model - " + (meetings ? "meetings get no digest or transcript." : "the plan's AI buttons do not work.")),
                tabAi, FixAiModel);
            if (model != null)
            {
                var stored = (model.ApiKey ?? "").Trim();
                string state, text;
                if (stored == "") { state = anyRequired ? Missing : Warn; text = "The model has no API key."; }
                else if (Secrets.IsEnvReference(stored))
                {
                    var name = stored.Substring(Secrets.EnvPrefix.Length).Trim();
                    var present = Secrets.Resolve(stored) != "";
                    state = present ? Ok : anyRequired ? Missing : Warn;
                    text = present ? $"From the environment variable {name} (present)."
                        : $"The environment variable {name} is not set on this server.";
                }
                else if (Secrets.IsFeatureReference(stored))
                {
                    var present = Secrets.Resolve(stored) != "";
                    state = present ? Ok : anyRequired ? Missing : Warn;
                    text = present ? "From the instance feature AI gateway (set)."
                        : "The instance feature AI gateway is off or has no API key (instance configuration).";
                }
                else { state = Ok; text = "Stored in the settings (consider feature:AiGateway)."; }
                b.Add("API key", state, text, tabAi, FixAiModel);
            }
            foreach (var (code, required) in needed)
            {
                var prompt = AiService.PromptOf(db, t, code);
                var pm = prompt == null ? null : AiService.ModelOf(db, t, prompt);

                var seeds = prompt == null && global::AppNow.Platform.Packages.Makej.ai.PlanPrompts.WillSeed(db, t, code);
                var ok = prompt != null && pm != null || seeds;
                b.Add($"Prompt {code}", ok ? Ok : required ? Missing : Warn,
                    seeds ? "Created from the default on the first use."
                    : ok ? $"{prompt.Name} → {pm.Name}"
                        : prompt == null ? ("No active prompt - " + Use(code, false))
                        : "The prompt has no active model.",
                    tabAi, required ? FixAiPrompt : FixPlanPrompts, code);
            }
        }

        if (helpdesk)
        {
            b.Area("Helpdesk");
            var box = db.MailboxSet.FirstOrDefault(m => m.MailboxType == MailboxType.TICKET && m.Tenant.Id == tid);
            if (box == null)
                b.Add("Intake mailbox", Missing, "No helpdesk mailbox (type Tickets) - requests by mail do not come in.", tabMail, FixMailbox);
            else if (Has(box.LastError))
                b.Add("Intake mailbox", Warn, $"{box.Email}: the last read failed - {box.LastError}", tabMail);
            else if (!box.Autoprocessing)
                b.Add("Intake mailbox", Warn, $"{box.Email}: automatic reading is off.", tabMail);
            else
                b.Add("Intake mailbox", Ok,
                    box.LastCheckedAt.HasValue ? $"{box.Email}, read {Lang.Day(false, box.LastCheckedAt)} {box.LastCheckedAt:HH:mm}" : box.Email, tabMail);

            var apps = Scope.TenantApplications(db, t, db.ProductSet).ToList().Where(a => Sla.LevelOf(a) != SlaLevel.NONE).ToList();
            var missingLevels = apps.GroupBy(a => Sla.LevelOf(a)).Where(g => Sla.TargetOf(db, t, g.Key) == null)
                .Select(g => $"{g.Key.Name} ({Names(g.Select(a => a.Name), 3)})").ToList();
            b.Add("SLA levels", missingLevels.Count == 0 ? Ok : Missing,
                missingLevels.Count == 0
                    ? (apps.Count == 0 ? "No product has an SLA." : $"Every level used by {apps.Count} product(s) has its targets.")
                    : $"Products with an SLA level without targets: {string.Join("; ", missingLevels)}",
                Tab("Modules › Helpdesk", "Modules › Helpdesk"), FixSla);
        }

        if (plan)
        {
            b.Area("Plan");
            var tabProc = Tab("Processes", "Processes");
            var templates = TenantConfig.Of(t, db.CaseProcessSet).Where(p => p.IsTemplate).ToList();
            var templateIds = templates.Select(p => p.Id).ToList();
            var gated = new HashSet<Guid>(db.ProcessGateSet.Where(g => templateIds.Contains(g.Process.Id)).Select(g => g.Process.Id).ToList());
            var withGates = templates.Where(p => gated.Contains(p.Id)).Select(p => p.Name).ToList();
            b.Add("Process templates", templates.Count == 0 ? Missing : withGates.Count == 0 ? Warn : Ok,
                templates.Count == 0 ? "No process template - cases get no process."
                    : withGates.Count == 0 ? $"{templates.Count} template(s), none with gates."
                    : $"{templates.Count} template(s); with gates: {Names(withGates)}",
                tabProc, FixProcess);
            var disciplines = TenantConfig.Of(t, db.DisciplineSet).Count();
            b.Check(disciplines > 0, "Disciplines", $"{disciplines} discipline(s)",
                "No discipline - tasks cannot ask for one.", tabPlan, FixDiscipline);
            var labels = TenantConfig.Of(t, db.PriorityLabelSet).Count();
            b.Check(labels > 0, "Priority labels", $"{labels} label(s)",
                "No own labels - priorities show their names (Critical, High…).", tabPlan, FixPriority, warnOnly: true);

            b.Area("Documents");
            var tabTpl = Tab("Templates", "Templates");
            var docTemplates = TenantConfig.Of(t, db.DocumentTemplateSet).Where(d => d.Kind != DocumentChoices.SummaryEn).Count();
            b.Check(docTemplates > 0, "Document templates", $"{docTemplates} template(s)",
                "No document template - Create a document has nothing to offer.", tabTpl, FixDocTemplate);
            b.Check(DocLook.IsSet(t), "Document look", DocLook.Summary(t, ui: true),
                "Not set - documents use the default look without a logo.", tabTpl, FixDocLook, warnOnly: true);
        }

        if (billing)
        {
            b.Area("Billing");
            var flowErp = FlowErpApiClient.IsEnabledFor(t);
            b.Check(flowErp, "FlowERP", "Connected: approvals and hand-overs go to FlowERP.",
                "Not connected - approvals and hand-overs to FlowERP do not happen.",
                Tab("Modules › FlowERP", "Modules › FlowERP"), FixIntegration, warnOnly: true);
        }
        if (time)
        {
            b.Area("Time");
            var noRate = members.Where(m => m.User != null && people.Any(e => e.Account != null && e.Account.Id == m.User.Id) && !DeveloperRate.HasRate(m))
                .Select(m => m.Name ?? m.User.Name).ToList();
            b.Add("Rates", noRate.Count == 0 ? Ok : Warn,
                noRate.Count == 0 ? "Every member who logs time has a rate."
                    : $"Without a rate (their time costs 0): {Names(noRate)}",
                tabPeople, FixMembers);
            var noKeys = people.Where(e => PersonalInvoicing.AppOf(e) == PersonalInvoicing.FaktApp && (!Has(e.APIURL) || !Has(e.APIKEY))).Select(e => e.Name).ToList();
            if (noKeys.Count > 0)
                b.Add("FaktApp of contractors", Warn,
                    $"FaktApp chosen without API URL or key: {Names(noKeys)}", "People", FixPeople);
        }
        return b.Rows;
    }

    static string Use(string code, bool cs) => code switch
    {
        PlanAi.MeetingDigest => "meetings get no digest and proposals.",
        MeetingAudio.Transcript => "meeting recordings are not transcribed.",
        PlanAi.PlanIngest => "updating the plan from a document does not work.",
        PlanAi.DocFill => "documents are not filled in by AI.",
        ManagementSummary.PromptCode => "the management summary has no AI text.",
        _ => "this AI feature does not work.",
    };

    static bool Has(string s) => !string.IsNullOrWhiteSpace(s);

    public static Language LanguageOf(Tenant t) =>
        Language.ENGLISH;

    public static IQueryable<ReadinessCheck> Grid(AppDatabase db, IBusinessContext ctx) => Rows(db, ctx).AsQueryable();

    public static string Summary(AppDatabase db, IBusinessContext ctx)
    {
        var rows = Rows(db, ctx);
        var ok = rows.Count(r => r.State == Ok);
        var warn = rows.Count(r => r.State == Warn);
        var missing = rows.Count(r => r.State == Missing);
        return $"Ready {ok} / {rows.Count}"
            + (warn > 0 ? $" · {warn} warning(s)" : "")
            + (missing > 0 ? $" · {missing} missing" : "");
    }

    public static int BlockingCount(AppDatabase db, IBusinessContext ctx) => Rows(db, ctx).Count(r => r.Blocking);

    public static string BlockingText(AppDatabase db, IBusinessContext ctx)
    {
        var rows = Rows(db, ctx).Where(r => r.Blocking).ToList();
        return $"{rows.Count} blocking item(s): " + string.Join(", ", rows.Select(r => r.Item));
    }

    public static string StateText(ReadinessCheck r) =>
        r.State == Ok ? "✓ OK" : r.State == Warn ? "! Warning" : "✗ Missing";

    public static int StateRank(ReadinessCheck r) => r.State == Missing ? 0 : r.State == Warn ? 1 : 2;

    public static bool ShowOnMyDay(AppDatabase db, IBusinessContext ctx) =>
        TenantContext.Current(db, ctx) != null && Access.Can(ctx, db, Permission.TenantManage) && BlockingCount(db, ctx) > 0;

    public static string MyDayText(AppDatabase db, IBusinessContext ctx) =>
        "The company is not ready to go live. " + BlockingText(db, ctx)
        + ". See Settings › Readiness.";
}
