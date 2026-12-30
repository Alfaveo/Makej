namespace AppNow.Platform.Packages.Makej.ai;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public static class MyDayAlfa
{
    static Employee Me(AppDatabase db, IBusinessContext ctx) => TenantContext.EmployeeOf(db, ctx);

    public static string Subtitle(AppDatabase db, IBusinessContext ctx)
    {
        var culture = CultureInfo.GetCultureInfo("en-GB");
        var parts = new List<string> { DateTime.Today.ToString("dddd d MMM", culture) };
        var tenant = TenantContext.Current(db, ctx);
        if (tenant != null) parts.Add(tenant.Name);
        return string.Join(" · ", parts);
    }

    static string Hours(decimal h) => Math.Round(h, 1).ToString("0.0", CultureInfo.GetCultureInfo("en-GB")) + " h";

    public static Activity Running(AppDatabase db, IBusinessContext ctx) =>
        Scope.Activities(db, ctx, db.ActivitySet)
            .Where(a => a.ActivityStatus == ActivityStatus.START && a.Employee.Account == ctx.User)
            .OrderByDescending(a => a.DateStart).FirstOrDefault();

    public static bool IsRunning(AppDatabase db, IBusinessContext ctx) => Running(db, ctx) != null;

    public static bool IsRunningOn(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        var a = Running(db, ctx);
        return a != null && w != null && a.WorkItem != null && a.WorkItem.Id == w.Id;
    }

    public static bool IsRunningOn(AppDatabase db, IBusinessContext ctx, Case c)
    {
        var a = Running(db, ctx);
        return a != null && c != null && a.Case != null && a.Case.Id == c.Id;
    }

    public static string RunningText(AppDatabase db, IBusinessContext ctx)
    {
        var a = Running(db, ctx);
        if (a == null) return "";
        var span = DateTime.Now - a.DateStart;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        var parts = new List<string> { a.Case?.Name ?? "" };
        if (a.WorkItem != null) parts.Add(((a.WorkItem.Code ?? "") + " " + (a.WorkItem.Name ?? "")).Trim());
        parts.Add("running " + $"{(int)span.TotalHours}:{span.Minutes:00}");
        return string.Join(" · ", parts.Where(p => p != ""));
    }

    public static bool Unseen(IBusinessContext ctx, WorkItem w) =>
        w != null && w.Assignee != null && w.Assignee.Account == ctx.User && w.CreatedBy != ctx.User
        && (!w.SeenAt.HasValue || (w.AssignedAt.HasValue && w.SeenAt.Value < w.AssignedAt.Value));

    public static bool Late(WorkItem w) =>
        w != null && w.DueDate.HasValue && w.DueDate.Value.Date < DateTime.Today && SimpleStates.Of(w) != SimpleStates.Done && SimpleStates.Of(w) != SimpleStates.Cancelled;

    public static List<WorkItem> Tasks(AppDatabase db, IBusinessContext ctx)
    {
        var m = CustomerMessages(db, ctx);
        return WorkItems.Mine(db, ctx, db.WorkItemSet).ToList()
            .OrderByDescending(w => m.Tasks.ContainsKey(w.Id)).ThenByDescending(w => Unseen(ctx, w)).ThenByDescending(Late)
            .ThenBy(w => w.DueDate ?? DateTime.MaxValue).ThenBy(w => w.Code ?? "").ToList();
    }

    public static string Dot(IBusinessContext ctx, WorkItem w) => Unseen(ctx, w) ? "New" : "";

    public static CaseMessage TaskMessage(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w == null || !CustomerMessages(db, ctx).Tasks.TryGetValue(w.Id, out var id)) return null;
        return db.CaseMessageSet.FirstOrDefault(m => m.Id == id);
    }

    public static bool CanMarkSeen(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w != null && w.Assignee != null && w.Assignee.Account == ctx.User && (Unseen(ctx, w) || HasCustomerMessage(db, ctx, w));

    public static string TasksLine(AppDatabase db, IBusinessContext ctx)
    {
        var tasks = Tasks(db, ctx);
        var parts = new List<string>();
        var msgs = CustomerMessages(db, ctx);
        var mc = tasks.Count(w => msgs.Tasks.ContainsKey(w.Id));
        if (mc > 0) parts.Add(mc + (mc == 1 ? " message" : " messages"));
        var n = tasks.Count(w => Unseen(ctx, w));
        if (n > 0) parts.Add(n + " new");
        var late = tasks.Count(Late);
        if (late > 0) parts.Add(late + " " + "overdue");
        return string.Join(" · ", parts);
    }

    public static bool AnyUnseen(AppDatabase db, IBusinessContext ctx) => Tasks(db, ctx).Any(w => Unseen(ctx, w));

    public static string Due(WorkItem w)
    {
        if (w == null || !w.DueDate.HasValue) return "";
        var d = w.DueDate.Value.Date;
        if (d == DateTime.Today) return "today";
        if (d == DateTime.Today.AddDays(1)) return "tomorrow";
        return Lang.Day(d);
    }

    sealed class MessageData { public Dictionary<Guid, Guid> Tasks = new Dictionary<Guid, Guid>(); public Dictionary<Guid, Guid> Projects = new Dictionary<Guid, Guid>(); }
    sealed class MessageCached { public DateTime At; public object Key; public MessageData Value; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IBusinessContext, MessageCached> MessageCache = new System.Runtime.CompilerServices.ConditionalWeakTable<IBusinessContext, MessageCached>();

    static MessageData CustomerMessages(AppDatabase db, IBusinessContext ctx)
    {
        var tenant = TenantContext.Current(db, ctx);
        var key = (tenant?.Id, DateTime.Today);
        if (ctx != null && MessageCache.TryGetValue(ctx, out var hit) && Equals(hit.Key, key) && (DateTime.UtcNow - hit.At).TotalSeconds < 2) return hit.Value;

        var d = new MessageData();
        var tasks = WorkItems.Mine(db, ctx, db.WorkItemSet).ToList();
        var taskIds = tasks.Select(w => w.Id).ToList();
        var mine = Scope.ActiveProjects(db, ctx, db.CaseSet).Select(c => c.Id).ToList();
        var projectIds = Scope.Projects(db, ctx, db.CaseSet).Where(c => mine.Contains(c.Id)).Select(c => c.Id).ToList();
        var caseIds = projectIds.Concat(tasks.Where(w => w.Case != null).Select(w => w.Case.Id)).Distinct().ToList();

        if (taskIds.Count > 0 || caseIds.Count > 0)
        {
            var customer = MessageType.CUSTOMER;
            var support = MessageType.SUPPORT;
            var pending = RequestState.NEW;
            var since = DateTime.Today.AddDays(-90);

            var decisionId = CustomerComms.EstimateDecisionId;
            var decisionSubject = CustomerComms.EstimateDecisionLegacySubject;

            var near = db.CaseMessageSet.Where(m => m.CreatedAt >= since && m.Case != null
                && ((m.WorkItem != null && taskIds.Contains(m.WorkItem.Id)) || caseIds.Contains(m.Case.Id)));

            var rows = near.Where(m => m.Type == customer && m.ExternalId != decisionId
                    && !(m.Subject == decisionSubject && (m.ExternalId == null || m.ExternalId == "") && m.SentByCustomerContact == null)
                    && (m.WorkItem != null || m.Request == null || m.Request.State != pending))
                    .Select(m => new { m.Id, CaseId = m.Case.Id, TaskId = m.WorkItem == null ? (Guid?)null : m.WorkItem.Id, m.CreatedAt }).ToList()
                    .Select(r => (Customer: true, r.Id, r.CaseId, r.TaskId, r.CreatedAt))
                .Concat(near.Where(m => m.Type == support)
                    .Select(m => new { m.Id, CaseId = m.Case.Id, TaskId = m.WorkItem == null ? (Guid?)null : m.WorkItem.Id, m.CreatedAt }).ToList()
                    .Select(r => (Customer: false, r.Id, r.CaseId, r.TaskId, r.CreatedAt)))
                .ToList();

            var answerProject = rows.Where(r => !r.Customer && r.TaskId == null).GroupBy(r => r.CaseId).ToDictionary(g => g.Key, g => g.Max(r => r.CreatedAt));
            var answerTask = rows.Where(r => !r.Customer && r.TaskId != null).GroupBy(r => r.TaskId.Value).ToDictionary(g => g.Key, g => g.Max(r => r.CreatedAt));
            var answerAny = rows.Where(r => !r.Customer).GroupBy(r => r.CaseId).ToDictionary(g => g.Key, g => g.Max(r => r.CreatedAt));

            var handled = Handled(db, ctx);
            var lastOfTask = rows.Where(r => r.Customer && r.TaskId != null).GroupBy(r => r.TaskId.Value).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.CreatedAt).First());

            foreach (var w in tasks)
            {
                if (!lastOfTask.TryGetValue(w.Id, out var newest)) continue;
                var last = newest.CreatedAt;
                if (answerTask.TryGetValue(w.Id, out var a) && a >= last) continue;
                if (w.Case != null && answerProject.TryGetValue(w.Case.Id, out var p) && p >= last) continue;
                if (w.SeenAt.HasValue && w.SeenAt.Value >= last) continue;
                if (handled.Contains(newest.Id)) continue;
                d.Tasks[w.Id] = newest.Id;
            }

            var taskSet = new HashSet<Guid>(taskIds);
            var projectSet = new HashSet<Guid>(projectIds);
            foreach (var g in rows.Where(r => r.Customer && projectSet.Contains(r.CaseId) && (r.TaskId == null || !taskSet.Contains(r.TaskId.Value))).GroupBy(r => r.CaseId))
            {
                var newest = g.OrderByDescending(r => r.CreatedAt).First();
                if (answerAny.TryGetValue(g.Key, out var a) && a >= newest.CreatedAt) continue;
                if (handled.Contains(newest.Id)) continue;
                d.Projects[g.Key] = newest.Id;
            }
        }

        if (ctx != null) MessageCache.AddOrUpdate(ctx, new MessageCached { At = DateTime.UtcNow, Key = key, Value = d });
        return d;
    }

    public static IReadOnlyDictionary<Guid, Guid> TaskMessageIds(AppDatabase db, IBusinessContext ctx) => CustomerMessages(db, ctx).Tasks;

    public static IReadOnlyDictionary<Guid, Guid> ProjectMessageIds(AppDatabase db, IBusinessContext ctx) => CustomerMessages(db, ctx).Projects;

    public static bool HasCustomerMessage(AppDatabase db, IBusinessContext ctx, WorkItem w) => w != null && CustomerMessages(db, ctx).Tasks.ContainsKey(w.Id);

    public static bool HasCustomerMessage(AppDatabase db, IBusinessContext ctx, Case c) => c != null && CustomerMessages(db, ctx).Projects.ContainsKey(c.Id);

    public static CaseMessage ProjectMessage(AppDatabase db, IBusinessContext ctx, Case c)
    {
        if (c == null || !CustomerMessages(db, ctx).Projects.TryGetValue(c.Id, out var id)) return null;
        return db.CaseMessageSet.FirstOrDefault(m => m.Id == id);
    }

    const string HandledPrefix = "seen:msg:";

    static string HandledKey(CaseMessage m, Employee me) => HandledPrefix + m.Id.ToString("N") + ":" + me.Id.ToString("N");

    static HashSet<Guid> Handled(AppDatabase db, IBusinessContext ctx)
    {
        var set = new HashSet<Guid>();
        var me = Me(db, ctx);
        if (me == null) return set;
        var suffix = ":" + me.Id.ToString("N");
        foreach (var k in ApprovalResults.Taken(db, ctx))
            if (k.StartsWith(HandledPrefix) && k.EndsWith(suffix) && k.Length > HandledPrefix.Length + 32
                && Guid.TryParseExact(k.Substring(HandledPrefix.Length, 32), "N", out var id)) set.Add(id);
        return set;
    }

    public static bool CanMarkHandled(AppDatabase db, IBusinessContext ctx, CaseMessage m)
    {
        if (m == null || ctx?.User == null || Access.IsCustomer(db, ctx) || Me(db, ctx) == null) return false;
        var d = CustomerMessages(db, ctx);
        return d.Tasks.Values.Contains(m.Id) || d.Projects.Values.Contains(m.Id);
    }

    public static string MarkHandled(AppDatabase db, IBusinessContext ctx, CaseMessage m)
    {
        if (!CanMarkHandled(db, ctx, m)) throw new BusinessException("This message does not wait for you.");
        var me = Me(db, ctx);
        var c = m.Case;
        var item = WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = HandledKey(m, me), Kind = WorkItemKind.CUSTOMER_MESSAGE, Project = c, Assignee = me, Source = WorkItemInbox.SourceHuman,
            Title = "Message handled: " + WorkItemInbox.ProjectLabel(c),
            Body = "Handled on My day without an answer.",
        });
        if (item != null) ApprovalResults.Close(item, ctx);
        db.SaveChanges();
        if (ctx != null) MessageCache.Remove(ctx);
        MorningOverview.Forget(ctx);
        return "Handled.";
    }

    public static void MarkSeen(WorkItem w)
    {
        if (w != null) w.SeenAt = DateTime.Now;
    }

    public static int MarkAllSeen(AppDatabase db, IBusinessContext ctx)
    {
        var n = 0;
        foreach (var w in Tasks(db, ctx).Where(w => Unseen(ctx, w))) { w.SeenAt = DateTime.Now; n++; }
        return n;
    }

    public static IQueryable<Activity> Today(AppDatabase db, IBusinessContext ctx)
    {
        var today = DateTime.Today;
        var tomorrow = today.AddDays(1);
        return Scope.Activities(db, ctx, db.ActivitySet)
            .Where(a => a.Employee.Account == ctx.User && ((a.DateStart >= today && a.DateStart < tomorrow) || a.ActivityStatus == ActivityStatus.START));
    }

    public static decimal TodayHours(AppDatabase db, IBusinessContext ctx) =>
        Today(db, ctx).ToList().Sum(a => a.ActivityStatus == ActivityStatus.START ? MyDayTeam.RunningPart(a, DateTime.Today, DateTime.Now) : a.Hours);

    public static string TodayLine(AppDatabase db, IBusinessContext ctx) => "total " + Hours(TodayHours(db, ctx));

    public static string Span(Activity a)
    {
        if (a == null) return "";
        var from = a.DateStart.ToString("H:mm");
        return a.ActivityStatus == ActivityStatus.START ? from + " – " + "now" : from + " – " + a.DateStop.ToString("H:mm");
    }

    public static string Description(Activity a) => a == null || a.Name == "NA" ? "" : a.Name;

    public static List<Case> LogProjects(AppDatabase db, IBusinessContext ctx, Activity a)
    {
        var list = Scope.ActiveProjects(db, ctx, db.CaseSet).OrderBy(c => c.Name).ToList();
        if (a?.Case != null && !list.Contains(a.Case)) list.Insert(0, a.Case);
        return list;
    }

    public static List<WorkItem> LogTasks(AppDatabase db, IBusinessContext ctx, Activity a)
    {
        if (a?.Case == null) return new List<WorkItem>();
        var id = a.Case.Id;
        var list = WorkItems.Visible(db, ctx, db.WorkItemSet).Where(w => w.Case.Id == id).ToList()
            .Where(w => WorkItems.IsOpen(w) || w == a.WorkItem).OrderBy(w => w.Code ?? "").ToList();
        return list;
    }

    public static List<Case> AddProjects(AppDatabase db, IBusinessContext ctx) =>
        Scope.ActiveProjects(db, ctx, db.CaseSet).ToList().Where(c => DbHelper.CanAddActivity(db, ctx, c)).OrderBy(c => c.Name).ToList();

    public static List<WorkItem> AddTasks(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null) return new List<WorkItem>();
        var id = project.Id;
        return WorkItems.Visible(db, ctx, db.WorkItemSet).Where(w => w.Case.Id == id).ToList()
            .Where(w => WorkItems.IsOpen(w) && WorkItems.IsWork(w)).OrderBy(w => w.Code ?? "").ToList();
    }

    public static DateTime AddFrom(AppDatabase db, IBusinessContext ctx)
    {
        var last = Today(db, ctx).Where(a => a.ActivityStatus != ActivityStatus.START).OrderByDescending(a => a.DateStop).FirstOrDefault();
        var now = DateTime.Now;
        var from = last != null && last.DateStop < now ? last.DateStop : now.AddHours(-1);
        return new DateTime(from.Year, from.Month, from.Day, from.Hour, from.Minute / 5 * 5, 0);
    }

    public static DateTime AddTo() { var n = DateTime.Now; return new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute / 5 * 5, 0); }

    public static bool HasDocument(AppDatabase db, Case c) => AssistantMemory.HasLivingDocument(db, c);

    public static WorkItem LogTask(Activity a) =>
        a?.WorkItem != null && a.Case != null && a.WorkItem.Case != null && a.WorkItem.Case.Id == a.Case.Id ? a.WorkItem : null;

    public static IQueryable<Case> Projects(AppDatabase db, IBusinessContext ctx)
    {
        var m = CustomerMessages(db, ctx);
        return Scope.ActiveProjects(db, ctx, db.CaseSet).ToList()
            .OrderByDescending(c => m.Projects.ContainsKey(c.Id)).ThenByDescending(c => MonthHours(db, ctx, c)).ThenBy(c => c.Name).ToList().AsQueryable();
    }

    public static decimal MonthHours(AppDatabase db, IBusinessContext ctx, Case c)
    {
        if (c == null) return 0m;
        var from = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var id = c.Id;
        return db.ActivitySet.Where(a => a.Case.Id == id && a.Employee.Account == ctx.User && a.DateStart >= from).ToList().Sum(a => a.Hours);
    }

    public static string MonthText(AppDatabase db, IBusinessContext ctx, Case c)
    {
        var h = MonthHours(db, ctx, c);
        return h > 0 ? Hours(h) : "";
    }

    public static IQueryable<Invoice> InvoicesToSend(AppDatabase db, IBusinessContext ctx)
    {

        var fresh = InvoiceStatus.NEW;
        var me = TenantContext.EmployeeOf(db, ctx);
        var user = ctx.User;
        var hidden = new HashSet<string>(db.WorkItemSet.Where(w => w.Key.StartsWith("seen:inv:") && w.Assignee != null && w.Assignee.Account == user)
            .Select(w => w.Key).ToList());
        return Scope.Invoices(db, ctx, db.InvoiceSet)
            .Where(i => i.EmployeeGet != null && i.EmployeeGet.Account == ctx.User && i.InvoiceStatus == fresh && i.TotalAmountWithVAT > 0)
            .OrderBy(i => i.DateOfIssue).ToList()

            .Where(i => !hidden.Contains(HiddenKey(i, me))).AsQueryable();
    }

    static string HiddenKey(Invoice i, Employee me) => "seen:inv:" + i.Id.ToString("N") + ":" + (me?.Id.ToString("N") ?? "");

    public static bool CanHideInvoice(AppDatabase db, IBusinessContext ctx, Invoice i) =>
        i != null && ctx?.User != null && !Access.IsCustomer(db, ctx) && i.EmployeeGet != null && i.EmployeeGet.Account == ctx.User
        && TenantContext.EmployeeOf(db, ctx) != null && Scope.CanView(db, ctx, i);

    public static string HideInvoice(AppDatabase db, IBusinessContext ctx, Invoice i)
    {
        if (!CanHideInvoice(db, ctx, i)) throw new BusinessException("This invoice is not yours to hide.");
        var me = TenantContext.EmployeeOf(db, ctx);
        var item = WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = HiddenKey(i, me), Kind = WorkItemKind.ACTION_INVOICE, Assignee = me, Source = WorkItemInbox.SourceHuman,
            Tenant = Scope.TenantOf(db, i),
            Title = "Invoice " + i.Name + ": hidden from My day",
            Body = "Hidden on My day.",
        });
        if (item != null) ApprovalResults.Close(item, ctx);
        db.SaveChanges();
        MorningOverview.Forget(ctx);
        return "Hidden.";
    }

    public static bool AnyInvoiceToSend(AppDatabase db, IBusinessContext ctx) => InvoicesToSend(db, ctx).Any();

    public static string InvoiceLine(Invoice i)
    {
        if (i == null) return "";
        var culture = CultureInfo.GetCultureInfo("en-GB");
        var month = i.DateOfSupply.ToString("MMMM", culture);
        var amount = i.TotalAmountWithVAT.ToString("N0", culture) + " " + (i.Currency == null ? "" : i.Currency.Code);
        return $"Invoice {i.Name} for {month} ({amount.Trim()}) waits to be sent to FaktApp";
    }

}
