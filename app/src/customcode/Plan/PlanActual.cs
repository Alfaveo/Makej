namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class PlanActual
{

    public const int DefaultWeeks = 4;

    public static Dictionary<DateTime, decimal> Baseline(decimal hours, DateTime start, DateTime end, ISet<DateTime> holidays)
    {
        if (hours <= 0m) return new Dictionary<DateTime, decimal>();
        var s = start.Date; var e = end.Date < s ? s : end.Date;
        var days = PlanCalendar.Workdays(s, e, holidays).ToList();
        if (days.Count == 0) days.Add(PlanCalendar.IsWorkday(e, holidays) ? e : PlanCalendar.AddWorkdays(e, -1, holidays));
        var per = hours / days.Count;
        return days.ToDictionary(d => d, d => per);
    }

    public sealed class Line
    {
        public decimal Plan, Actual, OnPlanned;
        public decimal Difference => Actual - Plan;

        public decimal Percent => Plan > 0m ? Math.Round(100m * Actual / Plan) : 0m;
        public bool Big => PlanActual.Big(Plan, Actual);
    }

    public static bool Big(decimal plan, decimal actual)
    {
        if (plan <= 0m) return false;
        var d = Math.Abs(actual - plan);
        return d >= 2m && d >= 0.25m * plan;
    }

    public sealed class Totals
    {
        public Dictionary<Guid, Line> People = new Dictionary<Guid, Line>();
        public Dictionary<Guid, Line> Cases = new Dictionary<Guid, Line>();
        public Dictionary<(Guid Person, DateTime Day), Line> Days = new Dictionary<(Guid, DateTime), Line>();
        public Line All = new Line();
    }

    static Line Get<TK>(Dictionary<TK, Line> d, TK k) { if (!d.TryGetValue(k, out var l)) d[k] = l = new Line(); return l; }

    public static Totals Sum(IEnumerable<(Guid Person, Guid Case, Guid Task, DateTime Day, decimal Hours)> plan,
        IEnumerable<(Guid Person, Guid Case, Guid Task, DateTime Day, decimal Hours)> logs, DateTime from, DateTime to)
    {
        var f = from.Date; var t = to.Date;
        var r = new Totals();
        var tasks = new Dictionary<(Guid, DateTime), HashSet<Guid>>();
        var caseLevel = new Dictionary<(Guid, DateTime), HashSet<Guid>>();
        var casesOfTasks = new Dictionary<(Guid, DateTime), HashSet<Guid>>();
        HashSet<Guid> Set(Dictionary<(Guid, DateTime), HashSet<Guid>> d, (Guid, DateTime) k) { if (!d.TryGetValue(k, out var s)) d[k] = s = new HashSet<Guid>(); return s; }
        foreach (var p in plan)
        {
            var day = p.Day.Date;
            if (day < f || day > t || p.Hours == 0m) continue;
            r.All.Plan += p.Hours;
            if (p.Case != Guid.Empty) Get(r.Cases, p.Case).Plan += p.Hours;
            if (p.Person == Guid.Empty) continue;
            Get(r.People, p.Person).Plan += p.Hours;
            Get(r.Days, (p.Person, day)).Plan += p.Hours;
            if (p.Task != Guid.Empty) { Set(tasks, (p.Person, day)).Add(p.Task); Set(casesOfTasks, (p.Person, day)).Add(p.Case); }
            else Set(caseLevel, (p.Person, day)).Add(p.Case);
        }
        foreach (var a in logs)
        {
            var day = a.Day.Date;
            if (day < f || day > t || a.Hours == 0m) continue;
            r.All.Actual += a.Hours;
            if (a.Case != Guid.Empty) Get(r.Cases, a.Case).Actual += a.Hours;
            var person = Get(r.People, a.Person);
            var dayLine = Get(r.Days, (a.Person, day));
            person.Actual += a.Hours; dayLine.Actual += a.Hours;
            var k = (a.Person, day);
            var planned = (caseLevel.TryGetValue(k, out var cl) && cl.Contains(a.Case))
                || (a.Task != Guid.Empty ? tasks.TryGetValue(k, out var ts) && ts.Contains(a.Task) : casesOfTasks.TryGetValue(k, out var ct) && ct.Contains(a.Case));
            if (planned) { person.OnPlanned += a.Hours; dayLine.OnPlanned += a.Hours; r.All.OnPlanned += a.Hours; }
        }
        return r;
    }

    public static DateTime LastDay(DateTime today) => today.Date.AddDays(-1);
    public static DateTime From(DateTime? from) => (from ?? Load.Monday(DateTime.Today).AddDays(-7 * DefaultWeeks)).Date;
    public static DateTime To(DateTime? to) { var last = LastDay(DateTime.Today); var t = (to ?? last).Date; return t > last ? last : t; }
    public static string PeriodText(DateTime? from, DateTime? to) => Lang.Date(From(from)) + " – " + Lang.Date(To(to));

    public static List<(Guid Person, Guid Case, Guid Task, DateTime Day, decimal Hours)> PlanEntries(AppDatabase db, Tenant tenant, DateTime from, DateTime to, Case only)
    {
        var f = from.Date; var t = to.Date;
        var res = new List<(Guid, Guid, Guid, DateTime, decimal)>();
        if (t < f) return res;
        var open = CaseStatus.OPEN; var testing = CaseStatus.TESTING; var resolved = CaseStatus.RESOLVED;
        var tenantCases = Scope.TenantProjects(db, tenant, db.CaseSet)
            .Where(c => (c.Status == open || c.Status == testing || c.Status == resolved) && !c.ExcludeFromPlanning);
        if (only != null) { var oid = only.Id; tenantCases = tenantCases.Where(c => c.Id == oid); }
        var work = WorkItemKind.WORK; var dismissed = WorkItemState.DISMISSED;

        var tasks = Scope.TasksOf(tenantCases, db.WorkItemSet).Where(w => w.Kind == work && w.State != dismissed && w.Case != null
                && (w.DueDate >= f || w.StartDate >= f || (w.DueDate == null && w.StartDate == null && w.CreatedDate >= f)))
            .ToList().Where(w => ProjectPlan.StartOf(w) <= t).ToList();
        var taskCaseIds = tasks.Select(w => w.Case.Id).Distinct().ToList();
        var okCases = tenantCases.Where(c => taskCaseIds.Contains(c.Id)).Select(c => c.Id).ToList().ToHashSet();
        tasks = tasks.Where(w => okCases.Contains(w.Case.Id)).ToList();
        var noTasks = tenantCases.Where(c => c.EstimatedHours > 0m && c.EstimatedStart != null && c.EstimatedFinish != null
                && c.EstimatedFinish >= f && c.EstimatedStart <= t).ToList();
        if (noTasks.Count > 0)
        {
            var ids = noTasks.Select(c => c.Id).ToList();
            var withTasks = db.WorkItemSet.Where(w => w.Kind == work && w.Case != null && ids.Contains(w.Case.Id)).Select(w => w.Case.Id).Distinct().ToList().ToHashSet();
            noTasks = noTasks.Where(c => !withTasks.Contains(c.Id)).ToList();
        }
        if (tasks.Count == 0 && noTasks.Count == 0) return res;
        var hFrom = tasks.Select(ProjectPlan.StartOf).Concat(noTasks.Select(c => c.EstimatedStart.Value.Date)).Min();
        var hTo = tasks.Select(ProjectPlan.EndOf).Concat(noTasks.Select(c => c.EstimatedFinish.Value.Date)).Max();
        var holidays = PlanCalendar.Holidays(db, tenant, hFrom, hTo);
        void Add(Guid person, Guid cid, Guid task, Dictionary<DateTime, decimal> days)
        {
            foreach (var kv in days) if (kv.Key >= f && kv.Key <= t) res.Add((person, cid, task, kv.Key, kv.Value));
        }
        foreach (var w in tasks)
            Add(w.Assignee?.Id ?? Guid.Empty, w.Case.Id, w.Id, Baseline(MyWork.Hours(w), ProjectPlan.StartOf(w), ProjectPlan.EndOf(w), holidays));
        foreach (var c in noTasks)
            Add(c.Owner?.Id ?? Guid.Empty, c.Id, Guid.Empty, Baseline(c.EstimatedHours, c.EstimatedStart.Value, c.EstimatedFinish.Value, holidays));
        return res;
    }

    public static List<(Guid Person, Guid Case, Guid Task, DateTime Day, decimal Hours)> LogEntries(AppDatabase db, IBusinessContext ctx, DateTime from, DateTime to, Case only)
    {
        var f = from.Date; var t = to.Date.AddDays(1);
        var q = EstimateReport.Logged(db, ctx).Where(a => a.DateStart >= f && a.DateStart < t);
        if (only != null) { var oid = only.Id; q = q.Where(a => a.Case.Id == oid); }
        return q.Select(a => new { P = a.Employee.Id, C = a.Case.Id, T = a.WorkItem == null ? Guid.Empty : a.WorkItem.Id, a.DateStart, a.Hours }).ToList()
            .Select(x => (x.P, x.C, x.T, x.DateStart.Date, x.Hours)).ToList();
    }

    public static bool SeesAll(AppDatabase db, IBusinessContext ctx) => Access.SeesAll(db, ctx);

    public sealed class Report
    {
        public DateTime From, To;
        public Totals Totals = new Totals();
        public List<Employee> PeopleRows = new List<Employee>();
        public List<Case> CaseRows = new List<Case>();
        public Line Of(Employee e) => e != null && Totals.People.TryGetValue(e.Id, out var l) ? l : new Line();
        public Line Of(Case c) => c != null && Totals.Cases.TryGetValue(c.Id, out var l) ? l : new Line();
    }

    sealed class Cached { public DateTime At; public object Key; public Report Value; }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IBusinessContext, Cached> Cache = new System.Runtime.CompilerServices.ConditionalWeakTable<IBusinessContext, Cached>();

    public static Report For(AppDatabase db, IBusinessContext ctx, DateTime? from, DateTime? to, Case only)
    {
        var f = From(from); var t = To(to);
        var key = (f, t, only?.Id);
        if (ctx != null && Cache.TryGetValue(ctx, out var hit) && Equals(hit.Key, key) && (DateTime.UtcNow - hit.At).TotalSeconds < 2) return hit.Value;
        var r = new Report { From = f, To = t };
        if (t >= f && SeesAll(db, ctx) && TenantModules.OnCurrent(db, ctx, TenantModule.Time))
        {
            var tenant = TenantContext.Current(db, ctx);
            r.Totals = Sum(PlanEntries(db, tenant, f, t, only), LogEntries(db, ctx, f, t, only), f, t);
            var people = Load.PeopleOf(db, tenant).Select(p => p.Id).ToHashSet();
            var pids = r.Totals.People.Keys.ToList();

            r.PeopleRows = db.EmployeeSet.Where(e => pids.Contains(e.Id)).ToList().Where(e => people.Contains(e.Id) || r.Totals.People[e.Id].Actual != 0m).OrderBy(e => e.Name).ToList();
            var cids = r.Totals.Cases.Keys.ToList();
            r.CaseRows = Scope.Projects(db, ctx, db.CaseSet).Where(c => cids.Contains(c.Id)).ToList().OrderBy(c => c.Name).ToList();
        }
        if (ctx != null) Cache.AddOrUpdate(ctx, new Cached { At = DateTime.UtcNow, Key = key, Value = r });
        return r;
    }

    public static string H(decimal h) => EstimateReport.H(h);
    public static string Pct(Line l) => l.Plan > 0m ? EstimateReport.Pct(l.Percent) : "–";

    public static string Summary(Report r) =>
        r.To < r.From ? App.Translations.UiPvaEmptyPeriod
        : string.Format(App.Translations.UiPvaSummary, Lang.Date(r.From) + " – " + Lang.Date(r.To),
            H(r.Totals.All.Plan), H(r.Totals.All.Actual), Pct(r.Totals.All), EstimateReport.SignedH(r.Totals.All.Difference), H(r.Totals.All.OnPlanned));
}
