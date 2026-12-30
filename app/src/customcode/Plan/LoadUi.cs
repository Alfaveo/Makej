namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;

public static class LoadUi
{
    static string E(string s) => WebUtility.HtmlEncode(s ?? "");
    static string Rel(string url) => string.IsNullOrEmpty(url) ? "" : (Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.PathAndQuery : url);

    public const string Css = @"

.capwrap{overflow-x:auto;max-width:100%}
table.cap{border-collapse:collapse;font-size:12px;width:100%}
.cap th,.cap td{border:1px solid var(--jv-color-border,var(--jv-component-layout-borderColor,#e5e7eb));padding:4px 6px;text-align:center;vertical-align:top;white-space:nowrap}
.cap th.row,.cap td.row{text-align:left;position:sticky;left:0;background:var(--jv-color-surface,#fff)}
.cap tr.disc td.row{font-weight:600}
.cap tr.person td.row{padding-left:18px}
.cap td.hi{background:#fde2e1}.cap td.mid{background:#fff4d6}
.cap td a,.cap td span{color:inherit;text-decoration:none;display:block}
.cap small{display:block;color:var(--jv-surface-primary-secondaryText,#6b7280);max-width:140px;overflow:hidden;text-overflow:ellipsis}
.sum{margin:0 0 8px 0;color:var(--jv-surface-primary-primaryText,#374151)}
.cap td.off{background:var(--jv-surface-secondary-main,#f3f4f6);color:var(--jv-surface-primary-secondaryText,#9ca3af)}
.cap th.past{color:var(--jv-surface-primary-secondaryText,#9ca3af)}.cap th.now{background:#eef2ff}
.sum.note{font-size:12px;color:var(--jv-surface-primary-secondaryText,#6b7280)}
.cap .blk{display:block;margin:1px 0;padding:1px 3px;border-radius:3px;background:#e0ecff;font-size:11px;text-align:left}

.cap .blk.was{background:var(--jv-surface-secondary-main,#eef2f7)}
.cap small.pa{color:#111827}
.cap td.dev{box-shadow:inset 0 0 0 2px #f59e0b}
";

    static string Cls(decimal pct) => pct > 100m ? "hi" : pct >= 75m ? "mid" : "";

    public static DateTime WindowStart(DateTime from) => Load.Monday(from.Year > 2000 ? from : DateTime.Today);

    public static string RangeText(DateTime from)
    {
        var a = WindowStart(from); var b = a.AddDays(7 * (Load.Weeks - 1));
        var mark = "CW ";
        return $"{mark}{PlanCalendar.IsoWeek(a):00}/{PlanCalendar.IsoYear(a)} – {mark}{PlanCalendar.IsoWeek(b):00}/{PlanCalendar.IsoYear(b)}";
    }

    public static Case Visible(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null) return null;
        var id = project.Id;
        return Scope.Projects(db, ctx, db.CaseSet).Any(c => c.Id == id) ? project : null;
    }

    sealed class V
    {
        public Guid? DisciplineId, EmployeeId;
        public Discipline Discipline; public Employee Employee;
        public DateTime WeekStart; public decimal Hours, Capacity, Percent; public string Cases, Url;
    }

    public static string CapacitiesHtml(AppDatabase db, IBusinessContext ctx) => CapacitiesHtml(db, ctx, null, DateTime.Today);

    public static string CapacitiesHtml(AppDatabase db, IBusinessContext ctx, Case only) => CapacitiesHtml(db, ctx, only, DateTime.Today);

    public static string CapacitiesHtml(AppDatabase db, IBusinessContext ctx, Case only, DateTime from)
    {
        var tenant = TenantContext.Current(db, ctx);
        var tid = only != null ? (only.Tenant?.Id ?? tenant?.Id) : tenant?.Id;
        var forTenant = only != null && only.Tenant != null ? only.Tenant : tenant;
        var run = db.LoadRunSet.Where(x => x.Tenant.Id == tid).FirstOrDefault();
        if (run == null) return "<p class=\"sum\">" + E(App.Translations.UiLoadNotComputed) + "</p>";
        var start = WindowStart(from);
        var weeks = Enumerable.Range(0, Load.Weeks).Select(i => start.AddDays(7 * i)).ToList();
        var end = weeks.Last();
        var horizonFrom = Load.Monday(run.ComputedAt); var horizonTo = horizonFrom.AddDays(7 * (Load.Weeks - 1));
        bool Stored(DateTime w) => w >= horizonFrom && w <= horizonTo;

        var cells = db.LoadCellSet.Where(c => c.Tenant.Id == tid && c.WeekStart >= start && c.WeekStart <= end).ToList()
            .Where(c => Stored(c.WeekStart))
            .Select(c => new V
            {
                Discipline = c.Discipline, DisciplineId = c.Discipline?.Id, Employee = c.Employee, EmployeeId = c.Employee?.Id, WeekStart = c.WeekStart,
                Hours = c.Hours, Capacity = c.Capacity, Percent = c.Percent, Cases = c.Cases, Url = Rel(App.Urls.Pages.Load_cell_detail.Generate(c)),
            }).ToList();
        var onDemand = weeks.Where(w => !Stored(w)).ToList();
        if (onDemand.Count > 0)
        {
            var r = Load.Compute(db, forTenant, start, Load.Weeks, DateTime.Today);
            cells.AddRange(Load.Cells(r).Where(c => onDemand.Contains(c.WeekStart) && (c.Hours > 0m || c.Capacity > 0m)).Select(c => new V
            {
                Discipline = c.Discipline, DisciplineId = c.Discipline?.Id, Employee = c.Person, EmployeeId = c.Person?.Id, WeekStart = c.WeekStart,
                Hours = Math.Round(c.Hours, 1), Capacity = Math.Round(c.Capacity, 1), Percent = c.Percent, Cases = string.Join(" + ", c.CaseNames),
            }));
        }
        if (only != null)
        {
            var cid = only.Id; var work = WorkItemKind.WORK;
            var tasks = db.WorkItemSet.Where(w => w.Case.Id == cid && w.Kind == work).ToList().Where(WorkItems.IsOpen).ToList();
            var disc = tasks.Where(t => t.Discipline != null).Select(t => t.Discipline.Id).ToHashSet();
            var mine = new HashSet<Guid>();
            if (only.Owner != null) mine.Add(only.Owner.Id);
            foreach (var e in only.Team ?? new List<Employee>()) mine.Add(e.Id);
            foreach (var t in tasks)
            {
                if (t.Assignee != null) mine.Add(t.Assignee.Id);
                foreach (var e in t.CoOwnerPeople ?? new List<Employee>()) if (e != null) mine.Add(e.Id);
            }
            cells = cells.Where(c => (c.DisciplineId.HasValue && disc.Contains(c.DisciplineId.Value)) || (c.EmployeeId.HasValue && mine.Contains(c.EmployeeId.Value))).ToList();
            if (cells.Count == 0 && (disc.Count > 0 || mine.Count > 0))
                return "<p class=\"sum\">" + E(App.Translations.UiLoadNoneForProject) + "</p>";
        }
        if (cells.Count == 0)
            return "<p class=\"sum\">" + E(App.Translations.UiLoadNotComputed) + "</p>";
        var sb = new StringBuilder();
        sb.Append("<p class=\"sum\"><b>").Append(E(RangeText(start))).Append("</b> · ")
          .Append(E(string.Format(App.Translations.UiLoadComputedAt, (Lang.Day(run.ComputedAt) + run.ComputedAt.ToString(" HH:mm"))))).Append(" · ")
          .Append(E(string.Format(App.Translations.UiLoadSummary, run.OverdueHours.ToString("0.#"), run.UnscheduledHours.ToString("0.#"), run.NoTaskHours.ToString("0.#"), run.WithoutEstimate))).Append("</p>");
        var today = Load.Monday(DateTime.Today);
        if (onDemand.Count > 0) sb.Append("<p class=\"sum note\">").Append(E(App.Translations.UiLoadOnDemand)).Append("</p>");
        if (weeks.Any(w => w < today)) sb.Append("<p class=\"sum note\">").Append(E(App.Translations.UiLoadPastWeeks)).Append("</p>");
        sb.Append("<div class=\"capwrap\"><table class=\"cap\"><tr><th class=\"row\">" + E(App.Translations.UiLoadDisciplinePerson) + "</th>");
        foreach (var w in weeks)
            sb.Append("<th").Append(w < today ? " class=\"past\"" : w == today ? " class=\"now\"" : "").Append(">").Append(Lang.Week(w))
              .Append("<small>").Append(Lang.Date(w)).Append("</small></th>");
        sb.Append("</tr>");
        var people = cells.Where(c => c.Employee != null).Select(c => c.Employee).GroupBy(p => p.Id).Select(g => g.First()).OrderBy(p => p.Name).ToList();

        var disciplines = cells.Where(c => c.Discipline != null).Select(c => c.Discipline)
            .Concat(people.SelectMany(p => Capacity.DisciplinesOf(p)))
            .GroupBy(d => d.Id).Select(g => g.First()).OrderBy(d => d.Order).ThenBy(d => d.Name).ToList();

        var oneProject = cells.SelectMany(c => (c.Cases ?? "").Split(new[] { " + " }, StringSplitOptions.RemoveEmptyEntries)).Distinct().Count() <= 1;
        void Row(string cls, string label, Func<V, bool> pick)
        {
            sb.Append("<tr class=\"").Append(cls).Append("\"><td class=\"row\">").Append(E(label)).Append("</td>");
            foreach (var w in weeks)
            {
                var c = cells.FirstOrDefault(x => x.WeekStart == w && pick(x));
                if (c == null || (c.Hours <= 0m && c.Capacity <= 0m)) { sb.Append("<td></td>"); continue; }
                if (c.Hours <= 0m && w >= today) { sb.Append("<td></td>"); continue; }

                var text = (c.Capacity <= 0m ? $"{c.Hours:0.#} h" : w < today && c.Hours <= 0m ? $"0 / {c.Capacity:0.#} h" : $"{c.Percent:0} %")
                    + (oneProject ? "" : "<small>" + E(c.Cases) + "</small>");
                sb.Append("<td class=\"").Append(Cls(c.Percent)).Append("\">");
                if (string.IsNullOrEmpty(c.Url)) sb.Append("<span>").Append(text).Append("</span>");
                else sb.Append("<a href=\"").Append(E(c.Url)).Append("\">").Append(text).Append("</a>");
                sb.Append("</td>");
            }
            sb.Append("</tr>");
        }
        foreach (var d in disciplines)
        {
            Row("disc", d.Name, x => x.DisciplineId == d.Id);
            foreach (var p in people.Where(p => Capacity.DisciplinesOf(p).Any(x => x.Id == d.Id)))
                Row("person", p.Name, x => x.EmployeeId == p.Id);
        }
        var rest = people.Where(p => !Capacity.DisciplinesOf(p).Any(x => disciplines.Any(d => d.Id == x.Id))).ToList();
        if (rest.Count > 0)
        {
            sb.Append("<tr class=\"disc\"><td class=\"row\">" + E(App.Translations.UiLoadNoDiscipline) + "</td>").Append(string.Concat(weeks.Select(_ => "<td></td>"))).Append("</tr>");
            foreach (var p in rest) Row("person", p.Name, x => x.EmployeeId == p.Id);
        }
        sb.Append("</table></div>");
        return sb.ToString();
    }

    public static string PeopleDaysHtml(AppDatabase db, IBusinessContext ctx, DateTime from)
    {
        var tenant = TenantContext.Current(db, ctx);
        var today = DateTime.Today;
        var r = Load.Compute(db, tenant, from, 2, today);
        var holidays = PlanCalendar.Holidays(db, tenant, r.From, r.From.AddDays(14));
        var days = PlanCalendar.Workdays(r.From, r.From.AddDays(13), new HashSet<DateTime>()).ToList();
        var past = TenantModules.On(tenant, TenantModule.Time) ? days.Where(d => d < today).ToList() : new List<DateTime>();
        PlanActual.Totals pa = null;
        var wasPlan = new Dictionary<(Guid, DateTime), List<(Case Case, decimal Hours)>>();
        var seesAll = PlanActual.SeesAll(db, ctx);
        var me = seesAll ? null : TenantContext.EmployeeOf(db, ctx)?.Id;
        if (past.Count > 0)
        {
            var pf = past.Min(); var pt = past.Max();
            var planned = PlanActual.PlanEntries(db, tenant, pf, pt, null);
            var logs = PlanActual.LogEntries(db, ctx, pf, pt, null);
            if (!seesAll) logs = logs.Where(l => me.HasValue && l.Person == me.Value).ToList();
            pa = PlanActual.Sum(planned, logs, pf, pt);
            var ids = planned.Select(x => x.Case).Distinct().ToList();
            var cases = db.CaseSet.Where(c => ids.Contains(c.Id)).ToList().ToDictionary(c => c.Id);
            foreach (var g in planned.Where(x => x.Person != Guid.Empty && cases.ContainsKey(x.Case)).GroupBy(x => (x.Person, x.Day)))
                wasPlan[g.Key] = g.GroupBy(x => x.Case).Select(cg => (cases[cg.Key], cg.Sum(x => x.Hours))).OrderBy(x => x.Item1.Name).ToList();
        }
        var sb = new StringBuilder();
        if (pa != null)
        {
            sb.Append("<p class=\"sum note\">").Append(E(App.Translations.UiPvaPastDays)).Append("</p>");
            if (!seesAll) sb.Append("<p class=\"sum note\">").Append(E(App.Translations.UiPvaOwnOnly)).Append("</p>");
        }
        sb.Append("<div class=\"capwrap\"><table class=\"cap\"><tr><th class=\"row\">" + E(App.Translations.UiLoadPerson) + "</th>");
        foreach (var d in days) sb.Append(pa != null && d < today ? "<th class=\"past\">" : "<th>").Append(Lang.WeekDay(Lang.Cs, d)).Append("</th>");
        sb.Append("</tr>");
        foreach (var p in r.People.OrderBy(p => p.Discipline?.Order ?? 999).ThenBy(p => p.Name))
        {
            sb.Append("<tr class=\"person\"><td class=\"row\">").Append(E(p.Name)).Append("<small>").Append(E(p.Discipline?.Name ?? "")).Append("</small></td>");
            var showActual = seesAll || (me.HasValue && me.Value == p.Id);
            foreach (var d in days)
            {
                var cap = r.PersonCapacity.TryGetValue((p.Id, d), out var c) ? c : 0m;
                if (pa != null && d < today) { PastCell(sb, pa, wasPlan, p, d, cap, holidays.Contains(d), showActual); continue; }
                var mine = r.Items.Where(i => i.Person != null && i.Person.Id == p.Id && i.Days.ContainsKey(d)).ToList();
                var hours = mine.Sum(i => i.Days[d]);
                if (holidays.Contains(d)) { sb.Append("<td class=\"off\">").Append(E(App.Translations.UiLoadHoliday)).Append("</td>"); continue; }
                if (cap <= 0m && hours <= 0m) { sb.Append("<td class=\"off\">").Append(E(App.Translations.UiLoadAbsent)).Append("</td>"); continue; }
                sb.Append("<td class=\"").Append(cap > 0m && hours > cap ? "hi" : "").Append("\">");
                foreach (var g in mine.GroupBy(i => i.Case.Id))
                {
                    var cs = g.First().Case;
                    sb.Append("<a class=\"blk\" href=\"").Append(E(Rel(App.Urls.Pages.Case_detail.Generate(cs)))).Append("\">")
                      .Append(E(cs.Name)).Append(" ").Append(g.Sum(i => i.Days[d]).ToString("0.#")).Append(" h</a>");
                }
                sb.Append("<small>").Append(hours.ToString("0.#")).Append(" / ").Append(cap.ToString("0.#")).Append(" h</small></td>");
            }
            sb.Append("</tr>");
        }
        sb.Append("</table></div>");
        return sb.ToString();
    }

    static void PastCell(StringBuilder sb, PlanActual.Totals pa, Dictionary<(Guid, DateTime), List<(Case Case, decimal Hours)>> wasPlan,
        Employee p, DateTime d, decimal cap, bool holiday, bool showActual)
    {
        var line = pa.Days.TryGetValue((p.Id, d), out var l) ? l : new PlanActual.Line();
        var actual = showActual ? line.Actual : 0m;
        if (holiday || (cap <= 0m && line.Plan <= 0m && actual <= 0m))
        {
            sb.Append("<td class=\"off\">").Append(E(holiday ? App.Translations.UiLoadHoliday : App.Translations.UiLoadAbsent));
            if (actual > 0m) sb.Append("<small class=\"pa\">").Append(E(string.Format(App.Translations.UiPvaActual, actual.ToString("0.#")))).Append("</small>");
            sb.Append("</td>");
            return;
        }
        sb.Append("<td class=\"").Append(showActual && line.Big ? "dev" : "").Append("\">");
        if (wasPlan.TryGetValue((p.Id, d), out var blocks))
            foreach (var b in blocks)
                sb.Append("<a class=\"blk was\" href=\"").Append(E(Rel(App.Urls.Pages.Case_detail.Generate(b.Case)))).Append("\">")
                  .Append(E(b.Case.Name)).Append(" ").Append(b.Hours.ToString("0.#")).Append(" h</a>");
        if (showActual)
        {
            sb.Append("<small class=\"pa\">").Append(E(string.Format(App.Translations.UiPvaPlanActual, line.Plan.ToString("0.#"), actual.ToString("0.#")))).Append("</small>");
            if (actual > 0m && line.Plan > 0m) sb.Append("<small>").Append(E(string.Format(App.Translations.UiPvaOnPlanned, line.OnPlanned.ToString("0.#")))).Append("</small>");
        }
        else sb.Append("<small>").Append(line.Plan.ToString("0.#")).Append(" / ").Append(cap.ToString("0.#")).Append(" h</small>");
        sb.Append("</td>");
    }

    public static IQueryable<WorkItem> TasksOf(AppDatabase db, LoadCell cell)
    {
        var from = cell.WeekStart.Date; var to = from.AddDays(6);
        var q = WorkItems.OpenWork(db.WorkItemSet).Where(w => (w.StartDate ?? w.DueDate) <= to && w.DueDate >= from);
        if (cell.Discipline != null) { var did = cell.Discipline.Id; q = q.Where(w => (w.Discipline != null && w.Discipline.Id == did) || (w.Discipline == null && w.Assignee.Discipline.Id == did)); }
        if (cell.Employee != null) { var eid = cell.Employee.Id; q = q.Where(w => w.Assignee.Id == eid); }
        if (cell.Tenant != null) { var tid = cell.Tenant.Id; q = q.Where(w => w.Tenant.Id == tid); }
        return q;
    }

    public static decimal HoursInWeek(AppDatabase db, WorkItem w, LoadCell cell)
    {
        var estimate = MyWork.Hours(w);
        if (estimate <= 0m) return 0m;
        var logged = db.ActivitySet.Where(a => a.WorkItem.Id == w.Id).Select(a => a.Hours).ToList().Sum();
        var holidays = PlanCalendar.Holidays(db, cell.Tenant, DateTime.Today.AddYears(-1), DateTime.Today.AddYears(2));
        var days = Load.Spread(estimate - logged, ProjectPlan.StartOf(w), ProjectPlan.EndOf(w), DateTime.Today, holidays);
        if (days == null) return 0m;
        var from = cell.WeekStart.Date; var to = from.AddDays(6);
        return Math.Round(days.Where(kv => kv.Key >= from && kv.Key <= to).Sum(kv => kv.Value), 1);
    }
}
