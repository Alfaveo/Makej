namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

public static class Intake
{
    public const string SourceMail = "MAIL";
    public const string SourcePortal = "PORTAL";
    public const string SourceManual = "MANUAL";

    public static Case RouteInboundMail(AppDatabase db, MailCommunication mail)
    {
        if (mail == null || mail.MailDirection != MailDirection.IN) return null;

        if (mail.TaskStatus == TaskStatus.DONE) return mail.Case;

        if (mail.Mailbox != null && mail.Mailbox.MailboxType != MailboxType.TICKET) return null;
        var subject = mail.Subject ?? "";
        var email = AddressOf((mail.Sender ?? "").Trim());
        var body = mail.Message ?? "";
        if (MailboxReader.OwnAddresses(db).Contains(email.ToLowerInvariant()))
        {
            mail.TaskStatus = TaskStatus.DONE;
            App.Log.Info($"Mail '{subject}' from {email}: our own address, not routed.");
            return null;
        }
        try
        {
            return Route(db, mail, subject, email, body);
        }
        catch (BusinessException ex)
        {

            RaiseUnassigned(db, mail, null, subject, email, body, "routing failed: " + ex.Message, mail.Mailbox?.Tenant);
            return null;
        }
    }

    private static Case Route(AppDatabase db, MailCommunication mail, string subject, string email, string body)
    {
        var only = mail.Mailbox?.Tenant;
        var whyNotReply = "";

        var (replyTo, request) = ThreadOf(db, mail);
        if (request != null && !InTenant(Requests.TenantOf(request), only))
        {
            whyNotReply = $"; the mail answers {request.Number} of another company than the mailbox's ({only?.Code})";
            request = null;
            replyTo = null;
        }
        if (request != null)
        {
            var contactOfRequest = ContactOf(db, email, Requests.CustomerOf(request));
            var message = db.CaseMessageSet.Add(new CaseMessage
            {
                Subject = subject,
                Body = CustomerComms.StripQuotedReply(body),
                SentBy = email,
                SentByCustomerContact = contactOfRequest,
                Type = MessageType.CUSTOMER,
                CreatedAt = mail.ReceivedAt ?? DateTime.Now,
                ExternalId = "mail:" + mail.Id,
                MailedTo = "",
            });

            Requests.OnReply(db, request, message);
            var project = message.Case;
            mail.TaskStatus = TaskStatus.DONE;
            mail.Case = project;
            mail.Request = request;
            mail.Contact = contactOfRequest;
            LinkAttachments(db, mail, project, message);
            if (project != null) CustomerComms.OnCustomerMessage(db, project, message);
            App.Log.Info($"Mail '{subject}' from {email}: a message of the request {request.Number}{(project == null ? "" : " on " + project.Number + " " + project.Name)}.");
            return project;
        }
        if (replyTo != null && !InTenant(replyTo.Tenant, only))
        {
            whyNotReply = $"; the mail answers {replyTo.Number} of another company than the mailbox's ({only?.Code})";
            replyTo = null;
        }
        if (replyTo == null)
        {
            replyTo = ProjectNamedIn(db, subject, email, out var whyNotNamed, only);
            if (whyNotNamed != null) whyNotReply = "; " + whyNotNamed;
        }

        var attachedTo = HelpdeskTriage.AttachedTarget(db, replyTo);
        if (attachedTo != null) replyTo = attachedTo;
        if (replyTo != null)
        {
            var contactOfReply = ContactOf(db, email, replyTo.Company);

            var message = db.CaseMessageSet.Add(new CaseMessage
            {
                Case = replyTo,
                Subject = subject,
                Body = CustomerComms.StripQuotedReply(body),
                SentBy = email,
                SentByCustomerContact = contactOfReply,
                Type = MessageType.CUSTOMER,
                CreatedAt = mail.ReceivedAt ?? DateTime.Now,
                ExternalId = "mail:" + mail.Id,
                MailedTo = "",
            });
            mail.TaskStatus = TaskStatus.DONE;
            mail.Case = replyTo;
            mail.Contact = contactOfReply;
            LinkAttachments(db, mail, replyTo, message);

            Requests.OnReply(db, replyTo, message, email);
            CustomerComms.OnCustomerMessage(db, replyTo, message);
            App.Log.Info($"Mail '{subject}' from {email}: a message on {replyTo.Number} {replyTo.Name}.");
            return replyTo;
        }

        var (company, application, contact, why) = Resolve(db, email, only);

        var requestTenant = company?.Tenant ?? application?.Tenant ?? only;
        if (Requests.On(db, requestTenant))
        {
            if (company != null && contact == null) contact = NewContact(db, mail.Sender, email, company);
            else if (company != null && contact.Company == null) contact.Company = company;
            var made = Requests.Create(db, requestTenant, company, application, contact, email, mail.Sender, subject, body, SourceMail, mail.ReceivedAt ?? DateTime.Now, mail: mail);
            return made.Case;
        }
        if (application != null)
        {

            if (contact == null) contact = NewContact(db, mail.Sender, email, company);
            else if (contact.Company == null) contact.Company = company;
            var project = CreateRequest(db, application, contact, email, subject, body, null, SourceMail, mail.ReceivedAt ?? DateTime.Now, mail: mail);

            HelpdeskTriage.AfterIntake(db, project, HelpdeskTriage.TriggerMail);
            App.Log.Info($"Mail '{subject}' from {email}: request {project.Number} {project.Name} ({project.Kind?.Code}, SLA {project.SlaLevel?.Code}) in '{application.Name}'.");
            return project;
        }

        RaiseUnassigned(db, mail, company, subject, email, body, why + whyNotReply, only);
        return null;
    }

    private static void RaiseUnassigned(AppDatabase db, MailCommunication mail, Company company, string subject, string email, string body, string why, Tenant only)
    {

        var candidates = company != null ? new List<Company> { company } : CandidateCompanies(db, email, only);
        var item = WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = "req:" + mail.Id,
            Kind = WorkItemKind.UNASSIGNED_REQUEST,
            Title = "Unassigned request: " + (subject == "" ? "(no subject)" : subject),
            Body = $"From {email}: {why}. Choose the customer and the product (Assign to product): the sender is added as a contact of that "
                + "company (when not one already) and the request is created there. Or dismiss it with a reason.",
            Company = company,
            Tenant = company?.Tenant ?? only,
            Mail = mail,
            SenderEmail = email,
            Subject = subject,
            Message = body,
            Source = WorkItemInbox.SourceHuman,
            Assignee = WorkItemInbox.SupportOf(db, candidates),
        });
        mail.TaskStatus = TaskStatus.DONE;

        HelpdeskTriage.AfterUnassigned(db, item);
        App.Log.Info($"Mail '{subject}' from {email}: unassigned ({why}).");
    }

    public static Case ThreadProjectOf(AppDatabase db, MailCommunication mail) => ThreadOf(db, mail).Project;

    public static (Case Project, Request Request) ThreadOf(AppDatabase db, MailCommunication mail)
    {
        var ids = MailboxReader.Ids(mail?.References);
        if (ids.Count == 0) return (null, null);
        var self = mail.Id;
        var known = db.MailCommunicationSet.Where(m => m.Id != self && m.Case != null && ids.Contains(m.MessageId)).ToList();
        var hit = ids.Select(id => known.FirstOrDefault(m => m.MessageId == id)).FirstOrDefault(m => m != null);
        if (hit != null)
        {

            var hid = hit.Id;
            var ofRequest = hit.Request ?? db.RequestSet.FirstOrDefault(r => r.Mail != null && r.Mail.Id == hid);
            return ofRequest != null ? (Requests.ProjectOf(ofRequest) ?? hit.Case, ofRequest) : (hit.Case, null);
        }

        foreach (var id in ids)
        {
            var m = Regex.Match(id, @"^makej\.(r?)([0-9a-f]{32})\.");
            if (!m.Success || !Guid.TryParseExact(m.Groups[2].Value, "N", out var gid)) continue;
            if (m.Groups[1].Value == "r")
            {
                var request = db.RequestSet.FirstOrDefault(r => r.Id == gid);
                if (request != null) return (Requests.ProjectOf(request), request);
                continue;
            }
            var project = db.CaseSet.FirstOrDefault(p => p.Id == gid);
            if (project != null) return (project, null);
        }
        return (null, null);
    }

    public static void LinkAttachments(AppDatabase db, MailCommunication mail, Case project, CaseMessage message)
    {
        if (mail == null) return;
        var mid = mail.Id;
        foreach (var a in db.AttachmentSet.Where(x => x.Communication != null && x.Communication.Id == mid).ToList())
        {
            a.Case = project;
            if (message != null) a.ProjectMessage = message;
        }
    }

    public static Contact NewContact(AppDatabase db, string sender, string email, Company company)
    {
        var m = Regex.Match(sender ?? "", @"^\s*""?([^""<]+?)""?\s*<");
        var name = m.Success && m.Groups[1].Value.Trim() != "" ? m.Groups[1].Value.Trim() : email;
        App.Log.Info($"New contact {name} <{email}> of {company?.Name} from a mail.");
        return db.ContactSet.Add(new Contact { Name = name, Email = email, Company = company, ContactRole = ContactRole.DEFAULT });
    }

    public static bool InTenant(Tenant tenant, Tenant only) => tenant != null && only != null && tenant.Id == only.Id;

    public static (Company Company, Product Application, Contact Contact, string Why) Resolve(AppDatabase db, string email, Tenant only)
    {
        var lower = (email ?? "").Trim().ToLowerInvariant();
        if (lower == "") return (null, null, null, "no sender address");
        var contacts = db.ContactSet.Where(c => c.Email.ToLower() == lower).ToList().Where(c => c.Company == null || InTenant(c.Company.Tenant, only)).ToList();

        var companies = contacts.Where(c => c.Company != null).Select(c => c.Company).GroupBy(c => c.Id).Select(g => g.First()).ToList();
        if (companies.Count > 1)
        {
            var enabled = companies.Where(c => c.CompanyStatus != CompanyStatus.DISABLED).ToList();
            if (enabled.Count != 1) return (null, null, null, $"{lower} is a contact of {companies.Count} companies ({string.Join(", ", companies.Select(c => c.Name))})");
            companies = enabled;
        }
        var company = companies.FirstOrDefault();
        var contact = company != null ? contacts.First(c => c.Company != null && c.Company.Id == company.Id) : contacts.FirstOrDefault();
        if (company == null)
        {
            var at = lower.IndexOf('@');
            var domain = at < 0 ? null : lower.Substring(at + 1);
            var matches = string.IsNullOrWhiteSpace(domain) ? new List<Company>()
                : db.CompanySet.Where(c => c.Domain != "").ToList().Where(c => DomainOf(c.Domain) == domain && c.CompanyStatus != CompanyStatus.DISABLED && InTenant(c.Tenant, only)).ToList();
            if (matches.Count > 1) return (null, null, contact, $"{matches.Count} companies have the domain {domain}");
            company = matches.FirstOrDefault();
            if (company == null) return (null, null, contact, $"no contact {lower} and no company with the domain {domain}");
        }
        var application = ApplicationOf(db, company, out var why);
        return (company, application, contact, why);
    }

    public static List<Company> CandidateCompanies(AppDatabase db, string email, Tenant only)
    {
        var lower = (email ?? "").Trim().ToLowerInvariant();
        if (lower == "") return new List<Company>();
        var disabled = CompanyStatus.DISABLED;
        var result = db.ContactSet.Where(c => c.Email.ToLower() == lower && c.Company != null).ToList().Select(c => c.Company).Where(c => c.CompanyStatus != disabled).ToList();
        var at = lower.IndexOf('@');
        var domain = at < 0 ? "" : lower.Substring(at + 1);
        if (domain != "")
            result.AddRange(db.CompanySet.Where(c => c.Domain != "").ToList().Where(c => DomainOf(c.Domain) == domain && c.CompanyStatus != disabled));
        return result.Where(c => InTenant(c.Tenant, only)).GroupBy(c => c.Id).Select(g => g.First()).ToList();
    }

    public static Product ApplicationOf(AppDatabase db, Company company, out string why)
    {
        why = "";
        var apps = db.ProductSet.Where(a => a.Company == company && a.AppStatus != AppStatus.CLOSED).ToList();
        if (apps.Count == 1) return apps[0];
        if (apps.Count == 0) { why = $"{company.Name} has no product"; return null; }
        var withSla = apps.Where(a => Sla.LevelOf(a) != SlaLevel.NONE).ToList();
        if (withSla.Count == 1) return withSla[0];
        var active = apps.Where(a => a.AppStatus == AppStatus.ACTIVE).ToList();
        if (active.Count == 1) return active[0];
        why = $"{company.Name} has {apps.Count} products - which one?";
        return null;
    }

    public static Case CreateRequest(AppDatabase db, Product application, Contact contact, string email, string subject, string body,
        RequestKind kind, string source, DateTime received, string externalRef = null, Priority priority = null, MailCommunication mail = null)
    {
        var tenant = Scope.TenantOf(db, application);
        var text = body ?? "";
        var name = string.IsNullOrWhiteSpace(subject) ? $"Request from {email}" : subject.Trim();

        kind = kind ?? GuessKind(subject, text);
        var billing = Billing.Resolve(application, kind);
        var project = db.CaseSet.Add(new Case
        {
            Tenant = tenant,
            Number = NumberSeriesService.Next(db, tenant, NumberSeriesService.Project) ?? "",
            Name = name.Length > 200 ? name.Substring(0, 200) : name,
            Type = CaseType.ISSUE,
            BillingType = billing,
            Kind = kind,
            Priority = priority ?? (IsUrgent(subject, text) ? Priority.CRITICAL : Priority.MID),
            Status = CaseStatus.NEW,
            ExternalRef = externalRef ?? "",
            Company = application.Company,
            Product = application,
            Owner = application.Owner ?? FlowErpResolver.DefaultOwner(db, tenant),
            ApprovalContact = contact,
            Summary = text.Length > 2000 ? text.Substring(0, 2000) : text,
            OriginalRequest = text,
            EstimatedStart = DateTime.Today,
            RequestSource = source ?? SourceManual,
        });

        ProjectSettings.FromLegacy(db, project);
        Sla.Apply(db, project, received);
        var first = db.CaseMessageSet.Add(new CaseMessage
        {
            Case = project,
            Subject = name,
            Body = text,
            SentBy = email ?? "",
            SentByCustomerContact = contact,
            Type = MessageType.CUSTOMER,
            CreatedAt = received,
            ExternalId = mail == null ? "" : "mail:" + mail.Id,
            MailedTo = "",
        });
        if (mail != null)
        {
            mail.TaskStatus = TaskStatus.DONE;
            mail.Case = project;
            mail.Contact = contact;
            LinkAttachments(db, mail, project, first);

            db.SaveChanges();
        }

        if ((source ?? SourceManual) != SourceManual) CustomerComms.Notify(db, project, CustomerComms.Received);
        return project;
    }

    public static void OnProjectCreated(AppDatabase db, Case project)
    {
        if (project == null || !HelpdeskModule.IsOnFor(db, project) || project.Type != CaseType.ISSUE) return;
        if (!string.IsNullOrWhiteSpace(project.RequestSource) || project.ResponseDue.HasValue) return;
        project.RequestSource = SourceManual;
        project.ProjectSource ??= ProjectSettings.SourceOf(db, Scope.TenantOf(db, project), SourceManual);
        Sla.Apply(db, project, project.CreatedDate.Year > 2000 ? project.CreatedDate : DateTime.Now);
    }

    public static void OnMessageCreated(AppDatabase db, CaseMessage message)
    {
        if (message?.Case == null || message.Type != MessageType.SUPPORT) return;
        Sla.MarkResponded(message.Case, message.CreatedAt.Year > 2000 ? message.CreatedAt : DateTime.Now);
        WorkItemInbox.Resolve(db, "sla:response:" + message.Case.Id, "answered by a support message");
    }

    public static IQueryable<Company> AssignableCompanies(AppDatabase db, IBusinessContext ctx, IQueryable<Company> set, Company current)
    {
        var active = CompanyStatus.ACTIVE;
        var closed = AppStatus.CLOSED;
        var q = Scope.TenantCompanies(db, TenantContext.Current(db, ctx), set);
        if (current == null) return q.Where(c => c.CompanyStatus == active && c.Applications.Any(a => a.AppStatus != closed)).OrderBy(c => c.Name);
        var cid = current.Id;
        return q.Where(c => (c.CompanyStatus == active && c.Applications.Any(a => a.AppStatus != closed)) || c.Id == cid).OrderBy(c => c.Name);
    }

    public static IQueryable<Product> AssignableApplications(AppDatabase db, IBusinessContext ctx, IQueryable<Product> set, Company company)
    {
        if (company == null) return set.Where(a => false);
        var cid = company.Id;
        var closed = AppStatus.CLOSED;
        return Scope.TenantApplications(db, TenantContext.Current(db, ctx), set).Where(a => a.Company.Id == cid && a.AppStatus != closed).OrderBy(a => a.Name);
    }

    public static Case Assign(AppDatabase db, WorkItem item, Product application, RequestKind kind)
    {
        if (item == null || item.Kind != WorkItemKind.UNASSIGNED_REQUEST) throw new BusinessException("Not an unassigned request.");
        if (item.State != WorkItemState.OPEN) throw new BusinessException("The request is closed already.");
        if (application == null) throw new BusinessException("Choose the product.");
        var email = item.SenderEmail ?? "";

        var contact = ContactOf(db, email, application.Company)
            ?? (item.Mail != null ? NewContact(db, item.Mail.Sender, email, application.Company)
                : db.ContactSet.Add(new Contact { Name = email, Email = email, Company = application.Company, ContactRole = ContactRole.DEFAULT }));
        var received = item.Mail?.ReceivedAt ?? (item.CreatedDate.Year > 2000 ? item.CreatedDate : DateTime.Now);
        var project = CreateRequest(db, application, contact, email, item.Subject, item.Message, kind, item.Mail != null ? SourceMail : SourcePortal, received, mail: item.Mail);
        item.State = WorkItemState.DONE;
        item.Reason = "assigned to " + application.Name;
        item.ClosedAt = DateTime.Now;
        item.Case = project;
        item.Product = application;
        HelpdeskTriage.OnAssigned(db, item, project);
        return project;
    }

    public static Contact ContactOf(AppDatabase db, string email, Company company)
    {
        var lower = (email ?? "").Trim().ToLowerInvariant();
        if (lower == "") return null;
        var rows = db.ContactSet.Where(c => c.Email.ToLower() == lower).ToList();
        return rows.FirstOrDefault(c => company != null && c.Company != null && c.Company.Id == company.Id) ?? (company == null ? rows.FirstOrDefault() : null);
    }

    public static string AddressOf(string sender)
    {
        var m = Regex.Match(sender ?? "", @"<([^>]+)>");
        return (m.Success ? m.Groups[1].Value : sender ?? "").Trim();
    }

    public static string DomainOf(string domain)
    {
        var d = (domain ?? "").Trim().ToLowerInvariant();
        d = Regex.Replace(d, @"^[a-z]+://", "");
        d = d.Split('/')[0];
        if (d.StartsWith("www.")) d = d.Substring(4);
        return d;
    }

    public static Case ProjectNamedIn(AppDatabase db, string subject, string email, out string whyNot, Tenant only = null)
    {
        whyNot = null;
        var tokens = Regex.Matches(subject ?? "", @"[A-Za-z0-9]+(?:-[A-Za-z0-9]+)+").Select(m => m.Value).Distinct().Take(8).ToList();
        if (tokens.Count == 0) return null;
        var named = db.CaseSet.Where(p => p.Number != "" && tokens.Contains(p.Number)).ToList().Where(p => InTenant(p.Tenant, only)).ToList();
        var mine = named.FirstOrDefault(p => BelongsTo(db, email, p.Company));
        if (mine == null && named.Count > 0) whyNot = $"the subject names {named[0].Number} of {named[0].Company?.Name}, but {email} is not theirs";
        return mine;
    }

    public static bool BelongsTo(AppDatabase db, string email, Company company)
    {
        if (company == null) return true;
        if (ContactOf(db, email, company) != null) return true;
        var lower = (email ?? "").Trim().ToLowerInvariant();
        var at = lower.IndexOf('@');
        var domain = at < 0 ? "" : lower.Substring(at + 1);
        if (domain != "" && DomainOf(company.Domain) == domain) return true;
        return db.ContactSet.Where(c => c.Email.ToLower() == lower).ToList().Any(c => c.Company != null && c.Company.ServiceProvider);
    }

    public static RequestKind GuessKind(string subject, string body)
    {
        var s = (subject ?? "").Trim().ToLowerInvariant();
        var all = s + " " + WorkItemInbox.Plain(body, 2000).ToLowerInvariant();
        if (s.EndsWith("?") || s.StartsWith("question") || s.StartsWith("how ")) return RequestKind.QUESTION;
        if (Regex.IsMatch(all, @"\b(change request|new feature|feature request|please add|could you add|enhancement)\b")) return RequestKind.CHANGE;
        return RequestKind.BUG;
    }

    public static bool IsUrgent(string subject, string body)
    {
        var all = ((subject ?? "") + " " + WorkItemInbox.Plain(body, 1000)).ToLowerInvariant();
        return Regex.IsMatch(all, @"\b(urgent|critical|outage|blocker|is down|production down)\b");
    }
}
