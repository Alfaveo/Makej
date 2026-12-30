namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class PlanUpdate : ITenantOwned { }

public static class PlanUpdates
{
    public const string Queued = "QUEUED";
    public const string Running = "RUNNING";
    public const string Done = "DONE";
    public const string Error = "ERROR";
    public static readonly TimeSpan StuckAfter = TimeSpan.FromMinutes(30);

    const int MaxText = 200_000;

    public static bool Busy(PlanUpdate u) =>
        u != null && (u.State == Queued || u.State == Running) && u.QueuedAt.HasValue && DateTime.Now - u.QueuedAt.Value < StuckAfter;

    public static bool Failed(PlanUpdate u) =>
        u != null && (u.State == Error || ((u.State == Queued || u.State == Running) && !Busy(u)));

    public static bool IsDone(PlanUpdate u) => u != null && u.State == Done;

    public static PlanUpdate Queue(AppDatabase db, IBusinessContext ctx, Case c, string fileName, string text)
    {
        if (c == null) throw new BusinessException("No project.");
        if (!Access.Can(ctx, db, Permission.PlanWrite) || !Scope.CanView(db, ctx, c)) throw new BusinessException("You can't change the plan of this project.");
        if (string.IsNullOrWhiteSpace(text)) throw new BusinessException("Upload a document (Excel or CSV) or paste it as text.");
        if (text.Length > MaxText) throw new BusinessException("The document is too long for the AI. Upload only the sheet with the schedule.");
        return db.PlanUpdateSet.Add(new PlanUpdate
        {
            Case = c, Tenant = c.Tenant, FileName = string.IsNullOrWhiteSpace(fileName) ? "" : fileName.Trim(), Text = text, State = Queued, Message = "", Summary = "",
            QueuedAt = DateTime.Now, RequestedBy = TenantContext.EmployeeOf(db, ctx),
        });
    }

    public static void Wake()
    {
        try { App.Commands.RunPlanUpdateJob.InvokeAsync(App.Security.TechnicalUsers.Scheduler); }
        catch (Exception ex) { App.Log.Warning($"[Plan update] the background command did not start: {ex.Message}"); }
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, byte> Claimed = new();

    public static void Drain(AppDatabase db)
    {
        var ran = false;
        for (var tries = 0; ; )
        {
            PlanUpdate u = null;
            var waiting = false;
            foreach (var t in db.TenantSet.Where(t => t.Active).OrderBy(t => t.Code).ToList())
            {
                var tid = t.Id;
                var queued = db.PlanUpdateSet.Where(x => x.Tenant.Id == tid && x.State == Queued).OrderBy(x => x.QueuedAt).ToList();
                waiting |= queued.Count > 0;
                u = queued.FirstOrDefault(x => Claimed.TryAdd(x.Id, 0));
                if (u != null) break;
            }
            if (u == null)
            {
                if (ran || waiting || ++tries > 10) return;
                System.Threading.Thread.Sleep(500);
                continue;
            }
            try { Run(db, u); }
            finally { Claimed.TryRemove(u.Id, out _); }
            ran = true;
        }
    }

    public static void Run(AppDatabase db, PlanUpdate u)
    {
        if (u == null || u.State != Queued) return;
        u.State = Running;
        u.QueuedAt = DateTime.Now;
        db.SaveChanges();
        try
        {
            u.Message = PlanAi.Ingest(db, u.Case, u.Text, u) ?? "";
            u.State = Done;
        }
        catch (Exception ex)
        {
            u.State = Error;
            u.Message = ex is BusinessException ? ex.Message : "The document could not be processed. Try it again or ask the administrator.";
            App.Log.Warning($"[Plan update] {u.Case?.Name} {u.FileName}: {ex.GetType().Name}: {ex.Message}");
        }
        u.DoneAt = DateTime.Now;
        db.SaveChanges();
    }

    public static string FileText(PlanUpdate u) =>
        u == null ? "" : !string.IsNullOrWhiteSpace(u.FileName) ? u.FileName : "pasted text";

    public static string SourceText(PlanUpdate u) =>
        u == null ? "" : "Document: " + FileText(u) + ", " + Lang.Date(u.CreatedDate);

    public static string Subtitle(PlanUpdate u)
    {
        if (u == null) return "";
        var who = u.RequestedBy?.Name ?? "";
        return string.Join(" · ", new[] { u.Case?.Name ?? "", FileText(u), Lang.Stamp(u.CreatedDate), who }.Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    public static string StateText(PlanUpdate u)
    {
        if (u == null) return "";
        var at = u.QueuedAt.HasValue ? u.QueuedAt.Value.ToString("H:mm") : "";
        if (Busy(u)) return $"AI is reading the document (since {at}). The proposals appear here when it is done, usually within a minute; you may close the page meanwhile.";
        if (u.State == Queued || u.State == Running) return $"The AI did not finish reading the document (started {at}). Upload the document again.";
        if (u.State == Error) return "The AI could not read the document: " + Text(u.Message ?? "") + " Try it again, or paste the document as text.";
        return "";
    }

    public static string SummaryText(AppDatabase db, PlanUpdate u)
    {
        if (u == null || !IsDone(u)) return StateText(u);
        var n = Count(db, u);
        var head = n == 0
            ? "The document brings no new proposals: the plan already matches it, or the same changes are waiting from an earlier upload (Proposals tab of the project)."
            : "";
        var summary = Text((u.Summary ?? "").Trim());

        var message = string.IsNullOrWhiteSpace(u.Message) || !HasWaiting(db, u) ? "" : "*" + Text(u.Message.Trim()) + "*";
        return string.Join("\n\n", new[] { summary, message, head }.Where(x => x != ""));
    }

    public static string Text(string s) =>
        string.Join("  \n", (s ?? "").Replace("\r", "").Split('\n').Select(ProposalWindow.Md));

    public static string CountText(AppDatabase db, PlanUpdate u)
    {
        if (u == null || !IsDone(u)) return "";
        var all = Of(db, u);
        if (all.Count == 0) return "";
        int waiting = all.Count(p => p.State == ProposalState.PROPOSED), accepted = all.Count(p => p.State == ProposalState.ACCEPTED), rejected = all.Count(p => p.State == ProposalState.REJECTED);
        var parts = new List<string> { $"{waiting} waiting" };
        if (accepted > 0) parts.Add($"{accepted} accepted");
        if (rejected > 0) parts.Add($"{rejected} rejected");
        return $"{all.Count} proposals: " + string.Join(", ", parts);
    }

    public static List<Proposal> Of(AppDatabase db, PlanUpdate u)
    {

        if (u?.Case == null) return new List<Proposal>();
        var id = u.Id; var cid = u.Case.Id;
        return db.ProposalSet.Where(p => p.PlanUpdate.Id == id && p.Case.Id == cid).ToList();
    }

    public static int Count(AppDatabase db, PlanUpdate u) { if (u?.Case == null) return 0; var id = u.Id; var cid = u.Case.Id; return db.ProposalSet.Count(p => p.PlanUpdate.Id == id && p.Case.Id == cid); }

    public static bool HasWaiting(AppDatabase db, PlanUpdate u)
    {
        if (u?.Case == null) return false;
        var id = u.Id; var cid = u.Case.Id; var proposed = ProposalState.PROPOSED;
        return db.ProposalSet.Any(p => p.PlanUpdate.Id == id && p.Case.Id == cid && p.State == proposed);
    }

    public static bool IsChange(ProposalKind k) => k == ProposalKind.DATE_CHANGE || k == ProposalKind.STATE_CHANGE || k == ProposalKind.TASK_CHANGE;

    public static bool IsNew(ProposalKind k) => k == ProposalKind.TASK || k == ProposalKind.MILESTONE;

    public static bool IsOther(ProposalKind k) => k != null && !IsChange(k) && !IsNew(k);

    public static IQueryable<Proposal> Group(AppDatabase db, PlanUpdate u, string group)
    {
        var list = Of(db, u).Where(p => group == "change" ? IsChange(p.Kind) : group == "new" ? IsNew(p.Kind) : IsOther(p.Kind));
        return list.OrderBy(p => p.State == ProposalState.PROPOSED ? 0 : 1).ThenBy(p => p.CreatedDate).ToList().AsQueryable();
    }

    public static bool ShowGroup(AppDatabase db, PlanUpdate u, string group) => Busy(u) || Group(db, u, group).Any();

    public sealed class Change
    {
        public string What = "";
        public string Was = "";
        public string Will = "";
    }

    static JsonElement Payload(Proposal p, out JsonDocument doc) => Payload(p?.Payload, out doc);

    static JsonElement Payload(string payload, out JsonDocument doc)
    {
        doc = null;
        try
        {
            doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(payload) ? "{}" : payload);
            return doc.RootElement;
        }
        catch (JsonException) { doc = JsonDocument.Parse("{}"); return doc.RootElement; }
    }

    static string Hours(decimal h) => h > 0m ? $"{h:0.##} h" : "–";

    static string Days(decimal d) => d > 0m ? $"{d:0.##} days" : "–";

    static string D(DateTime? d) => d.HasValue ? Lang.Date(d.Value) : "–";

    static string Or(string s) => string.IsNullOrWhiteSpace(s) ? "–" : s;

    static WorkItemState StateOf(string code)
    {
        code = (code ?? "").ToUpperInvariant();
        return code == "DONE" ? WorkItemState.DONE : code == "WAITING" ? WorkItemState.WAITING : code == "IN_PROGRESS" ? WorkItemState.IN_PROGRESS
            : code == "CANCELED" || code == "DISMISSED" ? WorkItemState.DISMISSED : WorkItemState.OPEN;
    }

    public static List<Change> Changes(AppDatabase db, Proposal p) =>
        p == null ? new List<Change>() : Changes(db, p.Kind, p.Case, p.WorkItem, p.Milestone, p.Payload);

    public static List<Change> Changes(AppDatabase db, ProposalKind kind, Case c, WorkItem task, Milestone milestone, string payload)
    {
        var list = new List<Change>();
        if (!IsChange(kind)) return list;
        var e = Payload(payload, out var doc);
        using (doc)
        {
            var w = Proposals.TaskOf(db, c, task, e);
            void Add(string what, string was, string will) => list.Add(new Change { What = what, Was = was, Will = will });
            if (kind == ProposalKind.DATE_CHANGE)
            {
                var date = Proposals.AnyDate(e, "date", "due", "newDue", "newDate", "dueDate");
                if (w == null && (milestone ?? Proposals.MilestoneOf(db, c, Proposals.Any(e, "task", "key", "code", "milestone"))) is Milestone ms)
                    Add($"Due date of {ms.Code}", D(ms.DueDate), D(date));
                else Add("Due date", D(w?.DueDate), D(date));
            }
            else if (kind == ProposalKind.STATE_CHANGE)
                Add("State", w?.State?.Name ?? "–", StateOf(Proposals.Any(e, "state", "status")).Name);
            else
            {
                var owner = Proposals.Any(e, "owner", "assignee", "responsible", "person");
                if (owner != "") Add("Assignee", Or(w?.Assignee?.Name), owner);
                var hours = Proposals.AnyNum(e, "hours", "estimatedHours", "estimate");
                if (hours > 0m) Add("Estimate", Hours(w?.EstimatedHours ?? 0m), Hours(hours));
                var days = Proposals.AnyNum(e, "days", "estimateDays");
                if (days > 0m) Add("Estimate (days)", Days(w?.EstimateDays ?? 0m), Days(days));
                if (Proposals.Str(e, "size") != "") Add("Size", w?.EstimateSize?.Code ?? "–", Proposals.Str(e, "size"));
                if (Proposals.Str(e, "milestone") != "") Add("Milestone", Or(w?.Milestone?.Code), Proposals.Str(e, "milestone"));
                if (Proposals.Str(e, "discipline") != "") Add("Discipline", Or(w?.Discipline?.Name), Proposals.Str(e, "discipline"));
                if (Proposals.Str(e, "name") != "") Add("Name", Or(w?.Name), Proposals.Str(e, "name"));
                var start = Proposals.AnyDate(e, "start", "startDate");
                if (start.HasValue) Add("Start", D(w?.StartDate), D(start));
                if (Proposals.Any(e, "priority", "prio") != "") Add("Priority", w?.Priority?.Name ?? "–", Proposals.Any(e, "priority", "prio"));
                var due = Proposals.AnyDate(e, "due", "dueDate", "date");
                if (due.HasValue) Add("Due date", D(w?.DueDate), D(due));
            }
        }
        return list;
    }

    public static string TaskText(AppDatabase db, Proposal p) => p == null ? "" : TaskText(db, p.Case, p.WorkItem, p.Milestone, p.Payload);

    public static string TaskText(AppDatabase db, Case c, WorkItem task, Milestone milestone, string payload)
    {
        var e = Payload(payload, out var doc);
        using (doc)
        {
            var w = Proposals.TaskOf(db, c, task, e);
            if (w != null) return ((w.Code ?? "") + " " + (w.Name ?? "")).Trim();
            var code = Proposals.Any(e, "task", "key", "code", "milestone");
            var ms = milestone ?? Proposals.MilestoneOf(db, c, code);
            if (ms != null) return ((ms.Code ?? "") + " " + (ms.Name ?? "")).Trim();
            return code != "" ? code + " (not found in the project)" : "–";
        }
    }

    public static string WhatText(AppDatabase db, Proposal p) => string.Join("  \n", Changes(db, p).Select(c => ProposalWindow.Md(c.What)));

    public static string WasText(AppDatabase db, Proposal p)
    {
        if (p == null) return "";
        if (p.State == ProposalState.PROPOSED) return string.Join("  \n", Changes(db, p).Select(c => ProposalWindow.Md(c.Was)));
        var e = Payload(p.Payload, out var doc);
        using (doc)
            return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(WasKey, out var was) && was.ValueKind == JsonValueKind.Array
                ? string.Join("  \n", was.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => ProposalWindow.Md(x.GetString())))
                : "";
    }

    public const string WasKey = "_was";

    public static void KeepWas(AppDatabase db, Proposal p)
    {
        if (p == null || !IsChange(p.Kind)) return;
        try
        {
            var was = Changes(db, p).Select(c => c.Was).ToList();
            if (was.Count == 0) return;
            var node = System.Text.Json.Nodes.JsonNode.Parse(string.IsNullOrWhiteSpace(p.Payload) ? "{}" : p.Payload) as System.Text.Json.Nodes.JsonObject;
            if (node == null) return;
            var arr = new System.Text.Json.Nodes.JsonArray();
            foreach (var w in was) arr.Add(w);
            node[WasKey] = arr;
            p.Payload = node.ToJsonString();
        }
        catch (JsonException) { }
    }

    public static void Touch(PlanUpdate u)
    {
        if (u != null) u.ModifiedDate = DateTime.Now;
    }

    public static string WillText(AppDatabase db, Proposal p) => string.Join("  \n", Changes(db, p).Select(c => "**" + ProposalWindow.Md(c.Will) + "**"));

    public static string NewName(Proposal p)
    {
        var e = Payload(p, out var doc);
        using (doc)
        {
            var code = Proposals.Any(e, "code", "key"); var name = Proposals.Any(e, "name", "title");
            var text = ((code + " " + name).Trim());
            return text != "" ? text : p?.Title ?? "";
        }
    }

    public static string NewDue(Proposal p) { var e = Payload(p, out var doc); using (doc) return D(Proposals.AnyDate(e, "due", "dueDate", "end", "date")); }

    public static string NewStart(Proposal p) { var e = Payload(p, out var doc); using (doc) return D(Proposals.AnyDate(e, "start", "startDate")); }

    public static string NewOwner(Proposal p) { var e = Payload(p, out var doc); using (doc) return Or(Proposals.Any(e, "owner", "assignee", "responsible", "person")); }

    public static string NewHours(Proposal p) { var e = Payload(p, out var doc); using (doc) return p?.Kind == ProposalKind.MILESTONE ? "" : Hours(Proposals.AnyNum(e, "hours", "estimateHours", "estimatedHours", "estimate")); }

    public static string NewMilestone(Proposal p) { var e = Payload(p, out var doc); using (doc) return p?.Kind == ProposalKind.MILESTONE ? (Proposals.Str(e, "kind").ToUpperInvariant() == "GATE" ? "gate" : "milestone") : Or(Proposals.Str(e, "milestone")); }

    public static int Waiting(AppDatabase db, Case c)
    {
        if (c == null) return 0;
        var cid = c.Id; var proposed = ProposalState.PROPOSED;
        return db.ProposalSet.Count(p => p.Case.Id == cid && p.State == proposed);
    }

    public static string TabLabel(AppDatabase db, Case c)
    {
        var n = Waiting(db, c);
        return "Proposals" + (n > 0 ? $" ({n})" : "");
    }

    public static string ProposalSource(Proposal p)
    {
        if (p == null) return "";
        if (p.Meeting != null) return "Meeting: " + p.Meeting.Name;
        if (p.PlanUpdate != null) return SourceText(p.PlanUpdate);
        return WorkItems.SourceLabel(p.Source);
    }

    public static IQueryable<PlanUpdate> OfProject(AppDatabase db, Case c)
    {
        if (c == null) return new List<PlanUpdate>().AsQueryable();
        var cid = c.Id;
        return db.PlanUpdateSet.Where(u => u.Case.Id == cid).OrderByDescending(u => u.CreatedDate).ToList().AsQueryable();
    }

    public static string ListState(AppDatabase db, PlanUpdate u)
    {
        if (u == null) return "";
        if (Busy(u)) return "AI is reading the document";
        if (Failed(u)) return "Failed";
        var all = Of(db, u);
        var waiting = all.Count(p => p.State == ProposalState.PROPOSED);
        return all.Count == 0 ? "No new proposals"
            : waiting > 0 ? $"{waiting} of {all.Count} waiting"
            : $"All {all.Count} decided";
    }

    public static PlanUpdate ForImport(AppDatabase db, Case c, Tenant t, string fileName, DateTime? at)
    {
        if (c == null || !at.HasValue) return null;
        var cid = c.Id; var name = fileName ?? ""; var when = at.Value;
        var found = db.PlanUpdateSet.Local.FirstOrDefault(u => u.Case == c && u.FileName == name && u.CreatedDate == when)
            ?? db.PlanUpdateSet.Where(u => u.Case.Id == cid && u.FileName == name && u.CreatedDate == when).FirstOrDefault();
        if (found != null) return found;
        return db.PlanUpdateSet.Add(new PlanUpdate
        {
            Case = c, Tenant = c.Tenant ?? t, FileName = name, Text = "", State = Done, Message = "", Summary = "", QueuedAt = when, DoneAt = when, CreatedDate = when,
        });
    }
}
