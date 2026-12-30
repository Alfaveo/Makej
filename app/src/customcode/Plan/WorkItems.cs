namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class WorkItems
{

    public static List<WorkItemState> StatesInOrder() => new List<WorkItemState>
        { WorkItemState.OPEN, WorkItemState.IN_PROGRESS, WorkItemState.DONE, WorkItemState.WAITING, WorkItemState.DISMISSED };

    public static bool IsOpen(WorkItemState s) => s == WorkItemState.OPEN || s == WorkItemState.IN_PROGRESS || s == WorkItemState.WAITING;

    public static bool IsOpen(WorkItem w) => w != null && IsOpen(w.State);

    public static bool IsWork(WorkItem w) => w != null && w.Kind == WorkItemKind.WORK;

    public static IQueryable<WorkItem> OpenWork(IQueryable<WorkItem> set)
    {
        var work = WorkItemKind.WORK;
        var a = WorkItemState.OPEN; var b = WorkItemState.IN_PROGRESS; var c = WorkItemState.WAITING;
        return set.Where(x => x.Kind == work && (x.State == a || x.State == b || x.State == c));
    }

    public static IQueryable<WorkItem> Visible(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set)
    {
        var work = WorkItemKind.WORK;
        var q = WorkItemInbox.InTenant(db, ctx, set).Where(x => x.Kind == work);
        if (TenantContext.IsTechnical(ctx) || Access.SeesAll(db, ctx)) return q;
        var ids = Scope.Projects(db, ctx, db.CaseSet).Select(p => p.Id).ToList();
        var user = ctx.User;
        return q.Where(x => (x.Case != null && ids.Contains(x.Case.Id)) || (x.Assignee != null && x.Assignee.Account == user) || x.CoOwnerPeople.Any(e => e.Account == user));
    }

    public static IQueryable<WorkItem> Mine(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set)
    {
        var user = ctx.User;
        var q = OpenWork(set);
        if (!TenantContext.IsTechnical(ctx))
        {
            var ids = Scope.MyTenantIds(db, user);
            q = q.Where(x => ids.Contains(x.Tenant.Id));
        }
        return q.Where(x => (x.Assignee != null && x.Assignee.Account == user) || x.CoOwnerPeople.Any(e => e.Account == user))
            .OrderBy(x => x.DueDate);
    }

    public static List<WorkItem> WaitingFor(AppDatabase db, IBusinessContext ctx)
    {
        var mine = Mine(db, ctx, db.WorkItemSet).ToList();
        return mine.SelectMany(m => m.DependsOn ?? new List<WorkItem>()).Where(IsOpen).Distinct().OrderBy(x => x.DueDate).ToList();
    }

    public static List<WorkItem> HandingOver(AppDatabase db, IBusinessContext ctx)
    {
        var mine = Mine(db, ctx, db.WorkItemSet).ToList();
        var ids = mine.Select(m => m.Id).ToHashSet();
        if (ids.Count == 0) return new List<WorkItem>();
        var caseIds = mine.Where(m => m.Case != null).Select(m => m.Case.Id).Distinct().ToList();
        return OpenWork(db.WorkItemSet).Where(x => x.Case != null && caseIds.Contains(x.Case.Id)).ToList()
            .Where(x => !ids.Contains(x.Id) && (x.DependsOn ?? new List<WorkItem>()).Any(d => ids.Contains(d.Id)))
            .OrderBy(x => x.DueDate).ToList();
    }

    public static bool CanCreate(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w == null) return false;
        if (!IsWork(w)) return false;
        if (!Access.Can(ctx, db, Permission.PlanWrite) || !Access.CanWrite(db, ctx)) return false;
        return w.Case == null || Scope.CanView(db, ctx, w.Case);
    }

    public static bool CanCreateAny(AppDatabase db, IBusinessContext ctx) =>
        Access.Can(ctx, db, Permission.PlanWrite) && Access.CanWrite(db, ctx);

    public static IEnumerable<Case> CreatableProjects(AppDatabase db, IBusinessContext ctx) =>
        !CanCreateAny(db, ctx) ? new List<Case>() :
            Scope.Projects(db, ctx, db.CaseSet).ToList().Where(c => MeetingCases.IsOpen(c) && Scope.CanView(db, ctx, c))
                .OrderBy(c => c.Name).ToList();

    public static Case OnlyProjectOf(AppDatabase db, IBusinessContext ctx, Company company)
    {
        if (company == null) return null;
        var cid = company.Id;
        var own = CreatableProjects(db, ctx).Where(c => (c.Company != null && c.Company.Id == cid) || (c.Product?.Company != null && c.Product.Company.Id == cid)).Take(2).ToList();
        return own.Count == 1 ? own[0] : null;
    }

    public static bool CanUpdate(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w != null && (!IsWork(w) ? CanEdit(db, ctx, w) : IsOpen(w) && CanEdit(db, ctx, w));

    public static bool CanEdit(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w == null) return false;
        if (!IsWork(w)) return w.State == WorkItemState.OPEN && WorkItemInbox.CanAct(db, ctx, w);
        if (!Access.CanWrite(db, ctx)) return false;

        if (TenantContext.IsTechnical(ctx)) return TenantContext.PayloadOf(ctx) == null || Scope.InCurrentTenant(db, ctx, w);
        var user = ctx.User;
        var mine = (w.Assignee != null && w.Assignee.Account == user) || (w.CoOwnerPeople != null && w.CoOwnerPeople.Any(e => e != null && e.Account == user));

        if (!Scope.InCurrentTenant(db, ctx, w)) return mine && w.Tenant != null && TenantContext.IsMember(db, user, w.Tenant);
        return mine || Access.Can(ctx, db, Permission.PlanWrite);
    }

    [ThreadStatic] public static bool Importing;

    public static WorkItemShift Shift(AppDatabase db, WorkItem w, DateTime? newDate, string reason, string source = "HUMAN", DateTime? recordedOn = null, AiCallLog aiCall = null)
    {
        if (w == null) throw new BusinessException("No task.");
        var from = w.DueDate?.Date;
        var to = newDate?.Date;
        if (from == to) return null;
        if (!w.OriginalDueDate.HasValue && from.HasValue) w.OriginalDueDate = from;
        var on = (recordedOn ?? DateTime.Today).Date;
        var shift = new WorkItemShift
        {
            WorkItem = w,
            Tenant = w.Tenant,
            IsoYear = PlanCalendar.IsoYear(on),
            IsoWeek = PlanCalendar.IsoWeek(on),
            FromDate = from,
            ToDate = to,
            Reason = (reason ?? "").Trim(),
            Source = source ?? "HUMAN",
            AiCall = aiCall,
        };
        db.WorkItemShiftSet.Add(shift);
        w.DueDate = to;
        return shift;
    }

    public static WorkItemShift ShiftWeeks(AppDatabase db, WorkItem w, int weeks, string reason, string source = "HUMAN")
    {
        if (w == null) throw new BusinessException("No task.");
        if (weeks == 0) throw new BusinessException("Choose by how many weeks.");
        var due = w.DueDate ?? DateTime.Today;
        return Shift(db, w, PlanCalendar.ShiftWeeks(due, weeks), reason, source);
    }

    public static void SetState(AppDatabase db, IBusinessContext ctx, WorkItem w, WorkItemState state, string note, string source = "HUMAN", string closedBy = null, Employee closedByPerson = null)
    {
        if (w == null) throw new BusinessException("No task.");
        if (!IsWork(w)) throw new BusinessException("Only a work task has these states; a decision is done or dismissed.");
        if (state == WorkItemState.DISMISSED && string.IsNullOrWhiteSpace(note)) throw new BusinessException("Write why the task is canceled.");
        WorkItemHistory.Record(db, ctx, w, w.State, state, note, source, closedBy, closedByPerson);
        if (w.State != state) Recorded[w.Id] = DateTime.UtcNow;
        w.State = state;
        PersonalTasks.ProgressByState(w, state);
        if (!string.IsNullOrWhiteSpace(note)) w.StatusNote = note.Trim();
        if (state == WorkItemState.DONE || state == WorkItemState.DISMISSED)
        {
            w.ClosedAt = DateTime.Now;
            w.ClosedBy = !string.IsNullOrWhiteSpace(closedBy) ? closedBy.Trim() : ctx?.User?.Name ?? "Makej";
            if (state == WorkItemState.DISMISSED) w.Reason = note?.Trim() ?? "";
        }
        else { w.ClosedAt = null; w.ClosedBy = ""; }
        if (state != WorkItemState.WAITING) { w.WaitingKind = WaitingKind.NONE; }
    }

    public static void StateSetByImport(WorkItem w) { if (w != null && w.Id != Guid.Empty) Recorded[w.Id] = DateTime.UtcNow; }

    [ThreadStatic] static Dictionary<Guid, DateTime> recorded;
    static Dictionary<Guid, DateTime> Recorded => recorded ??= new Dictionary<Guid, DateTime>();

    public static void StateEdited(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w == null || !IsWork(w)) return;
        if (Recorded.Remove(w.Id, out var at) && (DateTime.UtcNow - at).TotalMinutes < 10) return;
        var id = w.Id;
        var lastCode = db.WorkItemEventSet.Where(x => x.WorkItem.Id == id).OrderByDescending(x => x.At).Select(x => x.To).FirstOrDefault() ?? "";
        var from = WorkItemState.AllEntries.FirstOrDefault(x => x.Code == lastCode);
        if (from == w.State) return;
        var state = w.State;
        WorkItemHistory.Record(db, ctx, w, from, state, state == WorkItemState.DISMISSED ? w.StatusNote : "", "HUMAN");
        PersonalTasks.ProgressByState(w, state);
        if (state == WorkItemState.DONE || state == WorkItemState.DISMISSED)
        {
            if (w.ClosedAt == null) w.ClosedAt = DateTime.Now;
            if (string.IsNullOrWhiteSpace(w.ClosedBy)) w.ClosedBy = ctx?.User?.Name ?? "Makej";
            if (state == WorkItemState.DISMISSED) w.Reason = (w.StatusNote ?? "").Trim();
        }
        else { w.ClosedAt = null; w.ClosedBy = ""; }
        if (state != WorkItemState.WAITING) w.WaitingKind = WaitingKind.NONE;
    }

    public static string CoOwnerIds(WorkItem w) =>
        string.Join(",", (w?.CoOwnerPeople ?? new List<Employee>()).Where(e => e != null).Select(e => e.Id.ToString()).OrderBy(x => x));

    public static void CoOwnersChanged(AppDatabase db, WorkItem w, string actorId, string actorName)
    {
        if (w == null) return;
        var told = new HashSet<string>((w.CoOwnersNotified ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries));
        var current = (w.CoOwnerPeople ?? new List<Employee>()).Where(e => e != null).Select(e => e.Id.ToString()).ToHashSet();
        foreach (var e in (w.CoOwnerPeople ?? new List<Employee>()).Where(e => e != null && !told.Contains(e.Id.ToString())).ToList())
        {
            var result = "";
            try { result = TaskNotices.Assigned(db, w, e, true, actorId, actorName); }
            catch (Exception ex) { App.Log.Warning($"[Notice] co-owner of {w.Code}: {ex.Message}"); }

            if (result != "off") told.Add(e.Id.ToString());
        }
        w.CoOwnersNotified = string.Join(",", told.Where(current.Contains).OrderBy(x => x));
    }

    public static bool CoOwnerTold(WorkItem w, Guid personId) =>
        (w?.CoOwnersNotified ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Contains(personId.ToString());

    public static void MarkCoOwnerTold(WorkItem w, Guid personId)
    {
        if (w == null || CoOwnerTold(w, personId)) return;
        var ids = (w.CoOwnersNotified ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        ids.Add(personId.ToString());
        w.CoOwnersNotified = string.Join(",", ids.OrderBy(x => x));
    }

    public static string Responsible(WorkItem w)
    {
        if (w == null) return "";
        var people = new List<Employee>();
        if (w.Assignee != null) people.Add(w.Assignee);
        people.AddRange((w.CoOwnerPeople ?? new List<Employee>()).Where(e => e != null && (w.Assignee == null || e.Id != w.Assignee.Id)).OrderBy(e => e.Name));
        return string.Join(", ", people.Select(Initials));
    }

    public static string Initials(Employee e) => string.IsNullOrWhiteSpace(e?.ShortName) ? InitialsOf(e?.Name) : e.ShortName;

    public static string InitialsOf(string name) =>
        string.Concat((name ?? "").Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries).Select(p => char.ToUpperInvariant(p[0])));

    public static string SourceLabel(string code)
    {
        switch ((code ?? "").Trim().ToUpperInvariant())
        {
            case "HUMAN": return App.Translations.UiSourceHuman;
            case "AI": return App.Translations.UiSourceAi;
            case "IMPORT": return App.Translations.UiSourceImport;
            case "SYSTEM": return App.Translations.UiSourceSystem;
            case "PRODUCT": return App.Translations.UiSourceProduct;
            case "ERP": return App.Translations.UiSourceErp;
            case "PORTAL": return App.Translations.UiSourcePortal;
            case "MEETING": return App.Translations.UiSourceMeeting;
            case "MANUAL": return App.Translations.UiSourceManual;
            case "MAIL": return App.Translations.UiSourceMail;
            case "FOLLOW_UP": return App.Translations.UiSourceFollowUp;
            case "CLOSEVEO": return App.Translations.UiSourceCloseveo;
            case "AGENT": return App.Translations.UiSourceAgent;
            default: return code ?? "";
        }
    }

    public static WorkItem RelatedTask(AppDatabase db, WorkItem alert)
    {
        if (alert == null || IsWork(alert) || string.IsNullOrEmpty(alert.Key)) return null;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(alert.Key, "[0-9a-fA-F]{32}"))
        {
            if (!Guid.TryParseExact(m.Value, "N", out var id)) continue;
            var w = db.WorkItemSet.Where(x => x.Id == id).ToList().FirstOrDefault();
            if (w != null && IsWork(w)) return w;
        }
        return null;
    }

    public static string PriorityLabel(AppDatabase db, Tenant tenant, Priority p)
    {
        if (p == null) return "";
        var pid = p.Id;
        var own = TenantConfig.Of(tenant, db.PriorityLabelSet).Where(x => x.Priority.Id == pid).Select(x => x.Label).FirstOrDefault();
        return string.IsNullOrWhiteSpace(own) ? p.Name : own;
    }

    public static string CodePrefix(AppDatabase db, Case c)
    {
        if (c == null) return "U";
        var cid = c.Id;
        var best = db.WorkItemSet.Where(x => x.Case.Id == cid && x.Code != null && x.Code != "").Select(x => x.Code).ToList()
            .Select(x => new string(x.TakeWhile(char.IsLetter).ToArray()))
            .Where(x => x.Length > 0 && x.Length <= 4)
            .GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        return string.IsNullOrEmpty(best) ? "U" : best;
    }

    public static string NextCode(AppDatabase db, Case c, string prefix)
    {
        prefix = string.IsNullOrWhiteSpace(prefix) ? "U" : prefix.Trim();
        if (c == null) return prefix + "1";
        var cid = c.Id;
        var codes = db.WorkItemSet.Where(x => x.Case.Id == cid && x.Code.StartsWith(prefix)).Select(x => x.Code).ToList();
        var max = codes.Select(x => int.TryParse(x.Substring(prefix.Length), out var n) ? n : 0).DefaultIfEmpty(0).Max();
        return prefix + (max + 1);
    }
}

public static class MyWork
{
    public static string Bucket(WorkItem w)
    {
        var d = w?.DueDate?.Date; var today = DateTime.Today;
        if (!d.HasValue) return "Later";
        if (d.Value <= today) return d.Value < today ? "Overdue" : "Today";
        return d.Value <= Load.Monday(today).AddDays(6) ? "This week" : "Later";
    }

    public static DateTime WeekEnd(DateTime today) => Load.Monday(today).AddDays(6);

    public static string Block(bool inProgress, DateTime start, DateTime today)
    {
        if (inProgress || start.Date <= WeekEnd(today)) return "now";
        return start.Date <= today.AddDays(28) ? "next" : "";
    }

    public static IQueryable<WorkItem> MyBlock(AppDatabase db, IBusinessContext ctx, string block)
    {
        var today = DateTime.Today;
        return WorkItems.Mine(db, ctx, db.WorkItemSet).ToList()
            .Where(w => Block(w.State == WorkItemState.IN_PROGRESS, ProjectPlan.StartOf(w), today) == block)
            .OrderBy(w => block == "now" ? ProjectPlan.EndOf(w) : ProjectPlan.StartOf(w)).ThenBy(ActionList.CodeSort)
            .AsQueryable();
    }

    public static decimal Hours(WorkItem w)
    {
        if (w == null) return 0m;
        if (w.EstimatedHours > 0m) return w.EstimatedHours;
        if (w.EstimateDays > 0m) return w.EstimateDays * 8m;
        return TenantModules.SizeHours(w.Tenant ?? w.Case?.Tenant, w.EstimateSize);
    }

    public static string When(WorkItem w)
    {
        if (w == null) return "";
        var start = ProjectPlan.StartOf(w);
        var end = ProjectPlan.EndOf(w);
        var dates = !w.StartDate.HasValue || start.Date == end.Date ? Lang.Date(end) : $"{Lang.Day(start)} – {Lang.Date(end)}";
        return dates + (Hours(w) > 0 ? $" · {Hours(w):0.#} h" : "");
    }

    public const string LevelLate = "overdue", LevelNoSlack = "no slack", LevelInProgress = "in progress", LevelWaiting = "waiting", LevelToStart = "to start";

    public static string Level(WorkItem w)
    {
        if (w == null) return "";
        if (ProjectPlan.EndOf(w) < DateTime.Today) return LevelLate;
        if (w.Critical) return LevelNoSlack;
        if (w.State == WorkItemState.IN_PROGRESS) return LevelInProgress;
        if (w.State == WorkItemState.WAITING) return LevelWaiting;
        return LevelToStart;
    }

    public static string LevelText(WorkItem w)
    {
        var level = Level(w);
        return (level switch
        {
            LevelLate => "overdue", LevelNoSlack => "no slack", LevelInProgress => "in progress", LevelWaiting => "waiting", LevelToStart => "to start", _ => level,
        });
    }

    public static string OvertimeText(AppDatabase db, IBusinessContext ctx)
    {
        var c = db.ActivitySet.Where(x => x.Employee.Account == ctx.User && x.ActivityStatus == ActivityStatus.START).ToList().Select(x => x.Case).FirstOrDefault();
        return c == null ? "" : string.Format(App.Translations.UiOvertimeProject, c.Name, c.EstimatedHours, c.ActualHours);
    }

    public static string Subtitle(AppDatabase db, IBusinessContext ctx)
    {
        var me = TenantContext.EmployeeOf(db, ctx);
        var parts = new List<string>();
        if (me != null) { parts.Add(me.Name); if (me.Discipline != null) parts.Add(me.Discipline.Name); }
        parts.Add(Lang.Date(DateTime.Today));
        if (TenantModules.OnCurrent(db, ctx, TenantModule.Time)) parts.Add(string.Format(App.Translations.UiHoursThisWeek, Math.Round(Utils.HoursThisWeek(db.ActivitySet, ctx), 2)));

        var tenant = TenantContext.Current(db, ctx);
        if (tenant != null) parts.Add(tenant.Name);
        return string.Join(" · ", parts);
    }

    public static List<Guid> Led(AppDatabase db, IBusinessContext ctx)
    {
        var user = ctx.User; var resolved = CaseStatus.RESOLVED; var canceled = CaseStatus.CANCELED; var rejected = CaseStatus.REJECTED;
        return Scope.Projects(db, ctx, db.CaseSet).Where(c => (c.Owner.Account == user || c.Deputy.Account == user) && c.Status != resolved && c.Status != canceled && c.Status != rejected).Select(c => c.Id).ToList();
    }

    public static IQueryable<WorkItem> LeaderLate(AppDatabase db, IBusinessContext ctx)
    {
        var ids = Led(db, ctx); var today = DateTime.Today;
        return WorkItems.OpenWork(db.WorkItemSet).Where(w => w.Case != null && ids.Contains(w.Case.Id) && w.DueDate != null && w.DueDate < today)
            .OrderBy(w => w.DueDate);
    }

    public static int WeeksBetween(DateTime a, DateTime b) => (int)Math.Round((Load.Monday(b) - Load.Monday(a)).TotalDays / 7.0);

    public static string LateBy(bool cs, DateTime? due, DateTime today) => due.HasValue ? LateBy(cs, due.Value, today) : "";

    public static string LateBy(bool cs, DateTime due, DateTime today)
    {
        var w = WeeksBetween(due, today);
        return w > 0 ? w + WeeksUnit(cs) : (int)(today.Date - due.Date).TotalDays + " d";
    }

    static string WeeksUnit(bool cs) => " wk";

    public static string KtDate(DateTime? d) => d.HasValue ? $"{Lang.Week(d.Value)} ({Lang.Day(d.Value)})" : "";

    public static IQueryable<WorkItemShift> LeaderShifts(AppDatabase db, IBusinessContext ctx)
    {
        var ids = Led(db, ctx);
        var all = db.WorkItemShiftSet.Where(s => s.WorkItem.Case != null && ids.Contains(s.WorkItem.Case.Id)).ToList();
        if (all.Count == 0) return all.AsQueryable();
        var last = all.Max(s => s.IsoYear * 100 + s.IsoWeek);
        return all.Where(s => s.IsoYear * 100 + s.IsoWeek == last).OrderBy(s => ActionList.CodeSort(s.WorkItem)).AsQueryable();
    }

    public static string LeaderShiftsLine(AppDatabase db, IBusinessContext ctx)
    {
        var list = LeaderShifts(db, ctx).ToList();
        if (list.Count == 0) return "";
        var s = list[0]; var now = PlanCalendar.IsoWeek(DateTime.Today); var year = PlanCalendar.IsoYear(DateTime.Today);
        if (!Lang.Cs)
        {
            var whenEn = s.IsoWeek == now && s.IsoYear == year ? $"this week (CW{now})" : $"last in CW{s.IsoWeek} (today is CW{now}, no later moves recorded)";
            return $"Moves of the due dates recorded {whenEn}: {list.Count}, {list.Sum(ShiftWeeks)} wk in total.";
        }
        var when = s.IsoWeek == now && s.IsoYear == year ? $"this week (W{now})" : $"in W{s.IsoWeek} (current week W{now}, no more recent changes)";
        return $"Due date changes {when}: {list.Count}, totaling {list.Sum(ShiftWeeks)} weeks.";
    }

    public static int ShiftWeeks(WorkItemShift s) => s?.FromDate != null && s.ToDate != null ? WeeksBetween(s.FromDate.Value, s.ToDate.Value) : 0;

    public static string ShiftBy(bool cs, WorkItemShift s)
    {
        var w = ShiftWeeks(s);
        return (w > 0 ? "+" : "") + w + WeeksUnit(cs);
    }

    public static string ShiftBy(WorkItemShift s) => ShiftBy(Lang.Cs, s);

    public static IQueryable<Case> CasesWithoutTasks(AppDatabase db, IBusinessContext ctx)
    {
        var user = ctx.User; var work = WorkItemKind.WORK; var open = CaseStatus.OPEN; var testing = CaseStatus.TESTING; var nw = CaseStatus.NEW;
        return Scope.Projects(db, ctx, db.CaseSet)
            .Where(c => (c.Owner.Account == user || c.Deputy.Account == user) && (c.Status == open || c.Status == testing || c.Status == nw) && !db.WorkItemSet.Any(w => w.Case.Id == c.Id && w.Kind == work));
    }
}
