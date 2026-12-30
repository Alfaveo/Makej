namespace AppNow.Platform.Packages.Makej.ai;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;

public static class Requests
{

    public static DateTime? FinishOf(DateTime? due) => due.HasValue && due.Value.Date < DateTime.Today ? null : due;

    static string L(string en, string cs) => Lang.L(en, cs);

    public static string ProcessCode(Case c) => ((c?.Process?.BasedOn?.Code ?? c?.Process?.Code) ?? "").ToUpperInvariant();

    static bool IsOpen(Case c) => c != null && (c.Status == CaseStatus.NEW || c.Status == CaseStatus.OPEN);

    public static bool On(AppDatabase db, Tenant tenant) =>
        tenant != null && TenantModules.On(tenant, TenantModule.Helpdesk);

    public static Case HomeProject(AppDatabase db, Product product, RequestKind kind)
    {
        if (product == null) return null;
        var pid = product.Id; var fresh = CaseStatus.NEW; var open = CaseStatus.OPEN;
        var projects = db.CaseSet.Where(c => c.Product.Id == pid && (c.Status == fresh || c.Status == open)).ToList();

        Func<Case, bool> support = c => ProjectSettings.IsSupport(c.Process), development = c => ProjectSettings.IsDevelopment(c.Process);
        var first = kind == RequestKind.CHANGE ? development : support;
        var second = kind == RequestKind.CHANGE ? support : development;
        return projects.FirstOrDefault(first) ?? projects.FirstOrDefault(second)
            ?? projects.OrderByDescending(c => c.CreatedDate).FirstOrDefault();
    }

    public static Request Create(AppDatabase db, Tenant tenant, Company company, Product product, Contact contact, string email, string senderName,
        string subject, string text, string source, DateTime received, MailCommunication mail = null, string externalRef = null, bool notify = true)
    {
        tenant ??= product?.Tenant ?? company?.Tenant ?? mail?.Mailbox?.Tenant
            ?? throw new BusinessException("The request belongs to no company.");
        var kind = Intake.GuessKind(subject ?? "", text ?? "");
        var plain = WorkItemInbox.Plain(text ?? "", 4000);
        var r = db.RequestSet.Add(new Request
        {
            Tenant = tenant,
            Number = NextNumber(db, tenant, received),
            Subject = string.IsNullOrWhiteSpace(subject) ? "Request from " + (email ?? "") : subject.Trim(),
            Text = plain,
            Summary = plain.Length > 1500 ? plain.Substring(0, 1500) + "…" : plain,
            SenderEmail = (email ?? "").Trim(),
            SenderName = string.IsNullOrWhiteSpace(senderName) ? (contact?.Name ?? "") : senderName.Trim(),
            Source = source ?? Intake.SourceManual,
            ReceivedAt = received,
            Kind = kind,
            Company = company ?? product?.Company,
            Product = product,
            Contact = contact,

            Owner = product?.Owner,
            Assignee = product?.Owner,
            Mail = mail,
            ExternalRef = externalRef ?? "",
            DraftReply = "",
            Reason = "",
            DecidedBy = "",
            Proposed = "",
        });

        r.ProjectSource = SourceFor(db, tenant, r.Source);
        r.Proposed = Snapshot(r);

        HelpdeskTriage.AfterRequest(db, r, source == Intake.SourceManual ? HelpdeskTriage.TriggerManual : (source ?? HelpdeskTriage.TriggerMail));
        if (!string.IsNullOrWhiteSpace(text) || mail != null)
        {
            var first = db.CaseMessageSet.Add(new CaseMessage
            {
                Request = r,
                Subject = r.Subject,
                Body = string.IsNullOrWhiteSpace(text) ? "" : (text.Contains("<") ? text : "<p>" + WebUtility.HtmlEncode(text).Replace("\n", "<br>") + "</p>"),
                SentBy = email ?? "",
                SentByCustomerContact = contact,
                Type = MessageType.CUSTOMER,
                CreatedAt = received,
                ExternalId = mail == null ? "" : "mail:" + mail.Id,
                MailedTo = "",
            });
            if (mail != null) Intake.LinkAttachments(db, mail, null, first);
        }
        if (mail != null)
        {
            mail.TaskStatus = TaskStatus.DONE;
            mail.Case = null;
            mail.Request = r;
            mail.Contact = contact;
        }
        db.SaveChanges();

        if (notify && !IsUnknownSender(r) && (r.Company != null || r.Contact != null) && !string.IsNullOrWhiteSpace(email) && (source ?? Intake.SourceManual) != Intake.SourceManual) Notify(db, r);
        App.Log.Info($"[Requests] {r.Number} '{r.Subject}' from {email}: {(r.Company == null ? "no customer (unknown sender)" : "customer " + r.Company.Name)}.");
        return r;
    }

    public static ProjectSource SourceFor(AppDatabase db, Tenant t, string code) =>
        ProjectSettings.SourceOf(db, t, string.IsNullOrWhiteSpace(code) ? Intake.SourceManual : code) ?? ProjectSettings.SourceOf(db, t, Intake.SourceManual);

    public static string NextNumber(AppDatabase db, Tenant tenant, DateTime on)
    {
        var tid = tenant?.Id; var prefix = "POZ-" + on.ToString("yy", CultureInfo.InvariantCulture) + "-";
        var n = db.RequestSet.Where(r => r.Tenant.Id == tid).ToList()
            .Count(r => (r.Number ?? "").StartsWith(prefix)) + db.RequestSet.Local.Count(r => r.Tenant?.Id == tid && (r.Number ?? "").StartsWith(prefix));
        return prefix + (n + 1).ToString("0000", CultureInfo.InvariantCulture);
    }

    public static void Notify(AppDatabase db, Request r)
    {
        if (r == null || string.IsNullOrWhiteSpace(r.SenderEmail)) return;
        var p = ProjectOf(r);
        var t = (Func<string, string, string>)((cs, en) => CustomerComms.T(p, r, cs, en));
        var subject = $"[{r.Number}] {r.Subject}";
        var body = $"<p>{"Hello,"}</p><p>{"we have received your request as"} <b>{WebUtility.HtmlEncode(r.Number)}</b> ({WebUtility.HtmlEncode(r.Subject)}).</p>"
            + $"<p>{"To add anything, reply to this e-mail."}</p>";
        var message = db.CaseMessageSet.Add(new CaseMessage
        {
            Case = p, Request = r, Subject = subject, Body = body, SentBy = "Makej", Type = MessageType.NOTICE,
            CreatedAt = DateTime.Now, ExternalId = "notice:request:" + r.Id, MailedTo = "",
        });
        CustomerComms.Send(db, p, message, r.SenderEmail, subject, body, request: r);
    }

    public static void OnReply(AppDatabase db, Case project, CaseMessage message, string email)
    {
        if (project == null || message == null || string.IsNullOrWhiteSpace(email) || message.Request != null) return;
        var pid = project.Id; var e = email.Trim().ToLowerInvariant(); var rejected = RequestState.REJECTED; var fresh = RequestState.NEW;
        var r = db.RequestSet.Where(x => x.Case.Id == pid && x.State != rejected && x.State != fresh).ToList()
            .Where(x => (x.SenderEmail ?? "").Trim().ToLowerInvariant() == e).OrderByDescending(x => x.ReceivedAt).FirstOrDefault();
        OnReply(db, r, message);
    }

    public static void OnReply(AppDatabase db, Request r, CaseMessage message)
    {
        if (r == null || message == null) return;
        message.Request = r;

        if (!IsConverted(r)) { message.Case = null; RaiseMessage(db, r, message); return; }
        message.Case = r.Case;
        if (r.Task != null && r.Task.Case != null && r.Task.Case.Id == r.Case.Id)
        {
            message.WorkItem = r.Task;
            if (r.Task.State == WorkItemState.WAITING) WorkItems.SetState(db, null, r.Task, WorkItemState.IN_PROGRESS, "The customer answered.", "SYSTEM", "system");
        }
    }

    public static bool IsConverted(Request r) => r != null && r.Case != null && r.State != RequestState.NEW;

    public static Case ProjectOf(Request r) => IsConverted(r) ? r.Case : null;

    public static Case ProjectOf(CaseMessage m) => m == null ? null : m.Case ?? ProjectOf(m.Request);

    public static WorkItem TaskOf(CaseMessage m) => m == null ? null : m.WorkItem ?? (IsConverted(m.Request) ? m.Request.Task : null);

    public static IQueryable<CaseMessage> MessagesOf(IQueryable<CaseMessage> set, Case project)
    {
        if (project == null) return set.Where(m => false);
        var pid = project.Id; var fresh = RequestState.NEW;
        return set.Where(m => (m.Case != null && m.Case.Id == pid)
            || (m.Request != null && m.Request.State != fresh && m.Request.Case != null && m.Request.Case.Id == pid));
    }

    public static IQueryable<CaseMessage> MessagesOf(IQueryable<CaseMessage> set, WorkItem task)
    {
        if (task == null) return set.Where(m => false);
        var tid = task.Id; var fresh = RequestState.NEW;
        return set.Where(m => (m.WorkItem != null && m.WorkItem.Id == tid)
            || (m.Request != null && m.Request.State != fresh && m.Request.Case != null && m.Request.Task != null && m.Request.Task.Id == tid));
    }

    public static Case ProposedProject(AppDatabase db, Request r) =>
        r == null ? null : r.Case ?? AiRelatedProject(db, r) ?? (IsUnknownSender(r) ? null : HomeProject(db, ProposedProduct(db, r), r.Kind ?? RequestKind.BUG));

    static Case AiRelatedProject(AppDatabase db, Request r)
    {
        var c = HelpdeskTriage.OfRequest(db, r)?.RelatedCase;
        return c != null && c.Status != CaseStatus.RESOLVED && c.Status != CaseStatus.CANCELED
            && (r.Product == null || c.Product?.Id == r.Product.Id) ? c : null;
    }

    public static bool CanView(AppDatabase db, IBusinessContext ctx, CaseMessage m)
    {
        if (m == null || (m.Type == MessageType.INTERNAL && Access.IsExternal(db, ctx))) return false;
        if (m.Case != null && Scope.CanView(db, ctx, m.Case)) return true;
        if (m.Request == null) return false;
        if (Scope.CanView(db, ctx, m.Request)) return true;
        var p = ProjectOf(m.Request);
        return p != null && Scope.CanView(db, ctx, p);
    }

    public const string MessageKeyPrefix = "reqmsg:";

    public static string MessageKey(Request r) => MessageKeyPrefix + r.Id;

    public static Request OfMessageItem(AppDatabase db, WorkItem w)
    {
        var key = w?.Key ?? "";
        if (!key.StartsWith(MessageKeyPrefix) || !Guid.TryParse(key.Substring(MessageKeyPrefix.Length), out var id)) return null;
        return db.RequestSet.FirstOrDefault(r => r.Id == id);
    }

    public static WorkItem RaiseMessage(AppDatabase db, Request r, CaseMessage message)
    {
        if (r == null || message == null || IsConverted(r)) return null;
        return WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = MessageKey(r),
            Kind = WorkItemKind.CUSTOMER_MESSAGE,
            Title = "New message on request " + Label(r),
            Body = WorkItemInbox.Plain(message.Body, 1500),
            Application = r.Product,
            Company = CustomerOf(r),
            Tenant = TenantOf(r),
            Assignee = r.Owner ?? r.Assignee,
            SenderEmail = message.SentBy ?? "",
            Subject = message.Subject ?? "",
            Source = WorkItemInbox.SourceHuman,
            Reopen = true,
        });
    }

    public static void ResolveMessage(AppDatabase db, Request r, string why)
    {
        if (r != null) WorkItemInbox.Resolve(db, MessageKey(r), why);
    }

    public static List<(WorkItem Item, Request Request)> MessagesForMe(AppDatabase db, IBusinessContext ctx)
    {
        var list = new List<(WorkItem, Request)>();
        if (ctx?.User == null || Access.IsCustomer(db, ctx) || Access.IsExternal(db, ctx)) return list;
        var kind = WorkItemKind.CUSTOMER_MESSAGE; var open = WorkItemState.OPEN; var prefix = MessageKeyPrefix; var user = ctx.User;
        var items = WorkItemInbox.InTenant(db, ctx, db.WorkItemSet)
            .Where(x => x.State == open && x.Kind == kind && x.Key.StartsWith(prefix) && (x.Assignee == null || x.Assignee.Account == user))
            .OrderByDescending(x => x.ModifiedDate).ToList();
        foreach (var w in items)
        {
            var r = OfMessageItem(db, w);
            if (r == null || IsConverted(r) || !CanDecide(db, ctx, r) || !WorkItemInbox.CanAct(db, ctx, w)) continue;
            list.Add((w, r));
        }
        return list;
    }

    public static bool CanDecide(AppDatabase db, IBusinessContext ctx, Request r) =>
        r != null && Access.CanWrite(db, ctx) && !Access.IsExternal(db, ctx) && Scope.CanView(db, ctx, r);

    public static IQueryable<Request> ForMe(AppDatabase db, IBusinessContext ctx)
    {
        var me = TenantContext.EmployeeOf(db, ctx);
        var mid = me?.Id; var fresh = RequestState.NEW;

        if (ProjectSettings.Shown(db, ctx) && mid != null)
        {

            var id = mid.Value; var mine = MyCompanies(db, id);
            return Scope.Requests(db, ctx, db.RequestSet).Where(r => r.State == fresh && r.DeferredAt == null).ToList()
                .Where(r => IsMine(r, id, mine)).OrderBy(r => r.ReceivedAt).ToList().AsQueryable();
        }
        return Scope.Requests(db, ctx, db.RequestSet).Where(r => r.State == fresh && r.DeferredAt == null && (r.Owner == null || r.Owner.Id == mid))
            .OrderBy(r => r.ReceivedAt).ToList().AsQueryable();
    }

    static HashSet<Guid> MyCompanies(AppDatabase db, Guid me) =>
        db.ProductSet.Where(p => p.Company != null && ((p.Owner != null && p.Owner.Id == me) || (p.BackupOwner != null && p.BackupOwner.Id == me)))
            .Select(p => p.Company.Id).ToList().ToHashSet();

    static bool IsMine(Request r, Guid me, HashSet<Guid> companies)
    {
        if (r.Owner != null && r.Owner.Id == me) return true;
        var p = r.Product;
        if (p != null && ((p.Owner != null && p.Owner.Id == me) || (p.BackupOwner != null && p.BackupOwner.Id == me))) return true;
        if (p == null && r.Company != null && companies.Contains(r.Company.Id)) return true;
        return r.Owner == null && (p == null ? r.Company == null : p.Owner == null && p.BackupOwner == null);
    }

    public static IQueryable<Request> New(AppDatabase db, IBusinessContext ctx)
    {
        var fresh = RequestState.NEW;
        return Scope.Requests(db, ctx, db.RequestSet).Where(r => r.State == fresh).OrderBy(r => r.ReceivedAt).ToList().AsQueryable();
    }

    public static IQueryable<Case> Projects(AppDatabase db, IBusinessContext ctx, Request r)
    {
        var all = Scope.ActiveProjects(db, ctx, db.CaseSet).ToList();
        var cid = r?.Company?.Id; var pid = r?.Product?.Id;
        var mine = pid != null ? all.Where(c => c.Product != null && c.Product.Id == pid).ToList()
            : cid == null ? all : all.Where(c => c.Company != null && c.Company.Id == cid).ToList();

        var proposed = ProposedProject(db, r);
        if (proposed != null && !mine.Contains(proposed) && (all.Contains(proposed) || Scope.CanView(db, ctx, proposed))) mine.Insert(0, proposed);
        return (mine.Count > 0 ? mine : all).AsQueryable();
    }

    public static string Accept(AppDatabase db, IBusinessContext ctx, Request r)
    {
        if (r == null) throw new BusinessException("No request.");
        if (r.State != RequestState.NEW) throw new BusinessException("The request is decided already.");
        if (!CanDecide(db, ctx, r)) throw new BusinessException("You cannot decide this request.");

        var proposed = r.Case ?? (r.Large ? null : ProposedProject(db, r));
        if (!r.Large && proposed == null) throw new BusinessException("Choose the project of the task.");
        if (r.Large && r.Product == null && r.Case?.Product == null) throw new BusinessException("Choose the customer and the product of the new project.");
        if (proposed != null && !Scope.CanView(db, ctx, proposed)) throw new BusinessException("You do not see the project.");

        if (r.Product != null && !Scope.CanView(db, ctx, r.Product)) throw new BusinessException("You do not see the product.");
        if (r.Company != null && !Scope.CanView(db, ctx, r.Company)) throw new BusinessException("You do not see the customer.");
        if (r.Assignee != null && !Scope.CanViewEmployee(db, ctx, r.Assignee)) throw new BusinessException("The assignee is not of this company.");
        var me = TenantContext.EmployeeOf(db, ctx);
        var target = proposed;
        string made;
        if (r.Large)
        {
            var product = r.Product ?? r.Case?.Product ?? throw new BusinessException("The request has no product to create the project in.");
            var c = db.CaseSet.Add(new Case
            {
                Tenant = r.Tenant ?? product.Tenant,
                Name = r.Subject,
                Product = product,
                Company = r.Company ?? product.Company,
                Owner = r.Assignee ?? me,
                BillingType = Billing.Resolve(product, r.Kind),
                Kind = r.Kind,
                Summary = r.Summary ?? "",
                OriginalRequest = "<p>" + WebUtility.HtmlEncode(r.Text ?? "").Replace("\n", "<br>") + "</p>",
                EstimatedStart = DateTime.Today,
                EstimatedFinish = FinishOf(r.Due),
                RequestSource = r.Source ?? "",
            });

            ProjectSettings.FromLegacy(db, c);
            c.ProjectSource = r.ProjectSource ?? c.ProjectSource;
            if (!r.CustomerVisible) c.CustomerVisible = false;
            NumberSeriesService.AssignProjectNumber(db, c);
            db.SaveChanges();
            CaseProcesses.Ensure(db, c);
            try { AssistantMemory.CreateLivingDocument(db, ctx, c, useAi: false); }
            catch (Exception ex) { App.Log.Warning($"[Requests] {r.Number}: the shared document was not created: {ex.Message}"); }
            r.Project = c;
            target = c;
            made = $"Project created: {WorkItemInbox.ProjectLabel(c)}";
        }
        else made = "";
        var w = db.WorkItemSet.Add(new WorkItem
        {
            Kind = WorkItemKind.WORK, State = WorkItemState.OPEN, Case = target, Tenant = target.Tenant, Product = target.Product, Company = target.Company,
            Code = WorkItems.NextCode(db, target, WorkItems.CodePrefix(db, target)), Name = r.Subject, Title = r.Subject,
            Body = r.Summary ?? "", StartDate = DateTime.Today, DueDate = r.Due, OriginalDueDate = r.Due, Assignee = r.Assignee,
            WaitingKind = WaitingKind.NONE, Severity = Severity.INFO, Source = "HELPDESK", Reason = "request " + r.Number,
            Key = "", Subject = r.Subject ?? "", Message = r.Text ?? "", SenderEmail = r.SenderEmail ?? "", ClosedBy = "", Mail = r.Mail,
        });

        if (r.Assignee != null && me != null && r.Assignee.Id == me.Id) w.SeenAt = DateTime.Now;

        var rid = r.Id;
        if (!db.CaseMessageSet.Any(m => m.Request.Id == rid) && !string.IsNullOrWhiteSpace(r.Text)) AddFirstMessage(db, r);
        r.Task = w;
        r.State = RequestState.ACCEPTED;
        r.DecidedAt = DateTime.Now;
        r.DecidedBy = me?.Name ?? ctx?.User?.Name ?? "";
        r.Case = target;
        ResolveMessage(db, r, "accepted");
        var done = (made == "" ? "" : made + "; ") + $"Task created: {w.Code} {w.Name}";
        if (r.SendDraft && !string.IsNullOrWhiteSpace(r.DraftReply) && !string.IsNullOrWhiteSpace(r.SenderEmail))
        {
            done += "; " + CustomerComms.Reply(db, ctx, target, DraftHtml(r), false, null, null, r.SenderEmail, null, w, r);
        }
        return done;
    }

    public static string DraftHtml(Request r) =>
        r == null || string.IsNullOrWhiteSpace(r.DraftReply) ? "" : "<p>" + WebUtility.HtmlEncode(r.DraftReply.Trim().Replace("\r", "")).Replace("\n", "<br>") + "</p>";

    public static string Reject(AppDatabase db, IBusinessContext ctx, Request r, string reason)
    {
        if (r == null) throw new BusinessException("No request.");
        if (r.State != RequestState.NEW) throw new BusinessException("The request is decided already.");
        if (!CanDecide(db, ctx, r)) throw new BusinessException("You cannot decide this request.");
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Write why the request is rejected.");
        r.State = RequestState.REJECTED;

        r.Case = null;
        r.Reason = reason.Trim();
        r.DecidedAt = DateTime.Now;
        r.DecidedBy = TenantContext.EmployeeOf(db, ctx)?.Name ?? ctx?.User?.Name ?? "";
        ResolveMessage(db, r, "rejected");
        return $"Request {r.Number} rejected.";
    }

    public static string Origin(Request r) => r == null ? "" : (r.Source ?? "").ToUpperInvariant() switch
    {
        "MAIL" => "E-mail",
        "PRODUCT" => r.Product == null ? "Product" : r.Product.Name,
        "PORTAL" => "Customer page",
        _ => "By hand",
    };

    public static string From(Request r)
    {
        if (r == null) return "";
        var name = !string.IsNullOrWhiteSpace(r.SenderName) ? r.SenderName : r.Contact?.Name ?? "";
        var mail = r.SenderEmail ?? "";
        var who = name != "" && mail != "" && !name.Contains(mail) ? $"{name} ({mail})" : name != "" ? name : mail;
        return r.Company != null ? who + ", " + r.Company.Name : who;
    }

    public static string Subtitle(Request r) => r == null ? "" :
        string.Join(" · ", new[] { r.Number, From(r), Origin(r), Lang.Stamp(r.ReceivedAt), r.State?.Name ?? "" }.Where(x => !string.IsNullOrWhiteSpace(x)));

    public static void OnProjectState(AppDatabase db, Case project)
    {
        if (project == null) return;
        var done = project.Status == CaseStatus.RESOLVED;
        if (!done && project.Status != CaseStatus.CANCELED) return;
        var pid = project.Id; var accepted = RequestState.ACCEPTED;
        foreach (var r in db.RequestSet.Where(x => x.State == accepted && x.Project != null && x.Project.Id == pid).ToList())
            Ended(r, done, "The project was cancelled.");

        foreach (var r in db.RequestSet.Where(x => x.State == accepted && x.Project == null && x.Task == null && x.Case != null && x.Case.Id == pid).ToList())
            Ended(r, done, "The project was cancelled.");
    }

    public static void OnTaskState(AppDatabase db, WorkItem w)
    {
        if (w == null) return;
        var done = w.State == WorkItemState.DONE;
        if (!done && w.State != WorkItemState.DISMISSED) return;
        var wid = w.Id; var accepted = RequestState.ACCEPTED;

        foreach (var r in db.RequestSet.Where(x => x.State == accepted && x.Task != null && x.Task.Id == wid && x.Project == null).ToList())
            Ended(r, done, "The task was cancelled.");
    }

    static void Ended(Request r, bool done, string reason)
    {
        r.State = done ? RequestState.DONE : RequestState.REJECTED;
        if (!done && string.IsNullOrWhiteSpace(r.Reason)) r.Reason = reason;
    }

    public static string Decision(Request r)
    {
        if (r == null || r.State == RequestState.NEW) return "";
        if (r.State == RequestState.REJECTED) return $"Rejected {Lang.Stamp(r.DecidedAt)} ({r.DecidedBy}): {r.Reason}";
        var what = r.Task != null ? "task " + r.Task.Code + " " + r.Task.Name : "";
        if (r.Project != null) what = "project " + WorkItemInbox.ProjectLabel(r.Project) + (what == "" ? "" : ", " + what);
        else if (r.Task == null && r.Case != null) what = "attached to the project " + WorkItemInbox.ProjectLabel(r.Case);
        return $"Accepted {Lang.Stamp(r.DecidedAt)} ({r.DecidedBy}): {what}";
    }

    public static IQueryable<CaseMessage> Messages(AppDatabase db, Request r)
    {
        if (r == null) return Enumerable.Empty<CaseMessage>().AsQueryable();
        var rid = r.Id;
        return db.CaseMessageSet.Where(m => m.Request.Id == rid).OrderByDescending(m => m.CreatedAt).ToList().AsQueryable();
    }

    public static Request OfTask(AppDatabase db, WorkItem w)
    {
        if (w == null) return null;
        var wid = w.Id;
        return db.RequestSet.FirstOrDefault(r => r.Task.Id == wid);
    }

    public static string Label(Request r) => r == null ? "" : r.Number + " " + r.Subject;

    public static IQueryable<Request> InBacklog(AppDatabase db, IBusinessContext ctx)
    {
        var fresh = RequestState.NEW;
        return Backlog.Ordered(Scope.Requests(db, ctx, db.RequestSet).Where(r => r.State == fresh).ToList()).ToList().AsQueryable();
    }

    public static IQueryable<Request> InBacklog(AppDatabase db, IBusinessContext ctx, Company company)
    {
        var cid = company?.Id;
        return InBacklog(db, ctx).AsEnumerable()
            .Where(r => cid != null && ((r.Company != null && r.Company.Id == cid) || (r.Product?.Company != null && r.Product.Company.Id == cid)))
            .ToList().AsQueryable();
    }

    public static IQueryable<Request> InBacklog(AppDatabase db, IBusinessContext ctx, Product application)
    {
        var aid = application?.Id;
        return InBacklog(db, ctx).AsEnumerable().Where(r => aid != null && r.Product != null && r.Product.Id == aid).ToList().AsQueryable();
    }

    public static IQueryable<Request> All(AppDatabase db, IBusinessContext ctx)
    {
        var fresh = RequestState.NEW;
        var all = Scope.Requests(db, ctx, db.RequestSet).ToList();
        return Backlog.Ordered(all.Where(r => r.State == fresh))
            .Concat(all.Where(r => r.State != fresh).OrderByDescending(r => r.ReceivedAt))
            .ToList().AsQueryable();
    }

    public static Case SeenProject(AppDatabase db, IBusinessContext ctx, Request r)
    {
        var p = ProjectOf(r);
        return p != null && Scope.CanView(db, ctx, p) ? p : null!;
    }

    public static WorkItem SeenTask(AppDatabase db, IBusinessContext ctx, Request r) =>
        IsConverted(r) && r.Task != null && WorkItemInbox.CanSee(db, ctx, r.Task) ? r.Task : null!;

    public static string ConvertedProjectText(Request r) => ProjectOf(r)?.Name ?? "";

    public static string ConvertedTaskText(Request r) => IsConverted(r) && r.Task != null ? r.Task.Name : "";

    public static bool CanCreate(AppDatabase db, IBusinessContext ctx) =>
        ctx?.User != null && Access.CanWrite(db, ctx) && !Access.IsExternal(db, ctx) && !Access.IsCustomer(db, ctx)
        && TenantModules.OnCurrent(db, ctx, TenantModule.Helpdesk);

    public static bool CanCreate(AppDatabase db, IBusinessContext ctx, Company company, Product application, Contact contact) =>
        CanCreate(db, ctx)
        && (company == null || Scope.CanView(db, ctx, company))
        && (application == null || (Scope.CanView(db, ctx, application) && (company == null || (application.Company != null && application.Company.Id == company.Id))))
        && (contact == null || (Scope.CanViewContact(db, ctx, contact) && (company == null || (contact.Company != null && contact.Company.Id == company.Id))));

    public static IQueryable<Company> CustomersToChoose(AppDatabase db, IBusinessContext ctx) =>
        Scope.Companies(db, ctx, db.CompanySet).OrderBy(c => c.Name);

    public static IQueryable<Product> ApplicationsToChoose(AppDatabase db, IBusinessContext ctx, Company company) =>
        company == null ? db.ProductSet.Where(x => false) : Scope.CompanyApplications(db, ctx, db.ProductSet, company).OrderBy(x => x.Name);

    public static Product OnlyApplication(AppDatabase db, IBusinessContext ctx, Company company)
    {
        var active = ApplicationsToChoose(db, ctx, company).ToList().Where(x => x.AppStatus == AppStatus.ACTIVE).Take(2).ToList();
        return active.Count == 1 ? active[0] : null;
    }

    public static Contact OnlyContact(AppDatabase db, IBusinessContext ctx, Company company)
    {
        var all = ContactsToChoose(db, ctx, company).Take(2).ToList();
        return all.Count == 1 ? all[0] : null;
    }

    public static IQueryable<Contact> ContactsToChoose(AppDatabase db, IBusinessContext ctx, Company company)
    {
        if (company == null) return db.ContactSet.Where(x => false);
        var cid = company.Id;
        return Scope.Contacts(db, ctx, db.ContactSet).Where(c => c.Company.Id == cid).OrderBy(c => c.Name);
    }

    public static Request CreateByHand(AppDatabase db, IBusinessContext ctx, Company company, Product application, Contact contact,
        string subject, string text, Priority priority)
    {
        if (!CanCreate(db, ctx, company, application, contact))
            throw new BusinessException("You cannot create this request.");
        if (company == null) throw new BusinessException("Choose the customer.");
        if (string.IsNullOrWhiteSpace(subject)) throw new BusinessException("Write the subject.");
        var tenant = TenantContext.Current(db, ctx) ?? Scope.TenantOf(db, company);
        var r = Create(db, tenant, company, application, contact, contact?.Email ?? "", contact?.Name ?? "",
            subject.Trim(), text ?? "", Intake.SourceManual, DateTime.Now, notify: false);
        r.CustomerPriority = priority ?? Priority.MID;
        db.SaveChanges();
        App.Log.Info($"[Requests] {r.Number} typed in by hand ({company.Name}).");
        return r;
    }

    public static bool ShowBacklog(AppDatabase db, IBusinessContext ctx) =>
        ctx?.User != null && ProjectSettings.Shown(db, ctx) && TenantModules.OnCurrent(db, ctx, TenantModule.Helpdesk)
        && !Access.IsExternal(db, ctx) && (Access.CanWrite(db, ctx) || Access.SeesAll(db, ctx));

    public static string BacklogLabel(AppDatabase db, IBusinessContext ctx) => "Backlog (" + InBacklog(db, ctx).Count() + ")";

    public static string CompanyOverview(AppDatabase db, IBusinessContext ctx, Company company)
    {
        if (company == null || !ShowBacklog(db, ctx)) return "";
        var cid = company.Id;
        var projects = Scope.Projects(db, ctx, db.CaseSet)
            .Where(c => ((c.Company != null && c.Company.Id == cid) || (c.Product != null && c.Product.Company != null && c.Product.Company.Id == cid))
                && (c.Status == CaseStatus.NEW || c.Status == CaseStatus.OPEN || c.Status == CaseStatus.SENT || c.Status == CaseStatus.TESTING || c.Status == CaseStatus.APPROVED_x))
            .Count();
        var requests = InBacklog(db, ctx, company).Count();
        return $"{projects} active {(projects == 1 ? "project" : "projects")} · {requests} {(requests == 1 ? "request" : "requests")} in the backlog";
    }

    public static Company CustomerOf(Request r) => r?.Company ?? r?.Product?.Company;

    public static Company SeenCustomer(AppDatabase db, IBusinessContext ctx, Request r)
    {
        var c = CustomerOf(r);
        return c != null && Scope.CanView(db, ctx, c) ? c : null!;
    }

    public static Product SeenApplication(AppDatabase db, IBusinessContext ctx, Request r) =>
        r?.Product != null && Scope.CanView(db, ctx, r.Product) ? r.Product : null!;

    public static string DeferredText(Request r) =>
        r?.DeferredAt == null ? "" : Lang.Stamp(r.DeferredAt) + (r.DeferredBy == null ? "" : " (" + r.DeferredBy.Name + ")");

    public static string Defer(AppDatabase db, IBusinessContext ctx, Request r, bool back)
    {
        if (r == null) throw new BusinessException("No request.");
        if (r.State != RequestState.NEW) throw new BusinessException("The request is decided already.");
        if (!CanDecide(db, ctx, r)) throw new BusinessException("You cannot decide this request.");
        if (back)
        {
            r.DeferredAt = null;
            r.DeferredBy = null;
            return $"Request {r.Number} is back on My day.";
        }
        r.DeferredAt = DateTime.Now;
        r.DeferredBy = TenantContext.EmployeeOf(db, ctx);
        return $"Request {r.Number} deferred: it stays in the backlog.";
    }

    public static bool IsUnknownSender(Request r) =>
        r != null && r.Contact == null && r.Company == null && r.Product == null && !string.IsNullOrWhiteSpace(r.SenderEmail);

    public static bool ShowsUnknownSender(AppDatabase db, IBusinessContext ctx, Request r) =>
        r != null && r.State == RequestState.NEW && IsUnknownSender(r) && ProjectSettings.Shown(db, ctx);

    public static string UnknownSenderText(Request r) => r == null ? "" :
        $"The sender {r.SenderEmail} is not a contact of any customer. Assign them to a customer (the address becomes its contact), or hand the request over to sales. There is no proposal until then.";

    public static string AssignSender(AppDatabase db, IBusinessContext ctx, Request r, Company company, Product application)
    {
        if (r == null) throw new BusinessException("No request.");
        if (r.State != RequestState.NEW) throw new BusinessException("The request is decided already.");
        if (!CanDecide(db, ctx, r)) throw new BusinessException("You cannot decide this request.");
        if (company == null) throw new BusinessException("Choose the customer.");
        if (!Scope.CanView(db, ctx, company)) throw new BusinessException("You do not see the customer.");
        if (application != null && (!Scope.CanView(db, ctx, application) || application.Company?.Id != company.Id))
            throw new BusinessException("The application is not of the customer.");
        var email = (r.SenderEmail ?? "").Trim();
        var e = email.ToLowerInvariant(); var cid = company.Id;
        var contact = e == "" ? null : db.ContactSet.Where(c => c.Company.Id == cid && c.Email != null).ToList()
            .FirstOrDefault(c => (c.Email ?? "").Trim().ToLowerInvariant() == e);
        var made = false;
        if (contact == null && e != "")
        {
            var name = (r.SenderName ?? "").Trim();
            contact = Intake.NewContact(db, name == "" || name.Contains("@") ? email : $"{name} <{email}>", email, company);
            made = true;
        }
        r.Contact = contact;
        r.Company = company;

        r.Case = null;
        r.Product = application;
        r.Product = ProposedProduct(db, r);
        r.Owner = r.Product?.Owner;
        r.Assignee = r.Product?.Owner;
        if (r.Mail != null) r.Mail.Contact = contact;
        r.Proposed = Snapshot(r);
        App.Log.Info($"[Requests] {r.Number}: the sender {email} assigned to {company.Name}{(made ? " (a new contact)" : "")}.");
        return made
            ? $"{email} is a new contact of {company.Name}."
            : $"{email} is a contact of {company.Name}.";
    }

    public static Company GuessedCompany(AppDatabase db, IBusinessContext ctx, Request r)
    {
        var c = HelpdeskTriage.OfRequest(db, r)?.Company;
        return c != null && Scope.CanView(db, ctx, c) ? c : null!;
    }

    public static Product GuessedApplication(AppDatabase db, IBusinessContext ctx, Request r)
    {
        var p = HelpdeskTriage.OfRequest(db, r);
        var a = p?.Product;
        return a != null && p.Company != null && a.Company?.Id == p.Company.Id && Scope.CanView(db, ctx, a) ? a : null!;
    }

    public static string SalesReason() => "Handed over to sales";

    public static bool HandedToSales(Request r) =>
        r != null && r.State == RequestState.REJECTED && (r.Reason == "Handed over to sales");

    public static string ToSales(AppDatabase db, IBusinessContext ctx, Request r)
    {
        if (r == null) throw new BusinessException("No request.");
        if (r.State != RequestState.NEW) throw new BusinessException("The request is decided already.");
        if (!CanDecide(db, ctx, r)) throw new BusinessException("You cannot decide this request.");
        r.State = RequestState.REJECTED;
        r.Case = null;
        r.Reason = SalesReason();
        r.DecidedAt = DateTime.Now;
        r.DecidedBy = TenantContext.EmployeeOf(db, ctx)?.Name ?? ctx?.User?.Name ?? "";
        ResolveMessage(db, r, "handed over to sales");
        App.Log.Info($"[Requests] {r.Number} handed over to sales by {r.DecidedBy}.");
        return $"Request {r.Number} handed over to sales. Enter the lead in Closeveo: {From(r)}.";
    }

    public static string SalesNote(Request r) => !HandedToSales(r) ? "" :
        $"Enter the lead in Closeveo by hand (Makej does not send it): {From(r)} – {r.Subject}.";

    public sealed class Conversion
    {
        public ProposalKind Mode;
        public string Name = "";

        public string Description;

        public CaseProcess Process;
        public Company Company;
        public Product Product;
        public Case Project;
        public Employee Assignee;
        public DateTime? Due;

        public Case Made;
        public WorkItem MadeTask;
    }

    public static string AfterConvertUrl(Conversion x) =>
        x?.MadeTask != null ? App.Urls.Pages.Work_item_detail.Generate(x.MadeTask)
        : x?.Made != null ? App.Urls.Pages.Case_detail.Generate(x.Made) : null;

    public static IEnumerable<ProposalKind> Modes() => ProposalKind.AllEntries.Where(k => IsProject(k) || IsTask(k) || IsAttach(k)).ToList();

    public static bool IsProject(ProposalKind k) => k != null && k.Id == ProposalKind.PROJECT.Id;
    public static bool IsTask(ProposalKind k) => k != null && k.Id == ProposalKind.TASK.Id;
    public static bool IsAttach(ProposalKind k) => k != null && k.Id == ProposalKind.NOTE.Id;

    public static string ModeName(ProposalKind k) =>
        IsProject(k) ? "New project" : IsTask(k) ? "New task in a running project"
        : IsAttach(k) ? "Attach to a running project (as its communication)" : k?.Name ?? "";

    public static ProposalKind ProposedMode(AppDatabase db, Request r)
    {
        if (r == null) return ProposalKind.PROJECT;
        var action = HelpdeskTriage.RequestAction(HelpdeskTriage.OfRequest(db, r));
        if (action == HelpdeskTriage.ActionProject) return ProposalKind.PROJECT;

        var project = ProposedProject(db, r);
        if (project != null && action == HelpdeskTriage.ActionAttach) return ProposalKind.NOTE;
        if (project != null && action == HelpdeskTriage.ActionTask) return ProposalKind.TASK;
        return r.Large || project == null ? ProposalKind.PROJECT : ProposalKind.TASK;
    }

    public static Tenant TenantOf(Request r) => r?.Tenant ?? r?.Product?.Tenant ?? r?.Company?.Tenant;

    public static CaseProcess ProposedProcess(AppDatabase db, Request r, Company company = null, Product application = null)
    {
        if (r == null || IsUnknownSender(r)) return null;
        var t = TenantOf(r);
        company ??= ProposedCompany(db, r);
        application ??= company == null || company.Id == ProposedCompany(db, r)?.Id ? ProposedProduct(db, r) : null;
        var allowed = ProjectSettings.Allowed(db, company);
        bool Ok(CaseProcess p) => p != null && (allowed.Count == 0 || allowed.Any(a => a.Id == p.Id)) && SlaFits(db, p, application, company);
        var ai = ProjectSettings.ProcessOf(db, t, HelpdeskTriage.RequestProcessCode(HelpdeskTriage.OfRequest(db, r)));
        if (Ok(ai)) return ai;
        if (Ok(r.ProjectSource?.DefaultProcess)) return r.ProjectSource.DefaultProcess;
        if (allowed.Count > 0) return allowed.FirstOrDefault(Ok);
        var byKind = r.Kind != null && r.Kind.Id != RequestKind.CHANGE.Id ? ProjectSettings.ProcessOfKind(db, t, r.Kind) : null;
        if (Ok(byKind)) return byKind;
        var dev = ProjectSettings.ProcessForBilling(db, t, ProjectBilling.ESTIMATE);
        return Ok(dev) ? dev : null;
    }

    public static bool SlaFits(AppDatabase db, CaseProcess process, Product application, Company company)
    {
        var b = ProjectSettings.TemplateOf(process)?.DefaultBilling;
        if (b == null || b.Id != ProjectBilling.SLA.Id) return true;
        if (application != null) return Sla.LevelOf(application) != SlaLevel.NONE;
        if (company == null || db == null) return false;
        var cid = company.Id; var closed = AppStatus.CLOSED;
        return db.ProductSet.Where(x => x.Company.Id == cid && x.AppStatus != closed).ToList().Any(x => Sla.LevelOf(x) != SlaLevel.NONE);
    }

    public static Product ProposedProduct(AppDatabase db, Request r)
    {
        var p = r?.Product ?? r?.Case?.Product;
        if (p != null || r?.Company == null || db == null) return p;
        var cid = r.Company.Id; var closed = AppStatus.CLOSED;
        var apps = db.ProductSet.Where(x => x.Company.Id == cid && x.AppStatus != closed).Take(2).ToList();
        return apps.Count == 1 ? apps[0] : null;
    }

    public static Company ProposedCompany(AppDatabase db, Request r) => ProposedProduct(db, r)?.Company ?? r?.Company;

    public static Employee ProposedAssignee(AppDatabase db, IBusinessContext ctx, Request r, ProposalKind mode, Product application)
    {
        if (!IsProject(mode)) return r?.Assignee;
        return TenantContext.EmployeeOf(db, ctx) ?? application?.Owner ?? r?.Assignee;
    }

    public static string AssigneeLabel(ProposalKind mode) => IsProject(mode) ? "Owner" : "Assignee";

    public static ProjectBilling BillingOf(CaseProcess process, Product product, Company company) =>
        ProjectSettings.BillingFor(process, product, company, product != null);

    public static string ProposalLine(AppDatabase db, Request r)
    {
        if (r == null || r.State != RequestState.NEW) return "";

        if (IsUnknownSender(r)) return "No proposal: assign the sender to a customer first.";
        var mode = ProposedMode(db, r);
        if (IsProject(mode))
        {
            var product = ProposedProduct(db, r);
            var company = ProposedCompany(db, r);
            var process = ProposedProcess(db, r, company, product);

            var billing = process == null ? null : BillingOf(process, product, company);
            var parts = new[] { process?.Name ?? "no process", billing?.Name, product?.Name ?? company?.Name };
            return "Proposal: a new project" + " · " + string.Join(" · ", parts.Where(x => !string.IsNullOrWhiteSpace(x)));
        }
        var project = WorkItemInbox.ProjectLabel(ProposedProject(db, r));
        if (IsAttach(mode)) return "Proposal: attach to the project " + project;
        var task = new List<string> { "Proposal: a task in " + project };
        if (r.Assignee != null) task.Add(r.Assignee.Name);
        if (r.Due.HasValue) task.Add("due " + Lang.Day(r.Due.Value));
        return string.Join(" · ", task);
    }

    public static string Convert(AppDatabase db, IBusinessContext ctx, Request r, Conversion x)
    {
        if (r == null) throw new BusinessException("No request.");
        if (r.State != RequestState.NEW) throw new BusinessException("The request is decided already.");
        if (!CanDecide(db, ctx, r)) throw new BusinessException("You cannot decide this request.");
        x ??= new Conversion();
        if (IsUnknownSender(r)) throw new BusinessException("Assign the sender to a customer first.");
        var mode = x.Mode ?? ProposedMode(db, r);

        if (x.Company != null && !Scope.CanView(db, ctx, x.Company)) throw new BusinessException("You do not see the customer.");
        if (x.Product != null && !Scope.CanView(db, ctx, x.Product)) throw new BusinessException("You do not see the application.");
        if (x.Project != null && !Scope.CanView(db, ctx, x.Project)) throw new BusinessException("You do not see the project.");
        if (x.Assignee != null && !Scope.CanViewEmployee(db, ctx, x.Assignee)) throw new BusinessException("The assignee is not of this company.");
        if (x.Process != null && !TenantConfig.CurrentTemplates(db, ctx, db.CaseProcessSet).Any(p => p.Id == x.Process.Id)) throw new BusinessException("The process is not of this company.");
        var me = TenantContext.EmployeeOf(db, ctx);
        var name = string.IsNullOrWhiteSpace(x.Name) ? r.Subject ?? "" : x.Name.Trim();
        var description = x.Description ?? r.Summary ?? "";
        var rid = r.Id;

        var hasMessages = db.CaseMessageSet.Any(m => m.Request.Id == rid);
        WorkItem task = null;
        Case target;
        string done;
        if (IsProject(mode))
        {
            var product = x.Product ?? ProposedProduct(db, r)
                ?? throw new BusinessException("Choose the application of the new project.");
            var company = product.Company ?? x.Company ?? r.Company;
            var c = db.CaseSet.Add(new Case
            {
                Tenant = r.Tenant ?? product.Tenant,
                Name = name,
                Product = product,
                Company = company,
                Owner = x.Assignee ?? me,
                BillingType = Billing.Resolve(product, r.Kind),
                Kind = r.Kind,
                Summary = description,
                OriginalRequest = "<p>" + WebUtility.HtmlEncode(r.Text ?? "").Replace("\n", "<br>") + "</p>",
                EstimatedStart = DateTime.Today,
                EstimatedFinish = FinishOf(x.Due),
                RequestSource = r.Source ?? "",

                ExternalRef = "request:" + r.Number,
            });
            ProjectSettings.FromLegacy(db, c);

            var process = x.Process ?? ProposedProcess(db, r, company, product);
            c.Process = process;
            if (process != null) ProjectSettings.ApplyProcess(c, process);
            else c.CustomerVisible = true;
            c.ProjectSource = r.ProjectSource ?? c.ProjectSource;
            if (!r.CustomerVisible) c.CustomerVisible = false;

            if (c.ApprovalContact == null && r.Contact != null && (r.Contact.Company == null || (company != null && r.Contact.Company.Id == company.Id)))
                c.ApprovalContact = r.Contact;
            Billing.Sync(db, c);
            NumberSeriesService.AssignProjectNumber(db, c);
            db.SaveChanges();
            CaseProcesses.Ensure(db, c);
            try { AssistantMemory.CreateLivingDocument(db, ctx, c, useAi: false); }
            catch (Exception ex) { App.Log.Warning($"[Requests] {r.Number}: the shared document was not created: {ex.Message}"); }
            r.Project = c;
            target = c;
            x.Made = c;
            done = $"Project created: {WorkItemInbox.ProjectLabel(c)}";
        }
        else if (IsTask(mode))
        {
            target = x.Project ?? ProposedProject(db, r) ?? throw new BusinessException("Choose the project of the task.");
            if (x.Project == null && !Scope.CanView(db, ctx, target)) throw new BusinessException("You do not see the project.");
            var due = x.Due;
            task = db.WorkItemSet.Add(new WorkItem
            {
                Kind = WorkItemKind.WORK, State = WorkItemState.OPEN, Case = target, Tenant = target.Tenant, Product = target.Product, Company = target.Company,
                Code = WorkItems.NextCode(db, target, WorkItems.CodePrefix(db, target)), Name = name, Title = name,
                Body = description, StartDate = DateTime.Today, DueDate = due, OriginalDueDate = due, Assignee = x.Assignee,
                WaitingKind = WaitingKind.NONE, Severity = Severity.INFO, Source = "HELPDESK", Reason = "request " + r.Number,
                Key = "", Subject = r.Subject ?? "", Message = r.Text ?? "", SenderEmail = r.SenderEmail ?? "", ClosedBy = "", Mail = r.Mail,
            });
            if (x.Assignee != null && me != null && x.Assignee.Id == me.Id) task.SeenAt = DateTime.Now;
            r.Task = task;
            x.Made = target;
            x.MadeTask = task;
            done = $"Task created: {task.Code} {task.Name}";
        }
        else
        {

            target = x.Project ?? ProposedProject(db, r) ?? throw new BusinessException("Choose the project to attach the request to.");
            if (x.Project == null && !Scope.CanView(db, ctx, target)) throw new BusinessException("You do not see the project.");
            x.Made = target;
            done = $"Attached to the project {WorkItemInbox.ProjectLabel(target)}";
        }
        if (!hasMessages && !string.IsNullOrWhiteSpace(r.Text)) AddFirstMessage(db, r);
        r.State = RequestState.ACCEPTED;
        r.DecidedAt = DateTime.Now;
        r.DecidedBy = me?.Name ?? ctx?.User?.Name ?? "";

        r.Case = target;
        ResolveMessage(db, r, "converted");
        if (r.SendDraft && !string.IsNullOrWhiteSpace(r.DraftReply) && !string.IsNullOrWhiteSpace(r.SenderEmail))
            done += "; " + CustomerComms.Reply(db, ctx, target, DraftHtml(r), false, null, null, r.SenderEmail, null, task, r);
        App.Log.Info($"[Requests] {r.Number} converted ({mode.Code}) by {r.DecidedBy}: {done}.");
        return done;
    }

    static void AddFirstMessage(AppDatabase db, Request r) =>
        db.CaseMessageSet.Add(new CaseMessage
        {
            Request = r, Subject = r.Subject, Body = "<p>" + WebUtility.HtmlEncode(r.Text ?? "").Replace("\n", "<br>") + "</p>",
            SentBy = r.SenderEmail ?? "", SentByCustomerContact = r.Contact, Type = MessageType.CUSTOMER, CreatedAt = r.ReceivedAt, ExternalId = "", MailedTo = "",
        });

    public static string Snapshot(Request r) => r == null ? "" : string.Join("\n", new[]
    {
        "kind=" + (r.Kind?.Code ?? ""),
        "large=" + (r.Large ? "1" : "0"),
        "company=" + (r.Company?.Id.ToString() ?? ""),
        "product=" + (r.Product?.Id.ToString() ?? ""),
        "case=" + (r.Case?.Id.ToString() ?? ""),
        "assignee=" + (r.Assignee?.Id.ToString() ?? ""),
        "summary=" + Hash(r.Summary),
        "reply=" + Hash(r.DraftReply),
        "subject=" + Hash(r.Subject),
    });

    static string Hash(string s) => ((s ?? "").Trim().GetHashCode() & 0x7fffffff).ToString();

    static Dictionary<string, string> Parse(string snapshot) =>
        (snapshot ?? "").Split('\n').Select(l => l.Split('=', 2)).Where(a => a.Length == 2).GroupBy(a => a[0]).ToDictionary(g => g.Key, g => g.First()[1]);

    public static void ApplyAi(AppDatabase db, Request r, TriageProposal p)
    {
        if (r == null || p == null || r.State != RequestState.NEW) return;
        var was = Parse(r.Proposed);
        var now = Parse(Snapshot(r));

        var empty = Hash("");
        bool Untouched(string key) => now.TryGetValue(key, out var v) && (was.TryGetValue(key, out var w0) ? v == w0 : (v == "" || v == "0" || v == empty));
        var kind = HelpdeskTriage.KindOf(p);
        if (kind != null && Untouched("kind")) r.Kind = kind;

        if (IsUnknownSender(r))
        {
            if (!string.IsNullOrWhiteSpace(p.Summary) && Untouched("summary")) r.Summary = p.Summary;
            if (!string.IsNullOrWhiteSpace(p.ReplyDraft) && Untouched("reply")) r.DraftReply = p.ReplyDraft;
            r.Proposed = Snapshot(r);
            return;
        }

        var action = HelpdeskTriage.RequestAction(p);
        if (action != "" && Untouched("large")) r.Large = action == HelpdeskTriage.ActionProject;
        else if (p.KindCode != "" && Untouched("large")) r.Large = p.KindCode == HelpdeskTriage.NewRequest;
        if (p.Company != null && Untouched("company")) r.Company = p.Company;
        if (p.Product != null && Untouched("product") && (r.Company == null || p.Product.Company?.Id == r.Company.Id)) r.Product = p.Product;
        if (p.Assignee != null && Untouched("assignee")) r.Assignee = p.Assignee;
        if (!string.IsNullOrWhiteSpace(p.Summary) && Untouched("summary")) r.Summary = p.Summary;
        if (!string.IsNullOrWhiteSpace(p.ReplyDraft) && Untouched("reply")) r.DraftReply = p.ReplyDraft;
        r.Proposed = Snapshot(r);
    }
}
