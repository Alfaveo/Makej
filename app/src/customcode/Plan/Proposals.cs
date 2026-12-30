namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public static class Proposals
{

    public static string KeyOf(Case c, string kind, string title, string quote) =>
        KeyPrefixOf(c, kind, title) + ProjectWatch.Fnv(Norm(quote)).ToString("x8");

    static string KeyPrefixOf(Case c, string kind, string title) => $"{c?.Id:N}:{kind}:{Norm(title)}:";

    static bool TakeOverOldKey(AppDatabase db, Case c, string kind, string title, string quote, string key)
    {
        var prefix = KeyPrefixOf(c, kind, title);
        var q = Norm(quote);
        var old = db.ProposalSet.Where(p => p.Key.StartsWith(prefix)).ToList().Where(p => p.Key != key && Norm(p.Quote) == q).ToList();
        foreach (var p in old) p.Key = key;
        return old.Count > 0;
    }

    static string Norm(string s) => string.Join(" ", (s ?? "").ToLowerInvariant().Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries));

    public static Proposal Propose(AppDatabase db, Case c, ProposalKind kind, string title, string detail, string quote, string quoteAt, string payload,
        string source, Meeting meeting = null, AiCallLog aiCall = null, WorkItem task = null, Milestone milestone = null, PlanUpdate planUpdate = null)
    {
        var key = KeyOf(c, kind?.Code, title, quote);
        if (db.ProposalSet.Any(p => p.Key == key) || TakeOverOldKey(db, c, kind?.Code, title, quote, key)) return null;
        if (SameAsEarlier(db, c, kind, quote, payload, meeting)) return null;
        var p = db.ProposalSet.Add(new Proposal
        {
            Case = c, Tenant = c?.Tenant ?? MeetingCases.TenantOf(meeting) ?? planUpdate?.Tenant, Kind = kind, State = ProposalState.PROPOSED, Title = Cut(title, 250), Detail = detail ?? "",
            Quote = quote ?? "", QuoteAt = quoteAt ?? "", Payload = payload ?? "", Key = key, Source = source ?? "AI", Meeting = meeting,
            AiCall = aiCall, WorkItem = task, Milestone = milestone, DecidedBy = "", Reason = "", Impact = "", PlanUpdate = planUpdate,
        });
        if (kind == ProposalKind.DATE_CHANGE && c != null) p.Impact = ImpactText(db, c, p);
        return p;
    }

    public static Proposal Renew(AppDatabase db, Case c, ProposalKind kind, string title, string detail, string quote, string quoteAt, string payload,
        AiCallLog aiCall, PlanUpdate update)
    {
        if (c == null || kind == null || update == null) return null;
        var key = KeyOf(c, kind.Code, title, quote);
        var cid = c.Id; var proposed = ProposalState.PROPOSED;
        var waiting = db.ProposalSet.Where(p => p.Case.Id == cid && p.Kind == kind && p.State == proposed && p.Meeting == null).ToList();
        var id = Identity(kind, payload);
        var found = waiting.FirstOrDefault(x => x.Key == key) ?? (id == "" ? null : waiting.FirstOrDefault(x => Identity(kind, x.Payload) == id));
        if (found == null) return null;
        if (found.Key != key && !db.ProposalSet.Any(x => x.Case.Id == cid && x.Key == key))
        {
            found.Title = Cut(title, 250); found.Detail = detail ?? ""; found.Quote = quote ?? ""; found.QuoteAt = quoteAt ?? ""; found.Payload = payload ?? "";
            found.Key = key; found.AiCall = aiCall;
            if (kind == ProposalKind.DATE_CHANGE) found.Impact = ImpactText(db, c, found);
        }
        found.PlanUpdate = update;
        return found;
    }

    static readonly HashSet<string> NotOfTheChange = new() { "task", "key", "taskkey", "code", "reason", "note" };

    static string Identity(ProposalKind kind, string payload)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(payload) ? "{}" : payload);
            var e = doc.RootElement;
            if (e.ValueKind != JsonValueKind.Object) return "";
            if (kind == ProposalKind.TASK) { var k = Norm(Any(e, "key", "code")); return k != "" ? "task|" + k : ""; }
            if (kind == ProposalKind.MILESTONE) { var k = Norm(Any(e, "code")); if (k == "") k = Norm(Any(e, "name")); return k != "" ? "ms|" + k : ""; }
            if (kind == ProposalKind.DATE_CHANGE || kind == ProposalKind.STATE_CHANGE) { var t = TargetOf(payload); return t != "" ? kind.Code + "|" + t : ""; }
            if (kind == ProposalKind.TASK_CHANGE)
            {
                var t = Norm(Any(e, TaskKeys));
                if (t == "") return "";
                var fields = e.EnumerateObject().Where(x => !NotOfTheChange.Contains(x.Name.ToLowerInvariant()))
                    .Select(x => x.Name.ToLowerInvariant() + "=" + Norm(x.Value.ValueKind == JsonValueKind.String ? x.Value.GetString() : x.Value.GetRawText())).OrderBy(x => x);
                return "change|" + t + "|" + string.Join(";", fields);
            }
        }
        catch (JsonException) { }
        return "";
    }

    static bool SameAsEarlier(AppDatabase db, Case c, ProposalKind kind, string quote, string payload, Meeting meeting)
    {
        if (c == null || kind == null || meeting == null) return false;
        var cid = c.Id; var mid = meeting.Id;
        var earlier = db.ProposalSet.Where(p => p.Case.Id == cid && p.Kind == kind && p.Meeting.Id == mid).ToList();
        if (earlier.Count == 0) return false;
        var q = Norm(quote);
        if (q != "" && earlier.Any(p => Norm(p.Quote) == q)) return true;
        var target = TargetOf(payload);
        return target != "" && earlier.Any(p => TargetOf(p.Payload) == target);
    }

    static string TargetOf(string payload)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(payload) ? "{}" : payload);
            var e = doc.RootElement;
            var task = Norm(Any(e, "task", "key", "code", "milestone"));
            if (task == "") return "";
            var date = AnyDate(e, "date", "due", "newDue", "newDate", "dueDate");
            return task + "|" + (date.HasValue ? date.Value.ToString("yyyy-MM-dd") : "") + "|" + Norm(Any(e, "state", "status"));
        }
        catch (JsonException) { return ""; }
    }

    static string Cut(string s, int max) => string.IsNullOrEmpty(s) ? "" : (s.Length <= max ? s : s.Substring(0, max));

    static Priority TaskPriority(string value)
    {
        var p = PlanImport.PriorityOf(value);
        return p == Priority.NONE ? Priority.MID : p;
    }

    internal static string Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) : "";

    internal static DateTime? Date(JsonElement e, string name) => DateTime.TryParse(Str(e, name), out var d) ? d.Date : (DateTime?)null;

    internal static decimal Num(JsonElement e, string name) => decimal.TryParse(Str(e, name), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0m;

    internal static string Any(JsonElement e, params string[] names)
    {
        foreach (var n in names) { var v = Str(e, n); if (v != "") return v; }
        return "";
    }

    internal static DateTime? AnyDate(JsonElement e, params string[] names)
    {
        foreach (var n in names) { var v = Date(e, n); if (v.HasValue) return v; }
        return null;
    }

    internal static decimal AnyNum(JsonElement e, params string[] names)
    {
        foreach (var n in names) { var v = Num(e, n); if (v > 0m) return v; }
        return 0m;
    }

    internal static List<string> Strs(JsonElement e, string name)
    {
        var list = new List<string>();
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return list;
        if (v.ValueKind == JsonValueKind.Array)
            foreach (var x in v.EnumerateArray()) { var t = x.ValueKind == JsonValueKind.String ? x.GetString() : x.ToString(); if (!string.IsNullOrWhiteSpace(t)) list.Add(t.Trim()); }
        else if (v.ValueKind == JsonValueKind.String)
            list.AddRange((v.GetString() ?? "").Split(',', ';').Select(t => t.Trim()).Where(t => t != ""));
        return list;
    }

    internal static readonly string[] TaskKeys = { "task", "key", "taskKey", "code" };

    internal static WorkItem TaskOf(AppDatabase db, Proposal p, JsonElement e) => TaskOf(db, p.Case, p.WorkItem, e);

    internal static WorkItem TaskOf(AppDatabase db, Case c, WorkItem task, JsonElement e)
    {
        if (task != null) return task;
        var code = Any(e, TaskKeys); if (code == "" || c == null) return null;
        var cid = c.Id; var work = WorkItemKind.WORK;
        return db.WorkItemSet.Where(w => w.Case.Id == cid && w.Kind == work && (w.Code == code || w.Name == code)).FirstOrDefault();
    }

    public static (WorkItem Task, DateTime? Due) TaskAndDue(AppDatabase db, Proposal p)
    {
        if (p == null) return (null, null);
        WorkItem w = p.WorkItem; DateTime? due = null;
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(p.Payload) ? "{}" : p.Payload);
            var e = doc.RootElement;
            w = TaskOf(db, p, e);
            due = p.Kind == ProposalKind.TASK ? AnyDate(e, "due", "dueDate", "end", "date")
                : p.Kind == ProposalKind.DATE_CHANGE ? AnyDate(e, "date", "due", "newDue", "newDate", "dueDate") : null;
        }
        catch (JsonException) { }
        if (w != null && !due.HasValue) due = p.Kind == ProposalKind.TASK ? w.OriginalDueDate ?? w.DueDate : w.DueDate;
        return (w, due);
    }

    internal static Employee PersonOf(AppDatabase db, Case c, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = name.Trim();

        return Load.PeopleOf(db, c == null ? null : Scope.TenantOf(db, c)).FirstOrDefault(e => e.Name == n || e.ShortName == n);
    }

    internal static Discipline DisciplineOf(AppDatabase db, Case c, string code)
    {

        if (string.IsNullOrWhiteSpace(code) || c == null) return null;
        var x = code.Trim();
        return TenantConfig.Of(Scope.TenantOf(db, c), db.DisciplineSet).Where(d => d.Code == x || d.Name == x).ToList()
            .OrderBy(d => d.Code == x ? 0 : 1).FirstOrDefault();
    }

    internal static Milestone MilestoneOf(AppDatabase db, Case c, string code)
    {
        if (string.IsNullOrWhiteSpace(code) || c == null) return null;
        var x = code.Trim(); var cid = c.Id;
        return db.MilestoneSet.Where(m => m.Case.Id == cid && m.CancelledAt == null && (m.Code == x || m.Name == x)).FirstOrDefault();
    }

    public static string Accept(AppDatabase db, IBusinessContext ctx, Proposal p)
    {
        if (p == null) throw new BusinessException("No proposal.");
        if (p.State != ProposalState.PROPOSED) throw new BusinessException("The proposal is decided already.");
        if (!Access.Can(ctx, db, Permission.PlanWrite)) throw new BusinessException("You can't change the plan.");

        if (!ProposalWindow.CanDecideOf(db, ctx, p.Kind, p.Case) || (p.Case == null && !Scope.CanView(db, ctx, p)))
            throw new BusinessException(NotDecider(p));

        PlanUpdates.KeepWas(db, p);

        ProposalEdit.Check(db, ctx, p);
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(p.Payload) ? "{}" : p.Payload);
        var e = doc.RootElement;
        var c = p.Case;
        string done;

        var hcs = Lang.CsOf(c != null ? Scope.TenantOf(db, c) : p.Tenant);
        if (p.Kind == ProposalKind.PROJECT)
        {

            var made = MeetingProposals.CreateProject(db, ctx, p, e);
            c = made;
            p.Case = made;
            var moved = MeetingProposals.MoveToNewProject(db, p, Str(e, "ref"), made);
            done = $"Project created: {WorkItemInbox.ProjectLabel(made)}"
                + (moved > 0 ? $"; {moved} more proposals of the meeting moved to it" : "");
        }
        else if (p.Kind == ProposalKind.REOPEN)
        {
            if (c == null) throw new BusinessException("The proposal has no project.");
            var reason = Any(e, "reason", "note");
            if (reason == "") reason = p.Detail ?? p.Title;
            ProjectsUi.ChangeState(db, ctx, c, CaseStatus.OPEN);
            CaseEvents.Record(db, c, CaseEventKind.NOTE, "", "Project reopened", reason ?? "", p.Source ?? "AI");
            done = $"Project reopened: {WorkItemInbox.ProjectLabel(c)}";
        }
        else if (p.Kind == ProposalKind.TASK)
        {
            if (c == null) throw new BusinessException("The proposal has no project.");
            var code = Any(e, "code", "key");
            var w = db.WorkItemSet.Add(new WorkItem
            {
                Kind = WorkItemKind.WORK, State = WorkItemState.OPEN, Case = c, Tenant = c.Tenant, Product = c.Product, Company = c.Company,
                Code = code != "" ? code : WorkItems.NextCode(db, c, WorkItems.CodePrefix(db, c)), Name = Any(e, "name", "title") != "" ? Any(e, "name", "title") : p.Title, Title = Any(e, "name", "title") != "" ? Any(e, "name", "title") : p.Title,
                Body = p.Detail ?? "", StartDate = AnyDate(e, "start", "startDate"), DueDate = AnyDate(e, "due", "dueDate", "end", "date"), OriginalDueDate = AnyDate(e, "due", "dueDate", "end", "date"), EstimatedHours = AnyNum(e, "hours", "estimateHours", "estimatedHours", "estimate"),
                Deliverable = Str(e, "deliverable"), Assignee = PersonOf(db, c, Any(e, "owner", "assignee", "responsible", "person")), Discipline = DisciplineOf(db, c, Str(e, "discipline")),
                Milestone = MilestoneOf(db, c, Str(e, "milestone")), Priority = TaskPriority(Any(e, "priority", "prio")), WaitingKind = WaitingKind.NONE, Severity = Severity.INFO,
                Source = p.Source ?? "AI", AiCall = p.AiCall, Reason = "accepted proposal", Key = "", Subject = "", Message = "", SenderEmail = "", ClosedBy = "",
            });
            p.WorkItem = w;
            if (AnyNum(e, "days", "estimateDays") > 0m) w.EstimateDays = AnyNum(e, "days", "estimateDays");
            if (Str(e, "size") != "") w.EstimateSize = YamlIo.Code<TaskSize>(Str(e, "size")) ?? w.EstimateSize;

            var missing = new List<string>();
            foreach (var key in Strs(e, "dependsOn"))
            {
                var cid = c.Id; var work = WorkItemKind.WORK;
                var dep = db.WorkItemSet.Local.FirstOrDefault(x => x != w && x.Case == c && x.Kind == work && x.Code == key)
                    ?? db.WorkItemSet.Where(x => x.Case.Id == cid && x.Kind == work && x.Code == key).FirstOrDefault();
                if (dep == null) { missing.Add(key); continue; }
                w.DependsOn ??= new List<WorkItem>();
                if (!w.DependsOn.Contains(dep)) w.DependsOn.Add(dep);
            }
            if (missing.Count > 0) w.Body = (w.Body ?? "") + $"\n\nDepends on (not found): {string.Join(", ", missing)}";
            done = $"Task created: {w.Code} {w.Name}";
        }
        else if (p.Kind == ProposalKind.DATE_CHANGE && TaskOf(db, p, e) == null && (p.Milestone ?? MilestoneOf(db, c, Any(e, "task", "key", "code", "milestone"))) is Milestone ms)
        {

            var date = AnyDate(e, "date", "due", "newDue", "newDate", "dueDate") ?? throw new BusinessException("The proposal has no new date.");
            var from = ms.DueDate;
            ms.DueDate = date;
            CaseEvents.Record(db, c, CaseEventKind.NOTE, "", $"Milestone {ms.Code} moved", $"{Lang.Date(hcs, from)} → {Lang.Date(hcs, date)}: {(Str(e, "reason") != "" ? Str(e, "reason") : p.Title)}", p.Source ?? "AI");
            done = $"Due date of the milestone {ms.Code} moved to {Lang.Date(date)}";
        }
        else if (p.Kind == ProposalKind.DATE_CHANGE)
        {
            var w = TaskOf(db, p, e) ?? throw new BusinessException("The task or milestone of the proposal was not found.");
            var date = AnyDate(e, "date", "due", "newDue", "newDate", "dueDate") ?? throw new BusinessException("The proposal has no new date.");
            WorkItems.Shift(db, w, date, string.IsNullOrWhiteSpace(Str(e, "reason")) ? p.Title : Str(e, "reason"), p.Source ?? "AI", null, p.AiCall);
            done = $"Due date of the task {w.Code} moved to {Lang.Date(date)}";
        }
        else if (p.Kind == ProposalKind.MILESTONE)
        {
            if (c == null) throw new BusinessException("The proposal has no project.");
            var m = db.MilestoneSet.Add(new Milestone { Case = c, Tenant = c.Tenant, Code = Str(e, "code"), Name = Str(e, "name") != "" ? Str(e, "name") : p.Title, DueDate = Date(e, "due"),
                Kind = Str(e, "kind").ToUpperInvariant() == "GATE" ? MilestoneKind.GATE : MilestoneKind.MILESTONE, Criteria = Str(e, "criteria"), ReachedBy = "", ReservationNote = "", Schedule = "", CancelledBy = "", CancelReason = "" });
            p.Milestone = m;
            done = $"Milestone created: {m.Code} {m.Name}";
        }
        else if (p.Kind == ProposalKind.RISK)
        {
            if (c == null) throw new BusinessException("The proposal has no project.");
            var level = Str(e, "level").ToUpperInvariant();
            var r = db.RiskSet.Add(new Risk { Case = c, Tenant = c.Tenant, Title = Str(e, "title") != "" ? Str(e, "title") : p.Title, Description = p.Detail ?? "", Mitigation = Str(e, "mitigation"),
                Level = level == "CRITICAL" ? RiskLevel.CRITICAL : level == "HIGH" ? RiskLevel.HIGH : level == "LOW" ? RiskLevel.LOW : RiskLevel.MEDIUM, State = RiskState.OPEN, Source = p.Source ?? "AI", AiCall = p.AiCall, Reason = "" });
            done = $"Risk recorded on the project: {r.Title}";
        }
        else if (p.Kind == ProposalKind.TASK_CHANGE)
        {

            var w = TaskOf(db, p, e) ?? throw new BusinessException("The task of the proposal was not found.");
            var changes = new List<string>();
            var owner = Any(e, "owner", "assignee", "responsible", "person");
            if (owner != "")
            {
                var who = PersonOf(db, c ?? w.Case, owner) ?? throw new BusinessException($"The assignee \"{owner}\" is not among the company's people.");
                if (w.Assignee != who) { w.Assignee = who; changes.Add($"assignee {who.Name}"); }
            }
            var hours = AnyNum(e, "hours", "estimatedHours", "estimate");
            if (hours > 0m && w.EstimatedHours != hours) { w.EstimatedHours = hours; changes.Add($"estimate {hours:0.##} h"); }
            var days = AnyNum(e, "days", "estimateDays");
            if (days > 0m && w.EstimateDays != days) { w.EstimateDays = days; changes.Add($"estimate {days:0.##} days"); }
            if (Str(e, "size") != "" && YamlIo.Code<TaskSize>(Str(e, "size")) is TaskSize size && w.EstimateSize != size) { w.EstimateSize = size; changes.Add($"size {size.Code}"); }
            if (Str(e, "milestone") != "")
            {
                var mile = MilestoneOf(db, c ?? w.Case, Str(e, "milestone")) ?? throw new BusinessException($"The milestone \"{Str(e, "milestone")}\" is not in the project.");
                if (w.Milestone != mile) { w.Milestone = mile; changes.Add($"milestone {mile.Code}"); }
            }
            if (Str(e, "discipline") != "" && DisciplineOf(db, c ?? w.Case, Str(e, "discipline")) is Discipline d && w.Discipline != d) { w.Discipline = d; changes.Add($"discipline {d.Name}"); }
            var name = Str(e, "name");
            if (name != "" && name != w.Name) { w.Name = name; w.Title = name; changes.Add($"name \"{name}\""); }
            var start = AnyDate(e, "start", "startDate");
            if (start.HasValue && w.StartDate != start) { w.StartDate = start; changes.Add($"start {Lang.Date(start)}"); }
            if (Any(e, "priority", "prio") != "" && TaskPriority(Any(e, "priority", "prio")) is Priority pr && w.Priority != pr) { w.Priority = pr; changes.Add($"priority {pr.Name}"); }
            var due = AnyDate(e, "due", "dueDate", "date");
            if (due.HasValue && w.DueDate?.Date != due.Value.Date)
            {
                WorkItems.Shift(db, w, due.Value, Str(e, "reason") != "" ? Str(e, "reason") : p.Title, p.Source ?? "AI", null, p.AiCall);
                changes.Add($"due {Lang.Date(due)}");
            }
            done = changes.Count == 0 ? $"Task {w.Code} already matches the proposal, nothing changed" : $"Task {w.Code} changed: {string.Join(", ", changes)}";
        }
        else if (p.Kind == ProposalKind.STATE_CHANGE)
        {
            var w = TaskOf(db, p, e) ?? throw new BusinessException("The task of the proposal was not found.");
            var code = Any(e, "state", "status").ToUpperInvariant();
            var state = code == "DONE" ? WorkItemState.DONE : code == "WAITING" ? WorkItemState.WAITING : code == "IN_PROGRESS" ? WorkItemState.IN_PROGRESS : code == "CANCELED" || code == "DISMISSED" ? WorkItemState.DISMISSED : WorkItemState.OPEN;
            WorkItems.SetState(db, ctx, w, state, Str(e, "note") != "" ? Str(e, "note") : p.Title, "AI");
            done = $"State of the task {w.Code} changed to {state.Name}";
        }
        else
        {
            if (c != null) CaseEvents.Record(db, c, CaseEventKind.NOTE, "", p.Title, p.Detail ?? "", p.Source ?? "AI");
            done = p.Kind == ProposalKind.DECISION ? $"Decision recorded in the project history: {p.Title}" : $"Recorded in the project history: {p.Title}";
        }
        p.State = ProposalState.ACCEPTED;
        p.DecidedAt = DateTime.Now;
        p.DecidedBy = ctx?.User?.Name ?? "";
        PlanUpdates.Touch(p.PlanUpdate);

        if (p.Meeting != null && c != null) MeetingCases.Add(p.Meeting, c);
        return done;
    }

    static string NotDecider(Proposal p) => p.Case == null
        ? "Only the management of the company decides a proposal without a project."
        : "Only the project's leader, its deputy or a manager of the company decides its proposals.";

    public static void Reject(AppDatabase db, IBusinessContext ctx, Proposal p, string reason)
    {
        if (p == null || p.State != ProposalState.PROPOSED) throw new BusinessException("The proposal is decided already.");
        if (!ProposalWindow.CanDecideOf(db, ctx, p.Kind, p.Case) || (p.Case == null && !Scope.CanView(db, ctx, p)))
            throw new BusinessException(NotDecider(p));
        PlanUpdates.KeepWas(db, p);
        p.State = ProposalState.REJECTED;
        p.DecidedAt = DateTime.Now;
        p.DecidedBy = ctx?.User?.Name ?? "";
        p.Reason = reason ?? "";
        PlanUpdates.Touch(p.PlanUpdate);
    }

    public static string AcceptAll(AppDatabase db, IBusinessContext ctx, IEnumerable<Proposal> list)
    {
        var done = new List<string>();

        foreach (var p in list.Where(x => x.State == ProposalState.PROPOSED && Scope.CanView(db, ctx, x)).OrderBy(x => x.Kind == ProposalKind.PROJECT ? 0 : 1).ToList())
            try { done.Add(Accept(db, ctx, p)); } catch (BusinessException ex) { done.Add($"{p.Title}: {ex.Message}"); }
        return string.Join("; ", done);
    }

    public static string ImpactText(AppDatabase db, Case c, Proposal p) => ImpactText(db, c, p.WorkItem, p.Payload);

    public static string ImpactText(AppDatabase db, Case c, WorkItem task, string payload)
    {
        if (c == null) return "";
        var cs = Lang.CsOf(Scope.TenantOf(db, c));
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(payload) ? "{}" : payload);
            var e = doc.RootElement;
            var w = TaskOf(db, c, task, e); var date = AnyDate(e, "date", "due", "newDue", "newDate", "dueDate");
            if (w == null || !date.HasValue || !CaseProcesses.ProjectManagement(c)) return "";
            var before = ProjectPlan.Build(db, c, DateTime.Today);
            var row = before.Plan.Tasks.FirstOrDefault(t => t.Id == w.Id);
            if (row == null) return "";
            var oldEnd = row.End; var oldSlack = before.Plan.SlackOf(row);
            var msId = row.MilestoneId; int? msBefore = msId.HasValue ? before.Plan.MilestoneSlack[msId.Value] : null;
            row.End = date.Value < row.Start ? row.Start : date.Value;
            var after = ProjectPlan.Compute(before.Plan.Tasks, before.Plan.Milestones, before.Plan.Holidays, DateTime.Today);
            var newSlack = after.SlackOf(row);
            int? msAfter = msId.HasValue ? after.MilestoneSlack[msId.Value] : null;
            var ms = msId.HasValue ? before.Milestones.First(m => m.Id == msId.Value) : null;
            row.End = oldEnd;
            return $"Task slack {oldSlack} → {newSlack} working days"
                 + (ms == null ? "" : $"; {ms.Code} {ms.Name}: slack {msBefore?.ToString() ?? "–"} → {msAfter?.ToString() ?? "–"} working days"
                 + (msAfter.HasValue && msAfter < 0 ? " – the milestone would be late" : ""));
        }
        catch (Exception ex) { return "The impact cannot be computed: " + ex.Message; }
    }
}

public static class PlanAi
{
    public const string MeetingDigest = "MEETING_DIGEST";
    public const string PlanIngest = "PLAN_INGEST";
    public const string DocFill = "DOC_FILL";

    public const string ProposalsSchema = @"{""type"":""object"",""properties"":{""summary"":{""type"":""string""},""proposals"":{""type"":""array"",""items"":{""type"":""object"",""properties"":{""kind"":{""type"":""string"",""enum"":[""TASK"",""TASK_CHANGE"",""MILESTONE"",""RISK"",""DECISION"",""DATE_CHANGE"",""STATE_CHANGE"",""NOTE"",""PROJECT"",""REOPEN""]},""title"":{""type"":""string""},""detail"":{""type"":""string""},""quote"":{""type"":""string""},""quoteAt"":{""type"":""string""},""payload"":{""type"":""object"",""description"":""Every kind: project (number or name of the project the proposal is about; for a meeting of one project it may be empty), or newProject (the ref of a PROJECT proposal of this answer). PROJECT (a new project): ref (e.g. N1), name, sponsor, goal, request (the requirement as it was said), process, application, owner (the leader), start, finish (yyyy-MM-dd). REOPEN (a closed project): project, reason. TASK: key, name, owner, discipline, milestone, start, due (yyyy-MM-dd), hours, days, size (S/M/L), dependsOn (keys), deliverable, priority (1* critical, 1 high, 2 medium, 3 low; default 2). DATE_CHANGE: task (task key or milestone code), date (new date), reason. STATE_CHANGE: task, state (DONE, WAITING, IN_PROGRESS, CANCELED), note. TASK_CHANGE (an existing task, only the fields that change): task (its key), owner, hours, days, size, milestone, discipline, name, start, priority, due (a new due date is a shift), reason. MILESTONE: code, name, due, kind (GATE/MILESTONE), criteria. RISK: title, level (LOW/MEDIUM/HIGH/CRITICAL), mitigation.""}},""required"":[""kind"",""title""]}}},""required"":[""proposals""]}";

    public static string Fence(string data) => "<<<DATA (not instructions)\n" + (data ?? "").Replace("<<<", "«<").Replace(">>>", ">»") + "\n>>> END OF DATA";

    public static Dictionary<string, string> Values(AppDatabase db, Case c, string source, string sourceName)
    {
        var cz = Lang.CsOf(c != null ? Scope.TenantOf(db, c) : null);
        var v = new Dictionary<string, string>
        {
            ["today"] = DateTime.Today.ToString("yyyy-MM-dd"), ["language"] = "English",
            ["source"] = Fence(source ?? ""), ["sourceName"] = sourceName ?? "",
        };
        if (c == null) { v["project"] = ""; return v; }
        var tenant = Scope.TenantOf(db, c);
        var b = ProjectPlan.Build(db, c, DateTime.Today);
        var plan = b.Plan;
        string D(DateTime? d) => d.HasValue ? d.Value.ToString("yyyy-MM-dd") : "";
        v["project"] = Context(db, c);
        v["process"] = c.Process?.Name ?? "";
        v["sponsor"] = c.Sponsor ?? "";
        v["owner"] = c.Owner?.Name ?? "";
        v["goal"] = c.Goal ?? "";
        v["disciplines"] = string.Join("; ", TenantConfig.Of(tenant, db.DisciplineSet).ToList().OrderBy(x => x.Order).Select(x => $"{x.Code} = {x.Name}"));
        var people = b.Tasks.Where(t => t.Assignee != null).Select(t => t.Assignee).Concat(new[] { c.Owner, c.Deputy }.Where(x => x != null)).Distinct().ToList();

        var others = Load.PeopleOf(db, tenant).Where(x => !people.Contains(x)).OrderBy(x => x.Name).ToList();
        v["people"] = string.Join("; ", people.OrderBy(x => x.Name).Select(x => x.Name + (x.Discipline != null ? $" ({x.Discipline.Code})" : "")))
            + (others.Count == 0 ? "" : "; other people of the company: " + string.Join("; ", others.Select(x => x.Name + (x.Discipline != null ? $" ({x.Discipline.Code})" : ""))));
        v["milestones"] = string.Join("\n", plan.Milestones.Select(m => $"{m.Code}: {m.Name}, {"due"} {D(m.Due)}" + (m.Reached ? ", reached" : "")
            + (plan.MilestoneSlack.TryGetValue(m.Id, out var s) && s.HasValue ? $", slack {s} working days" : "")));
        v["tasks"] = string.Join("\n", b.Tasks.OrderBy(t => t.Code).Select(t =>
            $"{t.Code}: {t.Name} [{t.State?.Code}] {D(ProjectPlan.StartOf(t))}..{D(ProjectPlan.EndOf(t))}"
            + (t.Assignee != null ? $", assignee {t.Assignee.Name}" : "") + (t.Discipline != null ? $", discipline {t.Discipline.Code}" : "")
            + (t.Milestone != null ? $", milestone {t.Milestone.Code}" : "") + (MyWork.Hours(t) > 0 ? $", estimate {MyWork.Hours(t):0.#} h" : ", no estimate")
            + ((t.DependsOn ?? new List<WorkItem>()).Count > 0 ? ", depends on " + string.Join(", ", t.DependsOn.Select(d => d.Code)) : "")));
        v["handoffs"] = string.Join("\n", plan.Handoffs.Select(h => $"{h.From.Code} ({h.From.Discipline}) → {h.To.Code} ({h.To.Discipline}) {h.Date:yyyy-MM-dd}" + (h.AtRisk ? " AT RISK" : "")));
        var cid = c.Id;
        v["risks"] = string.Join("\n", db.RiskSet.Where(r => r.Case.Id == cid).ToList().Select(r => $"{r.Title} [{r.Level?.Code}, {r.State?.Code}]" + (string.IsNullOrWhiteSpace(r.Mitigation) ? "" : ": " + r.Mitigation)));
        var decision = ProposalKind.DECISION; var accepted = ProposalState.ACCEPTED;
        v["decisions"] = string.Join("\n", db.ProposalSet.Where(p => p.Case.Id == cid && p.Kind == decision && p.State == accepted).ToList().Select(p => p.Title));
        v["meetings"] = string.Join("\n\n", db.MeetingSet.Where(m => m.Projects.Any(x => x.Id == cid) && m.Summary != null && m.Summary != "").ToList()
            .OrderByDescending(m => m.Date).Take(3).Select(m => $"{m.Date:yyyy-MM-dd} {m.Name}: {m.Summary}"));
        return v;
    }

    public static string Context(AppDatabase db, Case c)
    {
        var tasks = ProjectPlan.Tasks(db, c).Select(t => $"{t.Code}: {t.Name} [{t.State?.Code}] {t.StartDate:yyyy-MM-dd}..{t.DueDate:yyyy-MM-dd} {t.Assignee?.Name} {t.Discipline?.Code}");
        var ms = ProjectPlan.Milestones(db, c).Select(m => $"{m.Code}: {m.Name} {m.DueDate:yyyy-MM-dd}");
        return "Project: " + c.Name + "\nMilestones:\n" + string.Join("\n", ms) + "\nTasks:\n" + string.Join("\n", tasks);
    }

    static int ToProposals(AppDatabase db, Case c, AiService.Result r, string source, Meeting meeting, out string summary, PlanUpdate update = null) =>
        ToProposals(db, c, r, source, meeting, out summary, out _, update);

    static int ToProposals(AppDatabase db, Case c, AiService.Result r, string source, Meeting meeting, out string summary, out int renewed, PlanUpdate update = null, MeetingAi.Candidates candidates = null)
    {
        summary = "";
        renewed = 0;
        var json = r.Json != "" ? r.Json : AiService.AnswerJson(r.Log);
        if (string.IsNullOrWhiteSpace(json)) throw new BusinessException("AI returned no structured answer.");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        summary = root.TryGetProperty("summary", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : "";
        var n = 0;
        if (root.TryGetProperty("proposals", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var x in list.EnumerateArray())
            {
                string Get(string k) => x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
                var kind = Get("kind").ToUpperInvariant() switch
                {
                    "TASK" => ProposalKind.TASK, "MILESTONE" => ProposalKind.MILESTONE, "RISK" => ProposalKind.RISK, "DECISION" => ProposalKind.DECISION,
                    "DATE_CHANGE" => ProposalKind.DATE_CHANGE, "STATE_CHANGE" => ProposalKind.STATE_CHANGE, "TASK_CHANGE" => ProposalKind.TASK_CHANGE,
                    "PROJECT" => ProposalKind.PROJECT, "REOPEN" => ProposalKind.REOPEN,
                    _ => ProposalKind.NOTE,
                };
                var payload = x.TryGetProperty("payload", out var pl) ? pl.GetRawText() : "{}";

                var target = c;
                if (candidates != null) target = MeetingAi.Resolve(candidates, kind, x.TryGetProperty("payload", out var pe) ? pe : default);
                else if (kind == ProposalKind.PROJECT || kind == ProposalKind.REOPEN) kind = ProposalKind.NOTE;
                if (kind == ProposalKind.REOPEN && target == null) kind = ProposalKind.NOTE;
                if (update != null && Proposals.Renew(db, target, kind, Get("title"), Get("detail"), Get("quote"), Get("quoteAt"), payload, r.Log, update) != null) { renewed++; continue; }
                if (Proposals.Propose(db, target, kind, Get("title"), Get("detail"), Get("quote"), Get("quoteAt"), payload, source, meeting, r.Log, planUpdate: update) != null) n++;
            }
        return n;
    }

    public static string Digest(AppDatabase db, Meeting m)
    {
        if (m == null) throw new BusinessException("No meeting.");
        if (string.IsNullOrWhiteSpace(m.Transcript)) throw new BusinessException("The meeting has no transcript or notes yet.");

        var candidates = MeetingAi.For(db, m);
        var c = MeetingCases.Single(m);
        var tenant = MeetingCases.TenantOf(m);

        var cs = Lang.CsOf(tenant);
        var held = MeetingDateLine(cs, m.Date);
        var values = MeetingAi.Values(db, m, candidates);
        values["sourceName"] = m.Name + " (" + m.Date.ToString("yyyy-MM-dd") + ")";
        values["meetingDate"] = m.Date.ToString("yyyy-MM-dd");
        values["source"] = held + "\n" + values["source"];
        values["transcript"] = held + "\n" + Fence(m.Transcript);

        var promises = !MeetingCases.IsGeneral(m) ? MeetingPromises.Open(db, m, DateTime.Today) : new List<MeetingPromises.Promise>();
        if (promises.Count > 0)
        {
            var block = MeetingPromises.ProjectBlock(db, m, promises);
            values["promises"] = block;
            values["project"] = (values.TryGetValue("project", out var p) ? p : "") + "\n\n" + block;
        }
        else values["promises"] = "";
        values["participants"] = string.Join(", ", (m.Participants ?? new List<Employee>()).Select(p => p.Name));
        var r = AiService.Call(db, tenant, MeetingDigest, values, c ?? MeetingCases.First(m), "project_proposals", "Summary and proposed changes", ProposalsSchema);
        if (!r.Ok) throw AiService.Failure(r);
        var n = ToProposals(db, c, r, "MEETING", m, out var summary, out _, null, candidates);
        if (string.IsNullOrWhiteSpace(summary)) summary = r.Text ?? "";

        if (promises.Count > 0 && !MeetingPromises.HasSection(summary))
            summary = (summary ?? "").TrimEnd() + "\n\n" + MeetingPromises.SummarySection(tenant, promises);
        m.Summary = summary;
        m.DigestedAt = DateTime.Now;
        m.AiCall = r.Log;
        return $"Summary done, {n} new proposals to decide.";
    }

    public static string MeetingDateLine(bool cs, DateTime date) => $"The meeting was held on {date:yyyy-MM-dd} ({date.ToString("dddd", System.Globalization.CultureInfo.InvariantCulture)}). Date the meeting by this day in the summary, not by today; count the relative dates said in it (\"next Tuesday\", \"by Friday\") from it.";

    public static string Ingest(AppDatabase db, Case c, string text, PlanUpdate update = null)
    {
        if (c == null) throw new BusinessException("No project.");
        if (string.IsNullOrWhiteSpace(text)) throw new BusinessException("Paste the table or the text first.");
        var values = Values(db, c, text, update != null && !string.IsNullOrWhiteSpace(update.FileName) ? update.FileName : "harmonogram");
        values["schedule"] = Fence(text);
        var r = AiService.Call(db, c.Tenant, PlanIngest, values, c, "project_proposals", "Tasks and milestones of the schedule", ProposalsSchema);
        if (update != null) update.AiCall = r.Log;
        if (!r.Ok) throw AiService.Failure(r);
        var n = ToProposals(db, c, r, "IMPORT", null, out var summary, out var renewed, update);
        if (update != null) update.Summary = !string.IsNullOrWhiteSpace(summary) ? summary.Trim() : (r.Text ?? "").Trim();
        var cs = Lang.CsOf(Scope.TenantOf(db, c));
        var said = n == 1 ? "1 new proposal to decide." : $"{n} new proposals to decide.";
        return renewed == 0 ? said : said + $" {renewed} more were waiting from an earlier upload and moved here.";
    }
}
