namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

public static class CaseTimeline
{
    sealed class Facts { public DateTime At; public string Html = ""; public string Css = ""; }

    static readonly ConcurrentDictionary<(Guid, bool), Facts> Cache = new ConcurrentDictionary<(Guid, bool), Facts>();

    public static string Html(AppDatabase db, Case c) => c == null ? "" : Of(db, c).Html;

    public static string Css(AppDatabase db, Case c) => BaseCss + (c == null ? "" : Of(db, c).Css);

    static Facts Of(AppDatabase db, Case c)
    {
        var key = (c.Id, Lang.Cs);
        if (Cache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromSeconds(5)) return hit;
        var f = Build(db, c, key.Item2);
        Cache[key] = f;
        return f;
    }

    static string E(string s) => WebUtility.HtmlEncode(s ?? "");
    static string Pct(double v) => v.ToString("0.###", CultureInfo.InvariantCulture) + "%";

    static readonly string[] Palette = { "#2f80ed", "#eb5757", "#f2994a", "#27ae60", "#9b51e0", "#f2c94c", "#56ccf2", "#bb6bd9" };

    public static string Color(string own, int order)
    {
        var x = (own ?? "").Trim();
        if ((x.Length == 4 || x.Length == 7) && x[0] == '#' && x.Substring(1).All(Uri.IsHexDigit)) return x;
        return order >= 0 ? Palette[order % Palette.Length] : "#8a96a3";
    }

    public static bool HiddenOld(bool done, bool hasPriority, DateTime end, DateTime today) => done && hasPriority && end < today.AddDays(-28);

    static Facts Build(AppDatabase db, Case c, bool cs)
    {

        string D(DateTime d) => Lang.Day(cs, d);
        string Dy(DateTime d) => Lang.Date(cs, d);
        var f = new Facts { At = DateTime.UtcNow };
        var today = DateTime.Today;
        var b = ProjectPlan.Build(db, c, today);
        var plan = b.Plan;
        var tasks = b.Tasks;
        if (tasks.Count == 0) { f.Html = "<p class=\"empty\">" + "No tasks yet. Use Update the plan from a document or create the tasks by hand." + "</p>"; return f; }

        var pt = plan.Tasks.ToDictionary(t => t.Id);
        var successors = plan.Tasks.ToDictionary(t => t.Id, t => new List<ProjectPlan.PlanTask>());
        foreach (var t in plan.Tasks) foreach (var p in t.DependsOn.Where(successors.ContainsKey)) successors[p].Add(t);

        var disciplines = tasks.Where(t => t.Discipline != null).Select(t => t.Discipline).GroupBy(d => d.Id).Select(g => g.First()).OrderBy(d => d.Order).ThenBy(d => d.Name).ToList();
        var colorOf = disciplines.Select((d, i) => (d.Id, Color(d.Color, i))).ToDictionary(x => x.Id, x => x.Item2);
        string ColorOf(WorkItem t) => t.Discipline != null && colorOf.TryGetValue(t.Discipline.Id, out var col) ? col : Color(null, -1);

        bool Shown(WorkItem t) => !HiddenOld(t.State == WorkItemState.DONE, t.Priority != null && t.Priority != Priority.NONE, ProjectPlan.EndOf(t), today);
        var hidden = tasks.Count(t => !Shown(t));
        var shown = tasks.Where(Shown).ToList();

        var dates = shown.Select(ProjectPlan.StartOf).Concat(shown.Select(ProjectPlan.EndOf)).Concat(b.Milestones.Where(m => m.DueDate.HasValue).Select(m => m.DueDate.Value.Date)).ToList();
        if (dates.Count == 0) dates.Add(today);
        var from = new DateTime(dates.Min().Year, dates.Min().Month, 1);
        var to = new DateTime(dates.Max().Year, dates.Max().Month, 1).AddMonths(1).AddDays(-1);
        if (today < from) from = new DateTime(today.Year, today.Month, 1);
        if (today > to) to = new DateTime(today.Year, today.Month, 1).AddMonths(1).AddDays(-1);
        var span = Math.Max(1.0, (to - from).TotalDays + 1);
        var months = (to.Year - from.Year) * 12 + to.Month - from.Month + 1;
        var longSpan = months > 12;
        double X(DateTime d) => 100.0 * (d.Date - from).TotalDays / span;
        double W(DateTime a, DateTime z) => Math.Max(0.4, 100.0 * ((z.Date - a.Date).TotalDays + 1) / span);
        string MonthName(DateTime m) => Lang.Month(cs, m) + (longSpan ? "" : " " + m.ToString("yy", CultureInfo.InvariantCulture));

        var css = new StringBuilder();
        var n = 0;
        string Geo(string decl) { var cls = "g" + (++n).ToString(CultureInfo.InvariantCulture); css.Append(".tl .").Append(cls).Append('{').Append(decl).Append("}\n"); return cls; }

        var sb = new StringBuilder("<div class=\"tl\"><div class=\"legend\">");
        foreach (var d in disciplines) sb.Append($"<span class=\"lg\"><span class=\"dot {Geo("background-color:" + colorOf[d.Id])}\"></span>{E(d.Name)}</span>");
        sb.Append("<span class=\"lg\"><span class=\"sample s-crit\"></span>" + "no slack (critical path)" + "</span>");
        sb.Append("<span class=\"lg\"><span class=\"sample s-hand\"></span>" + "hand-off to another discipline" + "</span>");
        sb.Append("<span class=\"lg\"><span class=\"sample s-done\"></span>" + "done" + "</span>");
        sb.Append("<span class=\"lg\"><span class=\"sample s-wait\"></span>" + "waiting" + "</span>");
        sb.Append("<span class=\"lg\"><span class=\"sample s-today\"></span>" + "today" + "</span>");
        sb.Append("<span class=\"lg\">" + "CW at the end of a bar = the due date as a calendar week" + "</span>");
        if (hidden > 0) sb.Append("<span class=\"lg\">" + hidden + " closed tasks of the action list older than 4 weeks are on the Action list tab" + "</span>");
        sb.Append("</div>");
        css.Append(".tl .grid{min-width:").Append((280 + months * (months > 18 ? 44 : longSpan ? 60 : 90)).ToString(CultureInfo.InvariantCulture)).Append("px}\n");

        sb.Append("<div class=\"wrap\"><div class=\"grid\"><div class=\"row head\"><div class=\"label\">" + "Task" + "</div><div class=\"track\">");
        for (var q = new DateTime(from.Year, (from.Month - 1) / 3 * 3 + 1, 1); q <= to; q = q.AddMonths(3))
        {
            var qs = q < from ? from : q;
            var qe = q.AddMonths(3).AddDays(-1) > to ? to : q.AddMonths(3).AddDays(-1);
            sb.Append($"<span class=\"quarter {Geo("left:" + Pct(X(qs)) + ";width:" + Pct(W(qs, qe)))}\">Q{(q.Month - 1) / 3 + 1} {q.Year}</span>");
        }
        for (var m = from; m <= to; m = m.AddMonths(1)) sb.Append($"<span class=\"month {Geo("left:" + Pct(X(m)))}\">{MonthName(m)}</span>");
        sb.Append("</div></div>");

        void Group(string title, IEnumerable<WorkItem> rows)
        {
            var list = rows.OrderBy(ProjectPlan.StartOf).ThenBy(ActionList.CodeSort).ToList();
            if (list.Count == 0) return;
            sb.Append($"<div class=\"row group\"><div class=\"label\">{E(title)}</div><div class=\"track\"></div></div>");
            foreach (var t in list)
            {
                var p = pt[t.Id];
                var s = ProjectPlan.StartOf(t); var e = ProjectPlan.EndOf(t);
                var done = t.State == WorkItemState.DONE;
                var cls = "bar";
                if (plan.IsCritical(p)) cls += " crit";
                if (done) cls += " done";
                if (t.State == WorkItemState.WAITING) cls += " wait";
                var handoff = successors[t.Id].Any(x => x.DisciplineId.HasValue && p.DisciplineId.HasValue && x.DisciplineId != p.DisciplineId);
                var waits = (t.DependsOn ?? new List<WorkItem>()).Select(d => d.Code).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
                var tip = $"{t.Code} {t.Name} | {t.Discipline?.Name ?? "no discipline"} | {WorkItems.Responsible(t).IfEmpty("no assignee")} | {D(s)} – {Dy(e)} ({Lang.Week(cs, e)})"
                        + (MyWork.Hours(t) > 0 ? $" | {MyWork.Hours(t):0.#} h" : "")
                        + (p.Open ? ($" | slack {plan.SlackOf(p)} working days") : " | " + t.State?.Name)
                        + (waits.Count > 0 ? " | waits for " + string.Join(", ", waits) : "")
                        + (string.IsNullOrWhiteSpace(t.Deliverable) ? "" : " | hands over: " + t.Deliverable);
                var name = done ? "<s>" + E(t.Name ?? t.Title) + "</s>" : E(t.Name ?? t.Title);
                var color = ColorOf(t);
                sb.Append($"<div class=\"row\" title=\"{E(tip)}\"><div class=\"label\"><span class=\"dot {Geo("background-color:" + color)}\"></span><span class=\"key\">{E(t.Code)}</span><span class=\"name\">{name}</span></div><div class=\"track\">");
                sb.Append($"<span class=\"{cls} {Geo("left:" + Pct(X(s)) + ";width:" + Pct(W(s, e)) + ";background-color:" + color)}\"></span>");
                if (handoff) sb.Append($"<span class=\"hand {Geo("left:" + Pct(X(e.AddDays(1))))}\"></span>");
                sb.Append($"<span class=\"ktl {Geo("left:" + Pct(X(e.AddDays(1))))}\">{Lang.Week(cs, e)}</span>");
                sb.Append("</div></div>");
            }
        }
        foreach (var m in b.Milestones) Group($"{m.Code} {m.Name}".Trim(), shown.Where(t => t.Milestone != null && t.Milestone.Id == m.Id));
        Group("No milestone", shown.Where(t => t.Milestone == null || Gates.Cancelled(t.Milestone)));

        sb.Append("<div class=\"overlay\">");
        if (today >= from && today <= to) sb.Append($"<span class=\"line today {Geo("left:" + Pct(X(today)))}\"><span class=\"tag\">{"today"}</span></span>");
        var i = 0;
        foreach (var g in b.Milestones.Where(m => m.DueDate.HasValue && m.DueDate.Value.Date >= from && m.DueDate.Value.Date <= to).GroupBy(m => m.DueDate.Value.Date).OrderBy(g => g.Key))
        {
            sb.Append($"<span class=\"line ms {Geo("left:" + Pct(X(g.Key)))}\"><span class=\"tag {(i % 2 == 0 ? "t1" : "t2")}\">{E(string.Join(" · ", g.Select(m => m.Code)))} {D(g.Key)}</span></span>");
            i++;
        }
        sb.Append("</div></div></div></div>");
        f.Html = sb.ToString();
        f.Css = css.ToString();
        return f;
    }

    static string IfEmpty(this string s, string other) => string.IsNullOrWhiteSpace(s) ? other : s;

    const string BaseCss = @"
.tl{font-size:13px}
.tl .empty{color:var(--jv-surface-primary-secondaryText,#7b8794)}
.tl .legend{display:flex;flex-wrap:wrap;gap:6px 16px;margin:0 0 8px;color:var(--jv-surface-primary-secondaryText,#52606d);font-size:12px}
.tl .lg{display:inline-flex;gap:6px;align-items:center}
.tl .dot{display:inline-block;width:10px;height:10px;border-radius:3px;flex:none}
.tl .sample{display:inline-block;width:16px;height:8px;border-radius:3px;background-color:#9aa5b1}
.tl .sample.s-crit{box-shadow:0 0 0 1px var(--jv-surface-primary-main,#fff),0 0 0 3px #d03b3b}
.tl .sample.s-done{opacity:.45}
.tl .sample.s-wait{background-image:repeating-linear-gradient(135deg,transparent 0 3px,rgba(255,255,255,.7) 3px 6px)}
.tl .sample.s-hand{width:8px;height:8px;border-radius:0;background-color:var(--jv-surface-primary-main,#fff);border:2px solid var(--jv-surface-primary-primaryText,#3e4c59);transform:rotate(45deg)}
.tl .sample.s-today{width:0;height:12px;border-radius:0;background:none;border-left:2px dashed var(--jv-color-primary-main,#24527a)}
.tl .wrap{overflow-x:auto;border:1px solid var(--jv-component-layout-borderColor,#d9dee3);border-radius:8px;background-color:var(--jv-surface-primary-main,#fff)}
.tl .grid{min-width:1000px;position:relative}
.tl .quarter{position:absolute;top:0;height:20px;border-left:1px solid var(--jv-component-layout-borderColor,#bcc4cc);padding:3px 5px;font-size:12px;font-weight:600;color:var(--jv-surface-primary-primaryText,#3e4c59);white-space:nowrap;box-sizing:border-box;border-bottom:1px solid var(--jv-component-layout-borderColor,#d9dee3)}
.tl .ktl{position:absolute;top:8px;margin-left:4px;font-size:10px;line-height:14px;color:var(--jv-surface-primary-secondaryText,#52606d);white-space:nowrap}
.tl .row{display:grid;grid-template-columns:280px 1fr;border-bottom:1px solid var(--jv-component-datagrid-row-borderColor,#eef1f4);min-height:30px}
.tl .row.head{background-color:var(--jv-component-datagrid-header-background,#f3f5f7);height:44px;border-bottom:1px solid var(--jv-component-layout-borderColor,#d9dee3)}
.tl .row.group{background-color:var(--jv-component-datagrid-header-background,#f3f5f7);min-height:26px}
.tl .row.group .label{font-weight:600;font-size:12px;color:var(--jv-surface-primary-primaryText,#3e4c59)}
.tl .row.head .label{font-weight:600}
.tl .label{padding:6px 10px;border-right:1px solid var(--jv-component-layout-borderColor,#d9dee3);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;display:flex;gap:7px;align-items:center;min-width:0}
.tl .label .name{overflow:hidden;text-overflow:ellipsis}
.tl .key{color:var(--jv-surface-primary-secondaryText,#7b8794);font-variant-numeric:tabular-nums}
.tl .track{position:relative}
.tl .month{position:absolute;top:20px;bottom:0;border-left:1px solid var(--jv-component-layout-borderColor,#d9dee3);padding:4px 5px;font-size:11px;color:var(--jv-surface-primary-secondaryText,#52606d);white-space:nowrap}
.tl .bar{position:absolute;top:8px;height:14px;border-radius:4px}
.tl .bar.crit{box-shadow:0 0 0 2px var(--jv-surface-primary-main,#fff),0 0 0 4px #d03b3b}
.tl .bar.done{opacity:.35}
.tl .bar.wait{background-image:repeating-linear-gradient(135deg,transparent 0 5px,rgba(255,255,255,.65) 5px 9px)}
.tl .hand{position:absolute;top:9px;width:9px;height:9px;margin-left:-6px;background-color:var(--jv-surface-primary-main,#fff);border:2px solid var(--jv-surface-primary-primaryText,#3e4c59);transform:rotate(45deg)}
.tl .overlay{position:absolute;top:0;bottom:0;left:280px;right:0;pointer-events:none}
.tl .line{position:absolute;top:0;bottom:0;border-left:1px solid var(--jv-color-secondary-dark,#dfe2e8)}
.tl .line.today{border-left:1px dashed var(--jv-color-primary-main,#24527a)}
.tl .tag{position:absolute;top:46px;left:4px;font-size:11px;font-weight:600;background-color:var(--jv-surface-primary-main,#fff);color:var(--jv-surface-primary-primaryText,#3e4c59);padding:0 3px;white-space:nowrap}
.tl .line.today .tag{color:var(--jv-color-primary-main,#24527a)}
.tl .tag.t2{top:62px}
@media (max-width:640px){.tl .row{grid-template-columns:150px 1fr}.tl .overlay{left:150px}.tl .grid{min-width:860px}}
";
}
