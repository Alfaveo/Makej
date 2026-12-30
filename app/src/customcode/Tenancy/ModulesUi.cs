namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;

public static class ModulesUi
{
    static bool Cs => false;
    static string L(string en, string cs) => en;
    static string E(string s) => WebUtility.HtmlEncode(s ?? "");
    static string Rel(string url) => string.IsNullOrEmpty(url) ? "" : (Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.PathAndQuery : url);

    public const string On = "On", Missing = "Missing", Off = "Off";

    public static readonly string[] Codes = { "PLAN", "MEETINGS", "TIME", "HELPDESK", "REPORTS", "MAIL" };
    public static readonly string[] Systems = { "FLOWERP", "FAKTAPP", "CLOSEVEO", "API" };
    public static bool IsSystem(string code) => Systems.Contains(Norm(code));

    static string Norm(string code) => (code ?? "").Trim().ToUpperInvariant() switch
    {
        "BILLING" => "FLOWERP",
        "INTEGRATIONS" => "API",
        var c => c,
    };
    public static bool Is(string code, string what) => Norm(code) == what;

    static TenantModule? ModuleOf(string code) => Norm(code) switch
    {
        "PLAN" => TenantModule.Plan,
        "MEETINGS" => TenantModule.Meetings,
        "TIME" => TenantModule.Time,
        "HELPDESK" => TenantModule.Helpdesk,
        "REPORTS" => TenantModule.Reports,
        _ => null,
    };

    public static bool IsSwitchable(string code) => ModuleOf(code) != null;

    public static bool IsOn(Tenant t, string code)
    {
        var m = ModuleOf(code);
        return m != null ? TenantModules.On(t, m.Value) : Norm(code) == "MAIL" ? Util.SmtpMailer.IsConfigured(t) : true;
    }

    public static void SetOn(Tenant t, string code, bool on)
    {
        switch (Norm(code))
        {
            case "PLAN": t.ModulePlan = on; break;
            case "MEETINGS": t.ModuleMeetings = on; break;
            case "TIME": t.ModuleTime = on; break;
            case "HELPDESK": t.ModuleHelpdesk = on; break;
            case "REPORTS": t.ModuleReports = on; break;
        }
    }

    public static bool CanSwitch(AppDatabase db, IBusinessContext ctx) =>
        Access.Can(ctx, db, Permission.ModulesManage) && TenancyUi.ShowsExpertSettings(db, ctx);

    public static bool CanSetUp(AppDatabase db, IBusinessContext ctx) => TenantMail.CanEdit(db, ctx);

    public static bool CanEditAny(AppDatabase db, IBusinessContext ctx, string code) => Norm(code) switch
    {
        "PLAN" => CanSwitch(db, ctx) || CanSetUp(db, ctx),
        "REPORTS" or "MAIL" => CanSetUp(db, ctx),
        "HELPDESK" => CanSwitch(db, ctx),
        _ => CanSwitch(db, ctx),
    };

    public static bool HasForm(string code) => Norm(code) is "PLAN" or "MEETINGS" or "TIME" or "HELPDESK" or "FLOWERP" or "REPORTS" or "MAIL";

    public static bool CanManageSystems(AppDatabase db, IBusinessContext ctx) =>
        Access.Can(ctx, db, Permission.IntegrationsManage) && TenancyUi.ShowsExpertSettings(db, ctx);

    public static bool CanOpen(AppDatabase db, IBusinessContext ctx, string code) =>
        TenancyUi.CanOpenSettings(db, ctx) && Norm(code) switch
        {
            "MAIL" => TenantMail.CanView(db, ctx),

            "FLOWERP" => CanManageSystems(db, ctx) || CanSwitch(db, ctx),
            "FAKTAPP" or "CLOSEVEO" or "API" => CanManageSystems(db, ctx),
            _ => Codes.Contains(Norm(code)),
        };

    public static string Title(string code) => Norm(code) switch
    {
        "PLAN" => "Plan",
        "MEETINGS" => "Meetings",
        "TIME" => "Time",
        "HELPDESK" => "Helpdesk",
        "REPORTS" => "Reports",
        "MAIL" => "Mail",
        "FLOWERP" => "FlowERP",
        "FAKTAPP" => "FaktApp",
        "CLOSEVEO" => "Closeveo",
        "API" => "API for other systems",
        _ => "Module",
    };

    public static string Info(string code) => Norm(code) switch
    {
        "PLAN" => "Milestones and gates of projects, tasks, the action list, capacities of the disciplines and the overview of the projects. Set how many hours a week a person works, from what load a discipline is overloaded and how many hours a task size S, M and L means. The daily summary mails each person what changed in their tasks.",
        "MEETINGS" => "Meetings of a project with minutes; AI writes their summary and proposes changes of the plan for a person to accept. With the feedback on, the AI also rates how the meeting was run. The AI needs the company's AI set up.",
        "TIME" => "Time tracking, timesheets and the statements of contractors. With the month close everybody confirms their time logs at the month end and a manager locks the month.",
        "HELPDESK" => "Requests of customers by e-mail and on the support pages. The mailboxes that take the requests are in the module Mail. Automatic triage gives every new request an AI proposal of its type, priority, estimate and assignee. The SLA targets below set by when a request of each level gets a response and a resolution.",
        "FLOWERP" => "Makej and FlowERP share customers and orders: a project can be made from an order of FlowERP or linked to its business case, approved projects go to FlowERP and the hours employees worked on its cases go there every month for the margins. With Billing the customer approves the estimate of a project (through an offer in FlowERP, without FlowERP through a link in an e-mail).",
        "FAKTAPP" => "Contractors invoice their worked time: an invoice from their statement goes to FaktApp of the person (their own accounting unit). Makej keeps the address and the key of FaktApp at each person, not at the company.",
        "CLOSEVEO" => "Closeveo (CRM) asks Makej for a project, for example a prototype of an application, and Makej tells it when the project is done or canceled, with the demo address and the hours.",
        "API" => "Tokens other systems call Makej with: FlowERP, Closeveo, a public page or an AI agent. A token is shown once when issued; store it in the other system.",

        "REPORTS" => "Report e-mails the company sends on its own through its mail (module Mail): the daily summary of time for the management (who worked how long on what) and the report of open projects to their owners. Tick the ones to send; Send now sends one at once.",
        "MAIL" => "The outgoing mail server (SMTP) the company sends approvals, statuses, summaries and messages through. Fill in the sender and the server, save, then check it with Send a test mail. The helpdesk mailboxes take the mail of customers.",
        _ => "",
    };

    public static string Guide(string code) => Norm(code) switch
    {
        "FLOWERP" => "1. In FlowERP issue the API key of the company.\n2. Add connection: the address of the FlowERP instance and that key, Enabled. Save.\n3. For FlowERP calling Makej (an order becomes a project) issue a token of type Partner in the card API for other systems and enter it in FlowERP with the address of Makej.\n4. Switch Billing on below when the customer should approve the estimates; set after how many days a waiting approval alerts the owner.",
        "FAKTAPP" => "1. The contractor finds in their FaktApp the API address and the key of their accounting unit.\n2. On the person's detail (People) fill in Invoicing application FAKTAPP, API URL and API key.\n3. The module Time must be on: the invoice comes from the person's statement, the button Send the invoice to FaktApp sends it.\n4. The people with FaktApp set are listed below.",
        "CLOSEVEO" => "1. In the card API for other systems issue a token of type Partner for Closeveo.\n2. In Closeveo: Modules › Makej › New connection with the address of Makej and that token as the API key.\n3. In Closeveo issue a token in its card API.\n4. Here Add connection: the address of Closeveo and the token from Closeveo, Enabled. Save. Without it Makej cannot tell Closeveo a project is done.\n5. The person Closeveo assigns the project to needs a user with the same e-mail in Makej.",
        "API" => "1. Issue API token: a name (who uses it) and the type (Partner for a system, Public page, Development).\n2. Copy the token at once: Makej stores only its fingerprint and never shows it again.\n3. Enter it in the other system with the address of Makej.\n4. A token that leaked or is no longer used: open it and revoke it. A system that still sends the old single key: Register legacy API key.",
        _ => "",
    };

    public static string Step(string code, int n)
    {
        var steps = Guide(code).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return n >= 1 && n <= steps.Length ? steps[n - 1] : "";
    }

    static int ConnectionCount(AppDatabase db, Tenant t, string partner)
    {
        var tid = t.Id;
        return db.TenantIntegrationSet.Count(x => x.Tenant != null && x.Tenant.Id == tid && x.Enabled && x.Partner != null && x.Partner.Code == partner && x.Url != null && x.Url != "");
    }

    public static IQueryable<Employee> FaktAppPeople(AppDatabase db, IBusinessContext ctx) =>
        Scope.Employees(db, ctx, db.EmployeeSet).Where(e => e.APIURL != null && e.APIURL != "" && e.APIKEY != null && e.APIKEY != ""
            && (e.InvoicingApp == null || e.InvoicingApp == "" || e.InvoicingApp.ToUpper() == PersonalInvoicing.FaktApp));

    public static IQueryable<TenantIntegration> Connections(AppDatabase db, IBusinessContext ctx, string partner) =>
        TenancyUi.Integrations(db, ctx, db.TenantIntegrationSet).Where(x => x.Partner != null && x.Partner.Code == partner);

    public static IQueryable<TenantIntegration> OtherConnections(AppDatabase db, IBusinessContext ctx) =>
        TenancyUi.Integrations(db, ctx, db.TenantIntegrationSet).Where(x => x.Partner == null || (x.Partner.Code != "FLOWERP" && x.Partner.Code != "CLOSEVEO"));

    public static bool HasSystemSwitch(string code) => Norm(code) is "FLOWERP" or "CLOSEVEO";

    static IQueryable<TenantIntegration> Rows(AppDatabase db, Tenant t, string code)
    {
        var tid = t.Id;
        var partner = Norm(code);
        return db.TenantIntegrationSet.Where(x => x.Tenant != null && x.Tenant.Id == tid && x.Partner != null && x.Partner.Code == partner && x.Url != null && x.Url != "");
    }

    public static bool CanSwitchOnSystem(AppDatabase db, IBusinessContext ctx, Tenant t, string code) =>
        t != null && HasSystemSwitch(code) && CanManageSystems(db, ctx) && !Rows(db, t, code).Any(x => x.Enabled) && Rows(db, t, code).Any();

    public static bool CanSwitchOffSystem(AppDatabase db, IBusinessContext ctx, Tenant t, string code) =>
        t != null && HasSystemSwitch(code) && CanManageSystems(db, ctx) && Rows(db, t, code).Any(x => x.Enabled);

    public static int SetSystemOn(AppDatabase db, Tenant t, string code, bool on)
    {
        var rows = Rows(db, t, code).ToList();
        foreach (var r in rows) r.Enabled = on;
        return rows.Count;
    }

    public static string LevelOf(AppDatabase db, IBusinessContext ctx, Tenant t, string code)
    {
        if (t == null) return Off;
        switch (Norm(code))
        {
            case "MAIL": return Util.SmtpMailer.IsConfigured(t) ? On : Missing;
            case "FLOWERP":

                return ConnectionCount(db, t, "FLOWERP") > 0 ? On : TenantModules.On(t, TenantModule.Billing) ? Missing : Off;
            case "FAKTAPP":
                return FaktAppPeople(db, ctx).Any() ? On : Off;
            case "CLOSEVEO":
                return ConnectionCount(db, t, "CLOSEVEO") > 0 ? On : Off;
            case "API":
                var aid = t.Id;
                return db.ApiTokenSet.Any(x => x.Tenant != null && x.Tenant.Id == aid && x.Active) ? On : Off;
            case "REPORTS":
                return !TenantModules.On(t, TenantModule.Reports) ? Off : Util.SmtpMailer.IsConfigured(t) ? On : Missing;
            case "HELPDESK":
                if (!TenantModules.On(t, TenantModule.Helpdesk)) return Off;
                var hid = t.Id;
                return db.MailboxSet.Any(m => m.Tenant.Id == hid) ? On : Missing;
            default:
                return IsOn(t, code) ? On : Off;
        }
    }

    public static string LevelLabel(string code, string level) =>
        level == Missing ? "Needs setup"
        : IsSystem(code) ? (level == On ? "Connected" : "Not connected")
        : level == On ? "On" : "Off";

    public static string StateSentence(AppDatabase db, IBusinessContext ctx, Tenant t, string code)
    {
        if (t == null) return "";
        var level = LevelOf(db, ctx, t, code);
        switch (Norm(code))
        {
            case "MAIL":
                var tid = t.Id;
                var boxes = db.MailboxSet.Count(m => m.Tenant != null && m.Tenant.Id == tid);
                return (level == On ? $"Sends as {t.MailFromEmail} through {t.SmtpServer}."
                                    : "No outgoing mail server: the company sends nothing.")
                       + " " + $"Mailboxes: {boxes}.";
            case "REPORTS":
                return level == Missing ? "The company has no outgoing mail: no report goes out." : "";
            case "HELPDESK":
                return level == Missing ? "No mailbox takes the requests yet (module Mail)." : level == On ? HelpdeskTriage.SettingLine(t) : "";
            case "TIME":
                return level == On ? MonthClose.SwitchText(t) : "";
            case "FLOWERP":
                var billing = TenantModules.On(t, TenantModule.Billing);
                var instance = level != On && FlowErpApiClient.Target().Enabled
                    ? " " + "The instance has its own FlowERP set by its administrator: it is used without a connection of the company."
                    : "";
                if (level == Missing)
                    return "Billing is on without FlowERP: the customer approves the estimate through a link, nothing is handed over." + instance;
                if (level == On)
                    return "Connected." + " " + (billing ? "Billing on." : "Billing off.");
                return instance.Trim();
            case "FAKTAPP":
                var people = FaktAppPeople(db, ctx).Count();
                return people > 0 ? $"FaktApp set for {people} people." : "";
            case "API":
                var tok = t.Id;
                var tokens = db.ApiTokenSet.Count(x => x.Tenant != null && x.Tenant.Id == tok && x.Active);
                return tokens > 0 ? $"Active tokens: {tokens}." : "";
            default:
                return "";
        }
    }

    public static string DetailUrl(Tenant t, string code)
    {
        string page;
        try { page = Rel(App.Urls.Pages.ConfigureModule.Generate()); }
        catch (Exception) { page = "/app/standalone/module"; }
        return page + (page.Contains("?") ? "&" : "?") + "Tenant=" + t.Id + "&Code=" + Norm(code) + "&displayAsModal=True";
    }

    static string CardSentence(AppDatabase db, IBusinessContext ctx, Tenant t, string code)
    {
        var s = StateSentence(db, ctx, t, code);
        if (s != "") return s;
        var info = Info(code);
        var cut = info.IndexOf(". ", StringComparison.Ordinal);
        return cut > 0 ? info.Substring(0, cut + 1) : info;
    }

    public static string CardsHtml(AppDatabase db, IBusinessContext ctx)
    {
        var t = TenantContext.Current(db, ctx);
        if (t == null) return "";
        var sb = new StringBuilder();
        Group(sb, db, ctx, t, "Modules", Codes);
        Group(sb, db, ctx, t, "Connected systems", Systems);
        return sb.ToString();
    }

    static void Group(StringBuilder sb, AppDatabase db, IBusinessContext ctx, Tenant t, string title, string[] codes)
    {
        var shown = codes.Where(c => CanOpen(db, ctx, c)).ToList();
        if (shown.Count == 0) return;
        sb.Append("<h3 class=\"md-h\">").Append(E(title)).Append("</h3><div class=\"md-grid\">");
        foreach (var code in shown)
        {
            var level = LevelOf(db, ctx, t, code);
            var cls = "md-c " + (level == On ? "on" : level == Missing ? "miss" : "off");
            var label = LevelLabel(code, level);
            sb.Append("<a class=\"").Append(cls).Append("\" href=\"").Append(E(DetailUrl(t, code))).Append("\">")
              .Append("<b>").Append(E(Title(code))).Append("</b>")
              .Append("<span class=\"md-s\">").Append(E(label)).Append("</span>")
              .Append("<span class=\"md-t\">").Append(E(CardSentence(db, ctx, t, code))).Append("</span></a>");
        }
        sb.Append("</div>");
    }

    public const string Css = @"
.md-h{font-size:15px;font-weight:600;margin:20px 0 10px;color:var(--jv-surface-secondary-primaryText,#1d2433)}
.md-h:first-child{margin-top:0}
.md-grid{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:12px}
@media (max-width:900px){.md-grid{grid-template-columns:repeat(2,minmax(0,1fr))}}
@media (max-width:560px){.md-grid{grid-template-columns:minmax(0,1fr)}}
.md-c{display:flex;flex-direction:column;gap:3px;border:1px solid var(--jv-component-layout-borderColor,#e7e9ee);border-radius:var(--jv-borderRadius-md,0.5rem);padding:12px 14px;min-height:104px;box-sizing:border-box;background:var(--jv-component-layout-surface-background,#ffffff);color:var(--jv-surface-secondary-primaryText,#1d2433);text-decoration:none}
.md-c:hover{border-color:var(--jv-component-input-default-border,#cfd4dd);box-shadow:var(--jv-boxShadow-md,0 4px 12px -2px rgb(16 24 40 / 0.08))}
.md-c.on{background:var(--jv-color-success-lightest,#e7f4ec);border-color:var(--jv-color-success-light,#9fd3b4)}
.md-c.miss{background:var(--jv-color-warning-lightest,#fdf1df);border-color:var(--jv-color-warning-light,#f0c987)}
.md-c b{font-size:14px;line-height:20px}
.md-s{font-size:12px;font-weight:600;color:var(--jv-surface-secondary-secondaryText,#5b6475)}
.md-c.on .md-s{color:var(--jv-color-success-darkest,#2a8c55)}
.md-c.miss .md-s{color:var(--jv-color-warning-darkest,#9a5b06)}
.md-t{font-size:12px;line-height:16px;color:var(--jv-surface-secondary-secondaryText,#5b6475)}
";
}
