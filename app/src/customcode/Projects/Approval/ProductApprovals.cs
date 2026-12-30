namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;

public static class ProductApprovals
{
    public const string Purpose = "product-approval";
    public const int ValidDays = 30;

    private static readonly ConditionalWeakTable<object, object> sending = new ConditionalWeakTable<object, object>();
    private static readonly ConditionalWeakTable<object, object> answering = new ConditionalWeakTable<object, object>();
    private static readonly object Mark_ = new object();

    public static bool Sending(Case project) => project != null && sending.TryGetValue(project, out _);

    public static bool Answering(Case project) => project != null && answering.TryGetValue(project, out _);

    public static ProductApproval Pending(AppDatabase db, Case project)
    {
        if (project == null || project.Status != CaseStatus.SENT) return null;
        var pid = project.Id;
        var last = db.ProductApprovalSet.Where(a => a.Case.Id == pid).OrderByDescending(a => a.SentAt).FirstOrDefault();
        return last != null && last.State == ProductApprovalState.SENT ? last : null;
    }

    static string L(string en, string cs) => Lang.L(en, cs);

    public static bool CanSend(AppDatabase db, IBusinessContext ctx, Case project) =>
        project != null && project.Status == CaseStatus.NEW && ProjectSettings.Shown(db, ctx) && Scope.CanView(db, ctx, project)
        && Access.CanWrite(db, ctx) && !Access.IsExternal(db, ctx) && Access.LeadsProject(db, ctx, project);

    public static Contact DefaultContact(AppDatabase db, Case project)
    {
        if (project == null) return null;
        var approver = project.Product?.Approver;
        if (approver != null && approver.ContactRole == ContactRole.PRODUCT) return approver;
        var company = project.Product?.Company ?? project.Company;
        if (company == null) return approver;
        var cid = company.Id; var product = ContactRole.PRODUCT;
        return db.ContactSet.Where(c => c.Company != null && c.Company.Id == cid && c.ContactRole == product).OrderBy(c => c.Name).FirstOrDefault() ?? approver;
    }

    public static IQueryable<Contact> Recipients(AppDatabase db, IBusinessContext ctx, Case project)
    {
        var all = Scope.Contacts(db, ctx, db.ContactSet);
        var company = project?.Product?.Company ?? project?.Company;
        if (company == null) return all;
        var cid = company.Id;
        var did = DefaultContact(db, project)?.Id;
        return all.Where(c => (c.Company != null && c.Company.Id == cid) || (did != null && c.Id == did));
    }

    public static string Content(Case project, string note = "")
    {
        if (project == null) return "";
        var parts = new System.Collections.Generic.List<string>();
        var summary = PlainText(project.Summary, 4000);
        var request = PlainText(project.OriginalRequest, 4000);
        if (summary != "") parts.Add("Summary:" + "\n" + summary);
        if (request != "") parts.Add("Request:" + "\n" + request);
        if (!string.IsNullOrWhiteSpace(note)) parts.Add(note.Trim());
        return string.Join("\n\n", parts);
    }

    public static string PreviewMarkdown(Case project, string note)
    {
        var text = Content(project, note ?? "");
        var md = System.Text.RegularExpressions.Regex.Replace(text, @"([\\`*_{}\[\]<>()#+\-.!|~])", @"\$1");
        return string.Join("\n\n", md.Split(new[] { "\n\n" }, StringSplitOptions.None).Select(p => p.Replace("\n", "  \n")));
    }

    public static bool HasContent(Case project) =>
        project != null && (PlainText(project.Summary, 10) != "" || PlainText(project.OriginalRequest, 10) != "");

    public static string PlainText(string html, int max)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var t = System.Text.RegularExpressions.Regex.Replace(html, @"<\s*(br|/p|/div|/li|/h[1-6]|/tr)\b[^>]*>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        t = System.Text.RegularExpressions.Regex.Replace(t, @"<\s*li\b[^>]*>", "- ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        t = System.Text.RegularExpressions.Regex.Replace(t, "<[^>]*>", "");
        t = WebUtility.HtmlDecode(t);
        var lines = t.Replace("\r", "").Split('\n').Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"[ \t]+", " ").Trim()).ToList();
        var text = System.Text.RegularExpressions.Regex.Replace(string.Join("\n", lines), "\n{3,}", "\n\n").Trim();
        return text.Length <= max ? text : text.Substring(0, max) + "...";
    }

    static string EmailOf(Employee e) =>
        e == null ? "" : !string.IsNullOrWhiteSpace(e.Account?.Email) ? e.Account.Email.Trim() : (e.PrivateEmail ?? "").Trim();

    public static string Send(AppDatabase db, IBusinessContext ctx, Case project, Contact contact, Employee employee, string text)
    {
        if (!CanSend(db, ctx, project)) throw new BusinessException("You cannot send the product approval of this project.");
        if ((contact == null) == (employee == null)) throw new BusinessException("Choose one recipient: a contact or one of our people.");
        if (contact != null && !Scope.CanViewContact(db, ctx, contact)) throw new BusinessException("You do not see the contact.");
        if (employee != null && !Scope.Employees(db, ctx, db.EmployeeSet).Any(e => e.Id == employee.Id)) throw new BusinessException("The person is not of this company.");
        var email = contact != null ? (contact.Email ?? "").Trim() : EmailOf(employee);
        if (contact != null && email == "") throw new BusinessException($"{contact.Name} has no e-mail.");
        if (!HasContent(project)) throw new BusinessException("Fill in the Summary or the Request of the project first - they go for approval.");
        var tenant = Scope.TenantOf(db, project);

        var mailer = email == "" ? null : Util.SmtpMailer.Require(tenant);

        sending.AddOrUpdate(project, Mark_);
        SystemState.Mark(project);
        if (!project.CanChangeState(CaseStatus.SENT))
            throw new BusinessException("The project cannot go for approval now (an active application is needed).");
        var me = TenantContext.EmployeeOf(db, ctx);
        var row = db.ProductApprovalSet.Add(new ProductApproval
        {
            Tenant = tenant, Case = project, Contact = contact, Employee = employee,
            Recipient = contact?.Name ?? employee?.Name ?? "", Email = email, Text = Content(project, text),
            SentAt = DateTime.Now, SentBy = me, State = ProductApprovalState.SENT, Reason = "", AnsweredBy = "",
        });
        db.SaveChanges();
        var url = Url(db, row);
        if (mailer != null) mailer.SendHtmlEmail(email, "Product approval: " + project.Name, AppTemplates.MasterTemplate.Render(MailHtml(project, row, url)));
        if (employee != null)
            WorkItemInbox.Raise(db, new WorkItemInbox.Spec
            {
                Key = "papr:" + row.Id, Kind = WorkItemKind.CHANGE_REQUEST_DECIDED, Project = project, Assignee = employee, Source = WorkItemInbox.SourceHuman,
                Title = "Product approval: " + WorkItemInbox.ProjectLabel(project),
                Body = $"{me?.Name ?? ctx?.User?.Name} asks for your product approval. Agree or reject it with a reason: {url}",
            });
        CustomerComms.AddInternalNote(db, project, me, me?.Name ?? ctx?.User?.Name ?? "",
            "<p>" + WebUtility.HtmlEncode($"Product approval sent to {row.Recipient}{(email == "" ? "" : " <" + email + ">")}.") + "</p>");
        project.Status = CaseStatus.SENT;

        CaseEvents.Record(db, project, CaseEventKind.APPROVAL_SENT, "", "PRODUCT", "", "HUMAN");
        db.SaveChanges();
        App.Log.Info($"[ProductApproval] {project.Name}: sent to {row.Recipient} {email}; the project waits for it (SENT).");
        return $"The product approval went to {row.Recipient}.";
    }

    static string MailHtml(Case project, ProductApproval row, string url)
    {
        string E(string s) => WebUtility.HtmlEncode(s ?? "");
        return $"<div style=\"font-family:sans-serif;font-size:14px\"><p>{E("Hello,")}</p>"
            + $"<p>{E("please give your product approval of the project")} <b>{E(project.Name)}</b>.</p>"
            + (string.IsNullOrWhiteSpace(row.Text) ? "" : "<p>" + E(row.Text).Replace("\n", "<br>") + "</p>")
            + $"<p><a style=\"font-weight:bold\" href=\"{E(url)}\">{E("Agree / reject")}</a></p>"
            + $"<p style=\"font-size:12px;color:#666\">{E($"The link is valid {ValidDays} days. The work starts once you agree.")}</p></div>";
    }

    public static string Token(AppDatabase db, ProductApproval row, DateTime? expiry = null)
    {
        if (row == null) return "";
        var date = (expiry ?? DateTime.Today.AddDays(ValidDays)).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        return date + "." + PublicPortal.Sign(db, Scope.TenantOf(db, row), Purpose, row.Id.ToString("N") + "|" + date);
    }

    public static string Url(AppDatabase db, ProductApproval row) =>
        App.Urls.Pages.Estimate_Approval.GeneratePublic() + $"?Project={row.Case?.Id}&Approval={row.Id}&Token={Uri.EscapeDataString(Token(db, row))}";

    public static bool IsOf(ProductApproval row, Case project) => row != null && project != null && row.Case != null && row.Case.Id == project.Id;

    public static string Remind(AppDatabase db, Case project)
    {
        var row = Pending(db, project) ?? throw new BusinessException("The project does not wait for a product approval.");
        if (string.IsNullOrWhiteSpace(row.Email)) return "The recipient has no e-mail: remind them in the application.";
        var mailer = Util.SmtpMailer.Require(Scope.TenantOf(db, project));
        mailer.SendHtmlEmail(row.Email, "Reminder - product approval: " + project.Name,
            AppTemplates.MasterTemplate.Render(MailHtml(project, row, Url(db, row))));
        CaseEvents.Record(db, project, CaseEventKind.APPROVAL_SENT, "", "PRODUCT", "again", "HUMAN");
        App.Log.Info($"[ProductApproval] {project.Name}: reminded {row.Recipient} {row.Email}.");
        return $"The product approval went to {row.Recipient} again.";
    }

    public static string WhyNot(AppDatabase db, ProductApproval row, string token)
    {
        if (row == null) return "no approval";
        if (string.IsNullOrWhiteSpace(token)) return "no token";
        var parts = token.Trim().Split('.');
        if (parts.Length != 2) return "malformed token";
        if (!DateTime.TryParseExact(parts[0], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expiry)) return "malformed expiry";
        if (!PublicPortal.Verify(Scope.TenantOf(db, row), Purpose, row.Id.ToString("N") + "|" + parts[0], parts[0], parts[1], PublicPortal.LegacyNone)) return "the token belongs to another approval";
        if (expiry.Date < DateTime.Today) return "the link has expired";
        if (row.State != ProductApprovalState.SENT) return "answered already";
        return null;
    }

    public static bool CanAnswer(AppDatabase db, ProductApproval row, string token) => WhyNot(db, row, token) == null;

    static void Require(AppDatabase db, ProductApproval row, string token)
    {
        var why = WhyNot(db, row, token);
        if (why == null) return;
        App.Log.Warning($"[ProductApproval] {row?.Id}: answer refused ({why})");
        if (why == "answered already")
            throw new BusinessException("The product approval is answered already.");
        throw new BusinessException("This link is not valid or has expired.");
    }

    public static string Agree(AppDatabase db, ProductApproval row, string token, string name)
    {
        Require(db, row, token);
        Answered(db, row, ProductApprovalState.AGREED, name, "");
        var p = row.Case;
        if (p != null && p.Status == CaseStatus.SENT)
        {
            answering.AddOrUpdate(p, Mark_);
            SystemState.Mark(p);
            if (p.CanChangeState(CaseStatus.OPEN))
            {
                p.Status = CaseStatus.OPEN;
                p.ApprovedDate = DateTime.Now;
            }
            else
            {
                var missing = PublicPortal.MissingForOpen(p);
                WorkItemInbox.Raise(db, new WorkItemInbox.Spec
                {
                    Key = "papr-agreed:" + row.Id, Kind = WorkItemKind.CHANGE_REQUEST_DECIDED, Project = p, Assignee = p.Owner, Source = WorkItemInbox.SourceHuman,
                    Severity = Severity.WARNING, Due = DateTime.Today,
                    Title = "Product approval agreed, the project misses data: " + WorkItemInbox.ProjectLabel(p),
                    Body = "Fill in " + string.Join(", ", missing.Select(m => CustomerComms.T(p, m.Cs, m.En)))
                        + " and start the project.",
                });
            }
            db.SaveChanges();
        }
        return "Thank you - your agreement is recorded.";
    }

    public static string Reject(AppDatabase db, ProductApproval row, string token, string name, string reason)
    {
        Require(db, row, token);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Please write why you reject it.");
        Answered(db, row, ProductApprovalState.REJECTED, name, reason.Trim());
        var p = row.Case;
        var text = "Product approval rejected" + $" ({row.AnsweredBy}, {Lang.Date(Lang.CsOf(p.Tenant), DateTime.Today)}): {row.Reason}";
        if (p.Status == CaseStatus.SENT)
        {
            answering.AddOrUpdate(p, Mark_);
            p.RejectedDate = DateTime.Now;
            p.ReasonRejected = row.Reason;
            SystemState.Mark(p).Status = CaseStatus.REJECTED;
        }
        WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = "papr-rejected:" + row.Id, Kind = WorkItemKind.CHANGE_REQUEST_DECIDED, Project = p, Assignee = p.Owner, Source = WorkItemInbox.SourceHuman,
            Title = "Product approval rejected: " + WorkItemInbox.ProjectLabel(p),
            Body = text,
        });
        db.SaveChanges();
        return "The rejection is recorded - thank you for the reason.";
    }

    static void Answered(AppDatabase db, ProductApproval row, ProductApprovalState state, string name, string reason)
    {
        row.State = state;
        row.Reason = reason ?? "";
        row.AnsweredAt = DateTime.Now;
        row.AnsweredBy = string.IsNullOrWhiteSpace(name) ? row.Recipient ?? "" : name.Trim();
        var text = state == ProductApprovalState.AGREED
            ? $"Product approval: {row.AnsweredBy} agrees."
            : $"Product approval: {row.AnsweredBy} rejects: {reason}";
        CustomerComms.AddInternalNote(db, row.Case, null, row.AnsweredBy, "<p>" + WebUtility.HtmlEncode(text) + "</p>");
        db.SaveChanges();
        App.Log.Info($"[ProductApproval] {row.Case?.Name}: {state.Code} by {row.AnsweredBy}.");
    }

    public static IQueryable<ProductApproval> Of(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null || !Scope.CanView(db, ctx, project)) return Enumerable.Empty<ProductApproval>().AsQueryable();
        var pid = project.Id;
        return db.ProductApprovalSet.Where(a => a.Case.Id == pid).OrderByDescending(a => a.SentAt);
    }

    public static string Line(ProductApproval a)
    {
        if (a == null) return "";
        var sent = $"to {a.Recipient} on {Lang.Stamp(a.SentAt)}";
        if (a.State == ProductApprovalState.SENT) return sent + " - no answer yet";
        return sent + " - " + a.State?.Name + $" ({a.AnsweredBy}, {Lang.Stamp(a.AnsweredAt)})" + (string.IsNullOrWhiteSpace(a.Reason) ? "" : ": " + a.Reason);
    }

    public static string Html(AppDatabase db, ProductApproval row, string token)
    {
        string E(string s) => WebUtility.HtmlEncode(s ?? "");
        var why = WhyNot(db, row, token);
        if (why != null && why != "answered already") return row == null ? PublicPortal.InvalidHtml() : PublicPortal.InvalidHtml(row.Case);
        var p = row.Case;
        var head = $"<div style=\"padding:8px 0\"><div style=\"font-size:18px;font-weight:700\">{E(p?.Name)}</div>"
            + $"<div style=\"color:#6b7280\">{E(p?.Company?.Name)}{(p?.Product == null ? "" : " · " + E(p.Product.Name))}</div>"
            + (string.IsNullOrWhiteSpace(row.Text) ? "" : $"<p>{E(row.Text).Replace("\n", "<br>")}</p>") + "</div>";
        if (why == "answered already")
            head += $"<p><b>{E("Answer:")}</b> {E(row.State?.Name)} ({E(row.AnsweredBy)}){(string.IsNullOrWhiteSpace(row.Reason) ? "" : ": " + E(row.Reason))}</p>";
        return head;
    }
}
