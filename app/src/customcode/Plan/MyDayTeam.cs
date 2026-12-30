namespace AppNow.Platform.Packages.Makej.ai;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public static class MyDayTeam
{

    public const double ForgottenHours = 10;

    public sealed class Line
    {
        public Activity Running;
        public int InProgress, Waiting, Overdue;
        public decimal Today, Week, Month;

        public DateTime? LastWork;

        public Vacation Absence;

        public List<string> TodayProjects = new List<string>();
    }

    public sealed class Data
    {
        public List<Employee> People = new List<Employee>();
        public Dictionary<Guid, Line> Lines = new Dictionary<Guid, Line>();
        public Line Of(Employee e) => e != null && Lines.TryGetValue(e.Id, out var l) ? l : new Line();
    }

    sealed class Cached { public DateTime At; public object Key; public Data Value; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IBusinessContext, Cached> Cache = new System.Runtime.CompilerServices.ConditionalWeakTable<IBusinessContext, Cached>();

    public static bool Show(AppDatabase db, IBusinessContext ctx) => MyDayFocus.Full(db, ctx) && Access.IsManager(db, ctx);

    public static bool ShowActivities(AppDatabase db, IBusinessContext ctx) =>
        TenantModules.OnCurrent(db, ctx, TenantModule.Time) && SeesTeam(db, ctx);

    static bool SeesTeam(AppDatabase db, IBusinessContext ctx) => Access.IsManager(db, ctx) || Access.SeesAll(db, ctx);

    public static Data Load(AppDatabase db, IBusinessContext ctx)
    {
        var tenant = TenantContext.Current(db, ctx);
        var key = (tenant?.Id, DateTime.Today);
        if (ctx != null && Cache.TryGetValue(ctx, out var hit) && Equals(hit.Key, key) && (DateTime.UtcNow - hit.At).TotalSeconds < 2) return hit.Value;

        var d = new Data();
        if (SeesTeam(db, ctx))
        {
            var active = Scope.ActiveEmployees(db, ctx, db.EmployeeSet).ToList();
            foreach (var p in active) d.Lines[p.Id] = new Line();

            d.People = active.Where(e => !AgentApi.IsAgent(e)).OrderBy(e => e.Name ?? "").ToList();

            var today = DateTime.Today;
            var tomorrow = today.AddDays(1);
            var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            var month = new DateTime(today.Year, today.Month, 1);
            var from = monday < month ? monday : month;
            var now = DateTime.Now;

            var tasks = WorkItems.OpenWork(WorkItems.Visible(db, ctx, db.WorkItemSet)).Where(w => w.Assignee != null).ToList();
            foreach (var w in tasks)
            {
                if (!d.Lines.TryGetValue(w.Assignee.Id, out var l)) continue;
                if (w.State == WorkItemState.IN_PROGRESS) l.InProgress++;
                if (w.State == WorkItemState.WAITING) l.Waiting++;
                if (w.DueDate.HasValue && w.DueDate.Value.Date < today) l.Overdue++;
            }

            var start = ActivityStatus.START;
            var logs = Scope.Activities(db, ctx, db.ActivitySet)
                .Where(a => a.DateStart >= from || a.ActivityStatus == start).ToList();
            foreach (var a in logs)
            {
                if (a.Employee == null || !d.Lines.TryGetValue(a.Employee.Id, out var l)) continue;
                var running = a.ActivityStatus == ActivityStatus.START;
                if (running && (l.Running == null || a.DateStart > l.Running.DateStart)) l.Running = a;
                if (l.LastWork == null || a.DateStart > l.LastWork.Value) l.LastWork = a.DateStart;
                var day = a.DateStart.Date;
                if (running)
                {

                    l.Today += RunningPart(a, today, now);
                    l.Week += RunningPart(a, monday, now);
                    l.Month += RunningPart(a, month, now);
                }
                else
                {
                    if (day >= today && day < tomorrow) l.Today += a.Hours;
                    if (day >= monday) l.Week += a.Hours;
                    if (day >= month) l.Month += a.Hours;
                }
                if (((day >= today && day < tomorrow) || running) && a.Case != null && !l.TodayProjects.Contains(a.Case.Name ?? "")) l.TodayProjects.Add(a.Case.Name ?? "");
            }

            var acts = Scope.Activities(db, ctx, db.ActivitySet);
            foreach (var p in d.People)
            {
                var l = d.Lines[p.Id];
                if (l.LastWork != null) continue;
                var pid = p.Id;
                l.LastWork = acts.Where(a => a.Employee.Id == pid && a.DateStart < from).Select(a => (DateTime?)a.DateStart).Max();
            }

            var weekEnd = monday.AddDays(7);
            var absences = Scope.Vacations(db, ctx, db.VacationSet).Where(v => v.DateTo >= today && v.DateFrom < weekEnd).ToList();
            foreach (var v in absences.OrderBy(v => v.DateFrom))
                if (v.Employee != null && d.Lines.TryGetValue(v.Employee.Id, out var l) && l.Absence == null) l.Absence = v;
        }
        if (ctx != null) Cache.AddOrUpdate(ctx, new Cached { At = DateTime.UtcNow, Key = key, Value = d });
        return d;
    }

    public static Line Of(AppDatabase db, IBusinessContext ctx, Employee e) => Load(db, ctx).Of(e);

    public static decimal RunningPart(Activity a, DateTime from, DateTime now)
    {
        if (a == null) return 0m;
        var start = a.DateStart > from ? a.DateStart : from;
        return (decimal)Math.Max(0, (now - start).TotalHours);
    }

    public static bool Forgotten(Activity a, DateTime now) =>
        a != null && a.ActivityStatus == ActivityStatus.START && (now - a.DateStart).TotalHours > ForgottenHours;

    public static string Since(Activity a) =>
        a == null ? "" : "since " + (a.DateStart.Date == DateTime.Today ? "" : Lang.WeekDay(Lang.Cs, a.DateStart) + " ") + a.DateStart.ToString("H:mm");

    public static string LastWork(Line l)
    {
        if (l == null) return "–";
        if (l.Running != null && !Forgotten(l.Running, DateTime.Now)) return "now";
        if (!l.LastWork.HasValue) return "–";
        var day = l.LastWork.Value.Date;
        var today = DateTime.Today;
        if (day == today) return "today";
        if (day == today.AddDays(-1)) return "yesterday";
        return day.Year == today.Year ? Lang.WeekDay(Lang.Cs, day) : Lang.Date(day);
    }

    public static string Absence(Line l)
    {
        var v = l?.Absence;
        if (v == null) return "";
        var kind = v.Kind != null && v.Kind.Id == AbsenceKind.SICK.Id ? "Sick leave"
            : v.Kind != null && v.Kind.Id == AbsenceKind.OTHER.Id ? "Absence"
            : "Vacation";
        return v.DateFrom.Date <= DateTime.Today
            ? kind + " " + "until " + Lang.Day(v.DateTo)
            : kind + " " + "from " + Lang.Day(v.DateFrom);
    }

    public static string Now(AppDatabase db, IBusinessContext ctx, Employee e)
    {
        var a = Of(db, ctx, e).Running;
        if (a == null) return "–";
        var parts = new List<string> { a.Case?.Name ?? "" };
        if (a.WorkItem != null) parts.Add(((a.WorkItem.Code ?? "") + " " + (a.WorkItem.Name ?? "")).Trim());
        var since = a.DateStart.Date == DateTime.Today ? a.DateStart.ToString("H:mm") : Lang.Day(a.DateStart) + " " + a.DateStart.ToString("H:mm");
        parts.Add("since " + since);
        return string.Join(" · ", parts.Where(p => p != ""));
    }

    public static string ProjectsToday(AppDatabase db, IBusinessContext ctx, Employee e)
    {
        var p = Of(db, ctx, e).TodayProjects.Where(x => x != "").ToList();
        return p.Count == 0 ? "–" : string.Join(", ", p);
    }

    public static IQueryable<Activity> Logs(AppDatabase db, IBusinessContext ctx, DateTime? from, DateTime? to)
    {
        if (!SeesTeam(db, ctx)) return db.ActivitySet.Where(x => false);
        var today = DateTime.Today;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        DateTime? f = from?.Date ?? (to == null ? monday : (DateTime?)null);
        DateTime? t = to?.Date.AddDays(1) ?? (from == null ? monday.AddDays(7) : (DateTime?)null);
        var q = Scope.Activities(db, ctx, db.ActivitySet);
        if (f.HasValue) { var start = f.Value; q = q.Where(a => a.DateStart >= start); }
        if (t.HasValue) { var end = t.Value; q = q.Where(a => a.DateStart < end); }
        return q;
    }

    public static bool IsRunning(AppDatabase db, IBusinessContext ctx, Employee e) => Of(db, ctx, e).Running != null;

    public static bool IsLate(AppDatabase db, IBusinessContext ctx, Employee e) => Of(db, ctx, e).Overdue > 0;

    public static string H(decimal h) => Math.Round(h, 1).ToString("0.0", CultureInfo.GetCultureInfo("en-GB"));

    public static string TasksUrl(Employee e, string show = "") =>
        TaskGrid.WithoutEmptyFilters(App.Urls.Pages.Person_tasks.Generate(new Person_tasksModel { Who = e, Show = show ?? "" }));
}
