namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;

public static class Portfolio
{

    public const string Late = "overdue", AtRisk = "at risk", Conflict = "conflict", Ok = "on track";

    public static string StateLabel(string state) => (state switch
    {
        Late => "late", AtRisk => "at risk", Conflict => "conflict", Ok => "on track", _ => state,
    });

    public static string StateText(AppDatabase db, Case c) => StateLabel(State(db, c));

    public static IQueryable<Case> Cases(AppDatabase db, IBusinessContext ctx)
    {
        var resolved = CaseStatus.RESOLVED; var canceled = CaseStatus.CANCELED; var rejected = CaseStatus.REJECTED;
        return Scope.Projects(db, ctx, db.CaseSet)
            .Where(c => c.Process != null && c.Process.ProjectManagement && !c.ExcludeFromPlanning && c.Status != resolved && c.Status != canceled && c.Status != rejected);
    }

    public static List<Case> LedCases(AppDatabase db, IBusinessContext ctx)
    {
        if (!MyDayFocus.Simple(db, ctx)) return new List<Case>();
        var resolved = CaseStatus.RESOLVED; var canceled = CaseStatus.CANCELED; var rejected = CaseStatus.REJECTED;
        return Scope.Projects(db, ctx, db.CaseSet)
            .Where(c => (c.Process == null || !c.Process.ProjectManagement) && c.Status != resolved && c.Status != canceled && c.Status != rejected)
            .ToList().OrderBy(c => c.Name).ToList();
    }

    public static string LastMeetingText(AppDatabase db, Case c)
    {
        var cid = c.Id; var now = DateTime.Now;
        var m = db.MeetingSet.Where(x => x.Projects.Any(p => p.Id == cid) && x.Date != null && x.Date <= now).OrderByDescending(x => x.Date).FirstOrDefault();
        return m == null ? "" : $"{Lang.Day(m.Date)} · {m.Name}";
    }

    public static string NextMeetingText(AppDatabase db, Case c)
    {
        var cid = c.Id; var now = DateTime.Now;
        var m = db.MeetingSet.Where(x => x.Projects.Any(p => p.Id == cid) && x.Date != null && x.Date > now).OrderBy(x => x.Date).FirstOrDefault();
        return m == null ? "" : $"{Lang.Day(m.Date)} · {m.Name}";
    }

    public static string OpenPointsText(AppDatabase db, Case c)
    {
        var n = MeetingScript.OpenDecisions(db, c).Count;
        return n == 0 ? "" : n.ToString();
    }

    public static string StateOf(bool late, bool conflict, int? nearestSlack, bool highRisk)
    {
        if (late) return Late;
        if (conflict) return Conflict;
        if (Jeopardy.IsTight(nearestSlack) || highRisk) return AtRisk;
        return Ok;
    }

    public static string State(AppDatabase db, Case c)
    {
        var today = DateTime.Today;
        var ms = ProjectPlan.Milestones(db, c).Where(m => m.ReachedAt == null && m.DueDate.HasValue).ToList();
        var late = ms.Any(m => Jeopardy.Of(m, today) == Jeopardy.Level.Late);
        var nearest = ms.OrderBy(m => m.DueDate).FirstOrDefault();
        var cid = c.Id; var open = WorkItemState.OPEN; var conflictKind = WorkItemKind.CAPACITY_CONFLICT;
        var conflict = db.WorkItemSet.Any(x => x.Case.Id == cid && x.State == open && x.Kind == conflictKind);
        return StateOf(late, conflict, (int?)nearest?.SlackDays, Risks.HasHighOpen(db, c));
    }

    public static string Sentence(AppDatabase db, Case c)
    {
        var cid = c.Id; var open = WorkItemState.OPEN; var work = WorkItemKind.WORK;
        var alerts = db.WorkItemSet.Where(x => x.Case.Id == cid && x.State == open && x.Kind != work).ToList();
        var top = alerts.OrderBy(x => x.Severity?.Rank ?? 9).ThenBy(x => x.DueDate ?? DateTime.MaxValue).FirstOrDefault();
        return top?.Title ?? "";
    }

    public static string CurrentGateText(AppDatabase db, Case c)
    {
        var g = Gates.CurrentGate(db, c);
        return g == null ? "" : $"{g.Code} {g.Name}".Trim();
    }

    public static string NextMilestoneText(AppDatabase db, Case c)
    {
        var m = Gates.NextMilestone(db, c);
        return m == null ? "" : $"{m.Code} {m.Name} · {Lang.Date(m.DueDate)}".Trim();
    }

    public static string Summary(AppDatabase db, IBusinessContext ctx)
    {
        var cases = Cases(db, ctx).ToList();
        var states = cases.Select(c => State(db, c)).ToList();
        var ids = cases.Select(c => c.Id).ToList();
        var next = db.MilestoneSet.Where(m => ids.Contains(m.Case.Id) && m.ReachedAt == null && m.CancelledAt == null && m.DueDate != null).OrderBy(m => m.DueDate).FirstOrDefault();
        var tenant = TenantContext.Current(db, ctx); var tid = tenant?.Id;
        var top = db.LoadCellSet.Where(x => x.Tenant.Id == tid && x.Discipline != null).OrderByDescending(x => x.Percent).FirstOrDefault();
        var timeOn = TenantModules.On(tenant, TenantModule.Time);
        var atRisk = states.Count(s => s == AtRisk || s == Late); var conflicts = states.Count(s => s == Conflict);
        var nextText = next == null ? "–" : $"{next.Case.Name} {next.Code} {Lang.Day(next.DueDate)}";
        var topText = top == null ? "–" : $"{top.Discipline.Name} {top.Percent:0} % ({Lang.Week((int)top.IsoWeek)})";

        var led = LedCases(db, ctx).Count;
        if (led > 0)
            return $"Projects with a plan: {cases.Count} (at risk {atRisk}, in conflict {conflicts}) · led by their description: {led} · next milestone: {nextText}";
        if (!Lang.Cs)
            return $"Projects: {cases.Count} (at risk {atRisk}, in conflict {conflicts}) · next milestone: {nextText} · "
                 + $"highest overload: {topText} · {(timeOn ? "time is tracked" : "time is not tracked")}";
        var time = timeOn ? "time tracking on" : "time tracking off";
        return $"Projects: {cases.Count} ({atRisk} at risk, {conflicts} in conflict) · "
             + $"next milestone: {nextText} · "
             + $"peak overload: {topText} · {time}";
    }

    static string E(string s) => WebUtility.HtmlEncode(s ?? "");

    public static readonly string TimelineCss = @"
.tl{position:relative;font-size:12px}
.tl .hdr{display:flex;margin-left:180px;border-bottom:1px solid #e5e7eb}
.tl .hdr div{flex:1;text-align:center;color:#6b7280;padding:2px 0}
.tl .row{display:flex;align-items:center;height:26px;border-bottom:1px solid #f3f4f6}
.tl .lbl{width:180px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;padding-right:6px}
.tl .lane{position:relative;flex:1;height:100%}
.tl .bar{position:absolute;top:8px;height:10px;background:#c7dbff;border-radius:3px}
.tl .ms{position:absolute;top:4px;width:12px;height:12px;margin-left:-6px;transform:rotate(45deg);background:#2563eb}
.tl .ms.gate{background:#7c3aed}.tl .ms.done{background:#16a34a}.tl .ms.late{background:#dc2626}
.tl .today{position:absolute;top:0;bottom:0;width:2px;background:#ef4444;margin-left:-1px}
.tl .cap{position:absolute;top:-1px;font-size:10px;white-space:nowrap;margin-left:8px;color:#374151}
.tl .cap.low{top:13px}
" + Steps();

    static string Steps()
    {
        var sb = new StringBuilder();
        for (var i = 0; i <= 200; i++)
        {
            var v = (i / 2m).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            sb.Append(".tl .l").Append(i).Append("{left:").Append(v).Append("%}.tl .w").Append(i).Append("{width:").Append(v).Append("%}\n");
        }
        return sb.ToString();
    }

    public sealed class Lane
    {
        public string Label = "";
        public DateTime? From;
        public DateTime? To;
        public List<(DateTime Date, string Text, string Cls)> Marks = new List<(DateTime, string, string)>();
    }

    public static string TimelineHtml(List<Lane> lanes, DateTime from, int months)
    {
        var start = new DateTime(from.Year, from.Month, 1);
        var end = start.AddMonths(months);
        var total = (end - start).TotalDays;
        int Step(DateTime d) => (int)Math.Round(Math.Max(0, Math.Min(100, (d - start).TotalDays / total * 100)) * 2);
        var sb = new StringBuilder("<div class=\"tl\"><div class=\"hdr\">");
        for (var i = 0; i < months; i++) { var mo = start.AddMonths(i); sb.Append("<div>").Append(Lang.Month(Lang.Cs, mo)).Append(' ').Append(mo.ToString("yy", System.Globalization.CultureInfo.InvariantCulture)).Append("</div>"); }
        sb.Append("</div>");
        foreach (var l in lanes)
        {
            sb.Append("<div class=\"row\"><div class=\"lbl\" title=\"").Append(E(l.Label)).Append("\">").Append(E(l.Label)).Append("</div><div class=\"lane\">");
            if (l.From.HasValue && l.To.HasValue && l.To >= start && l.From <= end)
            {
                var a = l.From.Value < start ? start : l.From.Value; var b = l.To.Value > end ? end : l.To.Value;
                sb.Append("<div class=\"bar l").Append(Step(a)).Append(" w").Append(Math.Max(1, Step(b) - Step(a))).Append("\"></div>");
            }
            var last = -100; var low = false;
            foreach (var m in l.Marks.Where(m => m.Date >= start && m.Date <= end).OrderBy(m => m.Date))
            {
                var st = Step(m.Date);
                low = st - last < 8 && !low; last = st;
                sb.Append("<div class=\"ms ").Append(m.Cls).Append(" l").Append(st).Append("\" title=\"").Append(E(m.Text)).Append("\"></div>")
                  .Append("<div class=\"cap l").Append(st).Append(low ? " low" : "").Append("\">").Append(E(m.Text.Split(' ')[0])).Append("</div>");
            }
            if (DateTime.Today >= start && DateTime.Today <= end) sb.Append("<div class=\"today l").Append(Step(DateTime.Today)).Append("\"></div>");
            sb.Append("</div></div>");
        }
        sb.Append("</div>");
        return lanes.Count == 0 ? "<p>" + "No projects with milestones." + "</p>" : sb.ToString();
    }

    static Lane MilestoneMarks(Lane lane, IEnumerable<Milestone> ms)
    {
        foreach (var m in ms.Where(m => m.DueDate.HasValue))
        {
            var cls = (m.Kind == MilestoneKind.GATE ? "gate " : "") + (m.ReachedAt.HasValue ? "done" : m.DueDate.Value.Date < DateTime.Today || (m.Forecast.HasValue && m.Forecast > m.DueDate) ? "late" : "");
            lane.Marks.Add((m.DueDate.Value, $"{m.Code} {m.Name} {Lang.Date(m.DueDate)}".Trim(), cls));
        }
        return lane;
    }

    public static string PortfolioTimeline(AppDatabase db, IBusinessContext ctx)
    {
        var lanes = new List<Lane>();
        foreach (var c in Cases(db, ctx).ToList().OrderBy(c => c.Name))
            lanes.Add(MilestoneMarks(new Lane { Label = c.Name, From = c.EstimatedStart, To = c.PromisedDate ?? c.EstimatedFinish }, ProjectPlan.Milestones(db, c)));
        return TimelineHtml(lanes, DateTime.Today.AddMonths(-1), 9);
    }

    public static string ProjectTimeline(AppDatabase db, Case c)
    {
        if (c == null) return "";
        var ms = ProjectPlan.Milestones(db, c);
        var tasks = ProjectPlan.Tasks(db, c).OrderBy(t => t.Milestone?.Order ?? 999).ThenBy(t => ProjectPlan.StartOf(t)).ToList();
        var lanes = new List<Lane> { MilestoneMarks(new Lane { Label = "Milestones and gates" }, ms) };
        foreach (var t in tasks.Take(80))
            lanes.Add(new Lane { Label = ((t.Code ?? "") + " " + (t.Name ?? t.Title ?? "")).Trim(), From = ProjectPlan.StartOf(t), To = ProjectPlan.EndOf(t) });
        var dates = tasks.Select(t => ProjectPlan.StartOf(t)).Concat(ms.Where(m => m.DueDate.HasValue).Select(m => m.DueDate.Value)).ToList();
        var from = dates.Count > 0 ? dates.Min() : DateTime.Today;
        var to = tasks.Select(t => ProjectPlan.EndOf(t)).Concat(ms.Where(m => m.DueDate.HasValue).Select(m => m.DueDate.Value)).DefaultIfEmpty(DateTime.Today.AddMonths(6)).Max();
        var months = Math.Max(3, Math.Min(30, ((to.Year - from.Year) * 12 + to.Month - from.Month) + 2));
        return TimelineHtml(lanes, from, months);
    }
}

public static class Risks
{
    public static bool IsHigh(Risk r) => r != null && (r.Level == RiskLevel.HIGH || r.Level == RiskLevel.CRITICAL);

    public static List<Risk> Open(AppDatabase db, Case c)
    {
        var cid = c.Id; var open = RiskState.OPEN;
        return db.RiskSet.Where(r => r.Case.Id == cid && r.State == open).ToList();
    }

    public static bool HasHighOpen(AppDatabase db, Case c) => Open(db, c).Any(IsHigh);

    public static IEnumerable<WorkItemInbox.Spec> Alerts(AppDatabase db, Case c, DateTime now) =>
        Open(db, c).Where(r => IsHigh(r) && string.IsNullOrWhiteSpace(r.Mitigation)).Select(r => new WorkItemInbox.Spec
        {
            Key = ProjectWatch.KeyPrefix + "risk:" + r.Id.ToString("N"), Kind = WorkItemKind.RISK_NO_MITIGATION,
            Severity = r.Level == RiskLevel.CRITICAL ? Severity.CRITICAL : Severity.WARNING,
            Title = "Risk without a mitigation: " + r.Title,
            Body = "Agree on a mitigation and who takes care of it.",
            Project = c, Assignee = r.Owner ?? c.Owner, Tenant = c.Tenant, Due = now.Date.AddDays(3),
        });
}

public static class CaseUi
{
    static string E(string s) => WebUtility.HtmlEncode(s ?? "");

    public static string HandoffsHtml(AppDatabase db, Case c) => HandoffsHtml(db, c, null);

    public static string HandoffsHtml(AppDatabase db, Case c, int? days)
    {
        if (c == null || !CaseProcesses.ProjectManagement(c)) return "";
        var b = ProjectPlan.Build(db, c, DateTime.Today);
        var list = days.HasValue
            ? b.Plan.Handoffs.Where(h => h.To.Open && h.Date >= DateTime.Today && h.Date <= DateTime.Today.AddDays(days.Value)).ToList()
            : b.Plan.Handoffs;
        if (list.Count == 0)
            return days.HasValue
                ? ($"<p>No hand-off between disciplines in the next {days} days.</p>")
                : "<p>No hand-offs. They come from the dependencies between tasks of two different disciplines – fill in “Depends on” and the discipline of the tasks.</p>";

        string Th(string en, string cs) => "<th style=\"text-align:left;padding:4px\">" + Lang.L(en, cs) + "</th>";
        const string Td = "<td style=\"padding:4px\">";
        string Side(ProjectPlan.PlanTask t) =>
            "<b>" + E(t.Discipline) + "</b><br/>" + E($"{t.Code} {t.Name}".Trim()) + "<br/><span class=\"ho-muted\">" + E(t.Owner) + "</span>";
        var sb = new StringBuilder("<div class=\"ho-wrap\"><table class=\"ho\" style=\"border-collapse:collapse;font-size:13px\"><tr>" + Th("When", "When") + Th("From", "From") + Th("To", "To") + Th("What", "What") + "<th></th></tr>");
        foreach (var h in list)
            sb.Append("<tr>").Append(Td).Append(E(Lang.Date(h.Date))).Append("</td>")
              .Append(Td).Append(Side(h.From)).Append("</td>")
              .Append(Td).Append(Side(h.To)).Append("</td>")
              .Append(Td).Append(E(string.IsNullOrWhiteSpace(h.From.Deliverable) ? h.From.Name : h.From.Deliverable)).Append("</td>")
              .Append("<td style=\"padding:4px;color:#dc2626\">").Append(h.AtRisk ? "<span class=\"ho-risk\">" + "no slack" + "</span>" : "").Append("</td></tr>");
        return sb.Append("</table></div>").ToString();
    }

    public const string HandoffsCss = @"
.ho-wrap{overflow-x:auto;max-width:100%;background:var(--jv-component-layout-surface-background,var(--jv-component-datagrid-background,#ffffff));border-radius:var(--jv-component-layout-borderRadius,.75rem);box-shadow:var(--jv-component-layout-surface-boxShadow,0 1px 3px 0 rgb(16 24 40 / 0.06),0 1px 2px -1px rgb(16 24 40 / 0.04))}
.ho tr:last-child td{border-bottom:0}
table.ho{border-collapse:collapse;width:100%;font-size:13px;color:var(--jv-surface-primary-primaryText,#1f2937)}
.ho th{text-align:left;font-weight:600;padding:8px 10px;border-bottom:2px solid var(--jv-component-layout-borderColor,#e5e7eb);white-space:nowrap}
.ho td{padding:8px 10px;vertical-align:top;border-bottom:1px solid var(--jv-component-layout-borderColor,#e5e7eb);line-height:1.4}
.ho td:first-child{white-space:nowrap}
.ho .ho-muted{color:var(--jv-surface-primary-secondaryText,#6b7280);font-size:12px}
.ho .ho-risk{display:inline-block;padding:2px 8px;border-radius:10px;border:1px solid #b91c1c;color:#b91c1c;font-size:12px;font-weight:600;white-space:nowrap}
p{margin:0}
";

    public static string Subtitle(Case c)
    {
        if (c == null) return "";
        if (!CaseProcesses.ProjectManagement(c)) return $"{c.Company?.Name} | {c.Product?.Name}";
        var parts = new List<string> { c.Process?.Name ?? "" };
        parts.Add("lead " + (c.Owner?.Name ?? "–"));
        parts.Add(c.PlanRecalculatedAt.HasValue ? "plan recalculated " + Lang.Stamp(c.PlanRecalculatedAt) : "plan not recalculated yet");
        return string.Join(" · ", parts.Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    public static bool HasPlan(AppDatabase db, Case c)
    {
        if (c == null) return false;
        var cid = c.Id; var work = WorkItemKind.WORK;
        return db.WorkItemSet.Any(w => w.Case.Id == cid && w.Kind == work) || db.MilestoneSet.Any(m => m.Case.Id == cid);
    }

    public static IQueryable<WorkItem> Alerts(AppDatabase db, Case c)
    {
        var cid = c.Id; var open = WorkItemState.OPEN; var prefix = ProjectWatch.KeyPrefix;
        return db.WorkItemSet.Where(x => x.Case.Id == cid && x.State == open && x.Key.StartsWith(prefix));
    }

    public static string Kpi(AppDatabase db, Case c, string what)
    {
        if (c == null) return "0";
        var cid = c.Id;
        switch (what)
        {
            case "open": return WorkItems.OpenWork(db.WorkItemSet).Count(w => w.Case.Id == cid).ToString();
            case "critical": return WorkItems.OpenWork(db.WorkItemSet).Count(w => w.Case.Id == cid && w.Critical).ToString();
            case "handoffs":
                var b = ProjectPlan.Build(db, c, DateTime.Today);
                return b.Plan.Handoffs.Count(h => h.To.Open && h.Date >= DateTime.Today && h.Date <= DateTime.Today.AddDays(14)).ToString();
            case "alerts": return Alerts(db, c).Count().ToString();
            case "proposals": var proposed = ProposalState.PROPOSED; return db.ProposalSet.Count(p => p.Case.Id == cid && p.State == proposed).ToString();
            case "risks": var openRisk = RiskState.OPEN; return db.RiskSet.Count(r => r.Case.Id == cid && r.State == openRisk).ToString();
            default: return "";
        }
    }

    public static string Overview(AppDatabase db, Case c)
    {
        if (c == null) return "";
        var parts = new List<string> { "Process: " + (c.Process?.Name ?? "–") };
        if (CaseProcesses.ProjectManagement(c))
        {
            var g = Gates.CurrentGate(db, c);
            parts.Add("gate: " + (g == null ? "–" : $"{g.Code} {g.Name}" + (g.SlackDays.HasValue ? $" ({"slack"} {g.SlackDays} d)" : "")));
            var m = Gates.NextMilestone(db, c);
            parts.Add("next milestone: " + (m == null ? "–" : $"{m.Code} {Lang.Date(m.DueDate)}"));
            parts.Add("state: " + Portfolio.StateText(db, c));
        }
        if (c.PromisedDate.HasValue) parts.Add("promised: " + Lang.Date(c.PromisedDate));
        return string.Join(" · ", parts);
    }
}
