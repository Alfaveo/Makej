namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

public static class ProposalEdit
{
    static bool Cs => false;
    static string L(string en, string cs) => en;

    public static string TargetError(AppDatabase db, IBusinessContext ctx, Proposal p)
    {
        if (p == null) return "No proposal.";
        var tenant = Scope.TenantOf(db, p)?.Id;
        if (p.Case != null && (Scope.TenantOf(db, p.Case)?.Id != tenant || !Scope.CanView(db, ctx, p.Case)))
            return "The project of the proposal is not one of the projects you see in this company.";
        if (p.WorkItem != null && (p.Case == null || p.WorkItem.Case == null || p.WorkItem.Case.Id != p.Case.Id))
            return "The task of the proposal is not a task of its project.";
        if (p.Milestone != null && (p.Case == null || p.Milestone.Case == null || p.Milestone.Case.Id != p.Case.Id))
            return "The milestone of the proposal is not a milestone of its project.";
        if (p.Meeting != null && Scope.TenantOf(db, p.Meeting)?.Id != tenant)
            return "The meeting of the proposal is of another company.";
        return "";
    }

    public static bool TargetOk(AppDatabase db, IBusinessContext ctx, Proposal p) => TargetError(db, ctx, p) == "";

    public static void Check(AppDatabase db, IBusinessContext ctx, Proposal p)
    {
        var error = TargetError(db, ctx, p);
        if (error != "") throw new BusinessException(error);
    }

    public static bool AboutTask(ProposalKind k) => k == ProposalKind.DATE_CHANGE || k == ProposalKind.STATE_CHANGE || k == ProposalKind.TASK_CHANGE;

    public static bool ShowsTask(ProposalKind k) => AboutTask(k);
    public static bool ShowsMilestone(ProposalKind k) => k == ProposalKind.TASK || k == ProposalKind.TASK_CHANGE || k == ProposalKind.DATE_CHANGE;
    public static bool ShowsName(ProposalKind k) => k == ProposalKind.TASK || k == ProposalKind.TASK_CHANGE || k == ProposalKind.MILESTONE || k == ProposalKind.RISK;
    public static bool ShowsWork(ProposalKind k) => k == ProposalKind.TASK || k == ProposalKind.TASK_CHANGE;
    public static bool ShowsDue(ProposalKind k) => k == ProposalKind.TASK || k == ProposalKind.TASK_CHANGE || k == ProposalKind.MILESTONE || k == ProposalKind.DATE_CHANGE;
    public static bool ShowsDependsOn(ProposalKind k) => k == ProposalKind.TASK;
    public static bool ShowsState(ProposalKind k) => k == ProposalKind.STATE_CHANGE;
    public static bool ShowsRisk(ProposalKind k) => k == ProposalKind.RISK;

    public static string DueLabel(ProposalKind k) => k == ProposalKind.DATE_CHANGE ? "New date" : k == ProposalKind.PROJECT ? "End" : "Due date";
    public static string NameLabel(ProposalKind k) => k == ProposalKind.RISK ? "Risk" : k == ProposalKind.PROJECT ? "Name of the project" : "Name";
    public static string OwnerLabel(ProposalKind k) => k == ProposalKind.PROJECT ? "Project leader" : "Assignee";
    public static string StartLabel(ProposalKind k) => "Start";
    public static string CaseLabel(ProposalKind k) => k == ProposalKind.REOPEN ? "Project to reopen" : "Project";
    public static string MilestoneLabel(ProposalKind k) => k == ProposalKind.DATE_CHANGE ? "Milestone (moved when no task is chosen)" : "Milestone of the task";

    static T Read<T>(Proposal p, Func<JsonElement, T> read)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(p?.Payload) ? "{}" : p.Payload);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? read(doc.RootElement) : default;
        }
        catch (JsonException) { return default; }
    }

    public static WorkItem Task(AppDatabase db, Proposal p) =>
        p == null || !AboutTask(p.Kind) ? null : p.WorkItem ?? Read(p, e => Proposals.TaskOf(db, p, e));

    public static Milestone Milestone(AppDatabase db, Proposal p)
    {
        if (p == null || p.Case == null) return null;
        if (p.Kind == ProposalKind.TASK || p.Kind == ProposalKind.TASK_CHANGE) return Read(p, e => Proposals.MilestoneOf(db, p.Case, Proposals.Str(e, "milestone")));
        if (p.Kind == ProposalKind.DATE_CHANGE && Task(db, p) == null)
            return p.Milestone != null && p.Milestone.Case == p.Case ? p.Milestone : Read(p, e => Proposals.MilestoneOf(db, p.Case, Proposals.Any(e, "task", "key", "code", "milestone")));
        return null;
    }

    public static string Name(Proposal p) => p == null ? "" : Read(p, e =>
        p.Kind == ProposalKind.TASK ? Proposals.Any(e, "name", "title") : p.Kind == ProposalKind.RISK ? Proposals.Str(e, "title") : Proposals.Str(e, "name")) ?? "";

    public static Employee Owner(AppDatabase db, Proposal p) =>
        p == null ? null : p.Kind == ProposalKind.PROJECT
            ? Read(p, e => Load.PeopleOf(db, Scope.TenantOf(db, p)).FirstOrDefault(x => x.Name == Proposals.Any(e, "owner", "leader", "manager").Trim()))
            : Read(p, e => Proposals.PersonOf(db, p.Case, Proposals.Any(e, "owner", "assignee", "responsible", "person")));

    public static Discipline Discipline(AppDatabase db, Proposal p) =>
        p == null ? null : Read(p, e => Proposals.DisciplineOf(db, p.Case, Proposals.Str(e, "discipline")));

    public static DateTime? Start(Proposal p) => p == null ? null : Read(p, e => Proposals.AnyDate(e, "start", "startDate"));

    public static DateTime? Due(Proposal p) => p == null ? null : Read(p, e =>
        p.Kind == ProposalKind.DATE_CHANGE ? Proposals.AnyDate(e, "date", "due", "newDue", "newDate", "dueDate")
        : p.Kind == ProposalKind.PROJECT ? Proposals.AnyDate(e, "finish", "end", "due", "dueDate")
        : p.Kind == ProposalKind.TASK_CHANGE ? Proposals.AnyDate(e, "due", "dueDate", "date")
        : p.Kind == ProposalKind.MILESTONE ? Proposals.Date(e, "due")
        : Proposals.AnyDate(e, "due", "dueDate", "end", "date"));

    public static decimal? Hours(Proposal p)
    {
        var h = p == null ? 0m : Read(p, e => Proposals.AnyNum(e, "hours", "estimateHours", "estimatedHours", "estimate"));
        return h > 0m ? h : null;
    }

    public static string DependsOn(Proposal p) => p == null ? "" : Read(p, e => string.Join(", ", Proposals.Strs(e, "dependsOn"))) ?? "";

    public static WorkItemState State(Proposal p)
    {
        var code = (p == null ? "" : Read(p, e => Proposals.Any(e, "state", "status")) ?? "").ToUpperInvariant();
        return code == "DONE" ? WorkItemState.DONE : code == "WAITING" ? WorkItemState.WAITING : code == "IN_PROGRESS" ? WorkItemState.IN_PROGRESS
            : code == "CANCELED" || code == "DISMISSED" ? WorkItemState.DISMISSED : WorkItemState.OPEN;
    }

    public static RiskLevel Level(Proposal p)
    {
        var code = (p == null ? "" : Read(p, e => Proposals.Str(e, "level")) ?? "").ToUpperInvariant();
        return code == "CRITICAL" ? RiskLevel.CRITICAL : code == "HIGH" ? RiskLevel.HIGH : code == "LOW" ? RiskLevel.LOW : RiskLevel.MEDIUM;
    }

    public static string Mitigation(Proposal p) => p == null ? "" : Read(p, e => Proposals.Str(e, "mitigation")) ?? "";

    public static ReviewProposalModel ModelOf(AppDatabase db, Proposal p)
    {
        if (p == null) return null;
        var name = Name(p);
        if (p.Kind == ProposalKind.PROJECT) name = MeetingProposals.Name(p);
        if (name == "" && (ShowsName(p.Kind) || p.Kind == ProposalKind.NOTE || p.Kind == ProposalKind.DECISION) && p.Kind != ProposalKind.TASK_CHANGE) name = p.Title ?? "";
        return new ReviewProposalModel
        {
            Proposal = p, Case = p.Case, Kind = p.Kind, Task = Task(db, p), Milestone = Milestone(db, p), Name = name, Owner = Owner(db, p),
            Discipline = Discipline(db, p), Start = Start(p), Due = Due(p), Hours = Hours(p), DependsOn = DependsOn(p), TaskState = State(p),
            Level = Level(p), Mitigation = Mitigation(p),
            Sponsor = MeetingProposals.Sponsor(p), Goal = MeetingProposals.Goal(p), Reason = MeetingProposals.Reason(p),
        };
    }

    public static bool Changed(AppDatabase db, ReviewProposalModel m)
    {
        if (m?.Proposal == null) return false;
        var o = ModelOf(db, m.Proposal);
        static bool Same(Guid? a, Guid? b) => a == b;
        static bool Text(string a, string b) => (a ?? "").Trim() == (b ?? "").Trim();
        return !(Same(m.Case?.Id, o.Case?.Id) && m.Kind?.Code == o.Kind?.Code && Same(m.Task?.Id, o.Task?.Id) && Same(m.Milestone?.Id, o.Milestone?.Id)
            && Text(m.Name, o.Name) && Same(m.Owner?.Id, o.Owner?.Id) && Same(m.Discipline?.Id, o.Discipline?.Id) && m.Start?.Date == o.Start?.Date
            && m.Due?.Date == o.Due?.Date && (m.Hours ?? 0m) == (o.Hours ?? 0m) && Text(m.DependsOn, o.DependsOn) && m.TaskState?.Code == o.TaskState?.Code
            && m.Level?.Code == o.Level?.Code && Text(m.Mitigation, o.Mitigation)
            && Text(m.Sponsor, o.Sponsor) && Text(m.Goal, o.Goal) && Text(m.Reason, o.Reason));
    }

    static string[] KeysOf(string field) => field switch
    {
        "owner" => OwnerKeys, "hours" => HourKeys, "due" => new[] { "due", "dueDate", "date" }, "start" => new[] { "start", "startDate" },
        "name" => new[] { "name" }, "discipline" => new[] { "discipline" }, "milestone" => new[] { "milestone" }, _ => new string[0],
    };

    public static bool Shows(ReviewProposalModel m, string field)
    {
        if (m?.Proposal == null || m.Kind == null) return false;
        var k = m.Kind;

        if (k == ProposalKind.PROJECT) return field is "name" or "owner" or "start" or "due" or "sponsor" or "goal";
        if (k == ProposalKind.REOPEN) return field is "case" or "reason";
        if (field == "case") return true;
        var rule = field switch
        {
            "kind" => m.Proposal.Kind == ProposalKind.NOTE,
            "task" => ShowsTask(k),
            "milestone" => ShowsMilestone(k) && !(k == ProposalKind.DATE_CHANGE && m.Task != null),
            "name" => ShowsName(k),
            "owner" or "discipline" or "start" or "hours" => ShowsWork(k),
            "due" => ShowsDue(k),
            "dependsOn" => ShowsDependsOn(k),
            "state" => ShowsState(k),
            "level" or "mitigation" => ShowsRisk(k),
            _ => false,
        };
        if (!rule || k != ProposalKind.TASK_CHANGE || m.Proposal.Kind != ProposalKind.TASK_CHANGE || field == "task") return rule;
        var keys = KeysOf(field);
        return Read(m.Proposal, e => keys.Any(key => Proposals.Str(e, key) != ""));
    }

    static readonly string[] FullOrder = { "kind", "name", "case", "task", "owner", "due", "state", "level", "mitigation", "sponsor", "reason", "goal" };

    static readonly string[] OtherOrder = { "kind", "name", "case", "task", "owner", "milestone", "start", "due", "hours", "dependsOn", "state", "level", "mitigation", "sponsor", "reason", "goal" };

    public static string Slot(AppDatabase db, IBusinessContext ctx, ReviewProposalModel m, string field)
    {
        var shown = (MyDayFocus.Full(db, ctx) ? FullOrder : OtherOrder).Where(f => Shows(m, f)).ToList();
        var i = shown.IndexOf(field);
        if (i < 0) return "";
        if (shown.Count % 2 == 1) { if (i == 0) return "W"; i--; }
        return (i % 2 == 0 ? "L" : "R") + (i / 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public static bool HasRow(AppDatabase db, IBusinessContext ctx, ReviewProposalModel m, int row)
    {
        var n = (MyDayFocus.Full(db, ctx) ? FullOrder : OtherOrder).Count(f => Shows(m, f));
        if (n % 2 == 1) n--;
        return row * 2 < n;
    }

    public static IEnumerable<ProposalKind> NoteKinds() => new[] { ProposalKind.NOTE, ProposalKind.TASK, ProposalKind.RISK, ProposalKind.DECISION };

    public static string KindOption(ProposalKind k) =>
        k == null ? "" : k == ProposalKind.NOTE ? "Keep it a note" : k.Name;

    public static IQueryable<Case> Projects(AppDatabase db, IBusinessContext ctx, Proposal p)
    {
        var tid = p == null ? null : Scope.TenantOf(db, p)?.Id;
        var ids = Scope.Projects(db, ctx, db.CaseSet).ToList().Where(c => Scope.TenantOf(db, c)?.Id == tid).Select(c => c.Id).ToList();
        return db.CaseSet.Where(c => ids.Contains(c.Id)).OrderBy(c => c.Name);
    }

    public static IQueryable<WorkItem> Tasks(AppDatabase db, IBusinessContext ctx, Case c)
    {
        if (c == null || !Scope.CanView(db, ctx, c)) return db.WorkItemSet.Where(w => false);
        var cid = c.Id; var work = WorkItemKind.WORK;
        return db.WorkItemSet.Where(w => w.Case.Id == cid && w.Kind == work).OrderBy(w => w.Code);
    }

    public static IQueryable<Milestone> Milestones(AppDatabase db, IBusinessContext ctx, Case c)
    {
        if (c == null || !Scope.CanView(db, ctx, c)) return db.MilestoneSet.Where(m => false);
        var cid = c.Id;
        return db.MilestoneSet.Where(m => m.Case.Id == cid && m.CancelledAt == null).OrderBy(m => m.DueDate);
    }

    public static List<Employee> People(AppDatabase db, IBusinessContext ctx, Proposal p) =>
        p == null || !Scope.CanView(db, ctx, p) ? new List<Employee>() : Load.PeopleOf(db, Scope.TenantOf(db, p)).OrderBy(e => e.Name).ToList();

    public static IQueryable<Discipline> Disciplines(AppDatabase db, IBusinessContext ctx, Proposal p)
    {
        if (p == null || !Scope.CanView(db, ctx, p)) return db.DisciplineSet.Where(d => false);
        return TenantConfig.Of(Scope.TenantOf(db, p), db.DisciplineSet).OrderBy(d => d.Order).ThenBy(d => d.Name);
    }

    public static bool MayOpen(AppDatabase db, IBusinessContext ctx, Proposal p, Case c) =>
        p != null && Scope.CanView(db, ctx, p) && (c == null || (Scope.CanView(db, ctx, c) && Scope.TenantOf(db, c)?.Id == Scope.TenantOf(db, p)?.Id));

    public static bool OtherProject(Case c, WorkItem w) => w != null && (c == null || w.Case == null || w.Case.Id != c.Id);
    public static bool OtherProject(Case c, Milestone m) => m != null && (c == null || m.Case == null || m.Case.Id != c.Id);

    public sealed class Fields
    {
        public string Task = "";
        public string Milestone = "";
        public string Name = "";
        public string Owner = "";
        public string Discipline = "";
        public DateTime? Start;
        public DateTime? Due;
        public decimal? Hours;
        public string DependsOn = "";
        public string State = "";
        public string Level = "";
        public string Mitigation = "";
        public string Sponsor = "";
        public string Goal = "";
        public string Reason = "";

        public bool DropTaskKeys;
    }

    static readonly string[] DueKeys = { "due", "dueDate", "end", "date", "newDue", "newDate" };
    static readonly string[] OwnerKeys = { "owner", "assignee", "responsible", "person" };
    static readonly string[] HourKeys = { "hours", "estimateHours", "estimatedHours", "estimate" };

    public static string Payload(string payload, string kind, Fields f)
    {
        JsonObject o;
        try { o = JsonNode.Parse(string.IsNullOrWhiteSpace(payload) ? "{}" : payload) as JsonObject ?? new JsonObject(); }
        catch (JsonException) { o = new JsonObject(); }
        void Drop(params string[] keys) { foreach (var k in keys) o.Remove(k); }
        void Text(string key, string value) { o.Remove(key); if (!string.IsNullOrWhiteSpace(value)) o[key] = value.Trim(); }
        void Day(string key, DateTime? d) { o.Remove(key); if (d.HasValue) o[key] = d.Value.ToString("yyyy-MM-dd"); }
        void Work()
        {
            Drop(OwnerKeys); Text("owner", f.Owner);
            Text("discipline", f.Discipline);
            Drop("start", "startDate"); Day("start", f.Start);
            Drop(HourKeys); if (f.Hours.HasValue && f.Hours.Value > 0m) o["hours"] = f.Hours.Value;
            Text("milestone", f.Milestone);
        }
        if (kind == "TASK")
        {
            if (f.DropTaskKeys) Drop(Proposals.TaskKeys);
            Drop("name", "title"); Text("name", f.Name);
            Work();
            Drop(DueKeys); Day("due", f.Due);
            o.Remove("dependsOn");
            var keys = (f.DependsOn ?? "").Split(',', ';').Select(x => x.Trim()).Where(x => x != "").Distinct().ToList();
            if (keys.Count > 0) o["dependsOn"] = new JsonArray(keys.Select(k => (JsonNode)JsonValue.Create(k)).ToArray());
        }
        else if (kind == "TASK_CHANGE")
        {
            Drop(Proposals.TaskKeys); Text("task", f.Task);
            Drop("name", "title"); Text("name", f.Name);
            Work();
            Drop(DueKeys); Day("due", f.Due);
        }
        else if (kind == "DATE_CHANGE")
        {
            Drop(Proposals.TaskKeys); Drop("milestone");
            if (!string.IsNullOrWhiteSpace(f.Task)) Text("task", f.Task); else Text("milestone", f.Milestone);
            Drop(DueKeys); Day("date", f.Due);
        }
        else if (kind == "STATE_CHANGE")
        {
            Drop(Proposals.TaskKeys); Text("task", f.Task);
            Drop("state", "status"); Text("state", f.State);
        }
        else if (kind == "MILESTONE")
        {
            Text("name", f.Name);
            Drop(DueKeys); Day("due", f.Due);
        }
        else if (kind == "PROJECT")
        {
            Drop("name", "title"); Text("name", f.Name);
            Drop("owner", "leader", "manager"); Text("owner", f.Owner);
            Text("sponsor", f.Sponsor);
            Text("goal", f.Goal);
            Drop("start", "startDate"); Day("start", f.Start);
            Drop("finish", "end", "due", "dueDate"); Day("finish", f.Due);
        }
        else if (kind == "REOPEN")
        {
            Drop("reason", "note"); Text("reason", f.Reason);
        }
        else if (kind == "RISK")
        {
            Text("title", f.Name);
            Text("level", f.Level);
            Text("mitigation", f.Mitigation);
        }
        return o.ToJsonString();
    }

    static string CodeOf(Milestone m) => m == null ? "" : !string.IsNullOrWhiteSpace(m.Code) ? m.Code : m.Name ?? "";
    static string CodeOf(WorkItem w) => w == null ? "" : !string.IsNullOrWhiteSpace(w.Code) ? w.Code : w.Name ?? "";
    static string CodeOf(Discipline d) => d == null ? "" : !string.IsNullOrWhiteSpace(d.Code) ? d.Code : d.Name ?? "";

    public sealed class Shape
    {
        public Proposal Proposal;
        public ProposalKind Kind;
        public Case Case;
        public WorkItem Task;
        public Milestone Milestone;
        public string Payload = "";

        public bool Edited;
    }

    public static Shape ShapeOf(Proposal p) =>
        p == null ? null : new Shape { Proposal = p, Kind = p.Kind, Case = p.Case, Task = p.WorkItem, Milestone = p.Milestone, Payload = p.Payload ?? "" };

    public static Shape ShapeOf(AppDatabase db, ReviewProposalModel m)
    {
        if (m?.Proposal == null) return null;

        if (m.Proposal.State != ProposalState.PROPOSED || !Changed(db, m)) return ShapeOf(m.Proposal);
        return Corrected(db, m.Proposal, m.Case, m.Kind, m.Task, m.Milestone, m.Name, m.Owner, m.Discipline, m.Start, m.Due, m.Hours, m.DependsOn,
            m.TaskState, m.Level, m.Mitigation, m.Sponsor, m.Goal, m.Reason);
    }

    static Shape Corrected(AppDatabase db, Proposal p, Case project, ProposalKind kind, WorkItem task, Milestone milestone,
        string name, Employee owner, Discipline discipline, DateTime? start, DateTime? due, decimal? hours, string dependsOn,
        WorkItemState state, RiskLevel level, string mitigation, string sponsor = null, string goal = null, string reason = null)
    {

        if (p.Kind == ProposalKind.PROJECT) project = null;

        if (kind == null || (kind != p.Kind && !(p.Kind == ProposalKind.NOTE && NoteKinds().Contains(kind)))) kind = p.Kind ?? ProposalKind.NOTE;
        var tenant = Scope.TenantOf(db, p)?.Id;
        if (OtherProject(project, task) || !AboutTask(kind)) task = null;
        if (OtherProject(project, milestone) || !ShowsMilestone(kind)) milestone = null;
        if (owner != null && !Load.PeopleOf(db, Scope.TenantOf(db, p)).Any(x => x.Id == owner.Id)) owner = null;
        if (discipline != null && discipline.Tenant != null && discipline.Tenant.Id != tenant) discipline = null;
        var payload = Payload(p.Payload, kind.Code, new Fields
        {
            Task = CodeOf(task), Milestone = CodeOf(milestone), Name = name ?? "", Owner = owner?.Name ?? "", Discipline = CodeOf(discipline),
            Start = start?.Date, Due = due?.Date, Hours = hours, DependsOn = dependsOn ?? "", State = state?.Code ?? "", Level = level?.Code ?? "",
            Mitigation = mitigation ?? "", DropTaskKeys = AboutTask(p.Kind) && kind == ProposalKind.TASK,
            Sponsor = sponsor ?? "", Goal = goal ?? "", Reason = reason ?? "",
        });

        return new Shape { Proposal = p, Kind = kind, Case = project, Task = task, Milestone = kind == ProposalKind.DATE_CHANGE && task == null ? milestone : null, Payload = payload, Edited = true };
    }

    public static string Save(AppDatabase db, IBusinessContext ctx, Proposal p, Case project, ProposalKind kind, WorkItem task, Milestone milestone,
        string name, Employee owner, Discipline discipline, DateTime? start, DateTime? due, decimal? hours, string dependsOn,
        WorkItemState state, RiskLevel level, string mitigation, string sponsor = null, string goal = null, string reason = null)
    {
        if (p == null) throw new BusinessException("No proposal.");
        if (p.State != ProposalState.PROPOSED) throw new BusinessException("The proposal is decided already.");
        if (!Access.Can(ctx, db, Permission.PlanWrite) || !Scope.CanView(db, ctx, p)) throw new BusinessException("You can't change the plan.");
        var tenant = Scope.TenantOf(db, p)?.Id;
        if (project != null && (Scope.TenantOf(db, project)?.Id != tenant || !Scope.CanView(db, ctx, project)))
            throw new BusinessException("The project is not one of the projects you see in this company.");
        var x = Corrected(db, p, project, kind, task, milestone, name, owner, discipline, start, due, hours, dependsOn, state, level, mitigation, sponsor, goal, reason);
        p.Payload = x.Payload;
        p.Case = x.Case;
        p.Kind = x.Kind;
        p.WorkItem = x.Task;
        p.Milestone = x.Milestone;
        if (x.Kind == ProposalKind.DATE_CHANGE) p.Impact = x.Case == null ? "" : Proposals.ImpactText(db, x.Case, p);
        Check(db, ctx, p);
        return "The proposal is changed.";
    }

    public static string SaveAndAccept(AppDatabase db, IBusinessContext ctx, ReviewProposalModel m)
    {
        var p = m?.Proposal ?? throw new BusinessException("No proposal.");
        if (Changed(db, m))
            Save(db, ctx, p, m.Case, m.Kind, m.Task, m.Milestone, m.Name, m.Owner, m.Discipline, m.Start, m.Due, m.Hours, m.DependsOn, m.TaskState, m.Level, m.Mitigation, m.Sponsor, m.Goal, m.Reason);
        return Proposals.Accept(db, ctx, p);
    }
}
