namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;

public static class PublicPortal
{
    public const string SecretVariable = "JV_PUBLIC_LINK_SECRET";
    public const int DefaultValidDays = 90;
    public const int ApprovalValidDays = 30;

    public static (string Token, string Url, ApiToken Row) IssueLink(AppDatabase db, Product application, int validDays, string name)
    {
        if (application == null) throw new BusinessException("Choose the product.");
        var tenant = Scope.TenantOf(db, application) ?? throw new BusinessException("The product belongs to no company.");
        var days = validDays > 0 ? validDays : DefaultValidDays;
        var prefix = Random(8);
        var token = ApiAuth.TokenPrefix + prefix + "_" + Random(32);
        var row = db.ApiTokenSet.Add(new ApiToken
        {
            Tenant = tenant,
            Type = ApiTokenType.PUBLIC_PAGE,
            Product = application,
            Company = application.Company,
            Name = string.IsNullOrWhiteSpace(name) ? $"Support page {application.Name}" : name.Trim(),
            Hash = ApiAuth.Hash(token),
            Prefix = prefix,
            Active = true,
            ValidUntil = DateTime.Today.AddDays(days).AddHours(23).AddMinutes(59),
        });
        App.Log.Info($"[Portal] support page token {prefix} for {application.Name} ({tenant.Code}), valid until {row.ValidUntil:yyyy-MM-dd}.");
        return (token, SupportUrl(token), row);
    }

    public static string SupportUrl(string token) => App.Urls.Pages.Support_Portal.GeneratePublic() + "?Token=" + Uri.EscapeDataString(token ?? "");

    public static string WhyNot(AppDatabase db, string token)
    {
        if (string.IsNullOrWhiteSpace(token)) return "no token";
        var row = ApiAuth.TokenOf(db, token.Trim(), ApiTokenType.PUBLIC_PAGE);
        if (row == null) return "unknown, revoked or not a public page token";
        if (row.ValidUntil.HasValue && row.ValidUntil.Value < DateTime.Now) return "the link has expired";
        if (row.Product == null) return "the token has no product";
        if (row.Tenant == null || !row.Tenant.Active) return "the tenant is not active";
        if (row.Product.AppStatus == AppStatus.CLOSED) return "the product is closed";
        return null;
    }

    public static bool CanOpen(AppDatabase db, string token) => WhyNot(db, token) == null;

    public static ApiToken Require(AppDatabase db, string token)
    {
        var why = WhyNot(db, token);
        if (why != null)
        {
            App.Log.Warning($"[Portal] support page refused: {why}");
            throw new BusinessException("This link is not valid or has expired. Please ask your contact person for a new link.");
        }
        var row = ApiAuth.TokenOf(db, token.Trim(), ApiTokenType.PUBLIC_PAGE);
        row.LastUsedAt = DateTime.Now;
        return row;
    }

    public static Product ApplicationOf(AppDatabase db, string token) =>
        CanOpen(db, token) ? ApiAuth.TokenOf(db, token.Trim(), ApiTokenType.PUBLIC_PAGE)?.Product : null;

    public static IQueryable<Case> Projects(AppDatabase db, string token, IQueryable<Case> set)
    {
        var application = ApplicationOf(db, token);
        if (application == null) return set.Where(p => false);
        var aid = application.Id;
        var canceled = CaseStatus.CANCELED;
        return set.Where(p => p.Product.Id == aid && p.Status != canceled).OrderByDescending(p => p.CreatedDate);
    }

    public static Case CreateRequest(AppDatabase db, string token, string subject, string message, RequestKind kind, string email)
    {
        var row = Require(db, token);
        if (string.IsNullOrWhiteSpace(subject)) throw new BusinessException("Write what the request is about (Subject).");
        if (string.IsNullOrWhiteSpace(message)) throw new BusinessException("Describe the request (Message).");
        var application = row.Product;
        var address = (email ?? "").Trim();
        var contact = Intake.ContactOf(db, address, application.Company);
        if (contact == null && address != "")
            contact = db.ContactSet.Add(new Contact { Name = address, Email = address, Company = application.Company, ContactRole = ContactRole.DEFAULT });
        contact ??= db.ContactSet.Where(c => c.Company == application.Company).ToList().OrderBy(c => c.ContactRole == ContactRole.SIGNATURE ? 0 : 1).FirstOrDefault();
        var project = Intake.CreateRequest(db, application, contact, address == "" ? "customer page" : address, subject, Html(message), kind, Intake.SourcePortal, DateTime.Now);
        HelpdeskTriage.AfterIntake(db, project, HelpdeskTriage.TriggerPortal);
        App.Log.Info($"[Portal] request '{project.Name}' in {application.Name} from {(address == "" ? "the customer page" : address)}.");
        return project;
    }

    public static CaseMessage AddMessage(AppDatabase db, string token, Case project, string message, string email)
    {
        var row = Require(db, token);
        if (project == null || project.Product == null || project.Product.Id != row.Product.Id)
            throw new BusinessException("Choose one of your projects.");
        if (string.IsNullOrWhiteSpace(message)) throw new BusinessException("Write the message.");
        var address = (email ?? "").Trim();
        var msg = db.CaseMessageSet.Add(new CaseMessage
        {
            Case = project,
            Subject = "Message from the customer page",
            Body = Html(message),
            SentBy = address == "" ? "customer page" : address,
            SentByCustomerContact = Intake.ContactOf(db, address, project.Company),
            Type = MessageType.CUSTOMER,
            CreatedAt = DateTime.Now,
            ExternalId = "",
            MailedTo = "",
        });
        CustomerComms.OnCustomerMessage(db, project, msg);
        return msg;
    }

    internal static string Html(string text) => (text ?? "").Contains("<") ? text : "<p>" + WebUtility.HtmlEncode(text ?? "").Replace("\n", "<br/>") + "</p>";

    public static string ApprovalToken(AppDatabase db, Case project, DateTime? expiry = null)
    {
        if (project == null) return "";
        var date = (expiry ?? DateTime.Today.AddDays(ApprovalValidDays)).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        return date + "." + Sign(db, project, "approval", date);
    }

    public static string ApprovalUrl(AppDatabase db, Case project, DateTime? expiry = null) =>
        App.Urls.Pages.Estimate_Approval.GeneratePublic() + $"?Project={project.Id}&Token={Uri.EscapeDataString(ApprovalToken(db, project, expiry))}";

    public static string WhyNotApproval(AppDatabase db, Case project, string token)
    {
        if (project == null) return "no project";
        if (string.IsNullOrWhiteSpace(token)) return "no token";
        var parts = token.Trim().Split('.');
        if (parts.Length != 2) return "malformed token";
        if (!DateTime.TryParseExact(parts[0], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expiry)) return "malformed expiry";
        if (!Verify(db, project, "approval", parts[0], parts[1], ApprovalValidDays)) return "the token belongs to another project";
        if (expiry.Date < DateTime.Today) return "the link has expired";
        if (project.Status != CaseStatus.SENT) return $"the estimate is decided already ({project.Status?.Name})";

        if (ProductApprovals.Pending(db, project) != null) return "the project waits for a product approval";

        if (!Approval.CanDecideInMakej(project)) return "the estimate is approved in FlowERP (customer approval)";
        return null;
    }

    public static bool CanApprove(AppDatabase db, Case project, string token) => WhyNotApproval(db, project, token) == null;

    public static bool CanApprove(AppDatabase db, IBusinessContext ctx, Case project, string token) =>
        CanApprove(db, project, token) && WhyNotDecide(db, ctx, project) == null;

    public static bool IsSignedIn(IBusinessContext ctx) =>
        ctx?.User != null && ctx.User != BusinessUser.Empty && ctx.User.Type == BusinessUserType.RegularUser;

    public static string WhyNotDecide(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null || !IsSignedIn(ctx)) return null;
        if (Access.CanIn(ctx, db, Permission.EstimateApprove, project.Tenant)) return null;
        var approver = (project.ApprovalContact?.Email ?? "").Trim();
        if (approver != "" && string.Equals(approver, (ctx.User.Email ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return null;
        return $"{ctx.User.Name} is signed in to Makej without the permission {Permission.EstimateApprove.Code}";
    }

    public static void RequireApproval(AppDatabase db, Case project, string token)
    {
        var why = WhyNotApproval(db, project, token);
        if (why != null)
        {
            App.Log.Warning($"[Portal] approval of {project?.Name}: refused ({why})");

            if (IsDecided(why))
                throw new BusinessException("The estimate is decided already. " + PublicStateOf(project));
            throw new BusinessException("This approval link is not valid or has expired.");
        }
    }

    public static void RequireApproval(AppDatabase db, IBusinessContext ctx, Case project, string token)
    {
        RequireApproval(db, project, token);
        var why = WhyNotDecide(db, ctx, project);
        if (why != null)
        {
            App.Log.Warning($"[Portal] approval of {project.Name}: refused ({why})");
            throw new BusinessException("You are signed in to Makej without the permission to approve estimates. The estimate is the customer's to decide.");
        }
    }

    public static (bool Ok, string Message) Approve(AppDatabase db, Case project, string token, string name) => Approve(db, null, project, token, name);

    public static (bool Ok, string Message) Approve(AppDatabase db, IBusinessContext ctx, Case project, string token, string name)
    {
        RequireApproval(db, ctx, project, token);
        var who = string.IsNullOrWhiteSpace(name) ? (project.ApprovalContact?.Name ?? "the customer") : name.Trim();

        SystemState.Mark(project);
        if (!project.CanChangeState(CaseStatus.OPEN)) return Blocked(db, project, who, "the state machine refuses SENT -> OPEN");
        try { project.Status = CaseStatus.OPEN; }
        catch (InvalidOperationException ex) { return Blocked(db, project, who, (ex.InnerException ?? ex).Message); }
        project.ApprovedDate = DateTime.Now;
        Decided(db, project, $"Approved by {who}{SignedInNote(ctx)} through the approval link (estimate {project.EstimatedHours:0.##} h).", who);
        return (true, "Thank you - the estimate is approved.");
    }

    public const string BlockedKeyPrefix = "approval-blocked:";
    public static string BlockedKey(Case project) => BlockedKeyPrefix + project.Id.ToString("N");

    private static (bool Ok, string Message) Blocked(AppDatabase db, Case project, string who, string why)
    {
        var missing = MissingForOpen(project);
        App.Log.Warning($"[Portal] approval of {project.Number} {project.Name} by {who}: the project cannot go to In progress ({why}; missing: {(missing.Count == 0 ? "?" : string.Join(", ", missing.Select(m => m.En)))}).");
        var t = project.Tenant;
        string L(string en, string cs) => ProjectWatch.L(t, en, cs);
        var list = missing.Count == 0 ? "see the conditions of Development on the project"
            : string.Join(", ", missing.Select(m => L(m.En, m.Cs)));

        WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = BlockedKey(project),
            Kind = WorkItemKind.CHANGE_REQUEST_DECIDED,
            Severity = Severity.WARNING,
            Title = $"The customer wants to approve the estimate, the project misses data: {list} - {WorkItemInbox.ProjectLabel(project)}",
            Body = "<p>" + WebUtility.HtmlEncode($"{who} tried to approve the estimate ({project.EstimatedHours:0.##} h) through the approval link on {Lang.Date(false, DateTime.Now)} {DateTime.Now:H:mm}, but the project cannot go to Development: {list}. Fill it in and move the project to Development (the approval link stays valid while the project waits for approval).") + "</p>",
            Project = project,
            Assignee = project.Owner,
            Tenant = t,
            Due = DateTime.Today,
            Source = WorkItemInbox.SourceHuman,
        });

        db.SaveChanges();
        return (false, "The estimate cannot be approved through the link right now - the project is missing data on our side. We have told the project leader, who will get back to you.");
    }

    public static System.Collections.Generic.List<(string En, string Cs)> MissingForOpen(Case p)
    {
        var r = new System.Collections.Generic.List<(string En, string Cs)>();
        if (p == null || StateImport.Has(p)) return r;
        var pm = CaseProcesses.ProjectManagement(p);
        if (!pm && string.IsNullOrEmpty(p.Summary)) r.Add(("the summary", "the summary"));
        if (p.Product == null || p.Product.AppStatus != AppStatus.ACTIVE) r.Add(("an active product", "an active product"));
        if (!pm && p.EstimatedHours <= 0m) r.Add(("the time estimate", "the time estimate"));
        if (CaseProcesses.DeadlineRequired(p) && !p.PromisedDate.HasValue && !p.EstimatedFinish.HasValue) r.Add(("a deadline (the process requires it)", "a deadline (the process requires it)"));
        return r;
    }

    public static void AfterState(AppDatabase db, Case p, CaseStatus previous)
    {
        if (p == null || previous == null || previous.Id != CaseStatus.SENT.Id || p.Status == CaseStatus.SENT) return;
        WorkItemInbox.Resolve(db, BlockedKey(p), "the project is " + p.Status?.Name);
    }

    public static string Decline(AppDatabase db, Case project, string token, string reason) => Decline(db, null, project, token, reason);

    public static string Decline(AppDatabase db, IBusinessContext ctx, Case project, string token, string reason)
    {
        RequireApproval(db, ctx, project, token);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Please tell us why you decline the estimate.");
        project.RejectedDate = DateTime.Now;
        project.ReasonRejected = reason.Trim();
        SystemState.Mark(project).Status = CaseStatus.REJECTED;
        Decided(db, project, $"Declined{SignedInNote(ctx)} through the approval link: {reason.Trim()}", project.ApprovalContact?.Name ?? "the customer");
        return "The estimate is declined - thank you for telling us why.";
    }

    private static string SignedInNote(IBusinessContext ctx) => IsSignedIn(ctx) ? $" (entered by {ctx.User.Name}, signed in to Makej)" : "";

    private static void Decided(AppDatabase db, Case project, string text, string who)
    {
        db.CaseMessageSet.Add(new CaseMessage { Case = project, Subject = "Estimate decision", Body = "<p>" + WebUtility.HtmlEncode(text) + "</p>", SentBy = who, Type = MessageType.CUSTOMER, CreatedAt = DateTime.Now, ExternalId = CustomerComms.EstimateDecisionId });
        WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = "cr:" + project.Id + ":" + project.Status?.Code,
            Kind = WorkItemKind.CHANGE_REQUEST_DECIDED,
            Title = (project.Status == CaseStatus.OPEN ? "Approved: " : "Declined: ") + WorkItemInbox.ProjectLabel(project),
            Body = text,
            Project = project,
            Assignee = project.Owner,
            Source = WorkItemInbox.SourceHuman,
        });
        App.Log.Info($"[Portal] {project.Name}: {text}");
    }

    public const int LegacyNone = -1;

    public static readonly DateTime LegacyKeyRetired = new DateTime(2026, 11, 10);

    public static bool EnsureLinkSecret(Tenant tenant)
    {
        if (tenant == null || !string.IsNullOrEmpty(tenant.PublicLinkSecret)) return false;
        tenant.PublicLinkSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        tenant.PublicLinkSecretCreatedAt ??= DateTime.Now;
        return true;
    }

    static string EnsureSecret(AppDatabase db, Tenant tenant)
    {
        if (tenant == null) return "";
        if (!EnsureLinkSecret(tenant)) return tenant.PublicLinkSecret;
        try { db.SaveChanges(); App.Log.Info($"[Portal] {tenant.Code}: the public link secret made."); }
        catch (Exception ex) { App.Log.Warning($"[Portal] {tenant.Code}: the public link secret not saved yet - {ex.Message}"); }
        return tenant.PublicLinkSecret;
    }

    static string Mac(string key, string payload)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(key));
        var mac = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload ?? ""));
        return Convert.ToBase64String(mac, 0, 18).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    static string EnvSecret => Environment.GetEnvironmentVariable(SecretVariable) ?? "";

    static string LegacyKey(Tenant tenant, string purpose) => "makej:" + purpose + ":" + (tenant?.Id.ToString() ?? "-") + ":" + EnvSecret;

    static string Key(Tenant tenant, string purpose, string secret) => "makej:v2:" + purpose + ":" + (tenant?.Id.ToString() ?? "-") + ":" + EnvSecret + ":" + secret;

    static Tenant TenantOf(AppDatabase db, Case project) => project.Tenant;

    internal static string Sign(AppDatabase db, Case project, string purpose, string expiry) =>
        Sign(db, TenantOf(db, project), purpose, project.Id.ToString("N") + "|" + expiry);

    internal static string Sign(AppDatabase db, Tenant tenant, string purpose, string payload)
    {
        var secret = EnsureSecret(db, tenant);
        return Mac(secret == "" ? LegacyKey(tenant, purpose) : Key(tenant, purpose, secret), payload);
    }

    internal static bool Verify(AppDatabase db, Case project, string purpose, string expiry, string signature, int legacyDays) =>
        project != null && Verify(TenantOf(db, project), purpose, project.Id.ToString("N") + "|" + expiry, expiry, signature, legacyDays);

    internal static bool Verify(Tenant tenant, string purpose, string payload, string expiry, string signature, int legacyDays)
    {
        var secret = tenant?.PublicLinkSecret ?? "";
        if (secret == "") return false;
        if (FixedEquals(Mac(Key(tenant, purpose, secret), payload), signature)) return true;
        if (!LegacyWindow(tenant, expiry, legacyDays)) return false;
        return FixedEquals(Mac(LegacyKey(tenant, purpose), payload), signature);
    }

    internal static bool LegacyWindow(Tenant tenant, string expiry, int legacyDays)
    {
        if (legacyDays == LegacyNone || tenant == null || !tenant.PublicLinkSecretCreatedAt.HasValue) return false;
        if (tenant.CreatedDate >= LegacyKeyRetired) return false;
        if (!DateTime.TryParseExact(expiry ?? "", "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var until)) return false;
        return until.Date <= tenant.PublicLinkSecretCreatedAt.Value.Date.AddDays(legacyDays);
    }

    internal static bool FixedEquals(string a, string b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        var diff = 0;
        for (var i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
        return diff == 0;
    }

    private const string Alphabet = "abcdefghijklmnopqrstuvwxyz0123456789";
    private static string Random(int length)
    {
        var bytes = RandomNumberGenerator.GetBytes(length);
        var chars = new char[length];
        for (var i = 0; i < length; i++) chars[i] = Alphabet[bytes[i] % Alphabet.Length];
        return new string(chars);
    }

    private const string Ink = "#1f2937";
    private const string Muted = "#6b7280";
    private static string E(string s) => WebUtility.HtmlEncode(s ?? "");

    public static string InvalidHtml() =>
        "<div style=\"padding:28px 16px;text-align:center;font-family:inherit\">"
        + "<div style=\"font-size:20px;font-weight:700;color:#b91c1c\">This link is not valid or has expired</div>"
        + "<div style=\"color:#6b7280;margin-top:6px\">Please ask your contact person for a new link.</div></div>";

    public static string InvalidHtml(Case p) =>
        "<div style=\"padding:28px 16px;text-align:center;font-family:inherit\">"
        + "<div style=\"font-size:20px;font-weight:700;color:#b91c1c\">" + E("This link is not valid or has expired") + "</div>"
        + "<div style=\"color:#6b7280;margin-top:6px\">" + E("Please ask your contact person for a new link.") + "</div></div>";

    public static string ApprovalText(Case p, string en, string cs) => p == null ? Lang.L(en, cs) : CustomerComms.T(p, cs, en);

    private static bool IsDecided(string why) => why != null && why.StartsWith("the estimate is decided");

    public static string Html(AppDatabase db, string token)
    {
        var application = ApplicationOf(db, token);
        if (application == null) return InvalidHtml();
        var now = DateTime.Now;
        var sb = new StringBuilder("<div style=\"font-family:inherit;color:" + Ink + "\">");
        sb.Append("<div style=\"font-size:20px;font-weight:700\">").Append(E(application.Name)).Append("</div>")
          .Append("<div style=\"color:").Append(Muted).Append(";margin:2px 0 12px\">").Append(E(application.Company?.Name)).Append(" - support. ")
          .Append(E(Sla.LevelOf(application) == SlaLevel.NONE ? "No SLA." : "SLA " + Sla.LevelOf(application).Name + ".")).Append("</div>");
        var aid = application.Id;
        var projects = db.CaseSet.Where(p => p.Product.Id == aid && p.Status != CaseStatus.CANCELED).ToList().OrderByDescending(p => p.CreatedDate).Take(50).ToList();
        if (projects.Count == 0)
            sb.Append("<div style=\"color:").Append(Muted).Append("\">No requests yet. Use the form below to send the first one.</div>");
        else
        {

            sb.Append("<style>.mk-req{container-type:inline-size;overflow-x:auto !important;max-width:100% !important;width:100%}.mk-req table{border-collapse:collapse;width:100% !important;max-width:100%;table-layout:auto;font-size:13px}")
              .Append(".mk-req th,.mk-req td{padding:4px 8px;vertical-align:top;text-align:left;white-space:normal !important}.mk-req .wrap{overflow-wrap:anywhere !important;word-break:normal;min-width:120px}")
              .Append(".mk-req .nowrap{white-space:nowrap !important}@container (max-width:900px){.mk-req .kind{display:none !important}}</style>");
            sb.Append("<div class=\"mk-req\" style=\"overflow-x:auto;max-width:100%\"><table><tr style=\"color:").Append(Muted).Append("\">")
              .Append("<th class=\"nowrap\">Number</th><th>Request</th><th class=\"kind\">Kind</th><th class=\"nowrap\">State</th><th>SLA</th></tr>");
            foreach (var p in projects)
                sb.Append("<tr style=\"border-top:1px solid #e5e7eb\" data-project=\"").Append(p.Id).Append("\">")
                  .Append("<td class=\"nowrap\"><a href=\"").Append(E(CustomerComms.RequestUrl(db, p))).Append("\">").Append(E(string.IsNullOrWhiteSpace(p.Number) ? "open" : p.Number)).Append("</a></td>")
                  .Append("<td class=\"wrap\" style=\"font-weight:600\">").Append(E(p.Name)).Append("</td>")
                  .Append("<td class=\"kind\">").Append(E(p.Kind?.Name)).Append("</td>")
                  .Append("<td class=\"nowrap\">").Append(E(StateLabel(p))).Append("</td>")
                  .Append("<td class=\"wrap\">").Append(E(Sla.Describe(p, now))).Append("</td></tr>");
            sb.Append("</table></div>");
        }
        sb.Append("</div>");
        return sb.ToString();
    }

    public static string StateLabel(Case p)
    {
        var s = p.Status;
        if ((s == CaseStatus.NEW || s == CaseStatus.OPEN) && p.WaitingForCustomerSince.HasValue) return "Waiting for your reply";
        if (s == CaseStatus.NEW) return "Received";
        if (s == CaseStatus.SENT) return "Waiting for your approval";
        if (s == CaseStatus.OPEN) return "In progress";
        if (s == CaseStatus.TESTING) return "Ready for your acceptance";
        if (s == CaseStatus.RESOLVED) return "Resolved";
        if (s == CaseStatus.REJECTED) return "Declined";
        if (s == CaseStatus.CANCELED) return "Canceled";
        return s?.Name ?? "";
    }

    public static string ApprovalHtml(AppDatabase db, Case project, string token)
    {
        var why = WhyNotApproval(db, project, token);
        if (why != null)
            return IsDecided(why)
                ? "<div style=\"padding:28px 16px;text-align:center\"><div style=\"font-size:20px;font-weight:700\">" + E("Thank you - the estimate is decided") + "</div><div style=\"color:#6b7280;margin-top:6px\">" + E(PublicStateOf(project)) + "</div></div>"
                : InvalidHtml(project);
        var sb = new StringBuilder("<div style=\"font-family:inherit;color:" + Ink + "\">");
        sb.Append("<div style=\"font-size:20px;font-weight:700\">").Append(E(WorkItemInbox.ProjectLabel(project))).Append("</div>")
          .Append("<div style=\"color:").Append(Muted).Append(";margin:2px 0 12px\">").Append(E(project.Product?.Name)).Append(" - ").Append(E(project.Company?.Name)).Append("</div>")
          .Append("<div style=\"font-size:16px;margin-bottom:8px\">").Append(E("Estimate: ")).Append("<b>").Append(project.EstimatedHours.ToString("0.##")).Append(" h</b>");
        if (Billing.IsWithinSla(project)) sb.Append(E(" - within the SLA, no charge"));
        sb.Append("</div>");
        if (project.EstimatedFinish.HasValue)
            sb.Append("<div>").Append(E("Delivery: ")).Append(Lang.Date(false, project.EstimatedFinish.Value)).Append("</div>");
        sb.Append("<div style=\"margin-top:10px\">").Append(project.Summary ?? "").Append("</div>");
        var criteria = CustomerComms.CriteriaBody(project.AcceptanceCriteria);
        if (!string.IsNullOrWhiteSpace(criteria))
            sb.Append("<div style=\"margin-top:10px\"><b>").Append(E("Acceptance criteria")).Append("</b><div>").Append(criteria).Append("</div></div>");
        sb.Append("</div>");
        return sb.ToString();
    }

    public static string ApprovalHtml(AppDatabase db, IBusinessContext ctx, Case project, string token)
    {
        var html = ApprovalHtml(db, project, token);
        if (!CanApprove(db, project, token) || WhyNotDecide(db, ctx, project) == null) return html;
        var approver = project.ApprovalContact;
        return "<div style=\"background:#fef3c7;border-left:4px solid #d97706;padding:8px 12px;border-radius:4px;margin-bottom:12px\">"
            + "<b>" + E("You are signed in to Makej as ") + E(ctx.User.Name) + ".</b> "
            + E("Approving estimates needs the permission ")
            + E(Permission.EstimateApprove.Code) + E(" in ") + E(project.Tenant?.Code ?? "-") + E(". The estimate is the customer's to decide")
            + (approver == null ? "" : " (" + E(approver.Name) + (string.IsNullOrWhiteSpace(approver.Email) ? "" : " &lt;" + E(approver.Email) + "&gt;") + ")")
            + ".</div>" + html;
    }

    private static string PublicStateOf(Case p) => p == null ? "" : (p.Status == CaseStatus.OPEN || p.Status == CaseStatus.TESTING || p.Status == CaseStatus.RESOLVED ? "The estimate is approved." : p.Status == CaseStatus.REJECTED ? "The estimate is declined." : StateLabel(p));
}
