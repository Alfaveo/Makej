namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

public static class CustomerComms
{
    public const int RequestValidDays = 365;
    public const int ReopenDays = 14;
    public const int WaitingReminderDays = 3;
    public const int WaitingCloseDays = 7;
    public const string Purpose = "request";

    public const string Received = "RECEIVED";
    public const string Testing = "TESTING";
    public const string Resolved = "RESOLVED";
    public const string Canceled = "CANCELED";
    public const string Reminder = "REMINDER";

    public const string SentForApproval = "Sent for approval";

    public const string EstimateDecisionId = "decision:estimate";
    public const string EstimateDecisionLegacySubject = "Estimate decision";

    public static bool IsEnglish(Case p) => true;

    public static string T(Case p, string cs, string en) => en;

    public static bool IsEnglish(Case p, Request r) => true;

    public static string T(Case p, Request r, string cs, string en) => en;

    private static string E(string s) => WebUtility.HtmlEncode(s ?? "");
    private static string Day(Case p, DateTime d) => d.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    private static string Stamp(Case p, DateTime d) => d.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);

    public static string RequestToken(AppDatabase db, Case project, DateTime? expiry = null)
    {
        if (project == null) return "";
        var date = (expiry ?? DateTime.Today.AddDays(RequestValidDays)).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        return date + "." + PublicPortal.Sign(db, project, Purpose, date);
    }

    public static string RequestUrl(AppDatabase db, Case project, DateTime? expiry = null) =>
        App.Urls.Pages.Customer_Request.GeneratePublic() + $"?Project={project.Id}&Token={Uri.EscapeDataString(RequestToken(db, project, expiry))}";

    public static string WhyNotRequest(AppDatabase db, Case project, string token)
    {
        if (project == null) return "no project";
        if (string.IsNullOrWhiteSpace(token)) return "no token";
        var parts = token.Trim().Split('.');
        if (parts.Length != 2) return "malformed token";
        if (!DateTime.TryParseExact(parts[0], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expiry)) return "malformed expiry";
        if (!PublicPortal.Verify(db, project, Purpose, parts[0], parts[1], RequestValidDays)) return "the token belongs to another project";
        if (expiry.Date < DateTime.Today) return "the link has expired";
        if (project.Status == CaseStatus.CANCELED && project.ClosedDate.HasValue && project.ClosedDate.Value < DateTime.Now.AddDays(-ReopenDays)) return "the request was canceled";
        return null;
    }

    public static bool CanOpen(AppDatabase db, Case project, string token) => WhyNotRequest(db, project, token) == null;

    public static void Require(AppDatabase db, Case project, string token)
    {
        var why = WhyNotRequest(db, project, token);
        if (why == null) return;
        App.Log.Warning($"[Request page] {project?.Number} {project?.Name}: refused ({why})");
        throw new BusinessException("This link is not valid or has expired. Please ask your contact person for a new link.");

    }

    public static string RecipientOf(AppDatabase db, Case project, string kind = null)
    {
        if (project == null || (WorkItemInbox.IsInternal(project) && !IsProductRequest(project))) return "";
        if (kind == Testing && !string.IsNullOrWhiteSpace(project.TestingContact?.Email)) return project.TestingContact.Email.Trim();
        var customer = MessageType.CUSTOMER;
        var last = Requests.MessagesOf(db.CaseMessageSet, project).Where(m => m.Type == customer).ToList().OrderByDescending(m => m.CreatedAt).FirstOrDefault();
        var fromMessage = last?.SentByCustomerContact?.Email;
        if (string.IsNullOrWhiteSpace(fromMessage) && (last?.SentBy ?? "").Contains("@")) fromMessage = Intake.AddressOf(last.SentBy);
        if (!string.IsNullOrWhiteSpace(fromMessage)) return fromMessage.Trim();
        return (project.ApprovalContact?.Email ?? "").Trim();
    }

    public static string DefaultRecipient(AppDatabase db, Case project, Request request)
    {
        if (request != null && !string.IsNullOrWhiteSpace(request.SenderEmail)) return request.SenderEmail.Trim();
        if (request != null && !string.IsNullOrWhiteSpace(request.Contact?.Email)) return request.Contact.Email.Trim();
        return project == null ? "" : RecipientOf(db, project);
    }

    public static string DefaultSubject(Case project, Request request) =>
        request != null ? "[" + request.Number + "] " + request.Subject : project == null ? "" : Subject(project);

    public static Mailbox HelpdeskMailbox(AppDatabase db, Tenant tenant)
    {
        if (tenant == null) return null;
        var tid = tenant.Id;
        var boxes = db.MailboxSet.Where(m => m.MailboxType == MailboxType.TICKET && m.Tenant.Id == tid).ToList().Where(m => (m.Email ?? "").Contains('@')).ToList();
        return boxes.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m.SmtpServer) && !string.IsNullOrEmpty(m.Password)) ?? boxes.FirstOrDefault();
    }

    internal static Util.SmtpMailer MailerFor(AppDatabase db, Case project) => MailerFor(db, project, null);

    internal static Util.SmtpMailer MailerFor(AppDatabase db, Case project, Request request)
    {
        var tenant = TenantOf(db, project, request);
        return Util.SmtpMailer.ForMailbox(HelpdeskMailbox(db, tenant)) ?? Util.SmtpMailer.ForTenant(tenant);
    }

    static Tenant TenantOf(AppDatabase db, Case project, Request request) =>
        project != null ? Scope.TenantOf(db, project) : Requests.TenantOf(request);

    public static string ReplyToAddress(AppDatabase db, Case project) => (HelpdeskMailbox(db, Scope.TenantOf(db, project))?.Email ?? "").Trim();

    public static string NewMessageId(Case project, string fromAddress) => NewMessageId(project, null, fromAddress);

    public static string NewMessageId(Case project, Request request, string fromAddress)
    {
        var at = (fromAddress ?? "").IndexOf('@');
        var domain = at > 0 ? fromAddress.Substring(at + 1).Trim().ToLowerInvariant() : "makej.local";
        return project != null || request == null ? $"makej.{project?.Id ?? Guid.Empty:N}.{Guid.NewGuid():N}@{domain}" : $"makej.r{request.Id:N}.{Guid.NewGuid():N}@{domain}";
    }

    public static (string InReplyTo, List<string> References) ThreadHeaders(AppDatabase db, Case project) => ThreadHeaders(db, project, null);

    public static (string InReplyTo, List<string> References) ThreadHeaders(AppDatabase db, Case project, Request request)
    {
        var pid = project?.Id ?? Guid.Empty; var hasProject = project != null;
        var rid = request?.Id ?? Guid.Empty; var hasRequest = request != null;
        var inbound = MailDirection.IN; var fresh = RequestState.NEW;
        var last = db.MailCommunicationSet.Where(m => m.MailDirection == inbound && m.MessageId != "" && (
                (hasProject && m.Case != null && m.Case.Id == pid)
                || (hasProject && m.Request != null && m.Request.State != fresh && m.Request.Case != null && m.Request.Case.Id == pid)
                || (hasRequest && m.Request != null && m.Request.Id == rid))).ToList()
            .OrderByDescending(m => m.ReceivedAt ?? m.CreatedDate).FirstOrDefault();
        if (last == null) return (null, new List<string>());

        var chain = MailboxReader.Ids(last.References);
        chain.Reverse();
        chain.Add(last.MessageId);
        var ids = chain.Distinct().ToList();
        return (last.MessageId, ids.Skip(Math.Max(0, ids.Count - 10)).ToList());
    }

    public static string Subject(Case p, string what = null) =>
        (string.IsNullOrWhiteSpace(p.Number) ? "" : "[" + p.Number + "] ") + p.Name + (string.IsNullOrWhiteSpace(what) ? "" : " - " + what);

    public static bool Send(AppDatabase db, Case project, CaseMessage message, string to, string subject, string bodyHtml, string cc = null,
        IEnumerable<(string Name, byte[] Content)> attachments = null, string footer = null, Request request = null)
    {
        if (string.IsNullOrWhiteSpace(to) || (project == null && request == null)) return false;
        var label = project != null ? project.Number + " " + project.Name : request.Number + " " + request.Subject;
        var body = bodyHtml
            + (string.IsNullOrWhiteSpace(footer) ? "" : "<p style=\"margin-top:16px\">" + footer + "</p>")
            + (project != null
                ? "<p style=\"margin-top:16px;font-size:13px;color:#6b7280\">" + "The state of the request, the whole conversation and a reply form are at"
                    + " <a href=\"" + E(RequestUrl(db, project)) + "\">" + "your request page" + "</a>. "
                    + "You can also reply to this e-mail." + "</p>"
                : "<p style=\"margin-top:16px;font-size:13px;color:#6b7280\">" + "You can reply to this e-mail." + "</p>");
        var html = AppTemplates.MasterTemplate.Render(body);
        var tenant = TenantOf(db, project, request);
        var mailbox = HelpdeskMailbox(db, tenant);
        var boxMailer = Util.SmtpMailer.ForMailbox(mailbox);
        var mailer = boxMailer ?? Util.SmtpMailer.ForTenant(tenant);
        if (mailer == null)
        {
            App.Log.Warning($"[Customer comms] {label}: the mail to {to} is not sent - mail is not set up for the company {tenant?.Code} (Settings › Modules › Mail).");
            return false;
        }
        var asMailbox = boxMailer != null;
        var from = mailer.FromAddress;
        var messageId = NewMessageId(project, request, from != "" ? from : mailbox?.Email);
        var (inReplyTo, references) = ThreadHeaders(db, project, request);
        MimeKit.MimeMessage sent;
        try
        {
            sent = mailer.SendHtmlEmail(to.Trim(), subject, html, asMailbox ? null : (mailbox?.Email ?? "").Trim(), cc, attachments, messageId, inReplyTo, references);
        }
        catch (Exception ex)
        {
            App.Log.Warning($"[Customer comms] {label}: the mail to {to} failed: {ex.Message}");
            return false;
        }
        if (message != null)
        {
            message.MailedAt = DateTime.Now;
            message.MailedTo = to.Trim() + (string.IsNullOrWhiteSpace(cc) ? "" : ", cc " + cc.Trim());
        }

        if (asMailbox && sent != null) MailboxReader.AppendToSent(mailbox, sent);
        try
        {
            if (mailbox != null)
                db.MailCommunicationSet.Add(new MailCommunication
                {
                    Mailbox = mailbox,
                    MailDirection = MailDirection.OUT,
                    TaskStatus = TaskStatus.DONE,
                    Subject = subject ?? "",
                    Message = body,
                    Sender = from,
                    To = to.Trim(),
                    Cc = (cc ?? "").Trim(),
                    Contact = Intake.ContactOf(db, to, project?.Company ?? Requests.CustomerOf(request)),
                    MessageId = messageId,
                    References = string.Join(" ", new[] { inReplyTo ?? "" }.Concat(Enumerable.Reverse(references)).Where(x => x != "").Distinct()),
                    ReceivedAt = DateTime.Now,
                    Case = project,
                    Request = request,
                });
        }
        catch (Exception ex)
        {
            App.Log.Warning($"[Customer comms] {label}: the mail log row failed: {ex.Message}");
        }
        return true;
    }

    public static string Reply(AppDatabase db, IBusinessContext ctx, Case project, string html, bool waitForCustomer, string cc,
        IDocument file)
    {
        if (project == null) throw new BusinessException("No project.");
        if (!Access.CanWrite(db, ctx) || Access.IsExternal(db, ctx) || !Scope.CanView(db, ctx, project)) throw new BusinessException("You cannot write on this project.");
        var employee = TenantContext.EmployeeOf(db, ctx);
        return ReplyAs(db, project, employee, employee?.Name ?? ctx?.User?.Name ?? "Makej", html, waitForCustomer, cc, FileOf(file));
    }

    public static string Reply(AppDatabase db, IBusinessContext ctx, Case project, string html, bool waitForCustomer, string cc,
        IDocument file, string to, string subject, WorkItem task, Request request = null)
    {
        if (project == null && request == null) throw new BusinessException("No project.");
        if (!Access.CanWrite(db, ctx) || Access.IsExternal(db, ctx)) throw new BusinessException("You cannot write on this project.");
        if (project != null && !Scope.CanView(db, ctx, project)) throw new BusinessException("You cannot write on this project.");
        if (project == null && (task != null || Requests.IsConverted(request))) throw new BusinessException("The request is of a project.");
        if (task != null && (task.Case == null || task.Case.Id != project.Id || !Scope.CanView(db, ctx, task))) throw new BusinessException("The task is of another project.");
        if (!string.IsNullOrWhiteSpace(to) && !to.Contains("@")) throw new BusinessException("To: write an e-mail address.");
        var employee = TenantContext.EmployeeOf(db, ctx);
        if (request != null && !Scope.CanView(db, ctx, request)) throw new BusinessException("You do not see the request.");
        if (request != null && project != null && (!Requests.IsConverted(request) || request.Case.Id != project.Id)) throw new BusinessException("The request is of another project.");

        if (project != null && request?.Task?.Case != null && request.Task.Case.Id == project.Id) task ??= request.Task;
        var result = ReplyAs(db, project, employee, employee?.Name ?? ctx?.User?.Name ?? "Makej", html, waitForCustomer, cc, FileOf(file), to, subject, task, request);
        if (waitForCustomer && task != null && WorkItems.IsOpen(task) && task.State != WorkItemState.WAITING)
            WorkItems.SetState(db, ctx, task, WorkItemState.WAITING, "Waiting for the customer's answer.");
        return result;
    }

    public static string ReplyAs(AppDatabase db, Case project, Employee employee, string byName, string html, bool waitForCustomer, string cc, (string Name, byte[] Content)? file,
        string toOverride = null, string subjectOverride = null, WorkItem task = null, Request request = null)
    {
        if (project == null && request == null) throw new BusinessException("No project.");
        var recipient = string.IsNullOrWhiteSpace(toOverride) ? (project == null ? DefaultRecipient(db, null, request) : RecipientOf(db, project)) : toOverride.Trim();
        var subject = string.IsNullOrWhiteSpace(subjectOverride) ? DefaultSubject(project, project == null ? request : null) : subjectOverride.Trim();
        if (string.IsNullOrWhiteSpace(WorkItemInbox.Plain(html, 10))) throw new BusinessException("Write the message.");

        if (recipient != "" && MailerFor(db, project, request) == null) throw new BusinessException(Util.SmtpMailer.NotSetUpMessage);
        var now = DateTime.Now;
        var message = db.CaseMessageSet.Add(new CaseMessage
        {
            Case = project,
            WorkItem = task,
            Request = request,
            Subject = subject,
            Body = SafeHtml(html),
            SentBy = byName ?? "Makej",
            SentByEmployee = employee,
            Type = MessageType.SUPPORT,
            CreatedAt = now,
            ExternalId = "",
            MailedTo = "",
        });
        var files = AttachFile(db, project, message, file, byName ?? "");
        if (project != null)
        {
            Sla.MarkResponded(project, now);
            WorkItemInbox.Resolve(db, "sla:response:" + project.Id, "answered by a support message");
            WorkItemInbox.ResolveCustomerMessages(db, project, "answered by " + (byName ?? "support"));
            project.WaitingForCustomerSince = waitForCustomer ? now : (DateTime?)null;
        }

        if (request != null) Requests.ResolveMessage(db, request, "answered by " + (byName ?? "support"));
        var to = recipient;
        if (to == "")
            return project == null ? "Saved, but the request has no customer e-mail."
                : WorkItemInbox.IsInternal(project) ? "Saved (internal work - nothing is mailed)."
                : "Saved, but the project has no customer e-mail. Give the customer the link: " + RequestUrl(db, project);
        var footer = waitForCustomer ? "<b>We are waiting for your answer.</b>" : null;
        var sent = Send(db, project, message, to, subject, message.Body, cc, files, footer, request);
        return sent ? $"Mailed to {to}{(string.IsNullOrWhiteSpace(cc) ? "" : ", cc " + cc.Trim())}." : $"Saved, but the mail to {to} failed (see the log).";
    }

    public static string InternalNote(AppDatabase db, IBusinessContext ctx, Case project, string html)
    {
        if (project == null) throw new BusinessException("No project.");
        if (!Access.CanWrite(db, ctx) || Access.IsExternal(db, ctx) || !Scope.CanView(db, ctx, project)) throw new BusinessException("You cannot write on this project.");
        var employee = TenantContext.EmployeeOf(db, ctx);
        return InternalNoteAs(db, project, employee, employee?.Name ?? ctx?.User?.Name ?? "", html);
    }

    public static string InternalNote(AppDatabase db, IBusinessContext ctx, Case project, string html, WorkItem task)
    {
        var result = InternalNote(db, ctx, project, html);
        if (task != null && task.Case != null && project != null && task.Case.Id == project.Id && Scope.CanView(db, ctx, task))
        {
            var note = db.CaseMessageSet.Local.LastOrDefault(m => m.Case == project && m.Type == MessageType.INTERNAL);
            if (note != null) note.WorkItem = task;
        }
        return result;
    }

    public static string InternalNoteAs(AppDatabase db, Case project, Employee employee, string byName, string html)
    {
        AddInternalNote(db, project, employee, byName, html);
        return "The internal note is saved.";
    }

    public static CaseMessage AddInternalNote(AppDatabase db, Case project, Employee employee, string byName, string html, string externalId = "")
    {
        if (string.IsNullOrWhiteSpace(WorkItemInbox.Plain(html, 10))) throw new BusinessException("Write the note.");
        return db.CaseMessageSet.Add(new CaseMessage
        {
            Case = project,
            Subject = "Internal note",
            Body = SafeHtml(html),
            SentBy = byName ?? "",
            SentByEmployee = employee,
            Type = MessageType.INTERNAL,
            CreatedAt = DateTime.Now,
            ExternalId = externalId ?? "",
            MailedTo = "",
        });
    }

    public const string SourceProduct = "PRODUCT";

    public static bool IsProductRequest(Case p) => p != null && string.Equals((p.RequestSource ?? "").Trim(), SourceProduct, StringComparison.OrdinalIgnoreCase);

    public static (string Name, byte[] Content)? FileOf(IDocument file)
    {
        if (file == null || !file.HasAnyRevision()) return null;
        var revision = file.GetLatestRevision();
        if (revision?.Content == null || revision.Content.Length == 0) return null;
        return (string.IsNullOrWhiteSpace(revision.FileName) ? "attachment" : revision.FileName, revision.Content);
    }

    private static List<(string Name, byte[] Content)> AttachFile(AppDatabase db, Case project, CaseMessage message, (string Name, byte[] Content)? file, string sentBy)
    {
        var list = new List<(string Name, byte[] Content)>();
        if (file == null || file.Value.Content == null || file.Value.Content.Length == 0) return list;
        if (file.Value.Content.Length > 15 * 1024 * 1024) throw new BusinessException("The file is larger than 15 MB.");
        var name = string.IsNullOrWhiteSpace(file.Value.Name) ? "attachment" : file.Value.Name;
        var attachment = db.AttachmentSet.Add(new Attachment { Name = name, Case = project, ProjectMessage = message, SentBy = sentBy ?? "", ExternalId = "" });
        db.SaveChanges();
        attachment.File.AddRevision(name, file.Value.Content);
        list.Add((name, file.Value.Content));
        return list;
    }

    public static bool Notify(AppDatabase db, Case project, string kind, bool again = false)
    {
        if (project == null || !HelpdeskModule.IsOnFor(db, project)) return false;
        if (DataImport.IsImported(project.Id) || (WorkItemInbox.IsInternal(project) && !IsProductRequest(project))) return false;
        var to = RecipientOf(db, project, kind);
        if (to == "") { App.Log.Info($"[Customer comms] {project.Number} {project.Name}: no customer e-mail for {kind}."); return false; }
        var key = "notice:" + kind + (kind == Testing && project.TestingDate.HasValue ? ":" + project.TestingDate.Value.Ticks
            : kind == Resolved && project.ClosedDate.HasValue ? ":" + project.ClosedDate.Value.Ticks : "");
        var pid = project.Id;
        if (!again && db.CaseMessageSet.Any(m => m.Case.Id == pid && m.ExternalId == key)) return false;
        var (what, body) = NoticeText(db, project, kind);
        var message = db.CaseMessageSet.Add(new CaseMessage
        {
            Case = project,
            Subject = Subject(project, what),
            Body = body,
            SentBy = "Makej",
            Type = MessageType.NOTICE,
            CreatedAt = DateTime.Now,
            ExternalId = key,
            MailedTo = "",
        });
        Send(db, project, message, to, Subject(project, what), body);
        return true;
    }

    private static (string What, string Body) NoticeText(AppDatabase db, Case p, string kind)
    {
        var now = DateTime.Now;
        var number = E(string.IsNullOrWhiteSpace(p.Number) ? p.Name : p.Number);
        switch (kind)
        {
            case Received:
                {
                    var due = p.ResponseDue.HasValue ? $" We will answer by {Stamp(p, p.ResponseDue.Value)}." : "";
                    return ("received",
                        $"<p>{"Hello,"}</p><p>{"we have received your request as"} <b>{number}</b> ({E(p.Name)}).{E(due)}</p>"
                        + $"<p>{"To add anything, reply to this e-mail or use the link below."}</p>");
                }
            case Testing:
                {
                    var body = CriteriaBody(p.AcceptanceCriteria);
                    var criteria = string.IsNullOrWhiteSpace(body) ? "" : $"<p><b>{"Acceptance criteria"}</b></p>{SafeHtml(body)}";
                    return ("ready for your acceptance",
                        $"<p>{"Hello,"}</p><p>{"the request"} <b>{number}</b> ({E(p.Name)}) {"is ready for your testing."}</p>{criteria}"
                        + $"<p>{"When everything works, confirm the acceptance on the request page (Confirm). If something does not work, reply to this e-mail."}</p>");
                }
            case Resolved:
                return ("resolved",
                    $"<p>{"Hello,"}</p><p>{"the request"} <b>{number}</b> ({E(p.Name)}) {"is resolved."}</p>"
                    + $"<p>{$"If the problem persists, reply to this e-mail within {ReopenDays} days or reopen it on the request page. We would be glad for your rating there."}</p>");
            case Canceled:
                {
                    var why = string.IsNullOrWhiteSpace(p.ReasonCanceled) ? "" : $"<p>{"Reason"}: {E(p.ReasonCanceled)}</p>";
                    return ("canceled",
                        $"<p>{"Hello,"}</p><p>{"the request"} <b>{number}</b> ({E(p.Name)}) {"was canceled."}</p>{why}"
                        + $"<p>{"If this is a mistake, please reply to this e-mail."}</p>");
                }
            case Reminder:
                return ("waiting for your answer",
                    $"<p>{"Hello,"}</p><p>{"on the request"} <b>{number}</b> ({E(p.Name)}) {"we are still waiting for your answer."}"
                    + (p.WaitingForCustomerSince.HasValue ? $" ({"since"} {Day(p, p.WaitingForCustomerSince.Value)})" : "") + "</p>"
                    + $"<p>{$"If we do not hear from you within {WaitingCloseDays} working days, we will close the request."}</p>");
            default:
                throw new BusinessException("Unknown notification " + kind + ".");
        }
    }

    public static int Hourly(AppDatabase db, DateTime now)
    {
        var waiting = db.CaseSet.Where(p => p.WaitingForCustomerSince != null && (p.Status == CaseStatus.OPEN || p.Status == CaseStatus.NEW)).ToList();
        var sent = 0;
        foreach (var p in waiting)
        {
            var since = p.WaitingForCustomerSince.Value;
            if (Sla.AddHours(since, WaitingReminderDays * (Sla.BusinessDayEnd - Sla.BusinessDayStart), true) > now) continue;
            var pid = p.Id;
            var reminded = db.CaseMessageSet.Where(m => m.Case.Id == pid && m.ExternalId == "notice:" + Reminder).ToList().Any(m => m.CreatedAt >= since);
            if (reminded) continue;
            if (Notify(db, p, Reminder, again: true)) sent++;
        }
        if (sent > 0) db.SaveChanges();
        return sent;
    }

    public static bool CanReply(AppDatabase db, Case p, string token) =>
        CanOpen(db, p, token) && p.Status != CaseStatus.RESOLVED && p.Status != CaseStatus.CANCELED && p.Status != CaseStatus.REJECTED;
    public static bool CanConfirm(AppDatabase db, Case p, string token) => CanOpen(db, p, token) && p.Status == CaseStatus.TESTING;
    public static bool CanReopen(AppDatabase db, Case p, string token) => CanOpen(db, p, token) && p.Status == CaseStatus.RESOLVED;
    public static bool CanRate(AppDatabase db, Case p, string token) => CanOpen(db, p, token) && p.Status == CaseStatus.RESOLVED && p.CustomerRating <= 0;

    public static string PortalReply(AppDatabase db, Case project, string token, string message, string name, string email,
        IDocument file) => PortalReplyAs(db, project, token, message, name, email, FileOf(file));

    public static string PortalReplyAs(AppDatabase db, Case project, string token, string message, string name, string email, (string Name, byte[] Content)? file)
    {
        Require(db, project, token);
        if (project.Status == CaseStatus.RESOLVED) throw new BusinessException("The request is resolved - use Reopen.");
        if (!CanReply(db, project, token)) throw new BusinessException("This request does not take messages any more.");
        if (string.IsNullOrWhiteSpace(message)) throw new BusinessException("Write the message.");
        var (contact, who) = Customer(db, project, name, email);
        var msg = db.CaseMessageSet.Add(new CaseMessage
        {
            Case = project,
            Subject = Subject(project),
            Body = PublicPortal.Html(message),
            SentBy = who,
            SentByCustomerContact = contact,
            Type = MessageType.CUSTOMER,
            CreatedAt = DateTime.Now,
            ExternalId = "",
            MailedTo = "",
        });
        AttachFile(db, project, msg, file, who);
        OnCustomerMessage(db, project, msg);
        return "Thank you - we have your message.";
    }

    public static string PortalConfirm(AppDatabase db, Case project, string token, string name)
    {
        Require(db, project, token);
        if (project.Status != CaseStatus.TESTING) throw new BusinessException("The request does not wait for your acceptance.");
        var who = string.IsNullOrWhiteSpace(name) ? (project.TestingContact?.Name ?? "the customer") : name.Trim();
        SystemState.Mark(project).Status = CaseStatus.RESOLVED;
        db.CaseMessageSet.Add(new CaseMessage
        {
            Case = project,
            Subject = "Accepted",
            Body = "<p>" + E($"Accepted by {who} on the request page.") + "</p>",
            SentBy = who,
            SentByCustomerContact = project.TestingContact,
            Type = MessageType.CUSTOMER,
            CreatedAt = DateTime.Now,
            ExternalId = "",
            MailedTo = "",
        });
        WorkItemInbox.Resolve(db, "act:accept:" + project.Id, "accepted by the customer");
        WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = "accept:" + project.Id,
            Kind = WorkItemKind.CHANGE_REQUEST_DECIDED,
            Title = "Accepted by the customer: " + WorkItemInbox.ProjectLabel(project),
            Body = $"{who} accepted the work on the request page; the project is resolved.",
            Project = project,
            Assignee = project.Owner,
            Source = WorkItemInbox.SourceHuman,
            Reopen = true,
        });
        return "Thank you - the request is accepted and resolved.";
    }

    public static string PortalReopen(AppDatabase db, Case project, string token, string message, string name, string email)
    {
        Require(db, project, token);
        if (project.Status != CaseStatus.RESOLVED) throw new BusinessException("Only a resolved request can be reopened.");
        if (string.IsNullOrWhiteSpace(message)) throw new BusinessException("Write what does not work.");
        var (contact, who) = Customer(db, project, name, email);
        var msg = db.CaseMessageSet.Add(new CaseMessage
        {
            Case = project,
            Subject = "Reopen",
            Body = PublicPortal.Html(message),
            SentBy = who,
            SentByCustomerContact = contact,
            Type = MessageType.CUSTOMER,
            CreatedAt = DateTime.Now,
            ExternalId = "",
            MailedTo = "",
        });
        var created = OnCustomerMessage(db, project, msg);
        return created != null
            ? $"Thank you - we opened a new request {created.Number}."
            : "Thank you - the request is open again.";
    }

    public static string PortalRate(AppDatabase db, Case project, string token, long stars, string note)
    {
        Require(db, project, token);
        if (!CanRate(db, project, token)) throw new BusinessException("Only a resolved request can be rated, once.");
        if (stars < 1 || stars > 5) throw new BusinessException("Choose 1 to 5 stars.");
        project.CustomerRating = stars;
        project.CustomerRatingNote = (note ?? "").Trim();
        db.CaseMessageSet.Add(new CaseMessage
        {
            Case = project,
            Subject = "Rating",
            Body = "<p>" + E($"Rated {stars}/5" + (string.IsNullOrWhiteSpace(note) ? "" : ": " + note.Trim())) + "</p>",
            SentBy = "customer",
            Type = MessageType.CUSTOMER,
            CreatedAt = DateTime.Now,
            ExternalId = "rating",
            MailedTo = "",
        });
        if (stars <= 2)
            WorkItemInbox.Raise(db, new WorkItemInbox.Spec
            {
                Key = "rating:" + project.Id,
                Kind = WorkItemKind.CUSTOMER_MESSAGE,
                Title = $"Low rating {stars}/5: " + WorkItemInbox.ProjectLabel(project),
                Body = string.IsNullOrWhiteSpace(note) ? "The customer gave a low rating without a note." : note.Trim(),
                Project = project,
                Assignee = project.Owner,
                Source = WorkItemInbox.SourceHuman,
            });
        return "Thank you for your rating.";
    }

    private static (Contact Contact, string Who) Customer(AppDatabase db, Case project, string name, string email)
    {
        var address = (email ?? "").Trim();
        var contact = Intake.ContactOf(db, address, project.Company);
        if (contact == null && address.Contains("@"))
            contact = db.ContactSet.Add(new Contact { Name = string.IsNullOrWhiteSpace(name) ? address : name.Trim(), Email = address, Company = project.Company, ContactRole = ContactRole.DEFAULT });
        var who = !string.IsNullOrWhiteSpace(address) ? address : !string.IsNullOrWhiteSpace(name) ? name.Trim() : "request page";
        return (contact, who);
    }

    public static int DeleteOrphanMessages(AppDatabase db)
    {
        var orphans = db.CaseMessageSet.Where(m => m.Case == null && m.Request == null).ToList();
        if (orphans.Count == 0) return 0;
        db.CaseMessageSet.DeleteRange(orphans);
        db.SaveChanges();
        return orphans.Count;
    }

    public static Case OnCustomerMessage(AppDatabase db, Case project, CaseMessage message)
    {
        if (project == null || message == null) return null;
        project.WaitingForCustomerSince = null;
        WorkItemInbox.Resolve(db, "wait:" + project.Id, "the customer answered");
        if (project.Status != CaseStatus.RESOLVED)
        {
            WorkItemInbox.CustomerMessage(db, project, message);
            return null;
        }
        var now = DateTime.Now;
        if (CanReopenInPlace(project, now))
        {
            SystemState.Mark(project).Status = CaseStatus.OPEN;
            Sla.Restart(db, project, now);
            db.CaseMessageSet.Add(new CaseMessage
            {
                Case = project,
                Subject = "Reopened",
                Body = "<p>" + "Reopened by the customer." + "</p>",
                SentBy = "Makej",
                Type = MessageType.NOTICE,
                CreatedAt = now,
                ExternalId = "reopened:" + now.Ticks,
                MailedTo = "",
            });
            WorkItemInbox.Raise(db, new WorkItemInbox.Spec
            {
                Key = "reopen:" + project.Id,
                Kind = WorkItemKind.CUSTOMER_MESSAGE,
                Title = "Reopened by the customer: " + WorkItemInbox.ProjectLabel(project),
                Body = WorkItemInbox.Plain(message.Body, 1500),
                Project = project,
                Assignee = project.Owner,
                Source = WorkItemInbox.SourceHuman,
                SenderEmail = message.SentBy ?? "",
                Reopen = true,
            });
            App.Log.Info($"[Customer comms] {project.Number} {project.Name} reopened by the customer.");
            return null;
        }

        var application = project.Product ?? throw new BusinessException("The request has no product.");
        var contact = message.SentByCustomerContact ?? project.ApprovalContact;
        var source = (message.ExternalId ?? "").StartsWith("mail:") ? Intake.SourceMail : Intake.SourcePortal;
        var created = Intake.CreateRequest(db, application, contact, contact?.Email ?? message.SentBy ?? "", "Re: " + project.Name,
            $"<p>Reopen of {E(project.Number)} {E(project.Name)}</p>" + (message.Body ?? ""), project.Kind, source, now, "reopen:" + project.Id);
        db.CaseMessageSet.Add(new CaseMessage
        {
            Case = project,
            Subject = "Reopened as a new request",
            Body = "<p>" + "Reopened as a new request" + $" {E(created.Number)} {E(created.Name)}.</p>",
            SentBy = "Makej",
            Type = MessageType.NOTICE,
            CreatedAt = now,
            ExternalId = "reopened-as:" + created.Id,
            MailedTo = "",
        });
        App.Log.Info($"[Customer comms] {project.Number}: the customer's message after the resolution became {created.Number}.");
        return created;
    }

    public static bool CanReopenInPlace(Case project, DateTime now) =>
        project.Status == CaseStatus.RESOLVED && project.ClosedDate.HasValue && project.ClosedDate.Value >= now.AddDays(-ReopenDays)
        && string.IsNullOrWhiteSpace(project.FlowERPOrderID) && SystemState.Mark(project).CanChangeState(CaseStatus.OPEN);

    public static string ThreadHtml(AppDatabase db, IBusinessContext ctx, Case project) => Thread(db, project, internalView: true, shared: MyDayFocus.Full(db, ctx));

    private static string Thread(AppDatabase db, Case project, bool internalView, bool shared = false)
    {
        if (project == null) return "";

        var messages = Requests.MessagesOf(db.CaseMessageSet, project).ToList().OrderByDescending(m => m.CreatedAt).ToList();

        if (!internalView) messages = messages.Where(m => m.Type == MessageType.CUSTOMER || m.Type == MessageType.SUPPORT || m.Type == MessageType.NOTICE).ToList();
        var mid = messages.Select(m => m.Id).ToList();
        var files = db.AttachmentSet.Where(a => a.ProjectMessage != null && mid.Contains(a.ProjectMessage.Id)).ToList();
        var mailOn = MailerFor(db, project) != null;
        var sb = new StringBuilder("<div style=\"font-family:inherit\">");
        if (messages.Count == 0) sb.Append("<div style=\"color:#6b7280\">").Append(internalView ? "No messages yet." : "No messages yet.").Append("</div>");
        foreach (var m in messages)
        {
            var t = m.Type;
            var (border, bg, label) = t == MessageType.INTERNAL ? ("#d97706", "#fffbeb", internalView ? (shared ? "Shared note" : "Internal note") : "")
                : t == MessageType.NOTICE ? ("#9ca3af", "#f9fafb", internalView ? "Notification" : "Notification")
                : t == MessageType.SUPPORT ? ("#2563eb", "#eff6ff", internalView ? "Support" : "Support")
                : ("#d1d5db", "#ffffff", internalView ? "Customer" : "You");
            sb.Append("<div style=\"border-left:4px solid ").Append(border).Append(";background:").Append(bg).Append(";padding:8px 12px;margin:0 0 10px;border-radius:4px\">");
            sb.Append("<div style=\"font-size:12px;color:#6b7280;margin-bottom:4px\"><b>").Append(E(label)).Append("</b> · ").Append(E(m.SentBy)).Append(" · ")
              .Append(E(Stamp(project, m.CreatedAt)));
            if (internalView && t != MessageType.CUSTOMER && t != MessageType.INTERNAL)
                sb.Append(" · ").Append(E(m.MailedAt.HasValue ? $"mailed to {m.MailedTo} at {m.MailedAt.Value:d. M. HH:mm}" : mailOn ? "not mailed" : "e-mail notifications off"));
            sb.Append("</div>");
            sb.Append("<div").Append(t == MessageType.NOTICE ? " style=\"font-style:italic;color:#4b5563\"" : "").Append(">").Append(SafeHtml(WithoutApprovalLink(m))).Append("</div>");
            var mine = files.Where(f => f.ProjectMessage.Id == m.Id).ToList();
            if (mine.Count > 0) sb.Append("<div style=\"font-size:12px;color:#6b7280;margin-top:4px\">").Append(internalView ? "Attachments: " : "Attachments: ").Append(E(string.Join(", ", mine.Select(f => f.Name)))).Append("</div>");
            sb.Append("</div>");
        }
        sb.Append("</div>");
        return sb.ToString();
    }

    private static string WithoutApprovalLink(CaseMessage m) =>
        m.Subject == SentForApproval && m.Type == MessageType.SUPPORT && (m.Body ?? "").Contains("<a ")
            ? Regex.Replace(m.Body, @"<a\s[^>]*>\s*approval link\s*</a>", "the approval link is in the e-mail", RegexOptions.IgnoreCase)
            : m.Body;

    public static string CriteriaBody(string html) =>
        Regex.Replace(html ?? "", @"^\s*(<p>)?\s*<(b|strong)>\s*Acceptance criteria\s*:?\s*</\2>\s*(?:<br\s*/?>\s*)*(?(1)</p>)\s*", "", RegexOptions.IgnoreCase);

    public static string CriteriaHtml(Case p)
    {
        var body = CriteriaBody(p?.AcceptanceCriteria);
        if (string.IsNullOrWhiteSpace(WorkItemInbox.Plain(body, 10))) return "";
        return "<b>" + ("Acceptance criteria") + ":</b><br>\n" + body;
    }

    public static string Title(AppDatabase db, Case project, string token) =>
        CanOpen(db, project, token) ? (string.IsNullOrWhiteSpace(project.Number) ? project.Name : project.Number + " " + project.Name) : "Request";

    public static string RequestPageHtml(AppDatabase db, Case project, string token)
    {
        if (!CanOpen(db, project, token)) return PublicPortal.InvalidHtml();
        var p = project;
        var now = DateTime.Now;
        var sb = new StringBuilder("<div style=\"font-family:inherit;color:#1f2937\">");
        sb.Append("<div style=\"font-size:20px;font-weight:700\">").Append(E(WorkItemInbox.ProjectLabel(p))).Append("</div>")
          .Append("<div style=\"color:#6b7280;margin:2px 0 10px\">").Append(E(p.Product?.Name)).Append(" - ").Append(E(p.Company?.Name)).Append("</div>");
        sb.Append("<div style=\"display:flex;flex-wrap:wrap;gap:8px 24px;margin-bottom:12px\">")
          .Append("<div><span style=\"color:#6b7280\">").Append("State").Append(":</span> <b>").Append(E(PublicPortal.StateLabel(p))).Append("</b></div>");
        if (p.SlaLevel != null && p.SlaLevel != SlaLevel.NONE && Sla.IsOpen(p))
            sb.Append("<div><span style=\"color:#6b7280\">SLA:</span> ").Append(E(Sla.Describe(p, now))).Append("</div>");
        if (p.CustomerRating > 0)
            sb.Append("<div><span style=\"color:#6b7280\">").Append("Your rating").Append(":</span> ").Append(new string('★', (int)Math.Min(5, p.CustomerRating))).Append("</div>");
        sb.Append("</div>");
        var hint = p.Status == CaseStatus.TESTING ? "Please test the solution and confirm the acceptance below, or write what does not work."
            : p.Status == CaseStatus.RESOLVED ? $"The request is resolved. You can reopen it within {ReopenDays} days; we would be glad for your rating."
            : p.WaitingForCustomerSince.HasValue ? "We are waiting for your answer - write it below."
            : p.Status == CaseStatus.CANCELED || p.Status == CaseStatus.REJECTED ? ""
            : "We are working on the request. You can add to it below.";
        if (hint != "") sb.Append("<div style=\"background:#f3f4f6;padding:8px 12px;border-radius:4px;margin-bottom:12px\">").Append(E(hint)).Append("</div>");
        sb.Append("<div style=\"font-weight:700;margin:6px 0\">").Append("Conversation").Append("</div>");
        sb.Append(Thread(db, p, internalView: false));
        sb.Append("</div>");
        return sb.ToString();
    }

    public static string SafeHtml(string html)
    {
        if (string.IsNullOrEmpty(html)) return "";
        var s = Regex.Replace(html, @"<(script|style|iframe|object|embed)\b[^>]*>.*?</\1\s*>", "", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        s = Regex.Replace(s, @"<(script|style|iframe|object|embed|link|meta)\b[^>]*/?>", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+on[a-z]+\s*=\s*(""[^""]*""|'[^']*'|[^\s>]+)", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"(href|src)\s*=\s*([""']?)\s*javascript:[^""'\s>]*\2", "$1=\"#\"", RegexOptions.IgnoreCase);
        return s;
    }

    public static string StripQuotedReply(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return html ?? "";
        var markers = new[]
        {
            @"<blockquote\b", @"<div[^>]*class=""?gmail_quote", @"<div[^>]*id=""?(divRplyFwdMsg|appendonsend)",
            @"(?:^|<br\s*/?>|<p[^>]*>|<div[^>]*>|\n)\s*On\s[^<\n]{3,200}?wrote:",
            @"(?:^|<br\s*/?>|<p[^>]*>|<div[^>]*>|\n)\s*Dne\s[^<\n]{3,200}?napsal(?:\(a\)|a)?:",
            @"-{2,}\s*Original Message\s*-{2,}",
            @"(?:^|<br\s*/?>|<p[^>]*>|<div[^>]*>|\n)\s*(?:<b>)?\s*(?:From|Od):\s*(?:</b>)?[^<\n]*@",
        };
        var cut = html.Length;
        foreach (var m in markers)
        {
            var match = Regex.Match(html, m, RegexOptions.IgnoreCase);
            if (match.Success && match.Index > 0 && match.Index < cut) cut = match.Index;
        }
        var text = html.Substring(0, cut).TrimEnd();

        return string.IsNullOrWhiteSpace(WorkItemInbox.Plain(text, 50)) ? html : text;
    }
}
