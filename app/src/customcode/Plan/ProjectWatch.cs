namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class ProjectWatch
{
    public const string KeyPrefix = "alert:";

    public static readonly List<Func<AppDatabase, Case, DateTime, IEnumerable<WorkItemInbox.Spec>>> Extra = new List<Func<AppDatabase, Case, DateTime, IEnumerable<WorkItemInbox.Spec>>>();

    public static bool Czech(Tenant t) => false;
    public static string L(Tenant t, string en, string cs) => en;
    static string D(Tenant t, DateTime? d) => d.HasValue ? Lang.Date(Czech(t), d.Value) : "–";
    static string Iso(DateTime d) => d.ToString("yyyyMMdd");

    public static List<WorkItemInbox.Spec> Derive(ProjectPlan.Built b, Case c, DateTime now)
    {
        var plan = b.Plan; var tenant = b.Tenant; var h = plan.Holidays; var today = now.Date;

        var owner = c.Owner;
        var specs = new List<WorkItemInbox.Spec>();
        WorkItemInbox.Spec S(string key, WorkItemKind kind, Severity sev, string title, string body, Employee to) =>
            new WorkItemInbox.Spec { Key = KeyPrefix + key, Kind = kind, Severity = sev, Title = title, Body = body, Project = c, Assignee = to ?? owner, Tenant = c.Tenant, Due = today };

        var endangered = new List<(ProjectPlan.PlanMilestone M, int Slack, bool Late)>();
        foreach (var m in plan.Milestones.Where(m => !m.Reached && m.Due.HasValue))
        {
            var slack = plan.MilestoneSlack[m.Id];
            if (!slack.HasValue) continue;
            var level = Jeopardy.Milestone(m.Due, plan.Forecast[m.Id], slack, today);
            if (level == Jeopardy.Level.Ok) continue;
            endangered.Add((m, slack.Value, level == Jeopardy.Level.Late));
        }
        if (endangered.Count > 0)
        {
            var list = endangered.OrderBy(x => x.Late ? 0 : 1).ThenBy(x => x.Slack).ThenBy(x => x.M.Due).ToList();
            var anyLate = list.Any(x => x.Late);
            string Line(ProjectPlan.PlanMilestone m, int slack, bool late) => $"{m.Code} {m.Name}".Trim() + " – "
                + (late ? (slack < 0 ? $"forecast {-slack} working days after the due date {D(tenant, m.Due)}" : $"past the due date {D(tenant, m.Due)}")
                        : $"slack {slack} working days (due {D(tenant, m.Due)})");
            var lines = list.Select(x =>
            {
                var critical = string.Join(", ", plan.Open.Where(t => t.MilestoneId == x.M.Id && plan.IsCritical(t)).Select(t => (t.Code + " " + t.Name).Trim()).Take(6));
                return Line(x.M, x.Slack, x.Late) + (critical == "" ? "" : $"; critical tasks: {critical}");
            }).ToList();
            var names = string.Join(", ", list.Take(3).Select(x => $"{x.M.Code} {x.M.Name}".Trim())) + (list.Count > 3 ? $" (+{list.Count - 3})" : "");
            var fingerprint = string.Join("\n", list.Select(x => (x.M.Code + " " + x.M.Name).Trim() + ":" + (x.Late ? "late" : "tight")).OrderBy(x => x, StringComparer.Ordinal));
            specs.Add(S($"gates:{c.Id:N}:{Fnv(fingerprint):x8}", WorkItemKind.GATE_SLACK, anyLate ? Severity.CRITICAL : Severity.WARNING,
                (anyLate ? "Milestones late: " : "Little slack: ") + names,

                string.Join(" · ", lines) + ".", owner));
        }

        foreach (var x in plan.Handoffs.Where(x => x.To.Open && x.Date >= today && ProjectPlan.Between(today, x.Date, h) <= 5))
        {
            var inDays = ProjectPlan.Between(today, x.Date, h);
            var what = string.IsNullOrWhiteSpace(x.From.Deliverable) ? x.From.Name : x.From.Deliverable;
            specs.Add(S($"handoff:{x.From.Id:N}:{x.To.Id:N}:{Iso(x.Date)}", WorkItemKind.HANDOFF_SOON, x.AtRisk ? Severity.WARNING : Severity.INFO,
                $"Hand-off {x.From.Discipline} → {x.To.Discipline} in {inDays} days: {what}",
                $"{x.From.Code} {x.From.Name} ({(x.From.HasOwner ? x.From.Owner : "no owner")}) ends {D(tenant, x.Date)}; {x.To.Code} {x.To.Name} waits for it."
                + (x.AtRisk ? " No slack." : ""), b.Task(x.From).Assignee));
        }

        foreach (var t in plan.Open)
        {
            var w = b.Task(t);
            if (t.End < today)
                specs.Add(S($"overdue:{t.Id:N}:{Iso(t.End)}", WorkItemKind.OVERDUE, Severity.WARNING,
                    $"Overdue: {t.Code} {t.Name}",
                    $"Due {D(tenant, t.End)}. Mark it done or move its date - the plan counts with it.", w.Assignee));
            else if (t.Todo && t.Start < today && t.DependsOn.All(d => !plan.Tasks.Any(o => o.Id == d && o.Open)))
                specs.Add(S($"start:{t.Id:N}:{Iso(t.Start)}", WorkItemKind.SHOULD_HAVE_STARTED, Severity.INFO,
                    $"Should have started: {t.Code} {t.Name}",
                    $"Start {D(tenant, t.Start)}, still to do.", w.Assignee));
            if (!t.HasOwner && t.Start <= PlanCalendar.AddWorkdays(today, 10, h))
                specs.Add(S($"owner:{t.Id:N}", WorkItemKind.NO_OWNER, Severity.INFO,
                    $"No owner: {t.Code} {t.Name}",
                    $"Starts {D(tenant, t.Start)} ({t.Discipline}).", owner));
        }

        var gaps = Gaps(b, c, tenant, today);
        if (gaps != null) specs.Add(gaps);

        foreach (var x in plan.Conflicts.Where(x => x.Kind == "OVERLAP"))
            specs.Add(S($"overlap:{x.Task.Id:N}:{x.Other.Id:N}", WorkItemKind.OVERLAP, Severity.INFO,
                $"{x.Task.Code} starts before {x.Other.Code} ends",
                $"{x.Task.Name} starts {D(tenant, x.Task.Start)}, {x.Other.Name} ends {D(tenant, x.Other.End)}. Move the start or drop the dependency.", b.Task(x.Task).Assignee));
        return specs;
    }

    public static WorkItemInbox.Spec Gaps(ProjectPlan.Built b, Case c, Tenant tenant, DateTime today)
    {

        var plan = b.Plan;
        var open = plan.Open.ToList();
        var successors = new HashSet<Guid>(plan.Tasks.SelectMany(t => t.DependsOn));
        var noEstimate = new List<(ProjectPlan.PlanTask T, bool Strict)>();
        var noDependency = new List<ProjectPlan.PlanTask>();
        foreach (var t in open)
        {
            var w = b.Task(t);
            if (MyWork.Hours(w) <= 0m) noEstimate.Add((t, w.Priority == Priority.CRITICAL || w.Priority == Priority.HIGH));
            var linked = t.DependsOn.Count > 0 || successors.Contains(t.Id) || w.WaitingForItem != null || w.WaitingForCompany != null;
            if (!linked) noDependency.Add(t);
        }
        if (noEstimate.Count == 0 && noDependency.Count == 0) return null;
        var strict = noEstimate.Count(x => x.Strict);
        string List(IEnumerable<ProjectPlan.PlanTask> ts) { var l = ts.ToList(); return string.Join(", ", l.Take(15).Select(t => (t.Code + " " + t.Name).Trim())) + (l.Count > 15 ? $" … (+{l.Count - 15})" : ""); }

        string K(ProjectPlan.PlanTask t) => PlanImport.TaskKey(b.Task(t));
        var keys = string.Join("\n", noEstimate.Select(x => "e" + K(x.T)).Concat(noDependency.Select(t => "d" + K(t))).OrderBy(x => x, StringComparer.Ordinal));
        var ids = string.Join(",", noEstimate.Select(x => "e" + x.T.Id.ToString("N")).Concat(noDependency.Select(t => "d" + t.Id.ToString("N"))).OrderBy(x => x));
        var parts = new List<string>();
        if (noEstimate.Count > 0) parts.Add(($"{noEstimate.Count} without an estimate" + (strict > 0 ? $" ({strict} of priority 1)" : "")));
        if (noDependency.Count > 0) parts.Add($"{noDependency.Count} without a dependency");
        var body = new List<string>();
        if (strict > 0) body.Add("Priority 1 without an estimate (must have one): " + List(noEstimate.Where(x => x.Strict).Select(x => x.T)) + ".");
        if (noEstimate.Count > strict) body.Add("Other tasks without an estimate: " + List(noEstimate.Where(x => !x.Strict).Select(x => x.T)) + ".");
        if (noDependency.Count > 0) body.Add("Without a dependency (nothing before or after them, not waiting for anything): " + List(noDependency) + ".");
        body.Add("The load and the critical path cannot count with them - add the estimates and the dependencies.");
        return new WorkItemInbox.Spec
        {
            Key = KeyPrefix + $"gaps:{c.Id:N}:{Fnv(keys):x8}", LegacyKey = KeyPrefix + $"gaps:{c.Id:N}:{Fnv(ids):x8}", Kind = WorkItemKind.PLAN_GAPS, Severity = strict > 0 ? Severity.WARNING : Severity.INFO,
            Title = "Gaps in the plan: " + string.Join(", ", parts),

            Body = string.Join("\n", body), Project = c, Assignee = c.Owner, Tenant = c.Tenant, Due = today,
        };
    }

    public static uint Fnv(string s)
    {
        uint h = 2166136261;
        foreach (var ch in s ?? "") { h ^= ch; h *= 16777619; }
        return h;
    }

    public static string Run(AppDatabase db, Case c, DateTime now)
    {
        if (c == null || !CaseProcesses.ProjectManagement(c) || WorkItems.Importing) return "";
        ProjectPlan.Recalculate(db, c, now.Date);
        var b = ProjectPlan.Build(db, c, now.Date);
        var specs = Derive(b, c, now);
        specs.AddRange(Risks.Alerts(db, c, now));
        foreach (var rule in Extra)
            try { specs.AddRange(rule(db, c, now)); }
            catch (Exception ex) { App.Log.Warning($"[Expert] {c.Name}: {ex.Message}"); }
        var wanted = specs.GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.First());
        int raised = 0, closed = 0;
        foreach (var s in wanted.Values) { WorkItemInbox.Raise(db, s, out var created); if (created) raised++; }
        var cid = c.Id; var open = WorkItemState.OPEN;
        foreach (var item in db.WorkItemSet.Where(x => x.Case.Id == cid && x.State == open && x.Key.StartsWith(KeyPrefix)).ToList().Where(x => !wanted.ContainsKey(x.Key)))
        {
            item.State = WorkItemState.DONE;
            item.Reason = "resolved: no longer applies";
            item.ClosedAt = now;
            item.ClosedBy = WorkItemInbox.SystemCloser;
            closed++;
        }
        db.SaveChanges();
        return $"{c.Name}: {raised} new, {closed} resolved";
    }

    public static string RunAll(AppDatabase db, DateTime now, Tenant only = null)
    {
        var cases = (only == null ? db.CaseSet.Where(x => x.Tenant.Active) : Scope.TenantProjects(db, only, db.CaseSet)).Where(x => x.Process != null && x.Process.ProjectManagement && !x.ExcludeFromPlanning).ToList()
            .Where(x => x.Status != CaseStatus.CANCELED && x.Status != CaseStatus.RESOLVED && x.Status != CaseStatus.REJECTED)
            .Where(x => TenantModules.On(db, x, TenantModule.Plan)).ToList();
        var lines = new List<string>();
        foreach (var c in cases)
        {
            try { lines.Add(Run(db, c, now)); }
            catch (Exception ex) { App.Log.Warning($"[Expert] {c.Name}: {ex.Message}"); lines.Add(c.Name + ": " + ex.Message); }
        }
        return lines.Count == 0 ? "No projects under project management." : string.Join(" | ", lines);
    }
}
