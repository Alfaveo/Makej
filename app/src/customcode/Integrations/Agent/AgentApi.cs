namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

public static class AgentApi
{
    public const string TokenNamePrefix = "Agent:";
    public const string Source = "AGENT";
    public const string AgentName = "AI Agent";
    public const string AgentEmail = "ai-agent@makej.invalid";
    public const string KeyPrefix = "agent:";
    public const int MaxBody = 64 * 1024;
    public const int MaxNote = 20000;

    public sealed class ApiError : Exception
    {
        public string Code { get; }
        public string Field { get; }
        public object Details { get; }
        public ApiError(string code, string message, string field = null, object details = null) : base(message) { Code = code; Field = field; Details = details; }
    }

    public static ApiError Err(string code, string message, string field = null, object details = null) => new ApiError(code, message, field, details);
    public static ApiError Bad(string message, string field = null) => new ApiError("BAD_REQUEST", message, field);

    public sealed class Caller
    {
        public Tenant Tenant;
        public ApiToken Token;
        public string Prefix => Token?.Prefix ?? "";
    }

    public static Caller CallerOf(AppDatabase db, IBusinessContext ctx, string namePrefix)
    {
        ApiAuth.FlushUse(db);
        var payload = TenantContext.PayloadOf(ctx);
        if (payload == null || payload.Source != "token" || !payload.TokenId.HasValue)
            throw Err("FORBIDDEN", $"Only a partner token named '{namePrefix} ...' may call this endpoint.");
        var id = payload.TokenId.Value;
        var token = db.ApiTokenSet.FirstOrDefault(t => t.Id == id);
        if (token == null || !token.Active || token.RevokedAt != null || !(token.Name ?? "").Trim().StartsWith(namePrefix, StringComparison.Ordinal))
            throw Err("FORBIDDEN", $"Only a partner token named '{namePrefix} ...' may call this endpoint.");
        var tenant = TenantContext.Current(db, ctx);
        if (tenant == null || token.Tenant == null || token.Tenant.Id != tenant.Id)
            throw Err("FORBIDDEN", "The token's tenant is not active.");
        return new Caller { Tenant = tenant, Token = token };
    }

    public sealed class Obj
    {
        private readonly Dictionary<string, JsonElement> map = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        public Obj(JsonElement e) { if (e.ValueKind == JsonValueKind.Object) foreach (var p in e.EnumerateObject()) map[p.Name] = p.Value.Clone(); }
        public IEnumerable<string> Keys => map.Keys;
        public bool Has(string k) => map.TryGetValue(k, out var v) && v.ValueKind != JsonValueKind.Null && v.ValueKind != JsonValueKind.Undefined;
        public bool Present(string k) => map.ContainsKey(k);
        public JsonElement Raw(string k) => map.TryGetValue(k, out var v) ? v : default;

        public string Str(string k, int max = 0)
        {
            if (!map.TryGetValue(k, out var v) || v.ValueKind == JsonValueKind.Null) return null;
            var s = v.ValueKind == JsonValueKind.String ? v.GetString()
                : v.ValueKind == JsonValueKind.Number || v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False ? v.GetRawText()
                : throw Bad($"{k} must be a text.", k);
            if (max > 0 && s.Length > max) throw Bad($"{k} is longer than {max} characters.", k);
            return s;
        }

        public decimal? Dec(string k)
        {
            if (!Has(k)) return null;
            var v = map[k];
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d)) return d;
            if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var s)) return s;
            throw Bad($"{k} must be a number.", k);
        }

        public long? Long(string k)
        {
            var d = Dec(k);
            if (d == null) return null;
            if (d.Value != Math.Floor(d.Value) || d.Value < long.MinValue || d.Value > long.MaxValue) throw Bad($"{k} must be a whole number.", k);
            return (long)d.Value;
        }

        public bool? Bool(string k)
        {
            if (!Has(k)) return null;
            var v = map[k];
            if (v.ValueKind == JsonValueKind.True) return true;
            if (v.ValueKind == JsonValueKind.False) return false;
            if (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var b)) return b;
            throw Bad($"{k} must be true or false.", k);
        }

        public DateTime? Date(string k)
        {
            var s = Str(k);
            if (string.IsNullOrWhiteSpace(s)) return null;
            var t = s.Trim();
            if (t.Length <= 10 && DateTime.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return day;
            if (t.Length > 10 && DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at))
                return at.Kind == DateTimeKind.Utc ? at.ToLocalTime() : at;
            throw Bad($"{k} must be a date (yyyy-MM-dd) or a date and time (ISO 8601).", k);
        }

        public List<string> List(string k)
        {
            if (!Has(k)) return null;
            var v = map[k];
            if (v.ValueKind == JsonValueKind.Array)
                return v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : throw Bad($"{k} must be a list of texts.", k))
                    .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToList();
            return (Str(k) ?? "").Split(',').Select(x => x.Trim()).Where(x => x != "").ToList();
        }

        public void Only(params string[] allowed)
        {
            foreach (var key in map.Keys)
                if (!allowed.Contains(key, StringComparer.OrdinalIgnoreCase)) throw Bad($"Unknown field '{key}' for this action. Known: {string.Join(", ", allowed)}.", key);
        }
    }

    public sealed class Request
    {
        public string Action = "";
        public string Target = "";
        public Obj Payload;
        public string RequestId = "";
        public string Actor = "";
        public string Source = "";
    }

    private static readonly Regex RequestIdShape = new Regex("^[A-Za-z0-9:._-]{1,64}$");

    public static Obj ParseObject(string data)
    {
        if (string.IsNullOrWhiteSpace(data)) throw Bad("Empty body: send a JSON object.");
        if (data.Length > MaxBody) throw Err("LIMIT", $"The body is larger than {MaxBody / 1024} KB.");
        try
        {
            using var doc = JsonDocument.Parse(data);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) throw Bad("The body must be a JSON object.");
            return new Obj(doc.RootElement);
        }
        catch (JsonException) { throw Bad("The body is not JSON."); }
    }

    public static Request Parse(string data)
    {
        if (string.IsNullOrWhiteSpace(data)) throw Bad("Empty body: send {Action, Target, Payload}.");
        if (data.Length > MaxBody) throw Err("LIMIT", $"The body is larger than {MaxBody / 1024} KB.");
        JsonElement root;
        try { using var doc = JsonDocument.Parse(data); root = doc.RootElement.Clone(); }
        catch (JsonException) { throw Bad("The body is not JSON."); }
        if (root.ValueKind != JsonValueKind.Object) throw Bad("The body must be a JSON object.");
        var o = new Obj(root);
        var r = new Request
        {
            Action = (o.Str("Action", 40) ?? "").Trim().ToLowerInvariant(),
            Target = (o.Str("Target", 200) ?? "").Trim(),
            RequestId = (o.Str("RequestId", 64) ?? "").Trim(),
            Actor = (o.Str("Actor", 200) ?? "").Trim(),
            Source = (o.Str("Source", 500) ?? "").Trim(),
        };
        if (r.Action == "") throw Bad("Action is missing.", "Action");
        if (r.RequestId != "" && !RequestIdShape.IsMatch(r.RequestId)) throw Bad("RequestId: at most 64 characters A-Z a-z 0-9 : . _ -", "RequestId");
        var payload = o.Raw("Payload");
        if (payload.ValueKind == JsonValueKind.String)
        {
            var text = payload.GetString();
            if (string.IsNullOrWhiteSpace(text)) payload = default;
            else
            {
                try { using var doc = JsonDocument.Parse(text); payload = doc.RootElement.Clone(); }
                catch (JsonException) { throw Bad("Payload is a text that is not a JSON object.", "Payload"); }
            }
        }
        if (payload.ValueKind != JsonValueKind.Undefined && payload.ValueKind != JsonValueKind.Null && payload.ValueKind != JsonValueKind.Object)
            throw Bad("Payload must be a JSON object.", "Payload");
        r.Payload = new Obj(payload);
        return r;
    }

    public const int CallsPerMinute = 120;
    public const int WritesPerMinute = 60;
    public const int WritesPerDay = 2000;

    private sealed class Bucket
    {
        public readonly Queue<DateTime> Calls = new Queue<DateTime>();
        public readonly Queue<DateTime> Writes = new Queue<DateTime>();
        public DateTime Day;
        public int DayWrites;
    }

    private static readonly ConcurrentDictionary<Guid, Bucket> buckets = new ConcurrentDictionary<Guid, Bucket>();

    public static void Throttle(Guid tokenId, bool write)
    {
        var b = buckets.GetOrAdd(tokenId, _ => new Bucket());
        var now = DateTime.UtcNow;
        lock (b)
        {
            while (b.Calls.Count > 0 && (now - b.Calls.Peek()).TotalSeconds >= 60) b.Calls.Dequeue();
            while (b.Writes.Count > 0 && (now - b.Writes.Peek()).TotalSeconds >= 60) b.Writes.Dequeue();
            if (b.Day != now.Date) { b.Day = now.Date; b.DayWrites = 0; }
            if (b.Calls.Count >= CallsPerMinute) throw Limited($"More than {CallsPerMinute} calls a minute.", 60 - (now - b.Calls.Peek()).TotalSeconds);
            if (write && b.Writes.Count >= WritesPerMinute) throw Limited($"More than {WritesPerMinute} writes a minute.", 60 - (now - b.Writes.Peek()).TotalSeconds);
            if (write && b.DayWrites >= WritesPerDay) throw Limited($"More than {WritesPerDay} writes a day.", (now.Date.AddDays(1) - now).TotalSeconds);
            b.Calls.Enqueue(now);
            if (write) { b.Writes.Enqueue(now); b.DayWrites++; }
        }
    }

    private static ApiError Limited(string message, double seconds)
    {
        var retry = Math.Max(1, (int)Math.Ceiling(seconds));
        return Err("RATE_LIMITED", message + $" Try again in {retry} s.", null, new { retryAfterSec = retry });
    }

    private static readonly ConcurrentDictionary<string, (DateTime At, object Result)> replays = new ConcurrentDictionary<string, (DateTime At, object Result)>();

    private static string ReplayKey(Caller c, Request r) => r.RequestId == "" ? null : $"{c.Token.Id:N}|{r.Action}|{r.RequestId}";

    private static object Replayed(Caller c, Request r)
    {
        var key = ReplayKey(c, r);
        if (key == null || !replays.TryGetValue(key, out var hit)) return null;
        if ((DateTime.UtcNow - hit.At).TotalHours > 24) { replays.TryRemove(key, out _); return null; }
        return hit.Result;
    }

    private static void Remember(Caller c, Request r, object result)
    {
        var key = ReplayKey(c, r);
        if (key == null) return;
        replays[key] = (DateTime.UtcNow, result);
        if (replays.Count > 5000)
            foreach (var old in replays.Where(x => (DateTime.UtcNow - x.Value.At).TotalHours > 24).Select(x => x.Key).ToList()) replays.TryRemove(old, out _);
    }

    private static readonly HashSet<string> Writes = new HashSet<string> { "create", "update", "state", "note", "time", "inbox.raise", "inbox.close" };
    private static readonly HashSet<string> Replayable = new HashSet<string> { "time" };

    public static DataResult Handle(AppDatabase db, IBusinessContext ctx, string data)
    {
        var watch = Stopwatch.StartNew();
        Caller caller = null;
        Request request = null;
        try
        {
            caller = CallerOf(db, ctx, TokenNamePrefix);
            request = Parse(data);
            Throttle(caller.Token.Id, Writes.Contains(request.Action));
            object result;
            if (Replayable.Contains(request.Action) && (result = Replayed(caller, request)) != null)
            {
                Log(caller, request, "ok (replayed)", watch);
                return DataResult.CommandJson(result, true, "ok");
            }
            result = Dispatch(db, ctx, caller, request);
            if (Writes.Contains(request.Action))
            {
                db.SaveChanges();
                if (Replayable.Contains(request.Action)) Remember(caller, request, result);
            }
            Log(caller, request, "ok", watch);
            return DataResult.CommandJson(result, true, "ok");
        }
        catch (ApiError e)
        {
            Log(caller, request, e.Code, watch);
            return Fail(e.Code, e.Message, e.Field, e.Details, request?.RequestId);
        }
        catch (BusinessException e)
        {
            Log(caller, request, "CONFLICT", watch);
            return Fail("CONFLICT", e.Message, null, null, request?.RequestId);
        }
        catch (Exception e)
        {
            App.Log.Error($"[Agent] {request?.Action} {request?.Target} failed: {e.GetType().Name}", e);
            Log(caller, request, "INTERNAL", watch);
            return Fail("INTERNAL", "Internal error (" + e.GetType().Name + ").", null, null, request?.RequestId);
        }
    }

    public static DataResult Fail(string code, string message, string field, object details, string requestId) =>
        DataResult.CommandJson(new { error = new { code, message, field, details }, requestId = string.IsNullOrEmpty(requestId) ? null : requestId }, false, message);

    private static void Log(Caller c, Request r, string outcome, Stopwatch watch) =>
        App.Log.Info($"[Agent] token={c?.Prefix ?? "-"} {r?.Action ?? "-"} {Short(r?.Target)} {(string.IsNullOrEmpty(r?.RequestId) ? "-" : r.RequestId)} {(string.IsNullOrEmpty(r?.Actor) ? "-" : r.Actor)} {outcome} {watch.ElapsedMilliseconds}ms");

    private static string Short(string s) => string.IsNullOrEmpty(s) ? "-" : s.Length > 80 ? s.Substring(0, 80) : s;

    private static object Dispatch(AppDatabase db, IBusinessContext ctx, Caller c, Request r)
    {
        switch (r.Action)
        {
            case "list":
                if (r.Target == "" || Same(r.Target, "projects")) return ListProjects(db, c, r.Payload);
                if (Same(r.Target, "applications")) return ListApplications(db, c, r.Payload);
                throw Bad("Target of list: projects or applications.", "Target");
            case "get": return GetProject(db, ctx, c, r);
            case "create": return Create(db, c, r);
            case "update": return Update(db, c, r);
            case "state": return State(db, c, r);
            case "note": return Note(db, c, r);
            case "time": return Time(db, c, r);
            case "inbox.raise": return InboxRaise(db, c, r);
            case "inbox.close": return InboxClose(db, ctx, c, r);
            case "inbox.mine": return InboxMine(db, ctx, c, r);
            case "work.mine": return WorkMine(db, ctx, c, r);
            default:
                throw Bad($"Unknown action '{r.Action}'. Known: list, get, create, update, state, note, time, inbox.raise, inbox.close, inbox.mine.", "Action");
        }
    }

    public static Case ProjectOf(AppDatabase db, Tenant tenant, string key, string field = "Target")
    {
        var k = (key ?? "").Trim();
        if (k == "") throw Bad($"{field}: the project's id or number.", field);
        var q = Scope.TenantProjects(db, tenant, db.CaseSet);
        var p = Guid.TryParse(k, out var id) ? q.FirstOrDefault(x => x.Id == id) : q.Where(x => x.Number == k).ToList().FirstOrDefault();
        return p ?? throw Err("NOT_FOUND", $"No project '{k}'.", field);
    }

    public static Product ApplicationOf(AppDatabase db, Tenant tenant, string key, string field = "Target")
    {
        var k = (key ?? "").Trim();
        if (k == "") throw Bad($"{field}: the application's id or exact name.", field);
        var q = Scope.TenantApplications(db, tenant, db.ProductSet);
        if (Guid.TryParse(k, out var id)) return q.FirstOrDefault(x => x.Id == id) ?? throw Err("NOT_FOUND", $"No application '{k}'.", field);
        var lower = k.ToLowerInvariant();
        var found = q.Where(x => x.Name.ToLower() == lower).ToList();
        if (found.Count > 1) throw Bad($"{found.Count} applications are named '{k}': use the id.", field);
        return found.FirstOrDefault() ?? throw Err("NOT_FOUND", $"No application '{k}'.", field);
    }

    public static Employee PersonOf(AppDatabase db, Tenant tenant, string email, string field)
    {
        var k = (email ?? "").Trim();
        if (k == "") throw Bad($"{field}: an e-mail.", field);
        if (Same(k, AgentEmail) || Same(k, AgentName)) return Agent(db);
        var e = CloseveoCases.EmployeeByEmail(db, tenant, k);
        if (e != null)
        {
            if (!TenantContext.IsMember(db, e.Account, tenant))
                throw Err("NOT_FOUND", $"No person '{k}' in the tenant.", field);
            return e;
        }
        var lower = k.ToLowerInvariant();

        var accountless = db.EmployeeSet.Where(x => x.Account == null && x.PrivateEmail.ToLower() == lower).ToList()
            .FirstOrDefault(x => Scope.OwnsPerson(tenant, x, null));
        return accountless ?? throw Err("NOT_FOUND", $"No person '{k}' in the tenant.", field);
    }

    public static bool IsAgent(Employee e) => e != null && e.Account == null && e.PrivateEmail == AgentEmail;

    public static Employee Agent(AppDatabase db)
    {

        var agent = db.EmployeeSet.Where(x => x.Account == null && x.PrivateEmail == AgentEmail).ToList().FirstOrDefault();
        if (agent != null) return agent;
        agent = db.EmployeeSet.Add(new Employee
        {
            Name = AgentName,
            ShortName = "AI",
            EmployeeType = EmployeeType.CONTRACTOR,
            Status = EmployeeStatus.ACTIVE,
            WeeklyHours = 0m,
            Notifications = false,
            InvoicingApp = "NONE",
            PrivateEmail = AgentEmail,
        });
        App.Log.Info("[Agent] the person AI Agent was created.");
        return agent;
    }

    private static T CodeOf<T>(string code, string field) where T : class, ICodebookEntry<T>
    {
        var all = T.AllEntries.ToList();
        return CodeOf(all, code, field, string.Join(", ", all.Select(x => x.Code)));
    }

    private static T CodeOf<T>(IEnumerable<T> entries, string code, string field, string known) where T : class, ICodebookEntry
    {
        if (code == null) return null;
        var c = code.Trim();
        return entries.FirstOrDefault(x => string.Equals(x.Code, c, StringComparison.OrdinalIgnoreCase)) ?? throw Bad($"{field}: one of {known}.", field);
    }

    private static Priority PriorityOf(string code, string field = "priority") => CodeOf<Priority>(code, field);
    private static RequestKind KindOf(string code, string field = "kind") => CodeOf(new[] { RequestKind.BUG, RequestKind.CHANGE, RequestKind.QUESTION }, code, field, "BUG, CHANGE, QUESTION");
    private static CaseType TypeOf(string code, string field = "type") => CodeOf(new[] { CaseType.FEATURE, CaseType.ISSUE }, code, field, "FEATURE, ISSUE");
    private static BacklogBand BandOf(string code, string field = "backlogBand") => code == null ? null : Backlog.BandOf(code) ?? throw Bad($"{field}: NOW, SOON or LATER.", field);
    private static CaseStatus StatusOf(string code, string field) => CodeOf<CaseStatus>(code, field);

    private static string EmailOf(Employee e) => e == null ? null : !string.IsNullOrWhiteSpace(e.Account?.Email) ? e.Account.Email : e.Account == null ? e.PrivateEmail : null;

    public static object ProjectShort(Case p) => new
    {
        id = p.Id,
        number = p.Number,
        name = p.Name,
        status = p.Status?.Code,
        type = p.Type?.Code,
        kind = p.Kind?.Code,
        priority = p.Priority?.Code,
        billing = Billing.LegacyCode(p),
        @internal = WorkItemInbox.IsInternal(p),
        application = p.Product == null ? null : new { id = p.Product.Id, name = p.Product.Name },
        company = p.Company?.Name,
        owner = p.Owner == null ? null : new { name = p.Owner.Name, email = EmailOf(p.Owner) },
        estimatedHours = p.EstimatedHours,
        actualHours = p.ActualHours,
        estimatedFinish = p.EstimatedFinish,
        backlogBand = (p.BacklogBand ?? BacklogBand.LATER).Code,
        backlogRank = p.BacklogRank,
        link = App.Urls.Pages.Case_detail.Generate(p.Id),
        createdAt = p.CreatedDate,
        modifiedAt = p.ModifiedDate,
    };

    public static object Agenda(WorkItem x) => new
    {
        source = "makej",
        id = x.Id,
        kind = x.Kind?.Code,
        title = x.Title,
        due = x.DueDate,
        amount = (decimal?)null,
        link = App.Urls.Pages.Work_item_detail.Generate(x.Id),
        owner = x.Assignee?.Name,
        state = x.State?.Code,
        project = x.Case == null ? null : new { id = x.Case.Id, number = x.Case.Number, name = x.Case.Name },
        createdAt = x.CreatedDate,
    };

    private static readonly Regex TokenLink = new Regex(@"https?://\S*?[?&](token|Token|t)=\S*", RegexOptions.Compiled);
    private static string NoTokens(string text) => TokenLink.Replace(text ?? "", "[link removed]");

    private static object ProjectDetail(AppDatabase db, IBusinessContext ctx, Case p)
    {
        var pid = p.Id;

        var messages = Requests.MessagesOf(db.CaseMessageSet, p).OrderByDescending(m => m.CreatedAt).Take(20).ToList()
            .Select(m => new { type = m.Type?.Code, by = m.SentBy, at = m.CreatedAt, text = NoTokens(WorkItemInbox.Plain(m.Body, 2000)) }).ToList();
        var activities = db.ActivitySet.Where(a => a.Case.Id == pid).OrderByDescending(a => a.DateStart).Take(10).ToList()
            .Select(a => new { id = a.Id, date = a.DateStart, hours = a.Hours, person = a.Employee?.Name, name = a.Name, status = a.ActivityStatus?.Code }).ToList();
        var open = WorkItemState.OPEN;
        var items = db.WorkItemSet.Where(x => x.Case.Id == pid && x.State == open).ToList().Select(Agenda).ToList();
        return new
        {
            project = ProjectShort(p),
            summary = p.Summary,
            businessSummary = p.BusinessSummary,
            acceptanceCriteria = p.AcceptanceCriteria,
            testingContact = p.TestingContact == null ? null : new { name = p.TestingContact.Name, email = p.TestingContact.Email },
            time = new { estimatedHours = p.EstimatedHours, actualHours = p.ActualHours, activities },
            messages,
            inbox = items,
            transitions = Transitions(p),
        };
    }

    private static readonly (string From, string To)[] InternalMoves =
    {
        ("NEW", "OPEN"), ("OPEN", "TESTING"), ("OPEN", "RESOLVED"), ("TESTING", "RESOLVED"), ("RESOLVED", "OPEN"),
        ("NEW", "CANCELED"), ("OPEN", "CANCELED"), ("TESTING", "CANCELED"),
    };

    private static bool AgentMay(Case p, CaseStatus to) =>
        WorkItemInbox.IsInternal(p) && InternalMoves.Any(m => m.From == p.Status?.Code && m.To == to?.Code);

    public const string PersonMustDoIt = "A person must change the state of a customer project: sending for approval, starting, testing, resolving and cancelling mail the customer or complete the FlowERP order.";

    private static List<CaseStatus> Reachable(Case p) =>
        CaseStatus.AllEntries.Where(s => s != SystemState.Mark(p).Status && p.CanChangeState(s)).ToList();

    private static List<object> Transitions(Case p)
    {
        var customer = !WorkItemInbox.IsInternal(p);
        return Reachable(p).Select(to =>
            {
                var mine = AgentMay(p, to);
                var failed = new List<string>();
                if (customer) failed.Add("a person must do it (customer project)");
                else if (!mine) failed.Add("not open to the agent");
                return (object)new { to = to.Code, allowed = mine, failed };
            }).ToList();
    }

    private static object ListProjects(AppDatabase db, Caller c, Obj p)
    {
        p.Only("application", "status", "owner", "band", "q", "updatedSince", "limit", "offset");
        var q = Scope.TenantProjects(db, c.Tenant, db.CaseSet);
        if (p.Has("application")) { var aid = ApplicationOf(db, c.Tenant, p.Str("application"), "application").Id; q = q.Where(x => x.Product.Id == aid); }
        var codes = p.List("status") ?? new List<string> { "NEW", "SENT", "OPEN", "TESTING" };
        var statuses = codes.Select(s => StatusOf(s, "status")).ToArray();
        if (statuses.Length > 0) q = q.Where(x => statuses.Contains(x.Status));
        if (p.Has("owner")) { var oid = PersonOf(db, c.Tenant, p.Str("owner"), "owner").Id; q = q.Where(x => x.Owner.Id == oid); }
        if (p.Has("band")) { var band = BandOf(p.Str("band"), "band"); q = q.Where(x => x.BacklogBand == band); }
        if (p.Has("q")) { var text = p.Str("q", 200).Trim(); q = q.Where(x => x.Name.Contains(text) || x.Number.Contains(text)); }
        if (p.Has("updatedSince")) { var since = p.Date("updatedSince").Value; q = q.Where(x => x.ModifiedDate >= since); }
        var limit = (int)Math.Min(Math.Max(p.Long("limit") ?? 50, 1), 200);
        var offset = (int)Math.Max(p.Long("offset") ?? 0, 0);
        var rows = q.ToList()
            .OrderBy(x => x.Product?.Name ?? "").ThenBy(x => Backlog.BandOrder(x.BacklogBand ?? BacklogBand.LATER))
            .ThenBy(x => x.BacklogRank > 0 ? x.BacklogRank : long.MaxValue).ThenBy(x => x.CreatedDate).ToList();
        return new { items = rows.Skip(offset).Take(limit).Select(ProjectShort).ToList(), total = rows.Count, limit, offset };
    }

    private static object ListApplications(AppDatabase db, Caller c, Obj p)
    {
        p.Only("status");
        var q = Scope.TenantApplications(db, c.Tenant, db.ProductSet);
        if (p.Has("status")) { var st = CodeOf<AppStatus>(p.Str("status"), "status"); q = q.Where(x => x.AppStatus == st); }
        return q.ToList().OrderBy(a => a.Name).Select(a => new
        {
            id = a.Id,
            name = a.Name,
            company = a.Company?.Name,
            owner = a.Owner == null ? null : new { name = a.Owner.Name, email = EmailOf(a.Owner) },
            status = a.AppStatus?.Code,
            @internal = Billing.IsOwnApplication(a),
        }).ToList();
    }

    private static object GetProject(AppDatabase db, IBusinessContext ctx, Caller c, Request r)
    {
        r.Payload.Only();
        return ProjectDetail(db, ctx, ProjectOf(db, c.Tenant, r.Target));
    }

    private static string Html(string text, string field)
    {
        if (text == null) return null;
        var t = text.Trim();
        if (t == "") return "";
        if (t.Contains('<') && t.Contains('>')) return CustomerComms.SafeHtml(t);
        return string.Concat(t.Replace("\r", "").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => "<p>" + WebUtility.HtmlEncode(x.Trim()).Replace("\n", "<br>") + "</p>"));
    }

    private static string By(Request r) => AgentName + (r.Actor == "" ? "" : " for " + r.Actor);

    private static string SourceHtml(Request r)
    {
        if (r.Source == "") return "";
        var safe = WebUtility.HtmlEncode(r.Source);
        return Regex.IsMatch(r.Source, "^https?://", RegexOptions.IgnoreCase) ? $"<p>Source: <a href=\"{safe}\">{safe}</a></p>" : $"<p>Source: {safe}</p>";
    }

    private static object Create(AppDatabase db, Caller c, Request r)
    {
        var p = r.Payload;
        p.Only("name", "summary", "businessSummary", "acceptanceCriteria", "originalRequest", "type", "kind", "priority", "estimatedHours", "estimatedFinish", "owner", "backlogBand", "backlogRank");
        var name = (p.Str("name", 200) ?? "").Trim();
        if (name == "") throw Bad("name is required.", "name");
        var summary = Html(p.Str("summary", MaxNote), "summary");
        if (string.IsNullOrWhiteSpace(WorkItemInbox.Plain(summary, 10))) throw Bad("summary is required (the AI would otherwise write it).", "summary");
        var application = ApplicationOf(db, c.Tenant, r.Target);
        if (application.AppStatus == AppStatus.CLOSED) throw Err("CONFLICT", $"The application '{application.Name}' is closed.", "Target");
        var company = application.Company ?? throw Err("CONFLICT", $"The application '{application.Name}' has no company.", "Target");
        var type = TypeOf(p.Str("type")) ?? CaseType.FEATURE;
        var kind = KindOf(p.Str("kind")) ?? (type == CaseType.ISSUE ? RequestKind.BUG : RequestKind.CHANGE);
        var priority = PriorityOf(p.Str("priority")) ?? Priority.MID;
        var hours = p.Dec("estimatedHours") ?? 0m;
        if (hours < 0m || hours > 10000m) throw Bad("estimatedHours: 0 to 10000.", "estimatedHours");
        var finish = p.Date("estimatedFinish");
        var owner = p.Has("owner") ? PersonOf(db, c.Tenant, p.Str("owner"), "owner")
            : application.Owner ?? FlowErpResolver.DefaultOwner(db, c.Tenant) ?? throw Err("CONFLICT", "No owner: name one (owner) or give the application an owner.", "owner");
        var band = BandOf(p.Str("backlogBand"));
        var rank = p.Long("backlogRank");

        var key = KeyPrefix + (r.RequestId != "" ? r.RequestId : Guid.NewGuid().ToString("N"));
        if (r.RequestId != "")
        {
            var existing = Scope.TenantProjects(db, c.Tenant, db.CaseSet).FirstOrDefault(x => x.ExternalRef == key);
            if (existing != null) return new { created = false, project = ProjectShort(existing) };
        }

        var tenant = c.Tenant ?? application.Tenant;
        var project = db.CaseSet.Add(new Case
        {
            Tenant = tenant,
            Number = NumberSeriesService.Next(db, tenant, NumberSeriesService.Project) ?? "",
            Name = name,
            Product = application,
            Company = company,
            Owner = owner,
            Type = type,
            Kind = kind,
            Priority = priority,
            BillingType = Billing.Resolve(application, kind),
            EstimatedHours = hours,
            EstimatedStart = DateTime.Today,
            EstimatedFinish = finish,
            Summary = summary,
            BusinessSummary = Html(p.Str("businessSummary", MaxNote), "businessSummary") ?? "",
            AcceptanceCriteria = Html(p.Str("acceptanceCriteria", MaxNote), "acceptanceCriteria") ?? "",
            OriginalRequest = Html(p.Str("originalRequest", MaxNote), "originalRequest") ?? summary,
            ExternalRef = key,
            RequestSource = Source,
            BacklogBand = band ?? BacklogBand.LATER,
        });

        ProjectSettings.FromLegacy(db, project);
        Billing.Sync(db, project);
        CustomerComms.AddInternalNote(db, project, Agent(db), By(r), $"<p>Created by {WebUtility.HtmlEncode(By(r))} through the agent API.</p>" + SourceHtml(r));
        db.SaveChanges();
        Backlog.Place(db, project, band ?? BacklogBand.LATER, rank);
        App.Log.Info($"[Agent] project {project.Number} '{project.Name}' created in '{application.Name}' ({project.ProjectBilling?.Code}).");
        return new { created = true, project = ProjectShort(project) };
    }

    private static readonly string[] NeverByUpdate = { "status", "state", "projectStatus", "billing", "projectBillingType", "company", "application", "tenant", "number", "approvalContact", "actualHours", "externalRef", "requestSource" };

    private static object Update(AppDatabase db, Caller c, Request r)
    {
        var p = r.Payload;
        foreach (var k in p.Keys)
            if (NeverByUpdate.Contains(k, StringComparer.OrdinalIgnoreCase)) throw Bad($"{k} is not changed through the agent API" + (Same(k, "status") || Same(k, "state") ? " (use the action state)." : "."), k);
        p.Only("name", "summary", "businessSummary", "acceptanceCriteria", "priority", "kind", "estimatedFinish", "owner", "testingContact", "estimatedHours", "backlogBand", "backlogRank");
        var project = ProjectOf(db, c.Tenant, r.Target);

        var name = p.Has("name") ? p.Str("name", 200).Trim() : null;
        if (name == "") throw Bad("name cannot be empty.", "name");
        var summary = p.Has("summary") ? Html(p.Str("summary", MaxNote), "summary") : null;
        if (summary != null && string.IsNullOrWhiteSpace(WorkItemInbox.Plain(summary, 10))) throw Bad("summary cannot be empty.", "summary");
        var business = p.Present("businessSummary") ? Html(p.Str("businessSummary", MaxNote), "businessSummary") ?? "" : null;
        var criteria = p.Present("acceptanceCriteria") ? Html(p.Str("acceptanceCriteria", MaxNote), "acceptanceCriteria") ?? "" : null;
        var priority = PriorityOf(p.Str("priority"));
        var kind = KindOf(p.Str("kind"));
        var finishGiven = p.Present("estimatedFinish");
        var finish = p.Date("estimatedFinish");
        var owner = p.Has("owner") ? PersonOf(db, c.Tenant, p.Str("owner"), "owner") : null;
        var testingGiven = p.Present("testingContact");
        Contact testing = null;
        if (testingGiven && p.Has("testingContact") && p.Str("testingContact").Trim() != "")
        {
            var lower = p.Str("testingContact").Trim().ToLowerInvariant();
            var company = project.Company;
            testing = db.ContactSet.Where(x => x.Company == company && x.Email.ToLower() == lower).ToList().FirstOrDefault()
                ?? throw Err("NOT_FOUND", $"No contact '{lower}' of {company?.Name}.", "testingContact");
        }
        var hours = p.Dec("estimatedHours");
        if (hours.HasValue)
        {
            if (hours.Value < 0m || hours.Value > 10000m) throw Bad("estimatedHours: 0 to 10000.", "estimatedHours");
            if (project.Status != CaseStatus.NEW && !WorkItemInbox.IsInternal(project))
                throw Err("CONFLICT", "The estimate of a customer project changes only while it is New (after that the customer approved it).", "estimatedHours");
        }
        var band = BandOf(p.Str("backlogBand"));
        var rank = p.Long("backlogRank");

        var changed = new List<string>();
        void Set<T>(string field, T now, T value, Action<T> set) { if (!Equals(now, value)) { set(value); changed.Add(field); } }
        if (name != null) Set("name", project.Name, name, v => project.Name = v);
        if (summary != null) Set("summary", project.Summary, summary, v => project.Summary = v);
        if (business != null) Set("businessSummary", project.BusinessSummary, business, v => project.BusinessSummary = v);
        if (criteria != null) Set("acceptanceCriteria", project.AcceptanceCriteria, criteria, v => project.AcceptanceCriteria = v);
        if (priority != null) Set("priority", project.Priority, priority, v => project.Priority = v);
        if (kind != null) Set("kind", project.Kind, kind, v => project.Kind = v);
        if (finishGiven) Set("estimatedFinish", project.EstimatedFinish, finish, v => project.EstimatedFinish = v);
        if (owner != null) Set("owner", project.Owner, owner, v => project.Owner = v);
        if (testingGiven) Set("testingContact", project.TestingContact, testing, v => project.TestingContact = v);
        if (hours.HasValue) Set("estimatedHours", project.EstimatedHours, hours.Value, v => project.EstimatedHours = v);
        var moveBand = band != null && band != (project.BacklogBand ?? BacklogBand.LATER);
        if (moveBand || rank.HasValue) changed.Add(moveBand && rank.HasValue ? "backlogBand, backlogRank" : moveBand ? "backlogBand" : "backlogRank");

        if (changed.Count > 0)
            CustomerComms.AddInternalNote(db, project, Agent(db), By(r), $"<p>{WebUtility.HtmlEncode(AgentName)}: changed {string.Join(", ", changed)}.</p>" + SourceHtml(r));
        if (moveBand || rank.HasValue) Backlog.Place(db, project, band ?? project.BacklogBand ?? BacklogBand.LATER, rank);
        return new { changed, project = ProjectShort(project) };
    }

    private static object State(AppDatabase db, Caller c, Request r)
    {
        var p = r.Payload;
        p.Only("to", "reason");
        var project = ProjectOf(db, c.Tenant, r.Target);
        var to = StatusOf(p.Str("to") ?? throw Bad("to is required: the state code (e.g. OPEN).", "to"), "to");
        var reason = (p.Str("reason", 2000) ?? "").Trim();

        SystemState.Mark(project);
        var from = project.Status;
        if (from == to) return new { from = from?.Code, to = to.Code, changed = false, project = ProjectShort(project) };
        var allowedTargets = Reachable(project).Where(s => AgentMay(project, s)).Select(s => s.Code).ToList();
        if (!WorkItemInbox.IsInternal(project))
            throw Err("TRANSITION_REFUSED", PersonMustDoIt + $" Ask the owner ({project.Owner?.Name}).", "to", new { allowed = new string[0], failed = new[] { "customer project" } });
        if (!AgentMay(project, to))
            throw Err("TRANSITION_REFUSED", $"{from?.Code} -> {to.Code} is not open to the agent.", "to", new { allowed = allowedTargets, failed = new[] { "not open to the agent" } });
        if (!project.CanChangeState(to))
            throw Err("TRANSITION_REFUSED", $"{from?.Code} -> {to.Code} is refused by the project's conditions (see the project in Makej).", "to", new { allowed = allowedTargets, failed = new[] { "the project's conditions" } });
        if (to == CaseStatus.CANCELED && reason != "") project.ReasonCanceled = reason;
        try
        {
            project.Status = to;
        }
        catch (InvalidOperationException ex)
        {
            throw Err("TRANSITION_REFUSED", $"{from?.Code} -> {to.Code}: {(ex.InnerException ?? ex).Message}", "to", new { allowed = allowedTargets, failed = new[] { (ex.InnerException ?? ex).Message } });
        }
        CustomerComms.AddInternalNote(db, project, Agent(db), By(r),
            $"<p>{WebUtility.HtmlEncode(AgentName)}: state {from?.Code} -&gt; {to.Code}{(reason == "" ? "" : ": " + WebUtility.HtmlEncode(reason))}</p>" + SourceHtml(r));
        App.Log.Info($"[Agent] project {project.Number} {from?.Code} -> {to.Code}.");
        return new { from = from?.Code, to = to.Code, changed = true, project = ProjectShort(project) };
    }

    private static object Note(AppDatabase db, Caller c, Request r)
    {
        var p = r.Payload;
        p.Only("text");
        var project = ProjectOf(db, c.Tenant, r.Target);
        var text = p.Str("text", MaxNote);
        if (string.IsNullOrWhiteSpace(text)) throw Bad("text is required.", "text");
        var ext = r.RequestId == "" ? "" : KeyPrefix + r.RequestId;
        if (ext != "")
        {
            var pid = project.Id;
            var again = db.CaseMessageSet.Where(m => m.Case.Id == pid && m.ExternalId == ext).ToList().FirstOrDefault();
            if (again != null) return new { created = false, messageId = again.Id };
        }
        var message = CustomerComms.AddInternalNote(db, project, Agent(db), By(r), Html(text, "text") + SourceHtml(r), ext);
        return new { created = true, messageId = message.Id };
    }

    private static object Time(AppDatabase db, Caller c, Request r)
    {
        var p = r.Payload;
        p.Only("hours", "note", "date");
        var project = ProjectOf(db, c.Tenant, r.Target);
        var hours = p.Dec("hours") ?? throw Bad("hours is required.", "hours");
        if (hours <= 0m || hours > 24m) throw Bad("hours: more than 0, at most 24.", "hours");
        var note = (p.Str("note", 500) ?? "").Trim();
        var date = p.Date("date")?.Date;
        if (date.HasValue && (date.Value > DateTime.Today || date.Value < DateTime.Today.AddDays(-30))) throw Bad("date: today or up to 30 days back.", "date");
        if (!WorkItemInbox.IsLive(project)) throw Err("CONFLICT", $"The project is {project.Status?.Code}: time goes only on a New, Sent, Open or Testing project.");

        var day = date ?? DateTime.Today;
        if (MonthClose.LockedAt(db, project.Tenant ?? c.Tenant, day.AddHours(-(double)hours), day.Add(DateTime.Now.TimeOfDay)))
            throw Err("CONFLICT", $"The month of {day:yyyy-MM-dd} is locked (month close): time goes only to an open month.", "date");
        var agent = Agent(db);
        Activity activity;
        try
        {
            activity = WorkItemInbox.LogTimeAs(db, agent, project, hours, note == "" ? "AI Agent: work on " + project.Name : note);
        }
        catch (BusinessException ex)
        {
            throw Err("LIMIT", ex.Message, "hours");
        }
        if (activity.Tenant == null) activity.Tenant = project.Tenant;
        if (date.HasValue && date.Value != DateTime.Today)
        {
            var stop = date.Value.Add(DateTime.Now.TimeOfDay);
            activity.DateStop = stop;
            activity.DateStart = stop.AddHours(-(double)hours);
            activity.Week = Utils.GetWeekNumber(stop);
        }
        return new { activityId = activity.Id, hours, person = agent.Name, date = activity.DateStart.Date, projectActualHours = project.ActualHours };
    }

    private static WorkItemKind TaskKind => WorkItemKind.TASK;

    private static object InboxRaise(AppDatabase db, Caller c, Request r)
    {
        var p = r.Payload;
        p.Only("title", "body", "assignee", "project", "application", "dueAt", "key");
        var title = (p.Str("title", 200) ?? "").Trim();
        if (title == "") throw Bad("title is required.", "title");
        var body = (p.Str("body", 4000) ?? "").Trim();
        var assignee = p.Has("assignee") ? PersonOf(db, c.Tenant, p.Str("assignee"), "assignee") : Agent(db);
        var project = p.Has("project") ? ProjectOf(db, c.Tenant, p.Str("project"), "project") : null;
        var application = p.Has("application") ? ApplicationOf(db, c.Tenant, p.Str("application"), "application") : project?.Product;
        var due = p.Date("dueAt");
        var k = (p.Str("key", 100) ?? "").Trim();
        if (k != "" && !RequestIdShape.IsMatch(k)) throw Bad("key: at most 64 characters A-Z a-z 0-9 : . _ -", "key");
        var key = KeyPrefix + (k != "" ? k : r.RequestId != "" ? r.RequestId : Guid.NewGuid().ToString("N"));
        var from = $"From {By(r)}." + (r.Source == "" ? "" : " Source: " + r.Source);
        var item = WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = key,
            Kind = TaskKind,
            Title = title,
            Body = (body == "" ? "" : body + "\n\n") + from,
            Project = project,
            Application = application,
            Company = application?.Company,
            Assignee = assignee,
            Due = due,
            Source = WorkItemInbox.SourceAi,
            Tenant = c.Tenant,
        }, out var created);
        if (item == null) throw Err("CONFLICT", $"A person closed the item '{key}': it is not raised again.", "key");
        return new { created, key, item = Agenda(item) };
    }

    private static object InboxClose(AppDatabase db, IBusinessContext ctx, Caller c, Request r)
    {
        var p = r.Payload;
        p.Only("done", "reason");
        if (!Guid.TryParse(r.Target, out var id)) throw Bad("Target: the item's id.", "Target");
        var item = WorkItemInbox.InTenant(db, ctx, db.WorkItemSet).FirstOrDefault(x => x.Id == id) ?? throw Err("NOT_FOUND", $"No inbox item '{r.Target}'.", "Target");
        if (item.Kind == WorkItemKind.SLA_AT_RISK || item.Kind == WorkItemKind.UNASSIGNED_REQUEST)
            throw Err("FORBIDDEN", $"A person closes {item.Kind.Code} items.", "Target");
        var done = p.Bool("done") ?? true;
        var reason = (p.Str("reason", 1000) ?? "").Trim();
        if (!done && reason == "") throw Bad("reason is required to dismiss an item.", "reason");
        if (item.State != WorkItemState.OPEN)
        {
            if (item.ClosedBy == AgentName) return new { alreadyClosed = true, item = Agenda(item) };
            throw Err("CONFLICT", $"The item is {item.State?.Code} already (closed by {item.ClosedBy}).");
        }
        WorkItemInbox.Close(db, ctx, item, done, AgentName + ": " + (reason == "" ? "done" : reason) + (r.Actor == "" ? "" : " (for " + r.Actor + ")"));
        item.ClosedBy = AgentName;
        return new { alreadyClosed = false, item = Agenda(item) };
    }

    private static object InboxMine(AppDatabase db, IBusinessContext ctx, Caller c, Request r)
    {
        var p = r.Payload;
        p.Only("includeProjects");
        var person = r.Target == "" ? Agent(db) : PersonOf(db, c.Tenant, r.Target, "Target");
        var pid = person.Id;
        var open = WorkItemState.OPEN;
        var work = WorkItemKind.WORK;
        var items = WorkItemInbox.InTenant(db, ctx, db.WorkItemSet).Where(x => x.State == open && x.Kind != work && x.Assignee.Id == pid).ToList()
            .OrderBy(x => x.DueDate ?? DateTime.MaxValue).ThenBy(x => x.CreatedDate).Select(Agenda).ToList();
        var projects = new List<object>();
        if (p.Bool("includeProjects") ?? true)
            projects = Scope.TenantProjects(db, c.Tenant, db.CaseSet).Where(x => x.Owner.Id == pid).ToList().Where(WorkItemInbox.IsLive)
                .OrderBy(x => x.Product?.Name ?? "").ThenBy(x => Backlog.BandOrder(x.BacklogBand ?? BacklogBand.LATER)).ThenBy(x => x.BacklogRank > 0 ? x.BacklogRank : long.MaxValue)
                .Select(ProjectShort).ToList();
        return new { person = new { name = person.Name, email = EmailOf(person) }, items, projects };
    }

    private static object WorkMine(AppDatabase db, IBusinessContext ctx, Caller c, Request r)
    {
        r.Payload.Only();
        var person = r.Target == "" ? Agent(db) : PersonOf(db, c.Tenant, r.Target, "Target");
        var pid = person.Id;
        var items = WorkItems.OpenWork(WorkItemInbox.InTenant(db, ctx, db.WorkItemSet))
            .Where(x => x.Assignee.Id == pid || x.CoOwnerPeople.Any(e => e.Id == pid)).ToList()
            .OrderBy(x => x.DueDate ?? DateTime.MaxValue).ThenBy(x => x.Code)
            .Select(x => new { code = x.Code, name = x.Name, state = x.State?.Code, start = x.StartDate, due = x.DueDate, originalDue = x.OriginalDueDate,
                hours = x.EstimatedHours, priority = x.Priority?.Code, milestone = x.Milestone?.Code, waiting = x.WaitingKind?.Code, statusNote = x.StatusNote,
                link = App.Urls.Pages.Work_item_detail.Generate(x.Id),
                project = x.Case == null ? null : new { id = x.Case.Id, number = x.Case.Number, name = x.Case.Name } }).ToList();
        return new { person = new { name = person.Name, email = EmailOf(person) }, items };
    }

    private static bool Same(string a, string b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
}
