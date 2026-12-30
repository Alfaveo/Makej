namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

public static partial class MyDayHtml
{
    static string E(string s) => WebUtility.HtmlEncode(s ?? "");
    static string L(string en, string cs) => Lang.L(en, cs);
    static CultureInfo Culture => CultureInfo.GetCultureInfo("en-GB");
    static string H(decimal h) => Math.Round(h, 1).ToString("0.0", Culture) + " h";

    static string Rel(string url) => string.IsNullOrEmpty(url) ? "" : (Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.PathAndQuery : url);

    public sealed class Data
    {
        public bool Time;
        public List<Invoice> Invoices = new List<Invoice>();
        public List<Request> RequestRows = new List<Request>();
        public List<Proposal> ProposalRows = new List<Proposal>();
        public Dictionary<Guid, CaseMessage> TaskMessage = new Dictionary<Guid, CaseMessage>();
        public Dictionary<Guid, CaseMessage> ProjectMessage = new Dictionary<Guid, CaseMessage>();

        public List<(WorkItem Item, Request Request)> RequestMessages = new List<(WorkItem Item, Request Request)>();
        public List<Activity> Today = new List<Activity>();
        public Activity Running;
        public decimal TodayHours, WeekHours;
        public List<WorkItem> Tasks = new List<WorkItem>();
        public List<Case> Projects = new List<Case>();
        public Dictionary<Guid, decimal> MonthHours = new Dictionary<Guid, decimal>();
        public MyDayTeam.Data Team;

        public List<Meeting> Review = new List<Meeting>();
        public int Late, Unseen;

        public bool Simple;

        public bool Own;
        public List<WorkItem> Alerts = new List<WorkItem>();
        public int MyOpen;

        public List<Case> AllMyProjects = new List<Case>();
        public HashSet<Guid> OwnerOf = new HashSet<Guid>(), DeputyOf = new HashSet<Guid>(), TeamOf = new HashSet<Guid>();
        public List<Case> MyProjects = new List<Case>();
        public ProjectsView View;
        public List<Company> ViewCompanies = new List<Company>();
        public List<Guid> ViewSelected = new List<Guid>();

        public Dictionary<Guid, DateTime> LastWork;
        public Dictionary<Guid, int> MyProjectTasks = new Dictionary<Guid, int>();
        public Dictionary<Guid, decimal> TodayOnProject = new Dictionary<Guid, decimal>();
        public Dictionary<Guid, decimal> TotalOnProject = new Dictionary<Guid, decimal>();
        public int Backlog;
        public List<ProductApproval> ApprovalAnswers = new List<ProductApproval>();
        public List<ProductApproval> ApprovalsForMe = new List<ProductApproval>();
        public List<Case> CustomerResults = new List<Case>();

        public List<Case> ManagementApprovals = new List<Case>();
        public int Approvals => RequestRows.Count + ProposalRows.Count + Invoices.Count + ApprovalAnswers.Count + ApprovalsForMe.Count + CustomerResults.Count + ManagementApprovals.Count;
        public int Messages => TaskMessage.Count + ProjectMessage.Count + RequestMessages.Count;
    }

    sealed class Cached { public DateTime At; public object Key; public Data Value; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IBusinessContext, Cached> Cache = new System.Runtime.CompilerServices.ConditionalWeakTable<IBusinessContext, Cached>();

    public static Data Load(AppDatabase db, IBusinessContext ctx)
    {
        var tenant = TenantContext.Current(db, ctx);
        var key = (tenant?.Id, DateTime.Today);
        if (ctx != null && Cache.TryGetValue(ctx, out var hit) && Equals(hit.Key, key) && (DateTime.UtcNow - hit.At).TotalSeconds < 2) return hit.Value;

        var d = new Data();
        d.Simple = MyDayFocus.Simple(db, ctx);

        d.Own = MyDayManagement.Hidden(db, ctx);
        if (d.Simple) return LoadSimple(db, ctx, d, key);
        d.Time = TenantModules.OnCurrent(db, ctx, TenantModule.Time);

        d.Invoices = MyDayAlfa.InvoicesToSend(db, ctx).ToList();
        d.RequestRows = Requests.ForMe(db, ctx).ToList().Where(r => Requests.CanDecide(db, ctx, r)).ToList();
        if (d.Own) { var own = MyDayManagement.OwnRequestIds(db, ctx, d.RequestRows); d.RequestRows = d.RequestRows.Where(r => own.Contains(r.Id)).ToList(); }
        d.ProposalRows = ProposalsToDecide(db, ctx, d.Own);

        d.Running = MyDayAlfa.Running(db, ctx);
        if (d.Time)
        {
            d.Today = MyDayAlfa.Today(db, ctx).ToList().OrderBy(a => a.DateStart).ToList();
            var now = DateTime.Now;

            d.TodayHours = d.Today.Sum(a => a.ActivityStatus == ActivityStatus.START ? MyDayTeam.RunningPart(a, DateTime.Today, now) : a.Hours);
            d.WeekHours = Utils.HoursThisWeek(db.ActivitySet, ctx);
        }

        d.Tasks = MyDayAlfa.Tasks(db, ctx);
        var taskMsg = MyDayAlfa.TaskMessageIds(db, ctx);
        var projectMsg = MyDayAlfa.ProjectMessageIds(db, ctx);
        var ids = taskMsg.Values.Concat(projectMsg.Values).Distinct().ToList();
        var messages = ids.Count == 0 ? new Dictionary<Guid, CaseMessage>()
            : db.CaseMessageSet.Where(m => ids.Contains(m.Id)).ToList().ToDictionary(m => m.Id);

        foreach (var kv in taskMsg) if (messages.TryGetValue(kv.Value, out var m) && MyDayAlfa.CanMarkHandled(db, ctx, m)) d.TaskMessage[kv.Key] = m;
        foreach (var kv in projectMsg) if (messages.TryGetValue(kv.Value, out var m) && MyDayAlfa.CanMarkHandled(db, ctx, m)) d.ProjectMessage[kv.Key] = m;
        d.Late = d.Tasks.Count(MyDayAlfa.Late);
        d.Unseen = d.Tasks.Count(w => MyDayAlfa.Unseen(ctx, w));

        d.RequestMessages = Requests.MessagesForMe(db, ctx);
        if (d.Own) { var own = MyDayManagement.OwnRequestIds(db, ctx, d.RequestMessages.Select(x => x.Request)); d.RequestMessages = d.RequestMessages.Where(x => own.Contains(x.Request.Id)).ToList(); }

        var from = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var user = ctx.User;
        d.MonthHours = db.ActivitySet.Where(a => a.Case != null && a.Employee.Account == user && a.DateStart >= from)
            .Select(a => new { CaseId = a.Case.Id, a.Hours }).ToList()
            .GroupBy(x => x.CaseId).ToDictionary(g => g.Key, g => g.Sum(x => x.Hours));
        d.Projects = Scope.ActiveProjects(db, ctx, db.CaseSet).ToList()
            .OrderByDescending(c => projectMsg.ContainsKey(c.Id)).ThenByDescending(c => Month(d, c)).ThenBy(c => c.Name).ToList();

        if (TenantModules.OnCurrent(db, ctx, TenantModule.Meetings)) d.Review = AssistantMemory.ToReviewForMe(db, ctx);
        if (d.Own) d.Review = MyDayManagement.OwnMeetings(db, ctx, d.Review);

        LoadProjects(db, ctx, d);

        if (!d.Own && MyDayTeam.Show(db, ctx))
        {
            var team = MyDayTeam.Load(db, ctx);
            if (team.People.Count > 0) d.Team = team;
        }

        TrimWaiting(d);
        if (ctx != null) Cache.AddOrUpdate(ctx, new Cached { At = DateTime.UtcNow, Key = key, Value = d });
        return d;
    }

    static Data LoadSimple(AppDatabase db, IBusinessContext ctx, Data d, object key)
    {

        d.ProposalRows = ProposalsToDecide(db, ctx, d.Own);
        d.Alerts = WorkItemInbox.MineToResolve(db, ctx)
            .OrderBy(w => MyDayFocus.IsBurnKind(w.Kind) ? 0 : 1).ThenBy(w => w.DueDate ?? DateTime.MaxValue).ThenBy(w => w.CreatedDate).ToList();
        if (TenantModules.OnCurrent(db, ctx, TenantModule.Meetings)) d.Review = AssistantMemory.ToReviewForMe(db, ctx);
        if (d.Own) d.Review = MyDayManagement.OwnMeetings(db, ctx, d.Review);
        var counts = TaskGrid.MyCounts(db, ctx);
        d.MyOpen = counts.Open;
        d.Late = counts.Late;
        TrimWaiting(d);
        if (ctx != null) Cache.AddOrUpdate(ctx, new Cached { At = DateTime.UtcNow, Key = key, Value = d });
        return d;
    }

    static List<Proposal> ProposalsToDecide(AppDatabase db, IBusinessContext ctx, bool own) =>
        MyDayFocus.Proposals(db, ctx, true).ToList().Where(p => ProposalWindow.CanDecide(db, ctx, p) && (!own || MyDayManagement.OwnProposal(ctx, p))).ToList();

    static decimal Month(Data d, Case c) => c != null && d.MonthHours.TryGetValue(c.Id, out var h) ? h : 0m;

    public const int AnswerDays = 7;

    public const int WaitingDays = 90;

    static void TrimWaiting(Data d)
    {
        var since = DateTime.Now.AddDays(-WaitingDays);
        bool Recent(DateTime? at) => !at.HasValue || at.Value >= since;
        d.RequestRows = d.RequestRows.Where(r => Recent(r.ReceivedAt)).ToList();
        d.ProposalRows = d.ProposalRows.Where(p => Recent(p.CreatedDate)).ToList();
        d.ManagementApprovals = d.ManagementApprovals.Where(c => Recent(c.ModifiedDate)).ToList();
        d.ApprovalsForMe = d.ApprovalsForMe.Where(a => Recent(a.SentAt)).ToList();
        d.ApprovalAnswers = d.ApprovalAnswers.Where(a => Recent(a.AnsweredAt)).ToList();
        d.CustomerResults = d.CustomerResults.Where(c => Recent(RejectedByCustomer(c) ? c.RejectedDate : c.ApprovedDate)).ToList();
        d.Alerts = d.Alerts.Where(w => Recent(w.CreatedDate)).ToList();
        d.TaskMessage = d.TaskMessage.Where(kv => Recent(kv.Value.CreatedAt)).ToDictionary(kv => kv.Key, kv => kv.Value);
        d.ProjectMessage = d.ProjectMessage.Where(kv => Recent(kv.Value.CreatedAt)).ToDictionary(kv => kv.Key, kv => kv.Value);
        d.RequestMessages = d.RequestMessages.Where(x => Recent(x.Item.ModifiedDate)).ToList();
        d.Review = d.Review.Where(m => Recent(m.Date)).ToList();
    }

    static void LoadProjects(AppDatabase db, IBusinessContext ctx, Data d)
    {
        var me = TenantContext.EmployeeOf(db, ctx);
        var user = ctx.User;
        var mid = me?.Id;
        var mine = Scope.ActiveProjects(db, ctx, db.CaseSet)
            .Where(c => c.Owner.Account == user || c.Deputy.Account == user || c.Team.Any(t => t.Account == user));
        d.AllMyProjects = mine.ToList();
        d.OwnerOf = new HashSet<Guid>(mine.Where(c => c.Owner.Account == user).Select(c => c.Id).ToList());
        d.DeputyOf = new HashSet<Guid>(mine.Where(c => c.Deputy.Account == user).Select(c => c.Id).ToList());
        d.TeamOf = new HashSet<Guid>(mine.Where(c => c.Team.Any(t => t.Account == user)).Select(c => c.Id).ToList());

        ApplyProjectsView(db, ctx, d, ProjectsView.Parse(null));
        foreach (var g in d.Tasks.Where(w => w.Case != null && WorkItems.IsOpen(w)).GroupBy(w => w.Case.Id)) d.MyProjectTasks[g.Key] = g.Count();
        foreach (var g in d.Today.Where(a => a.Case != null).GroupBy(a => a.Case.Id))
            d.TodayOnProject[g.Key] = g.Sum(a => a.ActivityStatus == ActivityStatus.START ? MyDayTeam.RunningPart(a, DateTime.Today, DateTime.Now) : a.Hours);
        var ids = d.AllMyProjects.Select(c => c.Id).ToList();
        if (ids.Count > 0 && d.Time)
            d.TotalOnProject = db.ActivitySet.Where(a => a.Case != null && ids.Contains(a.Case.Id)).Select(a => new { CaseId = a.Case.Id, a.Hours }).ToList()
                .GroupBy(x => x.CaseId).ToDictionary(g => g.Key, g => g.Sum(x => x.Hours));
        if (Requests.ShowBacklog(db, ctx))
        {

            if (d.Own)
            {
                var fresh = RequestState.NEW;
                d.Backlog = MyDayManagement.OwnRequests(db, ctx, Scope.Requests(db, ctx, db.RequestSet).Where(r => r.State == fresh)).Count();
            }
            else d.Backlog = Requests.InBacklog(db, ctx).Count();
        }

        var since = DateTime.Today.AddDays(-AnswerDays);
        var sent = ProductApprovalState.SENT;
        var led = Scope.Projects(db, ctx, db.CaseSet).Where(c => c.Owner.Account == user || c.Deputy.Account == user).Select(c => c.Id).ToList();

        var taken = ApprovalResults.Taken(db, ctx);
        var answers = db.ProductApprovalSet.Where(a => a.State != sent && a.AnsweredAt != null && a.AnsweredAt >= since
                && (led.Contains(a.Case.Id) || (mid != null && a.SentBy != null && a.SentBy.Id == mid))).ToList()
            .Where(a => Scope.CanView(db, ctx, a.Case)).ToList();

        d.ApprovalAnswers = answers.Where(a => !ApprovalResults.IsTaken(taken, me, a) && ApprovalResults.CanTake(db, ctx, null, a))
            .OrderByDescending(a => a.State == ProductApprovalState.REJECTED).ThenByDescending(a => a.AnsweredAt).ToList();
        if (mid != null)
            d.ApprovalsForMe = db.ProductApprovalSet.Where(a => a.State == sent && a.Employee != null && a.Employee.Id == mid).ToList()
                .Where(a => Scope.CanView(db, ctx, a.Case)).OrderBy(a => a.SentAt).ToList();
        d.CustomerResults = Scope.Projects(db, ctx, db.CaseSet)
            .Where(c => (c.Owner.Account == user || c.Deputy.Account == user) && ((c.ApprovedDate != null && c.ApprovedDate >= since) || (c.RejectedDate != null && c.RejectedDate >= since))).ToList()

            .Where(c => !ApprovalResults.IsTaken(taken, me, c) && !ApprovalResults.FromProductApproval(c, answers) && ApprovalResults.CanTake(db, ctx, c, null))
            .OrderByDescending(c => c.RejectedDate.HasValue && (!c.ApprovedDate.HasValue || c.RejectedDate > c.ApprovedDate)).ThenBy(c => c.Name).ToList();

        d.ManagementApprovals = ManagementApproval.Waiting(db, ctx);
    }

    static bool RejectedByCustomer(Case c) => ApprovalResults.RejectedResult(c);

    public static string Render(AppDatabase db, IBusinessContext ctx) => Render(db, ctx, null, null);

    public static string Render(AppDatabase db, IBusinessContext ctx, string taskView) => Render(db, ctx, taskView, null);

    public static string Render(AppDatabase db, IBusinessContext ctx, string taskView, string projectsView)
    {

        if (Access.IsCustomer(db, ctx)) return CustomerAccess.Is(db, ctx) ? RenderCustomer(db, ctx) : "";
        var d = Load(db, ctx);
        if (d.Simple) return RenderSimple(db, ctx, d, taskView);

        ApplyProjectsView(db, ctx, d, ProjectsViewOf(db, ctx, projectsView));
        var sb = new StringBuilder("<div class=\"md\">");
        Summary(sb, d);

        var any = false;
        if (d.Time) any |= Today(sb, d);
        Brief(sb, db, ctx);

        any |= NeedsMe(sb, db, ctx, d);

        if (d.Team != null) { Team(sb, db, ctx, d.Team); any = true; }

        any |= Projects(sb, db, ctx, d);
        any |= Tasks(sb, db, ctx, d);
        if (!any) sb.Append("<p class=\"md-empty\">").Append(E("Nothing waits for you. Have a good day.")).Append("</p>");
        sb.Append("</div>");
        return sb.ToString();
    }

    static string RenderSimple(AppDatabase db, IBusinessContext ctx, Data d, string taskView)
    {
        var sb = new StringBuilder("<div class=\"md\">");
        var waiting = d.ProposalRows.Count + d.Alerts.Count + d.Review.Count;
        sb.Append("<div class=\"md-sum\">");
        Figure(sb, d.MyOpen.ToString(), "My tasks", null, d.MyOpen > 0 ? "" : "zero");
        Figure(sb, d.Late.ToString(), "Overdue", null, d.Late > 0 ? "bad" : "zero");
        Figure(sb, waiting.ToString(), "Waiting for me", null, waiting > 0 ? "ask" : "zero");
        Figure(sb, d.ProposalRows.Count.ToString(), "Proposals", null, d.ProposalRows.Count > 0 ? "info" : "zero");
        sb.Append("</div>");
        Brief(sb, db, ctx);
        NeedsMe(sb, db, ctx, d);
        TaskGrid.Append(sb, db, ctx, taskView, TaskGrid.MyDay, false);
        sb.Append("</div>");
        return sb.ToString();
    }

    static void Brief(StringBuilder sb, AppDatabase db, IBusinessContext ctx)
    {
        if (!DayBriefs.Show(db, ctx)) return;
        var has = DayBriefs.HasText(db, ctx);
        var busy = DayBriefs.IsBusy(db, ctx);
        var failed = DayBriefs.Failed(db, ctx);
        if (!has && !busy && !failed) return;
        if (DayBriefs.IsClosed(db, ctx) && !busy) return;
        sb.Append("<section class=\"md-brief\"><div class=\"md-brief-h\"><span class=\"md-i i-bulb\"></span>")
          .Append(E("Summary of the day"))

          .Append(Act(App.Urls.Pages.CloseDayBrief.GenerateModal(), GCross, "Close the summary", "muted md-brief-x"))
          .Append("</div>");
        if (has) sb.Append("<div class=\"md-brief-t\">").Append(BriefHtml(DayBriefs.Markdown(db, ctx))).Append("</div>");
        if (busy || failed) sb.Append("<p class=\"md-brief-s").Append(failed ? " bad" : "").Append("\">").Append(E(DayBriefs.StateText(db, ctx))).Append("</p>");
        sb.Append("</section>");
    }

    static string BriefHtml(string md)
    {
        var html = new StringBuilder();
        var inList = false;
        foreach (var raw in (md ?? "").Replace("\r", "").Split('\n'))
        {
            var line = System.Text.RegularExpressions.Regex.Replace(raw.Trim(), @"^#+\s*", "");
            var item = System.Text.RegularExpressions.Regex.Match(line, @"^([-*•]|\d+\.)\s+(.*)$");
            if (item.Success)
            {
                if (!inList) { html.Append("<ul>"); inList = true; }
                html.Append("<li>").Append(Inline(item.Groups[2].Value)).Append("</li>");
                continue;
            }
            if (inList) { html.Append("</ul>"); inList = false; }
            if (line != "") html.Append("<p>").Append(Inline(line)).Append("</p>");
        }
        if (inList) html.Append("</ul>");
        return html.ToString();
    }

    static string Inline(string text)
    {
        var parts = System.Text.RegularExpressions.Regex.Split(text, @"(\[[^\]]*\]\([^)]*\))");
        var sb = new StringBuilder();
        foreach (var part in parts)
        {
            var m = System.Text.RegularExpressions.Regex.Match(part, @"^\[([^\]]*)\]\(([^)]*)\)$");
            if (m.Success && m.Groups[2].Value.StartsWith("/") && !m.Groups[2].Value.StartsWith("//"))
                sb.Append("<a class=\"md-in\" href=\"").Append(E(m.Groups[2].Value)).Append("\">").Append(E(m.Groups[1].Value)).Append("</a>");
            else
            {
                var esc = E(m.Success ? m.Groups[1].Value : part);
                esc = System.Text.RegularExpressions.Regex.Replace(esc, @"\*\*(.+?)\*\*", "<b>$1</b>");
                sb.Append(esc.Replace("`", ""));
            }
        }
        return sb.ToString();
    }

    static void Summary(StringBuilder sb, Data d)
    {
        sb.Append("<div class=\"md-sum\">");
        if (d.Time)
        {
            string sub;
            if (d.Running != null)
            {
                var span = DateTime.Now - d.Running.DateStart;
                if (span < TimeSpan.Zero) span = TimeSpan.Zero;
                sub = "▶︎ " + "running " + $"{(int)span.TotalHours}:{span.Minutes:00}" + " · " + (d.Running.Case?.Name ?? "");
            }
            else sub = null;
            Figure(sb, H(d.TodayHours), "Today", sub, d.Running != null ? "run" : d.TodayHours > 0 ? "" : "zero");
            Figure(sb, H(d.WeekHours), "This week", null, d.WeekHours > 0 ? "" : "zero");
        }

        Figure(sb, d.MyProjects.Count.ToString(), "My projects", null, d.MyProjects.Count > 0 ? "" : "zero");
        Figure(sb, d.Tasks.Count.ToString(), "My tasks", null, d.Tasks.Count > 0 ? "" : "zero");
        Figure(sb, d.Late.ToString(), "Overdue", null, d.Late > 0 ? "bad" : "zero");
        var waiting = WaitingCount(d);
        Figure(sb, waiting.ToString(), "Waiting for me", null, waiting > 0 ? "warn" : "zero");
        Figure(sb, d.Backlog.ToString(), "New requests", null, d.Backlog > 0 ? "info" : "zero",
            d.Backlog > 0 ? App.Urls.Pages.Request_backlog.Generate() : null);
        sb.Append("</div>");
    }

    static void Figure(StringBuilder sb, string value, string label, string sub, string cls, string url = null)
    {

        var tag = string.IsNullOrEmpty(url) ? "div" : "a";
        sb.Append("<").Append(tag).Append(" class=\"md-fig ").Append(cls).Append("\"");
        if (!string.IsNullOrEmpty(url)) sb.Append(" href=\"").Append(E(Rel(url))).Append("\"");
        sb.Append("><span class=\"md-fig-lbl\">").Append(E(label)).Append("</span>")
          .Append("<span class=\"md-fig-num\">").Append(E(value)).Append("</span>");
        if (!string.IsNullOrEmpty(sub)) sb.Append("<span class=\"md-fig-sub\">").Append(E(sub)).Append("</span>");
        sb.Append("</").Append(tag).Append(">");
    }

    static int WaitingCount(Data d) => d.Approvals + d.Messages + d.Alerts.Count + d.Review.Count;

    static void Head(StringBuilder sb, string cls, string title, int count, string hint, string link = null, string under = null)
    {
        sb.Append("<section class=\"md-sec ").Append(cls).Append("\"><h2 class=\"md-h\"><span>").Append(E(title)).Append("</span>");
        if (count > 0) sb.Append("<span class=\"md-count\">").Append(count).Append("</span>");
        if (!string.IsNullOrWhiteSpace(hint)) sb.Append("<span class=\"md-hint\">").Append(E(hint)).Append("</span>");

        if (!string.IsNullOrEmpty(link)) sb.Append("<span class=\"md-hint\">").Append(link).Append("</span>");
        sb.Append("</h2>");
        if (!string.IsNullOrEmpty(under)) sb.Append(under);
        sb.Append("<div class=\"md-list\">");
    }

    static void Foot(StringBuilder sb) => sb.Append("</div></section>");

    static string Go(string url, string text) => "<a class=\"md-go\" href=\"" + E(Rel(url)) + "\">" + E(text) + "</a>";

    static string In(string url, string text, string cls = "") =>
        "<a class=\"md-in" + (cls == "" ? "" : " " + cls) + "\" href=\"" + E(Rel(url)) + "\">" + E(text) + "</a>";

    static string Act(string url, string glyph, string name, string cls) =>
        "<a class=\"md-act " + cls + "\" href=\"" + E(Rel(url)) + "\" title=\"" + E(name) + "\" aria-label=\"" + E(name) + "\">" + glyph + "</a>";

    static string Off(string glyph, string why) =>
        "<span class=\"md-act off\" title=\"" + E(why) + "\" aria-label=\"" + E(why) + "\">" + glyph + "</span>";

    static string Icon(string glyph, string name, string cls) =>
        glyph == "" ? "<span class=\"md-ico\"></span>"
            : "<span class=\"md-ico " + cls + "\" title=\"" + E(name) + "\" role=\"img\" aria-label=\"" + E(name) + "\">" + glyph + "</span>";

    static string Tag(string text, string cls = "") => "<span class=\"md-chip" + (cls == "" ? "" : " " + cls) + "\">" + E(text) + "</span>";

    static string Chip(string state) => Tag(SimpleStates.Label(state));

    static void Row(StringBuilder sb, string cls, string icon, string state, string when, string title, string meta, string side, string acts, string note = null)
    {
        cls = (cls ?? "").Trim();
        sb.Append("<div class=\"md-row").Append(when == null ? " nw" : "").Append(cls == "" ? "" : " " + cls).Append("\">")
          .Append(icon).Append("<span class=\"md-state\">").Append(state ?? "").Append("</span>");
        if (when != null) sb.Append("<span class=\"md-when\">").Append(when).Append("</span>");
        sb.Append("<span class=\"md-main\"><span class=\"md-title\">").Append(title).Append("</span>");
        if (!string.IsNullOrEmpty(meta)) sb.Append("<span class=\"md-meta\">").Append(meta).Append("</span>");
        if (!string.IsNullOrEmpty(note)) sb.Append(note);
        sb.Append("</span><span class=\"md-side\">").Append(side ?? "").Append("</span>")
          .Append("<span class=\"md-acts\">").Append(acts ?? "").Append("</span></div>");
    }

    static string I(string name) => "<span class=\"md-i i-" + name + "\"></span>";
    static readonly string GEnvelope = I("mail"), GOpen = I("mail-opened"), GStar = I("bell"), GCheck = I("check"), GDone = I("check"),
        GCross = I("x"), GPlay = I("player-play"), GStop = I("player-pause"), GAgain = I("rotate"), GSend = I("send"), GSeen = I("eye"),
        GRequest = I("message-2"), GProposal = I("bulb"), GInvoice = I("file-invoice"), GRun = I("clock"), GMeeting = I("users");

    static string Sender(Request r) => r == null ? "" : !string.IsNullOrWhiteSpace(r.SenderName) ? r.SenderName : r.Contact?.Name ?? r.Company?.Name ?? r.SenderEmail ?? "";

    static string Sender(CaseMessage m) => m == null ? "" : m.SentByCustomerContact?.Name ?? m.SentByEmployee?.Name ?? m.SentBy ?? "";

    static string RunningOn(Activity a) => a == null ? "" : a.WorkItem != null ? TaskText(a.WorkItem) : a.Case?.Name ?? "";

    static string Meta(params string[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));

    static string TaskText(WorkItem w) => w == null ? "" : ((w.Code ?? "") + " " + (w.Name ?? "")).Trim();

    static bool NeedsMe(StringBuilder sb, AppDatabase db, IBusinessContext ctx, Data d)
    {
        var count = WaitingCount(d);
        if (count == 0) return false;

        var backlog = d.Simple || !Requests.ShowBacklog(db, ctx) ? null
            : In(App.Urls.Pages.Request_backlog.Generate(), "Backlog (" + d.Backlog + ")");
        Head(sb, "ask", "Waiting for me", count, null);

        foreach (var i in d.Invoices)
        {

            var acts = Act(App.Urls.Pages.SendInvoiceToFaktApp.GenerateModal(new SendInvoiceToFaktAppModel { Entity = i }), GSend, "Send to FaktApp", "go");

            acts += Act(App.Urls.Pages.HideInvoiceFromMyDay.GenerateModal(new HideInvoiceFromMyDayModel { Invoice = i }), GCross, "Hide from My day", "muted");
            Row(sb, "", Icon(GInvoice, "Invoice", ""), Tag("To send"), null, Go(App.Urls.Pages.Invoice_detail.Generate(i), MyDayAlfa.InvoiceLine(i)),
                "", "", acts);
        }

        foreach (var r in d.RequestRows)
        {
            var acts = new StringBuilder();

            if (Requests.IsUnknownSender(r))
                acts.Append(Act(App.Urls.Pages.AssignRequestSender.GenerateModal(new AssignRequestSenderModel { Request = r }), GPlay, "Assign to a customer", "go"));
            else
                acts.Append(Act(App.Urls.Pages.ConvertRequest.GenerateModal(new ConvertRequestModel { Request = r }), GPlay, "Start: convert as proposed", "go"));
            acts.Append(Act(App.Urls.Pages.DeferRequest.GenerateModal(new DeferRequestModel { Request = r }), GRun, "Defer", "muted"));
            acts.Append(Act(App.Urls.Pages.RejectRequest.GenerateModal(new RejectRequestModel { Request = r }), GCross, "Cancel", "no"));
            var company = r.Company?.Name ?? r.Product?.Company?.Name ?? "";
            var proposal = Requests.ProposalLine(db, r);
            Row(sb, "", Icon(GRequest, "Customer's request", "req"), Tag("Request", "req"), null,
                Go(App.Urls.Pages.Request_detail.GenerateModal(r), Requests.Label(r)),
                Meta(E(Sender(r)), Sender(r) == company ? "" : E(company)), E(HelpdeskOverview.Age(r.ReceivedAt)), acts.ToString(),
                proposal == "" ? null : "<span class=\"md-meta\">" + E(proposal) + "</span>");
        }

        foreach (var p in d.ProposalRows)
        {

            var acts = Act(App.Urls.Pages.AcceptProposal.GenerateModal(new AcceptProposalModel { Proposal = p }), GCheck, "Accept", "ok")
                     + Act(App.Urls.Pages.DecideProposal.GenerateModal(new DecideProposalModel { Proposal = p, BackToMyDay = true }), GCross, "Reject", "no");
            Row(sb, "", Icon(GProposal, "Proposal to decide", "prop"), Tag("Proposal", "prop"), null,
                Go(ProposalWindow.UrlFor(db, ctx, p, "myday"), p.Title),
                p.Case == null ? "" : In(App.Urls.Pages.Case_detail.Generate(p.Case), p.Case.Name), "", acts);
        }

        foreach (var c in d.ManagementApprovals)
        {
            var acts = Act(App.Urls.Pages.ManagementApprove.GenerateModal(new ManagementApproveModel { Project = c }), GCheck, "Approve", "ok")
                     + Act(App.Urls.Pages.ManagementReject.GenerateModal(new ManagementRejectModel { Project = c }), GCross, "Reject", "no");
            Row(sb, "", Icon(GStar, "To approve", "prop"), Tag("Approve", "prop"), null,
                Go(App.Urls.Pages.Case_detail.Generate(c), c.Name),

                Meta(E(c.Owner?.Name ?? ""), E(ManagementApproval.HoursText(c))), E(HelpdeskOverview.Age(c.ModifiedDate)), acts,
                ManagementApproval.SummaryText(c, 160) == "" ? null : "<span class=\"md-meta\">" + E(ManagementApproval.SummaryText(c, 160).Replace("\n", " ")) + "</span>");
        }
        foreach (var a in d.ApprovalsForMe)
            Row(sb, "", Icon(GStar, "Product approval", "prop"), Tag("Approve", "prop"), null,
                "<a class=\"md-go\" href=\"" + E(ProductApprovals.Url(db, a)) + "\">" + E("Product approval: " + (a.Case?.Name ?? "")) + "</a>",
                E(a.SentBy?.Name ?? ""), E(HelpdeskOverview.Age(a.SentAt)),

                "<a class=\"md-act ok\" href=\"" + E(ProductApprovals.Url(db, a)) + "\" title=\"" + E("Approve or reject") + "\" aria-label=\""
                    + E("Approve or reject") + "\">" + GCheck + "</a>");
        foreach (var a in d.ApprovalAnswers)
        {
            var rejected = a.State == ProductApprovalState.REJECTED;
            Row(sb, rejected ? "late" : "", Icon(rejected ? GCross : GCheck, "Product approval", rejected ? "bad" : "good"),
                Tag(rejected ? "Rejected" : "Agreed", rejected ? "bad" : "good"), null,
                Go(App.Urls.Pages.Case_detail.Generate(a.Case), "Product approval: " + (a.Case?.Name ?? "")),
                Meta(E(a.AnsweredBy), rejected && !string.IsNullOrWhiteSpace(a.Reason) ? E(a.Reason) : ""), E(a.AnsweredAt.HasValue ? Lang.Day(a.AnsweredAt.Value) : ""),
                Act(App.Urls.Pages.AcknowledgeApprovalResult.GenerateModal(new AcknowledgeApprovalResultModel { Answer = a }), GCheck, "Got it", "ok"));
        }
        foreach (var c in d.CustomerResults)
        {
            var rejected = RejectedByCustomer(c);

            var kind = ApprovalResults.KindLabel(c);
            Row(sb, rejected ? "late" : "", Icon(rejected ? GCross : GCheck, kind, rejected ? "bad" : "good"),
                Tag(rejected ? "Rejected" : "Approved", rejected ? "bad" : "good"), null,
                Go(App.Urls.Pages.Case_detail.Generate(c), kind + ": " + c.Name),
                rejected && !string.IsNullOrWhiteSpace(c.ReasonRejected) ? E(c.ReasonRejected) : "",
                E(Lang.Day((rejected ? c.RejectedDate : c.ApprovedDate).Value)),
                Act(App.Urls.Pages.AcknowledgeApprovalResult.GenerateModal(new AcknowledgeApprovalResultModel { Project = c }), GCheck, "Got it", "ok"));
        }

        var back = d.Simple ? Rel(App.Urls.Pages.Inbox.Generate()) : null;
        foreach (var w in d.Alerts)
        {

            var acts = Act(App.Urls.Pages.WorkItemDone.GenerateModal(new WorkItemDoneModel { Entity = w, Back = back }), GCheck, "Got it", "ok")
                     + Act(App.Urls.Pages.WorkItemDismiss.GenerateModal(new WorkItemDismissModel { Entity = w, Back = back }), GCross, "Reject", "no");
            var burn = MyDayFocus.IsBurnKind(w.Kind);
            Row(sb, "", Icon(GStar, w.Kind?.Name ?? "Alert", burn ? "bad" : "prop"), Tag("Alert", burn ? "bad" : "prop"), null,
                Go(App.Urls.Pages.Work_item_detail.GenerateModal(w), string.IsNullOrWhiteSpace(w.Title) ? w.Name : w.Title),
                Meta(w.Case == null ? "" : In(App.Urls.Pages.Case_detail.Generate(w.Case), w.Case.Name), E("since " + Lang.Day(w.CreatedDate))), "", acts);
        }

        foreach (var w in d.Tasks)
        {
            if (!d.TaskMessage.TryGetValue(w.Id, out var m)) continue;
            var acts = MessageActs(db, ctx, m);
            Row(sb, "", Icon(GEnvelope, "New message from the customer", "info"), Tag("Message", "info"), null,
                Go(App.Urls.Pages.Case_message_detail.GenerateModal(m), string.IsNullOrWhiteSpace(m.Subject) ? TaskText(w) : m.Subject),
                Meta(E(Sender(m)), In(App.Urls.Pages.Task_preview.GenerateModal(w), TaskText(w)), w.Case == null ? "" : In(App.Urls.Pages.Case_detail.Generate(w.Case), w.Case.Name)), E(HelpdeskOverview.Age(m.CreatedAt)), acts);
        }
        foreach (var c in d.Projects)
        {
            if (!d.ProjectMessage.TryGetValue(c.Id, out var m)) continue;
            Row(sb, "", Icon(GEnvelope, "New message from the customer", "info"), Tag("Message", "info"), null,
                Go(App.Urls.Pages.Case_message_detail.GenerateModal(m), string.IsNullOrWhiteSpace(m.Subject) ? c.Name : m.Subject),
                Meta(E(Sender(m)), In(App.Urls.Pages.Case_detail.Generate(c), c.Name)), E(HelpdeskOverview.Age(m.CreatedAt)), MessageActs(db, ctx, m));
        }

        foreach (var (w, r) in d.RequestMessages)
        {
            var acts = Act(App.Urls.Pages.Request_detail.GenerateModal(r), GOpen, "Open and reply", "info")
                     + Act(App.Urls.Pages.WorkItemDone.GenerateModal(new WorkItemDoneModel { Entity = w, Back = null }), GCheck,
                         "Handled: no answer needed, remove it from my day", "ok");
            var company = r.Company?.Name ?? r.Product?.Company?.Name ?? "";
            Row(sb, "", Icon(GEnvelope, "New message on the request", "info"), Tag("Message", "info"), null,
                Go(App.Urls.Pages.Request_detail.GenerateModal(r), "New message on request " + Requests.Label(r)),
                Meta(E(Sender(r)), Sender(r) == company ? "" : E(company)), E(HelpdeskOverview.Age(w.ModifiedDate)), acts);
        }
        ReviewRows(sb, db, ctx, d);
        Foot(sb);
        return true;
    }

    static string MessageActs(AppDatabase db, IBusinessContext ctx, CaseMessage m)
    {

        return Act(App.Urls.Pages.Case_message_detail.GenerateModal(m), GOpen, "Open and reply", "info")
            + Act(App.Urls.Pages.MarkMessageHandled.GenerateModal(new MarkMessageHandledModel { Message = m }), GCheck,
                "Handled: no answer needed, remove it from my day", "ok");
    }

    static void ReviewRows(StringBuilder sb, AppDatabase db, IBusinessContext ctx, Data d)
    {
        foreach (var m in d.Review)
        {

            var acts = Act(App.Urls.Pages.MarkMeetingReviewed.GenerateModal(new MarkMeetingReviewedModel { Meeting = m, BackToMyDay = true }), GCheck, "Reviewed", "ok");
            Row(sb, "", Icon(GMeeting, "Meeting", ""), Tag(AssistantMemory.MeetingStateText(db, m)), E(Lang.Date(m.Date)),
                Go(App.Urls.Pages.Meeting_detail.Generate(m), m.Name), E(MeetingCases.Label(m)), "", acts);
        }
    }

    public static string LogText(Activity a)
    {
        if (a == null) return "";
        var parts = new List<string> { a.Case?.Name ?? "" };
        if (a.WorkItem != null) parts.Add(TaskText(a.WorkItem));
        parts.Add(MyDayAlfa.Span(a));
        return string.Join(" · ", parts.Where(p => p != ""));
    }

    static bool Today(StringBuilder sb, Data d)
    {
        if (d.Today.Count == 0) return false;
        Head(sb, "today", "Today", d.Today.Count, null);
        var now = DateTime.Now;
        foreach (var a in d.Today)
        {
            var running = a.ActivityStatus == ActivityStatus.START;
            var hours = running ? (decimal)Math.Max(0, (now - a.DateStart).TotalHours) : a.Hours;
            var task = a.WorkItem;
            var title = task != null ? In(App.Urls.Pages.Task_preview.GenerateModal(task), TaskText(task))
                : a.Case != null ? In(App.Urls.Pages.Case_detail.Generate(a.Case), a.Case.Name) : E("Time log");
            var meta = task != null && a.Case != null ? In(App.Urls.Pages.Case_detail.Generate(a.Case), a.Case.Name) : "";
            string acts;
            if (running) acts = Act(App.Urls.Pages.StopMyActivity.GenerateModal(new StopMyActivityModel { Entity = a }), GStop, "Stop", "stop");
            else if (a.Case != null) acts = Act(App.Urls.Pages.RestartActivity.GenerateModal(new RestartActivityModel { Entity = a }), GAgain, "Start again", "go");
            else acts = "";

            var when = "<a class=\"md-go\" href=\"" + E(Rel(App.Urls.Pages.Activity_detail.GenerateModal(a))) + "\">" + E(MyDayAlfa.Span(a)) + "</a>";
            Row(sb, running ? "run" : "", running ? Icon(GRun, "Running", "info") : Icon(GCheck, "Finished", ""),
                running ? Tag("Running", "info") : Tag("Finished"),
                when, title, meta, "<span class=\"md-h-num\">" + E(H(hours)) + "</span>", acts);
        }
        Foot(sb);
        return true;
    }

    static bool Tasks(StringBuilder sb, AppDatabase db, IBusinessContext ctx, Data d)
    {
        if (d.Tasks.Count == 0) return false;
        Head(sb, "tasks", "My tasks", d.Tasks.Count, null);

        var running = d.Running;

        var mine = PersonalTasks.Mine(db, ctx, d.Tasks.Select(t => t.Id).ToList());
        var back = Rel(App.Urls.Pages.Inbox.Generate());
        foreach (var w in d.Tasks)
        {
            var hasMsg = d.TaskMessage.TryGetValue(w.Id, out var msg);
            var runningOn = running != null && running.WorkItem != null && running.WorkItem.Id == w.Id;
            var late = MyDayAlfa.Late(w);

            var unseen = MyDayAlfa.Unseen(ctx, w);
            var canSeen = MyDayAlfa.CanMarkSeen(db, ctx, w);
            var icon = hasMsg ? Icon(GEnvelope, "New message from the customer", "info")
                : unseen && canSeen ? "<a class=\"md-ico new\" href=\"" + E(Rel(App.Urls.Pages.MarkTaskSeen.GenerateModal(new MarkTaskSeenModel { Task = w }))) + "\" title=\""
                    + E("New task - click to mark it seen") + "\">" + GStar + "</a>"
                : unseen ? Icon(GStar, "New task", "new")
                : runningOn ? Icon(GRun, "Measuring now", "info") : Icon("", "", "");
            var due = MyDayAlfa.Due(w);
            var when = due == "" ? "" : E(due) + (late ? "<small>" + E("overdue") + "</small>" : "");

            var acts = new StringBuilder();
            if (runningOn)
                acts.Append(Act(App.Urls.Pages.StopMyActivity.GenerateModal(new StopMyActivityModel { Entity = running }), GStop, "Stop", "stop"));
            else if (w.Case != null && TenantModules.On(db, w, TenantModule.Time))
                acts.Append(Act(App.Urls.Pages.NewActivityFromCase.GenerateModal(new NewActivityFromCaseModel { Entity = w.Case, Task = w, FromMyDay = true }), GPlay, "Start", "go"));
            if (WorkItems.IsWork(w) && WorkItems.IsOpen(w) && WorkItems.CanUpdate(db, ctx, w))
                acts.Append(Act(App.Urls.Pages.MarkTaskDone.GenerateModal(new MarkTaskDoneModel { Task = w }), GDone, "Done", "ok"));
            if (canSeen && hasMsg)
                acts.Append(Act(App.Urls.Pages.MarkTaskSeen.GenerateModal(new MarkTaskSeenModel { Task = w }), GSeen, "Seen", "muted"));
            if (hasMsg)
                acts.Append(Act(App.Urls.Pages.Case_message_detail.GenerateModal(msg), GOpen, "Open message", "info"));

            mine.TryGetValue(w.Id, out var p);
            var canMark = PersonalTasks.CanMark(db, ctx, w);
            var tagList = p == null ? new List<PersonalTag>() : p.Tags.OrderBy(t => t.Name ?? "", StringComparer.CurrentCultureIgnoreCase).ToList();
            var chips = string.Concat(tagList.Select(t => "<span class=\"tg-tag tc-" + E((t.Color?.Code ?? "GREY").ToLowerInvariant()) + "\">" + E(t.Name) + "</span>"));
            var tags = chips;
            if (canMark)
            {
                var tagsUrl = p != null ? App.Urls.Pages.Task_tags_on_My_day.GenerateModal(p) : App.Urls.Pages.AddTaskTag.GenerateModal(new AddTaskTagModel { Task = w, Back = back });
                tags = "<a class=\"md-in md-tags\" href=\"" + E(Rel(tagsUrl)) + "\" title=\"" + E("My tags (only for me)") + "\">"
                    + (chips == "" ? "<span class=\"md-plus\">+ " + E("tag") + "</span>" : chips) + "</a>";
            }
            var noteText = (p?.MyNote ?? "").Trim();
            var side = "";
            if (canMark)
            {
                var noteUrl = App.Urls.Pages.SaveTaskNote.GenerateModal(new SaveTaskNoteModel { Task = w, Text = noteText, Back = back });
                side = "<a class=\"md-in md-note\" href=\"" + E(Rel(noteUrl)) + "\" title=\"" + E("My note (only for me)") + "\">"
                    + (noteText == "" ? "<span class=\"md-plus\">+ " + E("note") + "</span>" : E(noteText)) + "</a>";
            }
            else if (noteText != "") side = "<span class=\"md-note\">" + E(noteText) + "</span>";

            Row(sb, (runningOn ? "run" : "") + (late ? " late" : ""), icon, Chip(SimpleStates.Of(w)) + tags, when,

                Go(MyDayFocus.Full(db, ctx) ? App.Urls.Pages.Task_preview.GenerateModal(w) : App.Urls.Pages.Work_item_detail.Generate(w), TaskText(w)),
                Meta(w.Case == null ? "" : In(App.Urls.Pages.Case_detail.Generate(w.Case), w.Case.Name), E(SimpleStates.Origin(w))),
                side, acts.ToString());
        }
        Foot(sb);
        return true;
    }

    static bool Projects(StringBuilder sb, AppDatabase db, IBusinessContext ctx, Data d)
    {
        if (d.AllMyProjects.Count == 0) return false;
        Head(sb, "projects", "My projects", d.MyProjects.Count, null, under: ProjectsBar(d));
        if (d.MyProjects.Count == 0)
            sb.Append("<p class=\"md-empty\">").Append(E("No project matches the filter.")).Append("</p>");
        var running = d.Running;
        foreach (var c in d.MyProjects)
        {
            var hasMsg = d.ProjectMessage.TryGetValue(c.Id, out var msg);
            var runningOn = running != null && running.Case != null && running.Case.Id == c.Id;
            var icon = hasMsg ? Icon(GEnvelope, "New message from the customer", "info")
                : runningOn ? Icon(GRun, "Measuring now", "info") : Icon("", "", "");
            var acts = new StringBuilder();
            if (d.Time)
            {
                if (runningOn && running.WorkItem == null)
                    acts.Append(Act(App.Urls.Pages.StopMyActivity.GenerateModal(new StopMyActivityModel { Entity = running }), GStop, "Stop", "stop"));
                else
                {
                    var whyNot = ActivityRules.WhyNotAdd(db, ctx, c);
                    acts.Append(whyNot == null
                        ? Act(App.Urls.Pages.NewActivityFromCase.GenerateModal(new NewActivityFromCaseModel { Entity = c, FromMyDay = true }), GPlay, "Start", "go")
                        : Off(GPlay, whyNot));
                }
            }
            if (hasMsg)
                acts.Append(Act(App.Urls.Pages.Case_message_detail.GenerateModal(msg), GOpen, "Open message", "info"));

            var tasks = d.MyProjectTasks.TryGetValue(c.Id, out var n) ? n : 0;
            var due = c.PromisedDate ?? c.EstimatedFinish;
            var late = due.HasValue && due.Value.Date < DateTime.Today;
            var side = new StringBuilder();
            if (tasks > 0) side.Append("<span title=\"").Append(E("My open tasks")).Append("\">")
                .Append(E(tasks + " " + (tasks == 1 ? "task" : "tasks"))).Append("</span>");
            if (due.HasValue) side.Append("<span").Append(late ? " class=\"md-late\"" : "").Append(" title=\"").Append(E("Due date")).Append("\">")
                .Append(E("due " + Lang.Day(due.Value))).Append("</span>");
            if (d.Time)
            {
                var t = d.TodayOnProject.TryGetValue(c.Id, out var th) ? th : 0m;
                var total = d.TotalOnProject.TryGetValue(c.Id, out var tt) ? tt : 0m;
                side.Append("<span class=\"md-h-num\" title=\"").Append(E("My hours today / the project's total")).Append("\">")
                    .Append(E(H(t) + " / " + H(total))).Append("</span>");
            }
            Row(sb, (runningOn ? "run" : "") + (late ? " late" : ""), icon, Chip(SimpleStates.Of(c)), null, Go(App.Urls.Pages.Case_detail.Generate(c), c.Name),
                c.Company == null || (c.Name ?? "").Contains(c.Company.Name ?? "\u0000") ? "" : E(c.Company.Name), side.ToString(), acts.ToString());
        }
        Foot(sb);
        return true;
    }

    static string Num(int n, string url, string cls) =>
        n > 0 ? "<a class=\"md-in md-n " + cls + "\" href=\"" + E(Rel(url)) + "\">" + n + "</a>" : "<span class=\"md-n zero\">0</span>";

    static string Hn(decimal h) => "<span class=\"md-n" + (h > 0 ? "" : " zero") + "\">" + E(MyDayTeam.H(h)) + "</span>";

    static void Team(StringBuilder sb, AppDatabase db, IBusinessContext ctx, MyDayTeam.Data t)
    {
        Head(sb, "team", "Team", t.People.Count, null);
        sb.Append("<div class=\"md-trow md-thead\"><span></span>")
          .Append("<span>").Append(E("In progress")).Append("</span>")
          .Append("<span>").Append(E("Waiting")).Append("</span>")
          .Append("<span>").Append(E("Overdue")).Append("</span>")
          .Append("<span class=\"md-sep\"></span>")
          .Append("<span>").Append(E("Last work")).Append("</span>")
          .Append("<span>").Append(E("Today h")).Append("</span>")
          .Append("<span>").Append(E("Week h")).Append("</span>")
          .Append("<span>").Append(E("Month h")).Append("</span></div>");
        foreach (var e in t.People)
        {
            var l = t.Of(e);
            var running = l.Running != null;
            var forgotten = MyDayTeam.Forgotten(l.Running, DateTime.Now);
            sb.Append("<div class=\"md-trow").Append(running ? " run" : "").Append("\"><span class=\"md-main\"><span class=\"md-title\">")
              .Append(!running ? "" : forgotten ? Icon(GRun, "Running for more than 10 hours", "bad") : Icon(GRun, "Measuring now", "info"))
              .Append(Go(MyDayTeam.TasksUrl(e), e.Name)).Append("</span>");
            if (running)
            {
                var on = RunningOn(l.Running);
                if (forgotten) on = (on == "" ? "" : on + " · ") + MyDayTeam.Since(l.Running);
                sb.Append("<span class=\"md-meta").Append(forgotten ? " md-late" : "").Append("\">").Append(E(on)).Append("</span>");
            }
            var away = MyDayTeam.Absence(l);
            if (away != "") sb.Append("<span class=\"md-meta\">").Append(E(away)).Append("</span>");
            sb.Append("</span>")
              .Append(Num(l.InProgress, MyDayTeam.TasksUrl(e, "progress"), ""))
              .Append(Num(l.Waiting, MyDayTeam.TasksUrl(e, "waiting"), ""))
              .Append(Num(l.Overdue, MyDayTeam.TasksUrl(e, "late"), "bad"))
              .Append("<span class=\"md-sep\"></span>")
              .Append("<span class=\"md-n md-last\">").Append(E(MyDayTeam.LastWork(l))).Append("</span>")
              .Append(Hn(l.Today)).Append(Hn(l.Week)).Append(Hn(l.Month)).Append("</div>");
        }
        Foot(sb);
    }

    const string BaseCss = @"
.md{--md-ink:var(--jv-surface-primary-primaryText,#1d2433);--md-muted:var(--jv-surface-primary-secondaryText,#5b6475);--md-line:var(--jv-component-layout-borderColor,#e7e9ee);--md-card:var(--jv-component-layout-surface-background,#ffffff);--md-soft:var(--jv-color-secondary-main,#f2f4f7);--md-shadow:var(--jv-component-layout-surface-boxShadow,0 1px 3px 0 rgb(16 24 40 / 0.06),0 1px 2px -1px rgb(16 24 40 / 0.04));--md-pri:var(--jv-color-primary-main,#c2410c);--md-bad:var(--jv-color-danger-main,#e5484d);--md-info:var(--jv-color-info-main,#2563eb);--md-small:calc(var(--jv-component-datagrid-fontSize,.875rem) * .86);--md-strong:var(--jv-component-sectionheader-titleFontWeight,600);--md-gap:var(--jv-component-layout-elementGap,.5rem);--md-radius:var(--jv-component-layout-borderRadius,.75rem);--md-rowline:var(--jv-component-datagrid-row-borderColor,#eef0f3);--md-hover:var(--jv-component-datagrid-row-hoverBackground,#f6f8fb);--md-pv:var(--jv-component-datagrid-cell-paddingVertical,.5rem);--md-ph:var(--jv-component-datagrid-cell-paddingHorizontal,1rem);container-type:inline-size;font-family:inherit;font-size:var(--jv-component-datagrid-fontSize,.875rem);color:var(--jv-component-datagrid-color,var(--md-ink));margin-top:0}
.md a{color:inherit;text-decoration:none}
.md-sum{display:grid;grid-template-columns:repeat(auto-fit,minmax(130px,1fr));border-radius:var(--md-radius);background:var(--md-card);padding:0;margin:0;box-shadow:var(--jv-component-layout-surface-boxShadow)}
.md-fig{display:flex;flex-direction:column;justify-content:center;gap:2px;min-width:0;padding:.625rem 1rem;border-left:1px solid var(--md-line)}
.md-fig:first-child{border-left:0}
.md-fig-lbl{font-size:var(--md-small);font-weight:normal;color:var(--md-muted)}
.md-fig-num{font-family:var(--jv-font-heading,inherit);font-size:1.5rem;line-height:1.15;font-weight:600;letter-spacing:-.02em;font-variant-numeric:tabular-nums;white-space:nowrap}
.md-fig-sub{font-size:var(--md-small);color:var(--md-muted);overflow-wrap:anywhere}
.md-fig.zero .md-fig-num{color:var(--md-muted);opacity:.5;font-weight:500}
.md-fig.bad .md-fig-num{color:var(--md-bad)}
.md-fig.info .md-fig-num,.md-fig.run .md-fig-sub{color:var(--md-info)}
.md-sec{margin:var(--jv-component-sectionheader-marginTop,2rem) 0 0}
.md .md-h{display:flex;align-items:center;flex-wrap:wrap;gap:var(--jv-space-1,.25rem) var(--jv-space-4,1rem);margin:0 0 var(--md-gap);padding:var(--jv-component-sectionheader-paddingVertical,.5rem) var(--jv-component-sectionheader-paddingHorizontal,0);background:var(--jv-component-sectionheader-background,transparent);border-bottom:var(--jv-component-sectionheader-borderWidth,1px) solid var(--jv-component-sectionheader-borderColor,#e7e9ee);color:var(--jv-component-sectionheader-color,#5b6475);font-family:var(--jv-component-sectionheader-titleFont,inherit);font-size:var(--jv-component-sectionheader-titleFontSize,.8125rem);font-weight:var(--jv-component-sectionheader-titleFontWeight,600);line-height:1.3}
.md-count{font-family:var(--jv-font-body,inherit);font-size:var(--md-small);line-height:1.5;font-weight:var(--md-strong);padding:0 8px;border-radius:999px;background:var(--md-soft);color:var(--md-muted);font-variant-numeric:tabular-nums}
.md-hint{font-family:inherit;font-size:var(--jv-fontSize-md,.875rem);font-weight:300;text-transform:none;color:var(--jv-component-sectionheader-secondaryColor,#5b6475)}
.md-list{border-radius:var(--md-radius);background:var(--md-card);overflow:hidden;box-shadow:var(--jv-component-layout-surface-boxShadow)}
.md-row{position:relative;display:grid;grid-template-columns:24px 100px 76px minmax(0,1fr) auto auto;grid-template-areas:'ico state when main side acts';align-items:center;column-gap:12px;padding:var(--md-pv) var(--md-ph);box-sizing:border-box;border-top:1px solid var(--md-rowline)}
.md-row.nw{grid-template-columns:24px 100px minmax(0,1fr) auto auto;grid-template-areas:'ico state main side acts'}
.md-row:first-child{border-top:0}
.md-row:hover{background:var(--md-hover)}
.md-row.run{background:rgba(37,99,235,.07);background:color-mix(in srgb,var(--md-info) 8%,transparent)}
.md-row.run:hover{background:rgba(37,99,235,.13);background:color-mix(in srgb,var(--md-info) 14%,transparent)}
.md .md-ico{grid-area:ico;display:flex;align-items:center;justify-content:center;height:24px;color:var(--md-muted)}
.md .md-ico.info{color:var(--md-info)}
.md .md-ico.bad{color:var(--md-bad)}
.md .md-ico.new{color:var(--md-pri)}
.md .md-ico.req{color:var(--jv-color-success-darkest,#1f6e35)}
.md .md-ico.prop{color:var(--jv-color-warning-darkest,#8a4b00)}
.md-chip.req{color:var(--jv-color-success-darkest,#1f6e35);background:var(--jv-color-success-lightest,#e2f5e6)}
.md-chip.good{color:var(--jv-color-success-darkest,#1f6e35);background:var(--jv-color-success-lightest,#e2f5e6)}
.md .md-ico.good{color:var(--jv-color-success-darkest,#1f6e35)}
.md-chip.prop{color:var(--jv-color-warning-darkest,#8a4b00);background:var(--jv-color-warning-lightest,#fdf0d9)}
.md .md-ico.faint{opacity:.4}
.md a.md-ico{position:relative;z-index:1;border-radius:var(--jv-component-button-borderRadius,6px)}
.md a.md-ico:hover{background:var(--md-hover)}
.md-state{grid-area:state;min-width:0}
.md-when{grid-area:when;font-size:var(--md-small);color:var(--md-muted);font-variant-numeric:tabular-nums;white-space:nowrap}
.md-when small{display:block;font-size:var(--md-small)}
.md-row.late .md-when{color:var(--md-bad)}
.md-main{grid-area:main;min-width:0;display:flex;flex-direction:column;gap:2px}
.md-title{display:flex;align-items:center;gap:6px;font-weight:normal;overflow-wrap:anywhere}
.md-meta{font-size:var(--md-small);color:var(--md-muted);overflow-wrap:anywhere}
.md a.md-go::after{content:'';position:absolute;inset:0}
.md a.md-go:focus-visible{outline:none}
.md a.md-go:focus-visible::after{outline:2px solid var(--md-pri);outline-offset:-2px}
.md a.md-in,.md .md-act{position:relative;z-index:1}
.md-brief{margin:var(--md-gap) 0 0;padding:12px var(--md-ph);border-radius:var(--md-radius);background:var(--md-card);box-shadow:var(--md-shadow)}
.md-brief-h{display:flex;align-items:center;gap:6px;position:relative;font-size:var(--md-small);color:var(--md-muted);margin-bottom:4px}
.md-brief-h .md-i{width:16px;height:16px;-webkit-mask-size:16px 16px;mask-size:16px 16px;color:var(--md-info)}
.md-brief-t{line-height:1.5;max-width:75em}
.md-brief-t p{margin:0 0 6px}
.md-brief-t ul{margin:0 0 6px;padding-left:1.2em}
.md-brief-t li{margin:2px 0}
.md-brief-t a.md-in{color:var(--md-pri)}
.md .md-brief-x{margin-left:auto}
.md-brief-s{margin:0;font-size:var(--md-small);color:var(--md-muted)}
.md-brief-s.bad{color:var(--md-bad)}
.md .md-note{display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;overflow:hidden;line-height:1.35;color:var(--md-ink);font-size:var(--jv-component-datagrid-fontSize,.875rem);white-space:pre-line;overflow-wrap:anywhere;width:22em;max-width:28vw;text-align:left}
.md .md-state:has(.md-tags){display:flex;flex-wrap:wrap;align-items:center;gap:3px}
.md a.md-tags{display:inline-flex;flex-wrap:wrap;gap:3px;align-items:center}
.md .md-plus{font-size:var(--md-small);color:var(--md-muted);opacity:0;transition:opacity .15s}
.md-row:hover .md-plus,.md a.md-in:focus .md-plus{opacity:.8}
.md a,.md a:hover{text-decoration:none}
.md-side{grid-area:side;display:flex;align-items:center;justify-content:flex-end;gap:8px;white-space:nowrap;font-size:var(--md-small);color:var(--md-muted);font-variant-numeric:tabular-nums}
.md-h-num{font-weight:500;color:var(--md-ink)}
.md-late{color:var(--md-bad)}
a.md-fig:hover .md-fig-lbl{text-decoration:underline}
.md-chip{display:inline-block;white-space:nowrap;font-size:var(--md-small);line-height:1.6;font-weight:normal;padding:0 8px;border-radius:999px;background:var(--md-soft);color:var(--md-muted)}
.md-chip.bad{color:var(--jv-color-danger-darkest,#a3191e);background:var(--jv-color-danger-lightest,#fde2e1)}
.md-fig.ask .md-fig-num{color:var(--jv-color-warning-darkest,#8a4b00)}
.md-chip.info{color:var(--jv-color-info-darkest,#0b5cad);background:var(--jv-color-info-lightest,#e3f0fc)}
.md-chip.pri{color:var(--md-pri);background:rgba(194,65,12,.08);background:color-mix(in srgb,var(--md-pri) 10%,transparent)}
.md-acts{grid-area:acts;display:flex;align-items:center;gap:2px}
.md .md-act{display:inline-flex;align-items:center;justify-content:center;width:34px;height:34px;border-radius:var(--jv-component-button-borderRadius,8px);color:var(--md-muted)}
.md a.md-act:hover{color:var(--md-ink)}
.md a.md-act:focus-visible{outline:2px solid var(--md-pri);outline-offset:0}
.md .md-act.info{color:var(--md-info)}
.md .md-act.off{opacity:.3;cursor:not-allowed}
.md-trow{position:relative;display:grid;grid-template-columns:minmax(0,2fr) repeat(3,minmax(0,1fr)) 13px repeat(4,minmax(0,1fr));column-gap:8px;align-items:center;padding:var(--md-pv) var(--md-ph);border-top:1px solid var(--md-rowline);font-variant-numeric:tabular-nums}
.md-trow:first-child{border-top:0}
.md-trow .md-main{grid-area:auto}
.md-trow:not(.md-thead):hover{background:var(--md-hover)}
.md-trow.run{background:color-mix(in srgb,var(--md-info) 8%,transparent)}
.md-thead{font-size:var(--md-small);color:var(--md-muted);padding-top:6px;padding-bottom:6px}
.md-thead>span{text-align:right}
.md .md-n{text-align:right;padding:2px 0}
.md .md-n.zero{color:var(--md-muted);opacity:.5}
.md .md-n.bad{color:var(--md-bad);font-weight:500}
.md .md-last{white-space:nowrap}
.md a.md-n:hover{color:var(--md-pri)}
.md .md-title .md-ico{height:auto}
.md-sep{width:1px;align-self:stretch;justify-self:center;background:var(--md-line)}
.md-empty{margin:8px 4px;color:var(--md-muted)}
@container (max-width:640px){
.md{margin-top:0}
.md-sum{grid-template-columns:repeat(3,minmax(0,1fr));row-gap:var(--md-gap)}
.md-fig,.md-fig:first-child{padding:var(--md-pv) var(--md-ph);border-left:0}
.md-fig-sub{display:none}
.md-row,.md-row.nw{grid-template-columns:24px auto minmax(0,1fr);column-gap:8px;row-gap:4px}
.md-row{grid-template-areas:'ico state when' 'ico main main' 'ico side acts'}
.md-row.nw{grid-template-areas:'ico state state' 'ico main main' 'ico side acts'}
.md-state:empty{display:none}
.md-when:empty{display:none}
.md-side{justify-content:flex-start;flex-wrap:wrap;white-space:normal}
.md-acts{justify-self:end}
.md-trow{grid-template-columns:minmax(0,1fr) repeat(3,44px) 72px repeat(3,44px)}
.md-trow .md-sep{display:none}
}
";

    public const string Css = BaseCss + IconCss + TaskGrid.Css + ProjectsCss;

    const string IconCss = @"
.md .md-i{display:inline-block;width:20px;height:20px;flex:none;vertical-align:middle;background-color:currentColor;-webkit-mask-repeat:no-repeat;mask-repeat:no-repeat;-webkit-mask-position:center;mask-position:center;-webkit-mask-size:20px 20px;mask-size:20px 20px}
.md .i-check{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M5%2012l5%205l10%20-10'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M5%2012l5%205l10%20-10'/%3E%3C/svg%3E"")}
.md .i-x{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M18%206l-12%2012'/%3E%3Cpath%20d='M6%206l12%2012'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M18%206l-12%2012'/%3E%3Cpath%20d='M6%206l12%2012'/%3E%3C/svg%3E"")}
.md .i-player-play{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M7%204v16l13%20-8z'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M7%204v16l13%20-8z'/%3E%3C/svg%3E"")}
.md .i-player-pause{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M6%205m0%201a1%201%200%200%201%201%20-1h2a1%201%200%200%201%201%201v12a1%201%200%200%201%20-1%201h-2a1%201%200%200%201%20-1%20-1z'/%3E%3Cpath%20d='M14%205m0%201a1%201%200%200%201%201%20-1h2a1%201%200%200%201%201%201v12a1%201%200%200%201%20-1%201h-2a1%201%200%200%201%20-1%20-1z'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M6%205m0%201a1%201%200%200%201%201%20-1h2a1%201%200%200%201%201%201v12a1%201%200%200%201%20-1%201h-2a1%201%200%200%201%20-1%20-1z'/%3E%3Cpath%20d='M14%205m0%201a1%201%200%200%201%201%20-1h2a1%201%200%200%201%201%201v12a1%201%200%200%201%20-1%201h-2a1%201%200%200%201%20-1%20-1z'/%3E%3C/svg%3E"")}
.md .i-eye{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M10%2012a2%202%200%201%200%204%200a2%202%200%200%200%20-4%200'/%3E%3Cpath%20d='M21%2012c-2.4%204%20-5.4%206%20-9%206c-3.6%200%20-6.6%20-2%20-9%20-6c2.4%20-4%205.4%20-6%209%20-6c3.6%200%206.6%202%209%206'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M10%2012a2%202%200%201%200%204%200a2%202%200%200%200%20-4%200'/%3E%3Cpath%20d='M21%2012c-2.4%204%20-5.4%206%20-9%206c-3.6%200%20-6.6%20-2%20-9%20-6c2.4%20-4%205.4%20-6%209%20-6c3.6%200%206.6%202%209%206'/%3E%3C/svg%3E"")}
.md .i-mail-opened{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M3%209l9%206l9%20-6l-9%20-6l-9%206'/%3E%3Cpath%20d='M21%209v10a2%202%200%200%201%20-2%202h-14a2%202%200%200%201%20-2%20-2v-10'/%3E%3Cpath%20d='M3%2019l6%20-6'/%3E%3Cpath%20d='M15%2013l6%206'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M3%209l9%206l9%20-6l-9%20-6l-9%206'/%3E%3Cpath%20d='M21%209v10a2%202%200%200%201%20-2%202h-14a2%202%200%200%201%20-2%20-2v-10'/%3E%3Cpath%20d='M3%2019l6%20-6'/%3E%3Cpath%20d='M15%2013l6%206'/%3E%3C/svg%3E"")}
.md .i-mail{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M3%207a2%202%200%200%201%202%20-2h14a2%202%200%200%201%202%202v10a2%202%200%200%201%20-2%202h-14a2%202%200%200%201%20-2%20-2v-10z'/%3E%3Cpath%20d='M3%207l9%206l9%20-6'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M3%207a2%202%200%200%201%202%20-2h14a2%202%200%200%201%202%202v10a2%202%200%200%201%20-2%202h-14a2%202%200%200%201%20-2%20-2v-10z'/%3E%3Cpath%20d='M3%207l9%206l9%20-6'/%3E%3C/svg%3E"")}
.md .i-file-invoice{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M14%203v4a1%201%200%200%200%201%201h4'/%3E%3Cpath%20d='M17%2021h-10a2%202%200%200%201%20-2%20-2v-14a2%202%200%200%201%202%20-2h7l5%205v11a2%202%200%200%201%20-2%202z'/%3E%3Cpath%20d='M9%207l1%200'/%3E%3Cpath%20d='M9%2013l6%200'/%3E%3Cpath%20d='M13%2017l2%200'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M14%203v4a1%201%200%200%200%201%201h4'/%3E%3Cpath%20d='M17%2021h-10a2%202%200%200%201%20-2%20-2v-14a2%202%200%200%201%202%20-2h7l5%205v11a2%202%200%200%201%20-2%202z'/%3E%3Cpath%20d='M9%207l1%200'/%3E%3Cpath%20d='M9%2013l6%200'/%3E%3Cpath%20d='M13%2017l2%200'/%3E%3C/svg%3E"")}
.md .i-bell{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M10%205a2%202%200%201%201%204%200a7%207%200%200%201%204%206v3a4%204%200%200%200%202%203h-16a4%204%200%200%200%202%20-3v-3a7%207%200%200%201%204%20-6'/%3E%3Cpath%20d='M9%2017v1a3%203%200%200%200%206%200v-1'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M10%205a2%202%200%201%201%204%200a7%207%200%200%201%204%206v3a4%204%200%200%200%202%203h-16a4%204%200%200%200%202%20-3v-3a7%207%200%200%201%204%20-6'/%3E%3Cpath%20d='M9%2017v1a3%203%200%200%200%206%200v-1'/%3E%3C/svg%3E"")}
.md .i-rotate{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M19.95%2011a8%208%200%201%200%20-.5%204m.5%205v-5h-5'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M19.95%2011a8%208%200%201%200%20-.5%204m.5%205v-5h-5'/%3E%3C/svg%3E"")}
.md .i-send{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M10%2014l11%20-11'/%3E%3Cpath%20d='M21%203l-6.5%2018a.55%20.55%200%200%201%20-1%200l-3.5%20-7l-7%20-3.5a.55%20.55%200%200%201%200%20-1l18%20-6.5'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M10%2014l11%20-11'/%3E%3Cpath%20d='M21%203l-6.5%2018a.55%20.55%200%200%201%20-1%200l-3.5%20-7l-7%20-3.5a.55%20.55%200%200%201%200%20-1l18%20-6.5'/%3E%3C/svg%3E"")}
.md .i-message-2{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M8%209h8'/%3E%3Cpath%20d='M8%2013h6'/%3E%3Cpath%20d='M9%2018h-3a3%203%200%200%201%20-3%20-3v-8a3%203%200%200%201%203%20-3h12a3%203%200%200%201%203%203v8a3%203%200%200%201%20-3%203h-3l-3%203l-3%20-3z'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M8%209h8'/%3E%3Cpath%20d='M8%2013h6'/%3E%3Cpath%20d='M9%2018h-3a3%203%200%200%201%20-3%20-3v-8a3%203%200%200%201%203%20-3h12a3%203%200%200%201%203%203v8a3%203%200%200%201%20-3%203h-3l-3%203l-3%20-3z'/%3E%3C/svg%3E"")}
.md .i-bulb{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M3%2012h1m8%20-9v1m8%208h1m-15.4%20-6.4l.7%20.7m12.1%20-.7l-.7%20.7'/%3E%3Cpath%20d='M9%2016a5%205%200%201%201%206%200a3.5%203.5%200%200%200%20-1%203a2%202%200%200%201%20-4%200a3.5%203.5%200%200%200%20-1%20-3'/%3E%3Cpath%20d='M9.7%2017l4.6%200'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M3%2012h1m8%20-9v1m8%208h1m-15.4%20-6.4l.7%20.7m12.1%20-.7l-.7%20.7'/%3E%3Cpath%20d='M9%2016a5%205%200%201%201%206%200a3.5%203.5%200%200%200%20-1%203a2%202%200%200%201%20-4%200a3.5%203.5%200%200%200%20-1%20-3'/%3E%3Cpath%20d='M9.7%2017l4.6%200'/%3E%3C/svg%3E"")}
.md .i-clock{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M3%2012a9%209%200%201%200%2018%200a9%209%200%200%200%20-18%200'/%3E%3Cpath%20d='M12%207v5l3%203'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M3%2012a9%209%200%201%200%2018%200a9%209%200%200%200%20-18%200'/%3E%3Cpath%20d='M12%207v5l3%203'/%3E%3C/svg%3E"")}
.md .i-user{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M8%207a4%204%200%201%200%208%200a4%204%200%200%200%20-8%200'/%3E%3Cpath%20d='M6%2021v-2a4%204%200%200%201%204%20-4h4a4%204%200%200%201%204%204v2'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M8%207a4%204%200%201%200%208%200a4%204%200%200%200%20-8%200'/%3E%3Cpath%20d='M6%2021v-2a4%204%200%200%201%204%20-4h4a4%204%200%200%201%204%204v2'/%3E%3C/svg%3E"")}
.md .i-users{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M5%207a4%204%200%201%200%208%200a4%204%200%201%200%20-8%200'/%3E%3Cpath%20d='M3%2021v-2a4%204%200%200%201%204%20-4h4a4%204%200%200%201%204%204v2'/%3E%3Cpath%20d='M16%203.13a4%204%200%200%201%200%207.75'/%3E%3Cpath%20d='M21%2021v-2a4%204%200%200%200%20-3%20-3.85'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%20%3E%3Cpath%20stroke='none'%20d='M0%200h24v24H0z'%20fill='none'/%3E%3Cpath%20d='M5%207a4%204%200%201%200%208%200a4%204%200%201%200%20-8%200'/%3E%3Cpath%20d='M3%2021v-2a4%204%200%200%201%204%20-4h4a4%204%200%200%201%204%204v2'/%3E%3Cpath%20d='M16%203.13a4%204%200%200%201%200%207.75'/%3E%3Cpath%20d='M21%2021v-2a4%204%200%200%200%20-3%20-3.85'/%3E%3C/svg%3E"")}
";
}
