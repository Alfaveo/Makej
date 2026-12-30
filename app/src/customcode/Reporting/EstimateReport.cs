namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class EstimateReport
{

    public const int DefaultWeeks = 8;

    public static DateTime From(DateTime? from) => (from ?? Load.Monday(DateTime.Today).AddDays(-7 * (DefaultWeeks - 1))).Date;

    public const int DefaultMonths = 6;

    public static DateTime? FromOf(DateTime? from, bool byMonth) =>
        from ?? (byMonth ? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-(DefaultMonths - 1)) : null);

    public static DateTime To(DateTime? to) => (to ?? DateTime.Today).Date;
    public static string PeriodText(DateTime? from, DateTime? to) => Lang.Date(From(from)) + " – " + Lang.Date(To(to));

    public static string ProcessName(Case c) => c?.Process == null ? "" : c.Process.Name;

    public static bool IsOpen(Case c) => c != null && c.Status != CaseStatus.RESOLVED && c.Status != CaseStatus.CANCELED && c.Status != CaseStatus.REJECTED;

    public static bool HasEstimate(Case c) => c != null && c.EstimatedHours > 0m && !c.ExcludeFromPlanning;

    public static IQueryable<Activity> Logged(AppDatabase db, IBusinessContext ctx) =>
        Scope.Activities(db, ctx, db.ActivitySet).Where(a => a.ActivityStatus != ActivityStatus.START);

    public static IQueryable<Activity> InPeriod(AppDatabase db, IBusinessContext ctx, DateTime? from, DateTime? to, Company customer, Employee owner, CaseProcess process)
    {
        var f = From(from);
        var t = To(to).AddDays(1);
        var q = Logged(db, ctx).Where(a => a.DateStart >= f && a.DateStart < t);
        if (customer != null) { var cid = customer.Id; q = q.Where(a => a.Case.Company.Id == cid); }
        if (owner != null) { var oid = owner.Id; q = q.Where(a => a.Case.Owner.Id == oid); }
        if (process != null) { var pid = process.Id; q = q.Where(a => a.Case.Process != null && (a.Case.Process.Id == pid || (a.Case.Process.BasedOn != null && a.Case.Process.BasedOn.Id == pid))); }
        return q;
    }

    public static IQueryable<Activity> WithoutDescription(IQueryable<Activity> q) =>
        q.Where(a => a.Name == null || a.Name.Trim() == "" || a.Name.Trim().ToUpper() == "NA" || a.Name.Trim().ToUpper() == "N/A" || a.Name.Trim() == "-");

    public static List<Case> Projects(AppDatabase db, IBusinessContext ctx, DateTime? from, DateTime? to, Company customer, Employee owner,
        CaseProcess process, CaseStatus status, bool onlyOpen, bool withEstimate)
    {
        var f = From(from);
        var t = To(to).AddDays(1);
        var q = Scope.Projects(db, ctx, db.CaseSet);
        if (customer != null) { var cid = customer.Id; q = q.Where(c => c.Company.Id == cid); }
        if (owner != null) { var oid = owner.Id; q = q.Where(c => c.Owner.Id == oid); }
        if (process != null) { var pid = process.Id; q = q.Where(c => c.Process != null && (c.Process.Id == pid || (c.Process.BasedOn != null && c.Process.BasedOn.Id == pid))); }
        if (status != null) q = q.Where(c => c.Status == status);
        var withTime = q.Where(c => c.Activities.Any(a => a.ActivityStatus != ActivityStatus.START && a.DateStart >= f && a.DateStart < t));
        var open = q.Where(c => c.Status != CaseStatus.RESOLVED && c.Status != CaseStatus.CANCELED && c.Status != CaseStatus.REJECTED);
        var list = (onlyOpen ? open : open.Union(withTime)).ToList();
        if (onlyOpen) list = list.Where(IsOpen).ToList();
        return withEstimate
            ? list.Where(HasEstimate).ToList()
            : list.Where(c => !HasEstimate(c) && (c.ActualHours > 0m || Hours(db, ctx, c, from, to) > 0m)).ToList();
    }

    public static decimal Estimate(Case c) => c?.EstimatedHours ?? 0m;
    public static decimal Actual(Case c) => c?.ActualHours ?? 0m;
    public static decimal Difference(Case c) => Actual(c) - Estimate(c);
    public static decimal Percent(Case c) => Estimate(c) > 0m ? Math.Round(100m * Actual(c) / Estimate(c), 1) : 0m;
    public static decimal Remaining(Case c) => Math.Max(Estimate(c) - Actual(c), 0m);

    public static bool Over(Case c) => Estimate(c) > 0m && Actual(c) > Estimate(c);

    public static bool Near(Case c) => Estimate(c) > 0m && IsOpen(c) && !Over(c) && Actual(c) > 0.8m * Estimate(c);

    public static decimal Hours(AppDatabase db, IBusinessContext ctx, Case c, DateTime? from, DateTime? to)
    {
        if (c == null) return 0m;
        var f = From(from);
        var t = To(to).AddDays(1);
        var id = c.Id;
        return Logged(db, ctx).Where(a => a.Case.Id == id && a.DateStart >= f && a.DateStart < t).Sum(a => (decimal?)a.Hours) ?? 0m;
    }

    public static string H(decimal h) => Math.Round(h, 2).ToString("#,0.##");
    public static string SignedH(decimal h) => (h > 0m ? "+" : "") + H(h);
    public static string Pct(decimal p) => Math.Round(p, 0).ToString("0") + " %";

    public static string Summary(List<Case> withEstimate, List<Case> without)
    {
        var est = withEstimate.Sum(Estimate);
        var act = withEstimate.Sum(Actual);
        var pct = est > 0m ? 100m * act / est : 0m;
        var s = string.Format(App.Translations.EvaSummaryProjects, withEstimate.Count, H(est), H(act), Pct(pct), SignedH(act - est), withEstimate.Count(Over), withEstimate.Count(Near));
        if (without.Count > 0) s += " " + string.Format(App.Translations.EvaSummaryWithout, without.Count, H(without.Sum(Actual)));
        return s;
    }

    public static List<Case> Worst(List<Case> withEstimate, int n) => withEstimate.OrderByDescending(Percent).ThenByDescending(Difference).Take(n).ToList();

    public sealed class Bucket
    {
        public string Label;
        public decimal Hours;
        public int Count;
    }

    private sealed class Row
    {
        public Guid Id;
        public decimal Hours;
        public DateTime Start;
        public string Name;
        public string Customer;
        public string Process;
        public string TaskDiscipline;
        public string PersonDiscipline;
        public ProjectBilling Billing;
    }

    private static List<Row> Rows(IQueryable<Activity> q) => q.Select(a => new
    {
        a.Id,
        a.Hours,
        a.DateStart,
        a.Name,
        Customer = a.Case.Company.Name,
        Process = a.Case.Process == null ? null : a.Case.Process.Name,
        TaskDiscipline = a.WorkItem != null && a.WorkItem.Discipline != null ? a.WorkItem.Discipline.Name : null,
        PersonDiscipline = a.Employee.Discipline != null ? a.Employee.Discipline.Name : null,
        a.Case.ProjectBilling,
    }).ToList().Select(a => new Row
    {
        Id = a.Id,
        Hours = a.Hours,
        Start = a.DateStart,
        Name = a.Name,
        Customer = a.Customer,
        Process = a.Process,
        TaskDiscipline = a.TaskDiscipline,
        PersonDiscipline = a.PersonDiscipline,
        Billing = a.ProjectBilling,
    }).ToList();

    private static List<Bucket> Group(IEnumerable<Row> rows, Func<Row, string> key, int top)
    {
        var all = rows.GroupBy(key).Select(g => new Bucket { Label = g.Key, Hours = g.Sum(r => r.Hours), Count = g.Count() })
            .OrderByDescending(b => b.Hours).ToList();
        if (top <= 0 || all.Count <= top) return all;
        var rest = all.Skip(top - 1).ToList();
        return all.Take(top - 1).Append(new Bucket { Label = App.Translations.EvaOthers, Hours = rest.Sum(b => b.Hours), Count = rest.Sum(b => b.Count) }).ToList();
    }

    public static List<Bucket> ByCustomer(IQueryable<Activity> q, int top = 8) => Group(Rows(q), r => r.Customer ?? "?", top);
    public static List<Bucket> ByProcess(IQueryable<Activity> q) => Group(Rows(q), r => r.Process ?? App.Translations.EvaNoProcess, 0);

    public static List<Bucket> ByKind(IQueryable<Activity> q) => Group(Rows(q), r => r.TaskDiscipline ?? r.PersonDiscipline ?? App.Translations.EvaNoKind, 0);

    public static List<Bucket> ByBilling(IQueryable<Activity> q)
    {
        var rows = Rows(q);
        return ProjectBilling.AllEntries.Select(b => new Bucket { Label = b.Name, Hours = rows.Where(r => r.Billing == b).Sum(r => r.Hours), Count = rows.Count(r => r.Billing == b) })
            .Where(b => b.Count > 0).ToList();
    }

    public static string TimeSummary(IQueryable<Activity> q, DateTime? from, DateTime? to)
    {
        var rows = Rows(q);
        var total = rows.Sum(r => r.Hours);

        decimal Of(params ProjectBilling[] b) => rows.Where(r => b.Contains(r.Billing)).Sum(r => r.Hours);
        var billable = Of(ProjectBilling.ERP_ORDER, ProjectBilling.ESTIMATE);
        var na = WithoutDescription(q).Select(a => a.Hours).ToList();
        return string.Format(App.Translations.EvaSummaryTime, PeriodText(from, to), H(total), H(billable), Pct(total > 0m ? 100m * billable / total : 0m),
            H(Of(ProjectBilling.SLA, ProjectBilling.FLAT_RATE)), H(Of(ProjectBilling.INTERNAL_COST)), na.Count, H(na.Sum()), rows.Count);
    }

    public sealed class Week
    {
        public int X;

        public DateTime Monday;

        public DateTime End;
        public string Label;
    }

    public static List<Week> Weeks(DateTime from, DateTime to)
    {
        var list = new List<Week>();
        var m = Load.Monday(from);
        for (var i = 0; m <= to.Date && i < 60; i++, m = m.AddDays(7))
            list.Add(new Week { X = i, Monday = m, End = m.AddDays(7), Label = string.Format(App.Translations.EvaWeek, PlanCalendar.IsoWeek(m), Lang.Day(m)) });
        return list;
    }

    public static List<Week> Weeks(DateTime? from, DateTime? to) => Weeks(From(from), To(to));

    public static List<Week> Months(DateTime from, DateTime to)
    {
        var list = new List<Week>();
        var m = new DateTime(from.Year, from.Month, 1);
        for (var i = 0; m <= to.Date && i < 60; i++, m = m.AddMonths(1))
            list.Add(new Week { X = i, Monday = m, End = m.AddMonths(1), Label = m.Month + "/" + m.Year });
        return list;
    }

    public static List<Week> Axis(DateTime? from, DateTime? to, bool byMonth) => byMonth ? Months(From(from), To(to)) : Weeks(from, to);

    public static List<Bucket> PerWeek(IQueryable<Activity> q, List<Week> weeks, ProjectBilling billing)
    {
        var rows = Rows(q).Where(r => billing == null || r.Billing == billing).ToList();
        return weeks.Select(w => new Bucket { Label = w.X.ToString(), Count = w.X, Hours = rows.Where(r => r.Start >= w.Monday && r.Start < w.End).Sum(r => r.Hours) }).ToList();
    }

    public sealed class Line
    {
        public Guid Id;

        public int Projects;
        public int OverCount;
        public decimal Estimate;
        public decimal Actual;
        public decimal InPeriod;
        public decimal OnEstimated;
        public decimal OnOver;
        public decimal ActualPart;
        public decimal Difference => Actual - Estimate;
        public decimal Percent => Estimate > 0m ? Math.Round(100m * Actual / Estimate, 1) : 0m;
        public decimal OverShare => Share(OnOver, InPeriod);
        public bool Over => Estimate > 0m && Actual > Estimate;
        public string PctText => Estimate > 0m ? Pct(Percent) : "–";
    }

    public static Dictionary<Guid, Line> TallyProducts(IEnumerable<(Guid Case, Guid Product, decimal Estimate, decimal Actual, bool Counted)> projects,
        IEnumerable<(Guid Case, decimal Hours)> inPeriod)
    {
        var hours = inPeriod.GroupBy(x => x.Case).ToDictionary(g => g.Key, g => g.Sum(x => x.Hours));
        var seen = new HashSet<Guid>();
        var r = new Dictionary<Guid, Line>();
        foreach (var p in projects)
        {
            if (!seen.Add(p.Case)) continue;
            if (!r.TryGetValue(p.Product, out var l)) r[p.Product] = l = new Line { Id = p.Product };
            hours.TryGetValue(p.Case, out var h);
            l.InPeriod += h;
            if (!p.Counted) continue;
            var over = p.Estimate > 0m && p.Actual > p.Estimate;
            l.Projects++;
            l.Estimate += p.Estimate;
            l.Actual += p.Actual;
            l.OnEstimated += h;
            if (over) { l.OverCount++; l.OnOver += h; }
        }
        return r;
    }

    public static Dictionary<Guid, Line> TallyPeople(IEnumerable<(Guid Case, decimal Estimate, decimal Actual, bool Counted)> projects,
        IEnumerable<(Guid Case, Guid Person, decimal Hours, bool InPeriod)> logs)
    {
        var byCase = new Dictionary<Guid, (decimal Estimate, decimal Actual, bool Counted)>();
        foreach (var p in projects) byCase[p.Case] = (p.Estimate, p.Actual, p.Counted);
        var r = new Dictionary<Guid, Line>();
        var cases = new Dictionary<Guid, HashSet<Guid>>();
        foreach (var a in logs)
        {
            if (!byCase.TryGetValue(a.Case, out var p)) continue;
            if (!r.TryGetValue(a.Person, out var l)) { r[a.Person] = l = new Line { Id = a.Person }; cases[a.Person] = new HashSet<Guid>(); }
            var over = p.Counted && p.Estimate > 0m && p.Actual > p.Estimate;
            if (p.Counted) l.ActualPart += a.Hours;
            if (!a.InPeriod) continue;
            l.InPeriod += a.Hours;
            cases[a.Person].Add(a.Case);
            if (p.Counted) l.OnEstimated += a.Hours;
            if (over) l.OnOver += a.Hours;
        }
        foreach (var kv in r) kv.Value.Projects = cases[kv.Key].Count;
        return r.Where(kv => kv.Value.InPeriod != 0m).ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    public sealed class Breakdown
    {
        public List<Product> ProductRows = new List<Product>();
        public List<Employee> PeopleRows = new List<Employee>();
        public Dictionary<Guid, Line> Products = new Dictionary<Guid, Line>();
        public Dictionary<Guid, Line> People = new Dictionary<Guid, Line>();
        public Line Of(Product p) => p != null && Products.TryGetValue(p.Id, out var l) ? l : new Line();
        public Line Of(Employee e) => e != null && People.TryGetValue(e.Id, out var l) ? l : new Line();

        public List<Product> Top(int n) => ProductRows.Where(p => Of(p).Estimate > 0m).OrderByDescending(p => Of(p).Actual).Take(n).ToList();
    }

    sealed class CachedSplit { public DateTime At; public object Key; public Breakdown Value; }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IBusinessContext, CachedSplit> SplitCache = new System.Runtime.CompilerServices.ConditionalWeakTable<IBusinessContext, CachedSplit>();

    public static Breakdown Split(AppDatabase db, IBusinessContext ctx, DateTime? from, DateTime? to, Company customer, Employee owner,
        CaseProcess process, CaseStatus status, bool onlyOpen)
    {
        var key = (From(from), To(to), customer?.Id, owner?.Id, process?.Id, status, onlyOpen);
        if (ctx != null && SplitCache.TryGetValue(ctx, out var hit) && Equals(hit.Key, key) && (DateTime.UtcNow - hit.At).TotalSeconds < 2) return hit.Value;
        var listed = Projects(db, ctx, from, to, customer, owner, process, status, onlyOpen, true)
            .Concat(Projects(db, ctx, from, to, customer, owner, process, status, onlyOpen, false))
            .GroupBy(c => c.Id).Select(g => g.First()).ToList();
        var b = new Breakdown();
        if (listed.Count > 0)
        {
            var f = From(from);
            var t = To(to).AddDays(1);
            var ids = listed.Select(c => c.Id).ToList();
            var logs = Logged(db, ctx).Where(a => ids.Contains(a.Case.Id))
                .Select(a => new { CaseId = a.Case.Id, PersonId = a.Employee.Id, a.Hours, a.DateStart }).ToList();
            b.Products = TallyProducts(
                listed.Select(c => (c.Id, c.Product == null ? Guid.Empty : c.Product.Id, Estimate(c), Actual(c), HasEstimate(c))),
                logs.Where(a => a.DateStart >= f && a.DateStart < t).Select(a => (a.CaseId, a.Hours)));
            b.People = TallyPeople(
                listed.Select(c => (c.Id, Estimate(c), Actual(c), HasEstimate(c))),
                logs.Select(a => (a.CaseId, a.PersonId, a.Hours, a.DateStart >= f && a.DateStart < t)));
            b.ProductRows = listed.Where(c => c.Product != null).Select(c => c.Product).GroupBy(p => p.Id).Select(g => g.First()).ToList();
            var people = b.People.Keys.ToList();
            b.PeopleRows = db.EmployeeSet.Where(e => people.Contains(e.Id)).ToList();
        }
        if (ctx != null) SplitCache.AddOrUpdate(ctx, new CachedSplit { At = DateTime.UtcNow, Key = key, Value = b });
        return b;
    }

    public static List<Company> Customers(IQueryable<Activity> q) => q.Select(a => a.Case.Company).Distinct().ToList();

    public static List<Employee> People(IQueryable<Activity> q) => q.Select(a => a.Employee).Distinct().ToList();
    public static List<Case> ProjectsOf(IQueryable<Activity> q) => q.Select(a => a.Case).Distinct().ToList();

    public static decimal Sum(IQueryable<Activity> q) => q.Sum(a => (decimal?)a.Hours) ?? 0m;
    public static decimal Billable(IQueryable<Activity> q)
    {
        var closeveo = ProjectBilling.ERP_ORDER; var estimate = ProjectBilling.ESTIMATE;
        return q.Where(a => a.Case.ProjectBilling == closeveo || a.Case.ProjectBilling == estimate).Sum(a => (decimal?)a.Hours) ?? 0m;
    }
    public static int NaCount(IQueryable<Activity> q) => WithoutDescription(q).Count();

    public static IQueryable<Activity> OfCustomer(IQueryable<Activity> q, Company c) { var id = c.Id; return q.Where(a => a.Case.Company.Id == id); }
    public static IQueryable<Activity> OfPerson(IQueryable<Activity> q, Employee e) { var id = e.Id; return q.Where(a => a.Employee.Id == id); }
    public static IQueryable<Activity> OfProject(IQueryable<Activity> q, Case p) { var id = p.Id; return q.Where(a => a.Case.Id == id); }

    public static IQueryable<Activity> OfProduct(IQueryable<Activity> q, Product p) { var id = p.Id; return q.Where(a => a.Case.Product.Id == id); }
    public static List<Product> ProductsOf(IQueryable<Activity> q) => q.Select(a => a.Case.Product).Distinct().ToList();

    public static decimal Share(decimal part, decimal total) => total > 0m ? Math.Round(100m * part / total, 1) : 0m;

    public static string CaseLine(Case c) => HasEstimate(c)
        ? string.Format(App.Translations.EvaCaseLine, H(Estimate(c)), H(Actual(c)), SignedH(Difference(c)), Pct(Percent(c)), H(Remaining(c)))
        : string.Format(App.Translations.EvaCaseNoEstimate, H(Actual(c)));

    public static bool HasPhases(Case c) => c != null && (c.EstimatedHoursAnalysis + c.EstimatedHoursDevelopment + c.EstimatedHoursTesting + c.EstimatedHoursCommunication + c.EstimatedHoursBugFixing) > 0m;

    public static List<Bucket> Phases(Case c) => new List<Bucket>
    {
        new Bucket { Label = App.Translations.EvaPhaseAnalysis, Hours = c.EstimatedHoursAnalysis, Count = 0 },
        new Bucket { Label = App.Translations.EvaPhaseDevelopment, Hours = c.EstimatedHoursDevelopment, Count = 1 },
        new Bucket { Label = App.Translations.EvaPhaseTesting, Hours = c.EstimatedHoursTesting, Count = 2 },
        new Bucket { Label = App.Translations.EvaPhaseCommunication, Hours = c.EstimatedHoursCommunication, Count = 3 },
        new Bucket { Label = App.Translations.EvaPhaseBugFixing, Hours = c.EstimatedHoursBugFixing, Count = 4 },
    };

    public static IQueryable<Activity> OfCase(AppDatabase db, IBusinessContext ctx, Case c) { var id = c.Id; return Logged(db, ctx).Where(a => a.Case.Id == id); }

    public static List<Week> CaseWeeks(AppDatabase db, IBusinessContext ctx, Case c)
    {
        var q = OfCase(db, ctx, c);
        var first = q.Min(a => (DateTime?)a.DateStart) ?? c.ActualStart ?? c.EstimatedStart ?? DateTime.Today;
        var last = q.Max(a => (DateTime?)a.DateStart) ?? DateTime.Today;
        if (IsOpen(c) && DateTime.Today > last) last = DateTime.Today;
        if ((last - first).TotalDays > 7 * 52) first = last.AddDays(-7 * 51);
        return Weeks(first, last);
    }

    public static List<Bucket> Cumulative(List<Bucket> perWeek)
    {
        var sum = 0m;
        return perWeek.Select(b => { sum += b.Hours; return new Bucket { Label = b.Label, Count = b.Count, Hours = sum }; }).ToList();
    }
}
