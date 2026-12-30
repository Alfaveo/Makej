namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class AiOverview
{

    public sealed class Filter
    {
        public DateTime? From;
        public DateTime? To;
        public AiEventKind Kind;
        public Case Case;
        public AiOutcome Outcome;
        public Employee Person;
    }

    public const int DefaultDays = 30;

    public static bool CanSee(AppDatabase db, IBusinessContext ctx) =>
        Access.IsManager(db, ctx) || Access.Can(ctx, db, Permission.ReportsView);

    public static bool CanOpenCall(AppDatabase db, IBusinessContext ctx) => Access.IsManager(db, ctx);

    static bool Cs => false;
    static string L(string en, string cs) => en;
    public static string When(DateTime? d) => d.HasValue ? Lang.Date(d.Value) + d.Value.ToString(" H:mm") : "";

    sealed class Ctx
    {
        public AppDatabase Db;
        public IBusinessContext Bc;
        public DateTime From, To;
        public Guid? CaseId;
        public Func<Tenant, bool> InTenant;
        public Func<string, Employee> PersonByUser;
    }

    static readonly List<Func<Ctx, IEnumerable<AiEvent>>> Sources = new()
    {
        Proposals,
        Meetings,
        DayBriefs,
        Documents,
    };

    static IEnumerable<AiEvent> Proposals(Ctx c)
    {
        var q = c.Db.ProposalSet.Where(p => p.CreatedDate >= c.From && p.CreatedDate < c.To);
        if (c.CaseId.HasValue) { var id = c.CaseId.Value; q = q.Where(p => p.Case.Id == id); }
        foreach (var p in q.ToList().Where(p => c.InTenant(p.Tenant ?? p.Case?.Tenant)))
        {
            var outcome = p.State == ProposalState.ACCEPTED ? AiOutcome.ACCEPTED : p.State == ProposalState.REJECTED ? AiOutcome.REJECTED : AiOutcome.WAITING;
            var decided = outcome != AiOutcome.WAITING;
            yield return new AiEvent
            {
                At = p.CreatedDate, Kind = AiEventKind.PROPOSAL, Outcome = outcome, SubKind = p.Kind?.Name ?? "",
                What = "Proposal" + (p.Kind != null ? " (" + p.Kind.Name.ToLowerInvariant() + ")" : "") + ": " + (p.Title ?? ""),
                Detail = string.IsNullOrWhiteSpace(p.Quote) ? "" : "„" + p.Quote.Trim() + "“" + (string.IsNullOrWhiteSpace(p.QuoteAt) ? "" : " (" + p.QuoteAt + ")"),
                SourceText = p.Meeting != null ? p.Meeting.Name : WorkItems.SourceLabel(p.Source),
                DecidedBy = decided ? p.DecidedBy ?? "" : "", DecidedAt = decided ? p.DecidedAt : null, Reason = outcome == AiOutcome.REJECTED ? p.Reason ?? "" : "",
                Case = p.Case, Meeting = p.Meeting, Proposal = p, AiCall = p.AiCall, Person = decided ? c.PersonByUser(p.DecidedBy) : null,
                SourceKey = "proposal:" + p.Id.ToString("N"),
            };
        }
    }

    static IEnumerable<AiEvent> Meetings(Ctx c)
    {
        var q = c.Db.MeetingSet.Where(m => (m.AiJobAt >= c.From && m.AiJobAt < c.To) || (m.AiJobAt == null && m.DigestedAt >= c.From && m.DigestedAt < c.To));
        if (c.CaseId.HasValue) { var id = c.CaseId.Value; q = q.Where(m => m.Projects.Any(p => p.Id == id)); }
        foreach (var m in q.ToList().Where(m => c.InTenant(MeetingCases.TenantOf(m))))
        {
            var transcribe = m.AiJob == MeetingJobs.Transcribe;
            var outcome = m.AiJobState == MeetingJobs.Error ? AiOutcome.FAILED
                : m.AiJobState == MeetingJobs.Queued || m.AiJobState == MeetingJobs.Running ? AiOutcome.RUNNING : AiOutcome.DONE;
            var proposals = transcribe ? 0 : c.Db.ProposalSet.Count(p => p.Meeting.Id == m.Id);

            var call = m.AiCall;
            if (outcome == AiOutcome.FAILED && MeetingCases.First(m) != null && m.AiJobAt.HasValue)
            {
                var code = transcribe ? MeetingAudio.Transcript : PlanAi.MeetingDigest;
                var cid = MeetingCases.First(m).Id; var since = m.AiJobAt.Value.AddSeconds(-5);
                call = c.Db.AiCallLogSet.Where(x => x.Case.Id == cid && x.PromptCode == code && x.CreatedDate >= since)
                    .OrderByDescending(x => x.CreatedDate).FirstOrDefault() ?? call;
            }
            yield return new AiEvent
            {
                At = m.AiJobAt ?? m.DigestedAt ?? m.CreatedDate, Kind = AiEventKind.MEETING, Outcome = outcome,
                What = (transcribe ? "Meeting transcript: " : "Meeting processing: ") + (m.Name ?? ""),
                Detail = (m.AiJobMessage ?? "").Trim() + (transcribe ? "" : (string.IsNullOrWhiteSpace(m.AiJobMessage) ? "" : " · ") + $"{proposals} proposals"),
                SourceText = m.Name, DecidedBy = "", Reason = "", SubKind = "",
                Case = MeetingCases.Single(m), Meeting = m, AiCall = call, Person = m.AiJobBy,
                SourceKey = "meeting:" + m.Id.ToString("N"),
            };
        }
    }

    static IEnumerable<AiEvent> DayBriefs(Ctx c)
    {
        if (c.CaseId.HasValue) yield break;
        var q = c.Db.DayBriefSet.Where(b => (b.GeneratedAt ?? b.QueuedAt ?? b.CreatedDate) >= c.From && (b.GeneratedAt ?? b.QueuedAt ?? b.CreatedDate) < c.To);
        foreach (var b in q.ToList().Where(b => c.InTenant(b.Tenant)))
        {
            var outcome = b.State == global::AppNow.Platform.Packages.Makej.ai.DayBriefs.Error ? AiOutcome.FAILED
                : b.State == global::AppNow.Platform.Packages.Makej.ai.DayBriefs.Done ? AiOutcome.DONE : AiOutcome.RUNNING;
            yield return new AiEvent
            {
                At = b.GeneratedAt ?? b.QueuedAt ?? b.CreatedDate, Kind = AiEventKind.DAY_BRIEF, Outcome = outcome,
                What = "Day brief for " + (b.Employee?.Name ?? "?") + " (" + Lang.Day(b.Day) + ")",
                Detail = outcome == AiOutcome.FAILED ? b.Message ?? "" : "", SourceText = "My day",
                DecidedBy = "", Reason = "", SubKind = "", Person = b.Employee, AiCall = b.AiCall,
                SourceKey = "brief:" + b.Id.ToString("N"),
            };
        }
    }

    static IEnumerable<AiEvent> Documents(Ctx c)
    {
        var q = c.Db.CaseDocumentSet.Where(d => d.AiCall != null && d.CreatedDate >= c.From && d.CreatedDate < c.To);
        if (c.CaseId.HasValue) { var id = c.CaseId.Value; q = q.Where(d => d.Case.Id == id); }
        foreach (var d in q.ToList().Where(d => c.InTenant(d.Tenant ?? d.Case?.Tenant)))
        {
            var failed = d.AiCall != null && d.AiCall.Status != "OK";
            yield return new AiEvent
            {
                At = d.CreatedDate, Kind = AiEventKind.DOCUMENT, Outcome = failed ? AiOutcome.FAILED : AiOutcome.DONE,
                What = "Document filled in: " + (string.IsNullOrWhiteSpace(d.Number) ? d.Name : d.Number + " " + d.Name),
                Detail = d.SentAt.HasValue ? "sent " + When(d.SentAt) : CaseDocuments.IsFinal(d) ? "final" : "draft",
                SourceText = d.Template?.Name ?? "Document", DecidedBy = "", Reason = "", SubKind = "",
                Case = d.Case, Document = d, AiCall = d.AiCall,
                SourceKey = "document:" + d.Id.ToString("N"),
            };
        }
    }

    static IEnumerable<AiEvent> OtherCalls(Ctx c, HashSet<Guid> listed)
    {
        var q = HelpdeskSettings.AiCalls(c.Db, c.Bc, c.Db.AiCallLogSet).Where(x => x.CreatedDate >= c.From && x.CreatedDate < c.To);
        if (c.CaseId.HasValue) { var id = c.CaseId.Value; q = q.Where(x => x.Case.Id == id); }
        foreach (var x in q.ToList().Where(x => !listed.Contains(x.Id)))
            yield return new AiEvent
            {
                At = x.CreatedDate, Kind = AiEventKind.CALL, Outcome = CallOutcome(x),
                What = "AI call: " + (x.Prompt?.Name ?? (string.IsNullOrWhiteSpace(x.Name) ? x.PromptCode : x.Name)),
                Detail = string.IsNullOrWhiteSpace(x.Error) ? "" : x.Error, SourceText = x.PromptCode ?? "",
                DecidedBy = "", Reason = "", SubKind = "", Case = x.Case, AiCall = x,
                SourceKey = "call:" + x.Id.ToString("N"),
            };
    }

    static AiOutcome CallOutcome(AiCallLog x) =>
        x.Status == "OK" ? AiOutcome.DONE : x.Status == "STARTED" ? AiOutcome.RUNNING : AiOutcome.FAILED;

    static Ctx Context(AppDatabase db, IBusinessContext ctx, DateTime? from, DateTime? to, Case project)
    {
        var t = TenantContext.Current(db, ctx);
        Func<Tenant, bool> inTenant = (TenantContext.IsTechnical(ctx) && TenantContext.PayloadOf(ctx) == null) ? _ => true
            : t == null ? _ => false
            : x => x != null && x.Id == t.Id;
        var people = Scope.Employees(db, ctx, db.EmployeeSet).ToList();
        Employee ByUser(string name) =>
            string.IsNullOrWhiteSpace(name) ? null
            : people.FirstOrDefault(e => e.Account != null && e.Account.Name == name) ?? people.FirstOrDefault(e => e.Name == name);
        return new Ctx
        {
            Db = db, Bc = ctx, InTenant = inTenant, PersonByUser = ByUser,
            From = (from ?? DateTime.Today.AddDays(-DefaultDays)).Date,
            To = (to ?? DateTime.Today).Date.AddDays(1),
            CaseId = project?.Id,
        };
    }

    static List<AiEvent> All(AppDatabase db, IBusinessContext ctx, DateTime? from, DateTime? to, Case project)
    {
        if (!CanSee(db, ctx)) return new List<AiEvent>();
        var c = Context(db, ctx, from, to, project);
        var rows = Sources.SelectMany(s => s(c)).ToList();
        var listed = new HashSet<Guid>(rows.Where(r => r.AiCall != null).Select(r => r.AiCall.Id));
        rows.AddRange(OtherCalls(c, listed));
        return rows.OrderByDescending(r => r.At).ToList();
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AppDatabase, Dictionary<string, List<AiEvent>>> Cache = new();

    public static List<AiEvent> Events(AppDatabase db, IBusinessContext ctx, Filter f)
    {
        f ??= new Filter();
        var key = string.Join("|", ctx?.User?.Name, f.From?.Ticks, f.To?.Ticks, f.Kind?.Id, f.Case?.Id, f.Outcome?.Id, f.Person?.Id);
        var cache = Cache.GetOrCreateValue(db);
        lock (cache)
            if (cache.TryGetValue(key, out var hit)) return hit;
        var rows = All(db, ctx, f.From, f.To, f.Case);
        if (f.Kind != null) rows = rows.Where(r => r.Kind == f.Kind).ToList();
        if (f.Outcome != null) rows = rows.Where(r => r.Outcome == f.Outcome).ToList();
        if (f.Person != null) { var pid = f.Person.Id; rows = rows.Where(r => r.Person != null && r.Person.Id == pid).ToList(); }
        lock (cache) cache[key] = rows;
        return rows;
    }

    public static List<AiEvent> Events(AppDatabase db, IBusinessContext ctx, DateTime? from, DateTime? to, AiEventKind kind, Case project, AiOutcome outcome, Employee person) =>
        Events(db, ctx, new Filter { From = from, To = to, Kind = kind, Case = project, Outcome = outcome, Person = person });

    public const int ProjectDays = 90;

    public static bool HasAny(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null || !CanSee(db, ctx)) return false;
        var id = project.Id; var from = DateTime.Today.AddDays(-ProjectDays);
        return db.AiCallLogSet.Any(x => x.Case.Id == id && x.CreatedDate >= from)
            || db.ProposalSet.Any(p => p.Case.Id == id && p.CreatedDate >= from)
            || db.MeetingSet.Any(m => m.Projects.Any(p => p.Id == id) && (m.AiJobAt >= from || (m.AiJobAt == null && m.DigestedAt >= from)))
            || db.CaseDocumentSet.Any(d => d.Case.Id == id && d.AiCall != null && d.CreatedDate >= from);
    }

    public static List<AiEvent> OfProject(AppDatabase db, IBusinessContext ctx, Case project) =>
        project == null ? new List<AiEvent>() : Events(db, ctx, new Filter { Case = project, From = DateTime.Today.AddDays(-ProjectDays) });

    public static int CallsThisWeek(AppDatabase db, IBusinessContext ctx, Case project = null)
    {
        if (!CanSee(db, ctx)) return 0;
        var monday = DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek + 6) % 7));
        var q = HelpdeskSettings.AiCalls(db, ctx, db.AiCallLogSet).Where(x => x.CreatedDate >= monday);
        if (project != null) { var id = project.Id; q = q.Where(x => x.Case.Id == id); }
        return q.Count();
    }

    public static string Count(List<AiEvent> rows, AiOutcome outcome, AiEventKind kind = null) =>
        rows.Count(r => r.Outcome == outcome && (kind == null || r.Kind == kind)).ToString();

    public static string AcceptanceByKind(List<AiEvent> rows)
    {
        var proposals = rows.Where(r => r.Kind == AiEventKind.PROPOSAL).ToList();
        if (proposals.Count == 0) return "No proposals in the period.";
        var parts = proposals.GroupBy(r => r.SubKind ?? "").OrderByDescending(g => g.Count()).Select(g =>
        {
            var acc = g.Count(r => r.Outcome == AiOutcome.ACCEPTED);
            var dec = acc + g.Count(r => r.Outcome == AiOutcome.REJECTED);
            var wait = g.Count(r => r.Outcome == AiOutcome.WAITING);
            var pct = dec == 0 ? "–" : Math.Round(100m * acc / dec) + " %";
            return $"{g.Key}: {acc} / {dec} ({pct})" + (wait > 0 ? $", {wait} waiting" : "");
        });
        return "Accepted / decided by kind: " + string.Join(" · ", parts);
    }

    public static string ProjectSummary(AppDatabase db, IBusinessContext ctx, Case project)
    {
        var rows = OfProject(db, ctx, project);
        if (rows.Count == 0) return "AI has done nothing on this project in the last 90 days.";
        var p = rows.Where(r => r.Kind == AiEventKind.PROPOSAL).ToList();
        return $"Last 90 days: {rows.Count} AI events, AI calls this week {CallsThisWeek(db, ctx, project)}. Proposals: {p.Count(r => r.Outcome == AiOutcome.WAITING)} waiting, {p.Count(r => r.Outcome == AiOutcome.ACCEPTED)} accepted, {p.Count(r => r.Outcome == AiOutcome.REJECTED)} rejected. Failures: {rows.Count(r => r.Outcome == AiOutcome.FAILED)}.";
    }

    public static string PeriodText(DateTime? from, DateTime? to)
    {
        var f = Lang.Date(from ?? DateTime.Today.AddDays(-DefaultDays));
        var t = Lang.Date(to ?? DateTime.Today);
        return $"{f} – {t}";
    }

    public static string Decision(AiEvent r)
    {
        if (r == null) return "";
        var parts = new List<string> { r.Outcome?.Name ?? "" };
        if (!string.IsNullOrWhiteSpace(r.DecidedBy)) parts.Add(r.DecidedBy);
        if (r.DecidedAt.HasValue) parts.Add(When(r.DecidedAt));
        return string.Join(" · ", parts);
    }
}
