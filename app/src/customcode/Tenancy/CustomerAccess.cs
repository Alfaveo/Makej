namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

public static class CustomerAccess
{
    static string L(string en, string cs) => Lang.L(en, cs);

    public sealed class Who
    {
        public Tenant Tenant;
        public TenantMembership Membership;
        public Contact Contact;
        public Company Company;
        public Guid ContactId;
        public Guid CompanyId;
    }

    public static Who Of(AppDatabase db, IBusinessContext ctx)
    {
        if (ctx?.User == null || TenantContext.IsTechnical(ctx)) return null;
        var tenant = TenantContext.Current(db, ctx);
        if (tenant == null) return null;
        var m = TenantContext.Membership(db, ctx, tenant);
        if (m == null || m.Role != TenantRole.CUSTOMER || m.Contact == null) return null;
        var company = m.Contact.Company;
        if (company == null) return null;
        if (company.Tenant == null || company.Tenant.Id != tenant.Id) return null;
        return new Who { Tenant = tenant, Membership = m, Contact = m.Contact, Company = company, ContactId = m.Contact.Id, CompanyId = company.Id };
    }

    public static bool Is(AppDatabase db, IBusinessContext ctx) => Of(db, ctx) != null;

    public static string Subtitle(AppDatabase db, IBusinessContext ctx)
    {
        var w = Of(db, ctx);
        return w == null ? "Your access has no contact of a customer yet - ask us to link it."
            : (w.Company.Name ?? "") + " · " + (w.Contact.Name ?? "");
    }

    static IQueryable<Case> CompanyProjects(Who w, IQueryable<Case> set)
    {
        var t = w.Tenant; var cid = w.CompanyId;
        var q = set.Where(x => x.Tenant == t);
        return q.Where(x => (x.Company != null && x.Company.Id == cid) || (x.Company == null && x.Product != null && x.Product.Company != null && x.Product.Company.Id == cid));
    }

    public static IQueryable<Case> Projects(AppDatabase db, IBusinessContext ctx, IQueryable<Case> set)
    {
        var w = Of(db, ctx);
        if (w == null) return set.Where(x => false);
        return CompanyProjects(w, set).Where(x => x.CustomerVisible);
    }

    static List<Guid> ProjectIds(AppDatabase db, IBusinessContext ctx) => Projects(db, ctx, db.CaseSet).Select(x => x.Id).ToList();

    public static IQueryable<Case> MyProjects(AppDatabase db, IBusinessContext ctx, IQueryable<Case> set) =>
        Projects(db, ctx, set).OrderBy(x => x.Status == CaseStatus.RESOLVED || x.Status == CaseStatus.CANCELED || x.Status == CaseStatus.REJECTED ? 1 : 0)
            .ThenByDescending(x => x.CreatedDate);

    public static string State(AppDatabase db, IBusinessContext ctx, Case p) => CaseLabels.State(db, ctx, p);

    public static string TaskSubtitle(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w == null) return "";
        var owner = TaskOwner(db, ctx, w);
        return ProjectsUi.Join(w.Case?.Name, SimpleStates.Text(w), w.DueDate.HasValue ? "due " + Lang.Date(w.DueDate.Value) : "",
            owner == "" ? "" : "by " + owner);
    }

    public static DateTime? Deadline(Case p) => p?.PromisedDate ?? p?.EstimatedFinish;

    public static string DeadlineText(Case p) => Lang.Date(Deadline(p));

    public static IQueryable<Milestone> AllMilestones(AppDatabase db, IBusinessContext ctx, IQueryable<Milestone> set)
    {
        if (Of(db, ctx) == null) return set.Where(x => false);
        var ids = ProjectIds(db, ctx);
        return set.Where(x => x.Case != null && ids.Contains(x.Case.Id));
    }

    public static IQueryable<Milestone> Milestones(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (!CanView(db, ctx, project)) return db.MilestoneSet.Where(x => false);
        var pid = project.Id;
        return AllMilestones(db, ctx, db.MilestoneSet).Where(x => x.Case.Id == pid).OrderBy(x => x.Order).ThenBy(x => x.DueDate);
    }

    public static string MilestoneState(Milestone m)
    {
        if (m == null) return "";
        if (m.ReachedAt.HasValue) return "Reached " + Lang.Date(false, m.ReachedAt.Value);
        if (m.CancelledAt.HasValue) return "Cancelled";
        return "Planned";
    }

    public static bool IsRunning(Case p) =>
        p != null && p.Status != CaseStatus.RESOLVED && p.Status != CaseStatus.CANCELED && p.Status != CaseStatus.REJECTED;

    public static IQueryable<Case> RunningProjects(AppDatabase db, IBusinessContext ctx, IQueryable<Case> set)
    {
        var resolved = CaseStatus.RESOLVED; var cancelled = CaseStatus.CANCELED; var rejected = CaseStatus.REJECTED;
        return Projects(db, ctx, set).Where(x => x.Status != resolved && x.Status != cancelled && x.Status != rejected)
            .OrderBy(x => x.PromisedDate ?? x.EstimatedFinish ?? DateTime.MaxValue).ThenBy(x => x.Name);
    }

    public static Milestone NextMilestone(AppDatabase db, IBusinessContext ctx, Case project) =>
        Milestones(db, ctx, project).Where(m => m.ReachedAt == null && m.CancelledAt == null).FirstOrDefault();

    public static string NextMilestoneText(AppDatabase db, IBusinessContext ctx, Case project)
    {
        var m = NextMilestone(db, ctx, project);
        if (m == null) return "";
        return (m.Name ?? "") + (m.DueDate.HasValue ? " · " + Lang.Date(m.DueDate.Value) : "");
    }

    public static IQueryable<WorkItem> Tasks(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set)
    {
        var w = Of(db, ctx);
        if (w == null) return set.Where(x => false);
        var visible = CompanyProjects(w, db.CaseSet).Where(x => x.CustomerVisible).Select(x => x.Id).ToList();
        var all = CompanyProjects(w, db.CaseSet).Select(x => x.Id).ToList();
        var work = WorkItemKind.WORK; var me = w.ContactId;
        return set.Where(x => x.Kind == work && x.Case != null
            && ((x.CustomerVisible && visible.Contains(x.Case.Id)) || (x.CustomerContact != null && x.CustomerContact.Id == me && all.Contains(x.Case.Id))));
    }

    public static IQueryable<WorkItem> ProjectTasks(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set, Case project)
    {
        if (project == null) return set.Where(x => false);
        var pid = project.Id;
        return Tasks(db, ctx, set).Where(x => x.Case.Id == pid).OrderBy(x => x.Order).ThenBy(x => x.DueDate);
    }

    public static IQueryable<WorkItem> ForMe(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set)
    {
        var w = Of(db, ctx);
        if (w == null) return set.Where(x => false);
        var me = w.ContactId;
        return WorkItems.OpenWork(Tasks(db, ctx, set)).Where(x => x.CustomerContact != null && x.CustomerContact.Id == me).OrderBy(x => x.DueDate);
    }

    public static IQueryable<WorkItem> OpenTasks(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set) =>
        WorkItems.OpenWork(Tasks(db, ctx, set)).OrderBy(x => x.DueDate);

    public static IQueryable<WorkItem> AllTasks(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set)
    {
        var a = WorkItemState.OPEN; var b = WorkItemState.IN_PROGRESS; var c = WorkItemState.WAITING;
        return Tasks(db, ctx, set).OrderBy(x => x.State == a || x.State == b || x.State == c ? 0 : 1)
            .ThenBy(x => x.DueDate == null ? 1 : 0).ThenBy(x => x.DueDate);
    }

    public static bool IsForMe(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w?.CustomerContact == null) return false;
        var me = Of(db, ctx);
        return me != null && w.CustomerContact.Id == me.ContactId;
    }

    public static IQueryable<Employee> Solvers(AppDatabase db, IBusinessContext ctx, IQueryable<Employee> set)
    {
        var w = Of(db, ctx);
        if (w == null) return set.Where(x => false);
        var me = w.ContactId;
        var ids = Tasks(db, ctx, db.WorkItemSet).Where(x => x.Assignee != null && (x.CustomerContact == null || x.CustomerContact.Id != me))
            .Select(x => x.Assignee.Id).Distinct().ToList();
        return set.Where(e => ids.Contains(e.Id));
    }

    public static string TaskName(WorkItem w) => w == null ? "" : (string.IsNullOrWhiteSpace(w.Name) ? w.Title ?? "" : w.Name);

    public static string TaskOwner(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w == null) return "";
        if (IsForMe(db, ctx, w)) return w.CustomerContact?.Name ?? "";
        return w.Assignee?.Name ?? "";
    }

    public static IQueryable<Meeting> Meetings(AppDatabase db, IBusinessContext ctx, IQueryable<Meeting> set)
    {
        var w = Of(db, ctx);
        if (w == null) return set.Where(x => false);
        var ids = ProjectIds(db, ctx);
        var t = w.Tenant;
        var q = set.Where(x => x.Tenant == t);
        return q.Where(x => x.Projects.Any(c => ids.Contains(c.Id)) && x.Projects.All(c => ids.Contains(c.Id))).OrderByDescending(x => x.Date);
    }

    public static IQueryable<Meeting> ProjectMeetings(AppDatabase db, IBusinessContext ctx, IQueryable<Meeting> set, Case project)
    {
        if (project == null) return set.Where(x => false);
        var pid = project.Id;
        return Meetings(db, ctx, set).Where(x => x.Projects.Any(c => c.Id == pid));
    }

    public static IQueryable<CaseDocument> AllMinutes(AppDatabase db, IBusinessContext ctx, IQueryable<CaseDocument> set)
    {
        if (Of(db, ctx) == null) return set.Where(x => false);
        var ids = Meetings(db, ctx, db.MeetingSet).Select(x => x.Id).ToList();
        var kind = MeetingMinutes.Kind; var final = CaseDocumentState.FINAL; var sent = CaseDocumentState.SENT;
        return set.Where(d => d.Meeting != null && ids.Contains(d.Meeting.Id) && d.Kind == kind && (d.State == final || d.State == sent || d.Final));
    }

    public static IQueryable<CaseDocument> Minutes(AppDatabase db, IBusinessContext ctx, Meeting meeting)
    {
        if (!CanView(db, ctx, meeting)) return db.CaseDocumentSet.Where(x => false);
        var mid = meeting.Id;
        return AllMinutes(db, ctx, db.CaseDocumentSet).Where(d => d.Meeting.Id == mid);
    }

    public static IQueryable<Request> Requests(AppDatabase db, IBusinessContext ctx, IQueryable<Request> set)
    {
        var w = Of(db, ctx);
        if (w == null) return set.Where(x => false);
        var t = w.Tenant; var cid = w.CompanyId;
        var q = set.Where(x => x.Tenant == t);
        return q.Where(x => x.CustomerVisible && ((x.Company != null && x.Company.Id == cid) || (x.Company == null && x.Contact != null && x.Contact.Company != null && x.Contact.Company.Id == cid)));
    }

    public static IQueryable<Request> MyRequests(AppDatabase db, IBusinessContext ctx, IQueryable<Request> set) =>
        Requests(db, ctx, set).OrderBy(x => x.State == RequestState.NEW || x.State == RequestState.ACCEPTED ? 0 : 1)
            .ThenBy(x => x.CustomerRank == null ? 1 : 0).ThenBy(x => x.CustomerRank).ThenByDescending(x => x.ReceivedAt);

    public static IQueryable<Request> OpenRequests(AppDatabase db, IBusinessContext ctx, IQueryable<Request> set)
    {
        var n = RequestState.NEW; var a = RequestState.ACCEPTED;
        return MyRequests(db, ctx, set).Where(x => x.State == n || x.State == a);
    }

    public static string RequestStateText(Request r)
    {
        if (r == null) return "";
        var s = r.State?.Name ?? "";
        if (r.State == RequestState.REJECTED && !string.IsNullOrWhiteSpace(r.Reason)) return s + ": " + r.Reason;
        return s;
    }

    public static Case RequestProject(AppDatabase db, IBusinessContext ctx, Request r)
    {
        var p = r?.Project ?? r?.Task?.Case;
        return p != null && CanView(db, ctx, p) ? p : null;
    }

    public static Case SeenProject(AppDatabase db, IBusinessContext ctx, Case p) =>
        p != null && CanView(db, ctx, p) ? p : null!;

    public static bool CanOrder(AppDatabase db, IBusinessContext ctx, Request r)
    {
        if (r == null || (r.State != RequestState.NEW && r.State != RequestState.ACCEPTED)) return false;
        var id = r.Id;
        return Requests(db, ctx, db.RequestSet).Any(x => x.Id == id);
    }

    public static string Move(AppDatabase db, IBusinessContext ctx, Request r, bool up)
    {
        if (!CanOrder(db, ctx, r)) throw new BusinessException("You cannot order this request.");
        var n = RequestState.NEW; var a = RequestState.ACCEPTED;
        var list = Requests(db, ctx, db.RequestSet).Where(x => x.State == n || x.State == a).ToList()
            .OrderBy(x => x.CustomerRank ?? long.MaxValue).ThenByDescending(x => x.ReceivedAt).ToList();
        var i = list.FindIndex(x => x.Id == r.Id);
        var j = up ? i - 1 : i + 1;
        if (i < 0 || j < 0 || j >= list.Count) return "The request is in its place.";
        (list[i], list[j]) = (list[j], list[i]);
        for (var k = 0; k < list.Count; k++) list[k].CustomerRank = k + 1;
        db.SaveChanges();
        return "The order is changed.";
    }

    public static string SetPriority(AppDatabase db, IBusinessContext ctx, Request r, Priority priority)
    {
        if (!CanOrder(db, ctx, r)) throw new BusinessException("You cannot change this request.");
        if (priority == null) throw new BusinessException("Choose the priority.");
        r.CustomerPriority = priority;
        db.SaveChanges();
        return "The priority is changed.";
    }

    public static IQueryable<Product> Applications(AppDatabase db, IBusinessContext ctx, IQueryable<Product> set)
    {
        var w = Of(db, ctx);
        if (w == null) return set.Where(x => false);
        var cid = w.CompanyId; var closed = AppStatus.CLOSED;
        return set.Where(x => x.Company != null && x.Company.Id == cid && x.AppStatus != closed).OrderBy(x => x.Name);
    }

    public static string CreateRequest(AppDatabase db, IBusinessContext ctx, string subject, string text, Product application, Priority priority)
    {
        var w = Of(db, ctx) ?? throw new BusinessException("Only a customer's user creates a request here.");
        if (string.IsNullOrWhiteSpace(subject)) throw new BusinessException("Write what you need.");
        if (application != null && !Applications(db, ctx, db.ProductSet).Any(x => x.Id == application.Id))
            throw new BusinessException("The application is not yours.");
        var email = (w.Contact.Email ?? "").Trim();
        var r = global::AppNow.Platform.Packages.Makej.ai.Requests.Create(db, w.Tenant, w.Company, application, w.Contact, email, w.Contact.Name ?? "",
            subject.Trim(), text ?? "", CustomerComms.SourceProduct, DateTime.Now, notify: false);
        r.CustomerVisible = true;
        r.CustomerPriority = priority ?? Priority.MID;
        var n = RequestState.NEW; var a = RequestState.ACCEPTED;
        var last = Requests(db, ctx, db.RequestSet).Where(x => (x.State == n || x.State == a) && x.CustomerRank != null).Select(x => x.CustomerRank).ToList().Max() ?? 0;
        r.CustomerRank = last + 1;
        db.SaveChanges();
        App.Log.Info($"[Customer] {w.Contact.Name} ({w.Company.Name}) created the request {r.Number}.");
        return $"The request {r.Number} is created. We will let you know.";
    }

    public static IQueryable<ProductApproval> Approvals(AppDatabase db, IBusinessContext ctx, IQueryable<ProductApproval> set)
    {
        var w = Of(db, ctx);
        if (w == null) return set.Where(x => false);
        var me = w.ContactId; var sent = ProductApprovalState.SENT;
        return set.Where(x => x.Contact != null && x.Contact.Id == me && x.State == sent).OrderByDescending(x => x.SentAt);
    }

    public static IQueryable<Attachment> Files(AppDatabase db, IBusinessContext ctx, IQueryable<Attachment> set)
    {
        var w = Of(db, ctx);
        if (w == null) return set.Where(x => false);
        var projects = ProjectIds(db, ctx);
        var tasks = Tasks(db, ctx, db.WorkItemSet).Select(x => x.Id).ToList();
        var meetings = Meetings(db, ctx, db.MeetingSet).Select(x => x.Id).ToList();
        var note = MessageType.INTERNAL; var supplier = MessageType.SUPPLIER;
        return set.Where(a => a.Communication == null && (
            (a.WorkItem != null && tasks.Contains(a.WorkItem.Id))
            || (a.WorkItem == null && a.Meeting != null && meetings.Contains(a.Meeting.Id))
            || (a.WorkItem == null && a.Meeting == null && a.Milestone != null && a.Milestone.Case != null && projects.Contains(a.Milestone.Case.Id))
            || (a.WorkItem == null && a.Meeting == null && a.Milestone == null && a.Case != null && projects.Contains(a.Case.Id)
                && (a.ProjectMessage == null || (a.ProjectMessage.Type != note && a.ProjectMessage.Type != supplier)))));
    }

    public static IQueryable<Attachment> AllFiles(AppDatabase db, IBusinessContext ctx, IQueryable<Attachment> set) =>
        Files(db, ctx, set).OrderByDescending(x => x.CreatedDate);

    public static IQueryable<Attachment> ProjectFiles(AppDatabase db, IBusinessContext ctx, IQueryable<Attachment> set, Case project)
    {
        if (project == null) return set.Where(x => false);
        var pid = project.Id;
        return Files(db, ctx, set).Where(a => (a.Case != null && a.Case.Id == pid) || (a.WorkItem != null && a.WorkItem.Case != null && a.WorkItem.Case.Id == pid)
            || (a.Milestone != null && a.Milestone.Case.Id == pid) || (a.Meeting != null && a.Meeting.Projects.Any(c => c.Id == pid))).OrderByDescending(x => x.CreatedDate);
    }

    public static IQueryable<Attachment> TaskFiles(AppDatabase db, IBusinessContext ctx, IQueryable<Attachment> set, WorkItem task)
    {
        if (task == null) return set.Where(x => false);
        var tid = task.Id;
        return Files(db, ctx, set).Where(a => a.WorkItem != null && a.WorkItem.Id == tid).OrderByDescending(x => x.CreatedDate);
    }

    public static IQueryable<Attachment> MeetingFiles(AppDatabase db, IBusinessContext ctx, IQueryable<Attachment> set, Meeting meeting)
    {
        if (meeting == null) return set.Where(x => false);
        var mid = meeting.Id;
        return Files(db, ctx, set).Where(a => a.Meeting != null && a.Meeting.Id == mid).OrderByDescending(x => x.CreatedDate);
    }

    public static string FileTarget(Attachment a) => Attachments.CompanyTargetText(a);

    public static string AddFile(AppDatabase db, IBusinessContext ctx, Case project, WorkItem task, Meeting meeting, IDocument file, string note)
    {
        var w = Of(db, ctx) ?? throw new BusinessException("Only a customer's user adds a file here.");
        var parents = (project != null ? 1 : 0) + (task != null ? 1 : 0) + (meeting != null ? 1 : 0);
        if (parents != 1) throw new BusinessException("Add the file to one project, task or meeting.");
        if (!CanAddTo(db, ctx, project, task, meeting)) throw new BusinessException("You cannot add a file here.");
        var f = CustomerComms.FileOf(file) ?? throw new BusinessException("Choose the file.");
        if (f.Content.Length > 25 * 1024 * 1024) throw new BusinessException("The file is larger than 25 MB.");
        var a = db.AttachmentSet.Add(new Attachment
        {
            Name = f.Name, Case = project ?? task?.Case ?? MeetingCases.First(meeting), WorkItem = task, Meeting = meeting,
            SentBy = w.Contact.Name ?? w.Contact.Email ?? "", Note = (note ?? "").Trim(), ExternalId = "",
        });
        db.SaveChanges();
        a.File.AddRevision(f.Name, f.Content);
        db.SaveChanges();
        App.Log.Info($"[Customer] {w.Contact.Name} ({w.Company.Name}) added the file {f.Name}.");
        return "The file is added.";
    }

    public static bool CanAddTo(AppDatabase db, IBusinessContext ctx, Case project, WorkItem task, Meeting meeting) =>
        project != null ? CanView(db, ctx, project) : task != null ? CanView(db, ctx, task) : meeting != null && CanView(db, ctx, meeting);

    public static IQueryable<CaseMessage> Messages(AppDatabase db, IBusinessContext ctx, IQueryable<CaseMessage> set, Case project, WorkItem task)
    {
        if (project == null || !CanView(db, ctx, project) || (task != null && !CanView(db, ctx, task))) return set.Where(x => false);
        var q = global::AppNow.Platform.Packages.Makej.ai.Requests.MessagesOf(AllMessages(db, ctx, set), project);
        if (task != null) q = global::AppNow.Platform.Packages.Makej.ai.Requests.MessagesOf(q, task);
        return q.OrderBy(m => m.CreatedAt);
    }

    public static IQueryable<CaseMessage> AllMessages(AppDatabase db, IBusinessContext ctx, IQueryable<CaseMessage> set)
    {
        if (Of(db, ctx) == null) return set.Where(x => false);
        var projects = ProjectIds(db, ctx);
        var tasks = Tasks(db, ctx, db.WorkItemSet).Select(x => x.Id).ToList();
        var requests = Requests(db, ctx, db.RequestSet).Select(x => x.Id).ToList();
        var note = MessageType.INTERNAL; var supplier = MessageType.SUPPLIER; var fresh = RequestState.NEW;
        return set.Where(m => m.Type != note && m.Type != supplier
            && ((m.Case != null && projects.Contains(m.Case.Id) && (m.WorkItem == null || tasks.Contains(m.WorkItem.Id)) && (m.Request == null || requests.Contains(m.Request.Id)))
                || (m.Case == null && m.Request != null && requests.Contains(m.Request.Id) && m.Request.State != fresh && m.Request.Case != null && projects.Contains(m.Request.Case.Id)
                    && (m.Request.Task == null || tasks.Contains(m.Request.Task.Id)))));
    }

    public static IQueryable<CaseMessage> FromTeam(AppDatabase db, IBusinessContext ctx, IQueryable<CaseMessage> set, int days)
    {
        var since = DateTime.Now.AddDays(-days);
        return AllMessages(db, ctx, set).Where(m => m.SentByCustomerContact == null && m.Type != MessageType.CUSTOMER && m.CreatedAt >= since)
            .OrderByDescending(m => m.CreatedAt);
    }

    public static string MessageFrom(CaseMessage m) =>
        m == null ? "" : m.SentByEmployee?.Name ?? m.SentByCustomerContact?.Name ?? (string.IsNullOrWhiteSpace(m.SentBy) ? "Makej" : m.SentBy);

    public static string Write(AppDatabase db, IBusinessContext ctx, Case project, WorkItem task, string text)
    {
        var w = Of(db, ctx) ?? throw new BusinessException("Only a customer's user writes here.");
        if (task != null) project ??= task.Case;
        if (project == null || !CanView(db, ctx, project) || (task != null && (!CanView(db, ctx, task) || task.Case?.Id != project.Id)))
            throw new BusinessException("You cannot write here.");
        if (string.IsNullOrWhiteSpace(text)) throw new BusinessException("Write the message.");
        var msg = db.CaseMessageSet.Add(new CaseMessage
        {
            Case = project,
            WorkItem = task,
            Subject = task == null ? CustomerComms.Subject(project) : CustomerComms.Subject(project) + " · " + TaskName(task),
            Body = PublicPortal.Html(text.Trim()),
            SentBy = w.Contact.Name ?? w.Contact.Email ?? "",
            SentByCustomerContact = w.Contact,
            Type = MessageType.CUSTOMER,
            CreatedAt = DateTime.Now,
            ExternalId = "",
            MailedTo = "",
        });
        CustomerComms.OnCustomerMessage(db, project, msg);
        db.SaveChanges();
        App.Log.Info($"[Customer] {w.Contact.Name} ({w.Company.Name}) wrote on {project.Number}.");
        return "Thank you - the message is with the team.";
    }

    public static T Staff<T>(AppDatabase db, IBusinessContext ctx, T record) where T : class =>
        Access.IsCustomer(db, ctx) ? null : record;

    public static IQueryable<R> StaffRows<M, R>(M model, Func<IQueryable<R>> rows) where M : class =>
        model == null ? Enumerable.Empty<R>().AsQueryable() : rows();

    public static Case Mine(AppDatabase db, IBusinessContext ctx, Case project) => CanView(db, ctx, project) ? project : null;

    public static WorkItem Mine(AppDatabase db, IBusinessContext ctx, WorkItem task) => CanView(db, ctx, task) ? task : null;

    public static Meeting Mine(AppDatabase db, IBusinessContext ctx, Meeting meeting) => CanView(db, ctx, meeting) ? meeting : null;

    static readonly string[] InternalDocumentKinds = { LeadBriefs.Kind, MeetingScript.Kind, StatusReports.SummaryKind, AssistantMemory.LivingDocKind };

    public static IQueryable<CaseDocument> ProjectDocuments(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (!CanView(db, ctx, project)) return db.CaseDocumentSet.Where(x => false);
        var pid = project.Id;
        var minutes = ProjectMeetings(db, ctx, db.MeetingSet, project).Select(x => x.Id).ToList();
        var final = CaseDocumentState.FINAL; var sent = CaseDocumentState.SENT; var kind = MeetingMinutes.Kind;
        var internalKinds = InternalDocumentKinds.ToList();
        return db.CaseDocumentSet.Where(d => (d.State == final || d.State == sent || d.Final) && (
                (d.Meeting == null && d.Case != null && d.Case.Id == pid && !internalKinds.Contains(d.Kind))
                || (d.Meeting != null && d.Kind == kind && minutes.Contains(d.Meeting.Id))))
            .OrderByDescending(d => d.CreatedDate);
    }

    public static bool CanView(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null) return false;
        var id = project.Id;
        return Projects(db, ctx, db.CaseSet).Any(x => x.Id == id);
    }

    public static bool CanView(AppDatabase db, IBusinessContext ctx, WorkItem task)
    {
        if (task == null) return false;
        var id = task.Id;
        return Tasks(db, ctx, db.WorkItemSet).Any(x => x.Id == id);
    }

    public static bool CanView(AppDatabase db, IBusinessContext ctx, Meeting meeting)
    {
        if (meeting == null) return false;
        var id = meeting.Id;
        return Meetings(db, ctx, db.MeetingSet).Any(x => x.Id == id);
    }

    public static string MeetingWhen(AppDatabase db, IBusinessContext ctx, Meeting meeting) =>
        CanView(db, ctx, meeting) ? Lang.Stamp(meeting.Date) : "";

    public static string MeetingProjectNames(AppDatabase db, IBusinessContext ctx, Meeting meeting)
    {
        if (!CanView(db, ctx, meeting)) return "";
        var names = (meeting.Projects ?? new List<Case>()).Where(p => p != null && CanView(db, ctx, p)).Select(p => p.Name).OrderBy(n => n).ToList();
        return names.Count == 0 ? "–" : string.Join(", ", names);
    }

    public static string MeetingParticipantNames(AppDatabase db, IBusinessContext ctx, Meeting meeting)
    {
        if (!CanView(db, ctx, meeting)) return "";
        var ours = (meeting.Participants ?? new List<Employee>()).Where(e => e != null).Select(e => e.Name).OrderBy(n => n);
        var theirs = (meeting.ContactParticipants ?? new List<Contact>()).Where(c => c != null).Select(c => c.Name).OrderBy(n => n);
        var names = ours.Concat(theirs).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
        return names.Count == 0 ? "–" : string.Join(", ", names);
    }

    public static string MeetingSummary(AppDatabase db, IBusinessContext ctx, Meeting meeting, int index) =>
        CanView(db, ctx, meeting) ? MeetingSummaryText.At(meeting, index) : "";

    public static bool CanView(AppDatabase db, IBusinessContext ctx, Request request)
    {
        if (request == null) return false;
        var id = request.Id;
        return Requests(db, ctx, db.RequestSet).Any(x => x.Id == id);
    }

    public static TenantMembership MembershipOf(AppDatabase db, Contact contact)
    {
        if (contact == null) return null;
        var id = contact.Id; var customer = TenantRole.CUSTOMER;
        return db.TenantMembershipSet.Where(m => m.Contact != null && m.Contact.Id == id && m.Role == customer).OrderByDescending(m => m.Active).FirstOrDefault();
    }

    public static string AccessLine(AppDatabase db, Contact contact)
    {
        var m = MembershipOf(db, contact);
        if (m == null) return "No access to the application.";
        return (m.Active ? "Access to the application: active" : "Access to the application: off")
            + (m.User == null ? "" : $" ({m.User.Email})");
    }

    public static bool CanInvite(AppDatabase db, IBusinessContext ctx, Contact contact)
    {
        if (contact?.Company == null || ctx?.User == null || TenantContext.IsTechnical(ctx)) return false;
        if (!ProjectSettings.Shown(db, ctx) || !Access.Can(ctx, db, Permission.MembersManage) || !ctx.User.HasClaim(App.Security.Claims.Admin)) return false;
        if (!Scope.CanViewContact(db, ctx, contact) || contact.Company.ServiceProvider) return false;
        if (string.IsNullOrWhiteSpace(contact.Email)) return false;
        var m = MembershipOf(db, contact);
        return m == null || !m.Active;
    }

    public static bool CanRevoke(AppDatabase db, IBusinessContext ctx, Contact contact)
    {
        if (contact?.Company == null || ctx?.User == null || TenantContext.IsTechnical(ctx)) return false;
        if (!ProjectSettings.Shown(db, ctx) || !Access.Can(ctx, db, Permission.MembersManage)) return false;
        if (!Scope.CanViewContact(db, ctx, contact)) return false;
        var m = MembershipOf(db, contact);
        return m != null && m.Active && Scope.CanManage(db, ctx, m.Tenant);
    }

    public static string Invite(AppDatabase db, IBusinessContext ctx, Contact contact)
    {
        if (!CanInvite(db, ctx, contact)) throw new BusinessException("You cannot invite this contact.");
        var tenant = TenantContext.RequireCurrent(db, ctx);
        var email = contact.Email.Trim();
        var user = App.Security.Users.ToList().FirstOrDefault(u => string.Equals((u.Email ?? "").Trim(), email, StringComparison.OrdinalIgnoreCase)
            || string.Equals((u.Login ?? "").Trim(), email, StringComparison.OrdinalIgnoreCase));
        var how = "";
        if (user == null)
        {
            var admin = App.Security.UserAdministration;
            if (!admin.IsAvailable)
                throw new BusinessException($"This instance cannot create accounts (no user management, e.g. a development instance with test users). Create the account {email} in the administration first, then invite again.");
            CreatedUser created;
            try
            {
                created = admin.Create(ctx.User.Id, new NewManagedUser { Email = email, Name = contact.Name ?? "", Roles = new List<Guid>(), Claims = new List<Guid>() })
                    .GetAwaiter().GetResult();
            }
            catch (UserAdministrationException ex) { throw new BusinessException(ex.Message); }
            var id = created.User.Id;
            user = App.Security.Users.ToList().FirstOrDefault(u => u.Id == id)
                ?? throw new BusinessException("The account is created, but the application does not see it yet - invite again in a moment.");
            how = created.PasswordSetup?.Kind == PasswordSetupKind.Link
                ? $" The instance sends no e-mail: send {email} this link to set the password: {created.PasswordSetup.Link}"
                : $" {email} got the e-mail with the link to set the password.";
        }
        else
        {
            if (user.Type == BusinessUserType.TechnicalUser) throw new BusinessException("The e-mail is of a technical user.");
            var tid = tenant.Id; var u = user;
            var other = db.TenantMembershipSet.FirstOrDefault(m => m.Tenant.Id == tid && m.User == u);
            if (other != null && other.Role != TenantRole.CUSTOMER && other.Active)
                throw new BusinessException($"{email} is a member of the company already ({other.Role?.Name}).");
            how = $" The account {email} exists: it signs in as before.";
        }
        var row = TenantAdmin.Member(db, user, tenant, TenantRole.CUSTOMER, true);
        row.Contact = contact;
        row.Name = (contact.Name ?? "") + " (" + (contact.Company?.Name ?? "") + ")";

        db.SaveChanges();
        App.Log.Info($"[Customer] {ctx.User.Name} invited {contact.Name} <{email}> of {contact.Company?.Name} to {tenant.Code}.");
        return $"{contact.Name} has access to the application as a customer of {contact.Company?.Name}." + how;
    }

    public static string Revoke(AppDatabase db, IBusinessContext ctx, Contact contact, bool account)
    {
        if (!CanRevoke(db, ctx, contact)) throw new BusinessException("You cannot turn this access off.");
        var m = MembershipOf(db, contact);
        m.Active = false;
        db.SaveChanges();
        var text = $"The access of {contact.Name} is off.";
        if (account && m.User != null)
        {
            var u = m.User;
            if (db.TenantMembershipSet.Any(x => x.User == u && x.Active))
                text += " The account stays: it is a member of another company.";
            else if (!App.Security.UserAdministration.IsAvailable)
                text += " The account cannot be deactivated here (no user management on this instance).";
            else
            {
                try { App.Security.UserAdministration.Deactivate(ctx.User.Id, u.Id).GetAwaiter().GetResult(); text += " The account is deactivated."; }
                catch (UserAdministrationException ex) { text += " " + ex.Message; }
            }
        }
        App.Log.Info($"[Customer] {ctx.User.Name} turned off the access of {contact.Name}{(account ? " (and the account)" : "")}.");
        return text;
    }

    static List<(Contact Contact, string Email)> Recipients(AppDatabase db, WorkItem w, bool assignedOnly)
    {
        var list = new List<(Contact, string)>();
        var p = w?.Case;
        if (p == null) return list;
        var company = p.Company ?? p.Product?.Company;
        if (company == null) return list;
        var cid = company.Id; var customer = TenantRole.CUSTOMER;
        var tenant = Scope.TenantOf(db, p);
        var tid = tenant?.Id;
        var rows = db.TenantMembershipSet.Where(m => m.Active && m.Role == customer && m.Contact != null && m.Contact.Company != null && m.Contact.Company.Id == cid && m.Tenant.Id == tid).ToList();
        foreach (var m in rows)
        {
            var mine = w.CustomerContact != null && w.CustomerContact.Id == m.Contact.Id;
            var sees = mine || (w.CustomerVisible && p.CustomerVisible);
            if (!sees || (assignedOnly && !mine)) continue;
            var email = (m.Contact.Email ?? m.User?.Email ?? "").Trim();
            if (email != "" && !list.Any(x => string.Equals(x.Item2, email, StringComparison.OrdinalIgnoreCase))) list.Add((m.Contact, email));
        }
        return list;
    }

    public static void Notify(AppDatabase db, WorkItem w, bool assigned, bool byCustomer)
    {
        if (w == null || byCustomer || !WorkItems.IsWork(w) || w.Case == null || WorkItems.Importing || StateImport.Has(w)) return;
        if (assigned && w.CustomerContact == null) return;
        var recipients = Recipients(db, w, assignedOnly: assigned);
        if (recipients.Count == 0) return;
        var p = w.Case;
        var mailer = Util.SmtpMailer.OrWarn(Scope.TenantOf(db, p), "the customer's notice of a task");
        if (mailer == null) return;

        string E(string s) => WebUtility.HtmlEncode(s ?? "");
        var url = App.Urls.Pages.Work_item_detail.Generate(w);
        var subject = (assigned ? "A task for you: " : "Task changed: ") + TaskName(w);
        var html = $"<div style=\"font-family:sans-serif;font-size:14px\"><p>{E("Hello,")}</p>"
            + $"<p>{E(assigned ? "there is a new task for you in the project" : "a task changed in the project")} <b>{E(p.Name)}</b>:</p>"
            + $"<p><b>{E(TaskName(w))}</b><br>{E("State")}: {E(w.State?.Name)}"
            + (w.DueDate.HasValue ? $"<br>{E("Due")}: {E(Lang.Date(Lang.CsOf(p.Tenant), w.DueDate.Value))}" : "") + "</p>"
            + $"<p><a style=\"font-weight:bold\" href=\"{E(url)}\">{E("Open in the application")}</a></p></div>";
        foreach (var (contact, email) in recipients)
        {
            try { mailer.SendHtmlEmail(email, subject, AppTemplates.MasterTemplate.Render(html)); }
            catch (Exception ex) { App.Log.Warning($"[Customer] the notice of the task {w.Id} to {email} failed: {ex.Message}"); }
        }
        App.Log.Info($"[Customer] task {w.Code} {TaskName(w)}: {(assigned ? "assigned" : "changed")}, mailed {recipients.Count} customer user(s).");
    }

    public static IQueryable<Contact> TaskContacts(AppDatabase db, IBusinessContext ctx, WorkItem w, IQueryable<Contact> set)
    {
        var company = w?.Case?.Company ?? w?.Case?.Product?.Company;
        if (company == null) return set.Where(x => false);
        var cid = company.Id; var customer = TenantRole.CUSTOMER;
        var ids = db.TenantMembershipSet.Where(m => m.Active && m.Role == customer && m.Contact != null && m.Contact.Company != null && m.Contact.Company.Id == cid)
            .Select(m => m.Contact.Id).ToList();
        return Scope.Contacts(db, ctx, set).Where(c => ids.Contains(c.Id)).OrderBy(c => c.Name);
    }
}
