namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

public static class Conversations
{
    public const string Us = "us";
    public const string Customer = "customer";

    public static decimal DefaultOurHours => Sla.BusinessDayEnd - Sla.BusinessDayStart;

    public static decimal CustomerHours => CustomerComms.WaitingReminderDays * (Sla.BusinessDayEnd - Sla.BusinessDayStart);

    static bool Cs => false;
    static string L(string en, string cs) => en;

    public static (string Side, DateTime? Since) Classify(IEnumerable<(string Code, DateTime At)> messages)
    {
        var list = (messages ?? Enumerable.Empty<(string Code, DateTime At)>())
            .Where(m => m.Code == "CUSTOMER" || m.Code == "SUPPORT").OrderBy(m => m.At).ToList();
        if (list.Count == 0) return ("", null);
        var last = list[list.Count - 1].Code;
        var since = list[list.Count - 1].At;
        for (var i = list.Count - 2; i >= 0 && list[i].Code == last; i--) since = list[i].At;
        return (last == "CUSTOMER" ? Us : Customer, since);
    }

    public static bool IsOld(DateTime since, DateTime now, decimal hours, bool business) =>
        hours > 0m && Sla.AddHours(since, hours, business) <= now;

    public static string AgeText(TimeSpan age, bool cs)
    {
        var h = age.TotalHours;
        if (h < 1) return "less than 1 h";
        if (h < 48) return $"{Math.Floor(h):0} h";
        var d = (int)Math.Floor(h / 24);
        return $"{d} days";
    }

    public static bool CanOpen(AppDatabase db, IBusinessContext ctx) =>
        ctx?.User != null && (Access.IsManager(db, ctx) || WorkItemInbox.IsDesk(db, ctx)) && HelpdeskModule.IsOnCurrent(db, ctx);

    public sealed class Row
    {
        public Guid Id;
        public string Side = "";
        public DateTime Since;
        public bool Old;
        public string LastFrom = "";
        public DateTime LastAt;
        public string LastText = "";
    }

    public sealed class Snapshot
    {
        public DateTime At;
        public Dictionary<Guid, Row> Rows = new Dictionary<Guid, Row>();
        public IEnumerable<Row> Of(string side) => Rows.Values.Where(r => r.Side == side);
    }

    static readonly ConcurrentDictionary<string, Snapshot> Cache = new ConcurrentDictionary<string, Snapshot>();
    public static readonly TimeSpan KeepFor = TimeSpan.FromSeconds(5);

    public static Snapshot Get(AppDatabase db, IBusinessContext ctx)
    {
        var tenant = TenantContext.Current(db, ctx);
        var key = $"{ctx?.User?.Id}|{tenant?.Id}|{("en")}";
        var now = DateTime.Now;
        if (Cache.TryGetValue(key, out var hit) && now - hit.At < KeepFor) return hit;
        if (Cache.Count > 500)
            foreach (var k in Cache.Where(kv => now - kv.Value.At > KeepFor).Select(kv => kv.Key).ToList()) Cache.TryRemove(k, out _);
        var s = CanOpen(db, ctx) ? Compute(db, ctx, now) : new Snapshot { At = now };
        Cache[key] = s;
        return s;
    }

    static Snapshot Compute(AppDatabase db, IBusinessContext ctx, DateTime now)
    {
        var s = new Snapshot { At = now };
        var resolved = CaseStatus.RESOLVED; var canceled = CaseStatus.CANCELED; var rejected = CaseStatus.REJECTED;
        var cases = Scope.Projects(db, ctx, db.CaseSet).Where(c => c.Status != resolved && c.Status != canceled && c.Status != rejected).ToList();
        var lastIds = new Dictionary<Guid, Guid>();
        s.Rows = RowsOf(db, cases, now, lastIds);
        if (s.Rows.Count == 0) return s;
        var ids = lastIds.Values.ToList();
        var lasts = db.CaseMessageSet.Where(m => ids.Contains(m.Id)).ToList().ToDictionary(m => m.Id);

        foreach (var (caseId, messageId) in lastIds.Select(kv => (kv.Key, kv.Value)))
        {
            if (!lasts.TryGetValue(messageId, out var m) || !s.Rows.TryGetValue(caseId, out var r)) continue;
            var who = m.SentByEmployee?.Name ?? m.SentByCustomerContact?.Name ?? m.SentBy ?? "";
            r.LastFrom = (m.Type == MessageType.CUSTOMER ? "Customer" : "We") + (string.IsNullOrWhiteSpace(who) ? "" : ": " + who.Trim());
            r.LastText = WorkItemInbox.Plain(m.Body, 120);
        }
        return s;
    }

    public static Dictionary<Guid, Row> RowsOf(AppDatabase db, List<Case> openCases, DateTime now, Dictionary<Guid, Guid> lastIds = null)
    {
        var rows = new Dictionary<Guid, Row>();

        var cases = (openCases ?? new List<Case>()).Where(c => !WorkItemInbox.IsInternal(c) || CustomerComms.IsProductRequest(c)).ToList();
        if (cases.Count == 0) return rows;
        var ids = cases.Select(c => c.Id).ToList();
        var customer = MessageType.CUSTOMER; var support = MessageType.SUPPORT; var fresh = RequestState.NEW;

        var messages = db.CaseMessageSet.Where(m => (m.Type == customer || m.Type == support)
                && (ids.Contains(m.Case.Id) || (m.Request != null && m.Request.State != fresh && ids.Contains(m.Request.Case.Id))))
            .Select(m => new { m.Id, Own = (Guid?)m.Case.Id, OfRequest = (Guid?)m.Request.Case.Id, IsCustomer = m.Type == customer, m.CreatedAt }).ToList()
            .Select(m => new { m.Id, CaseId = m.Own.HasValue && ids.Contains(m.Own.Value) ? m.Own.Value : m.OfRequest.Value, m.IsCustomer, m.CreatedAt }).ToList();
        foreach (var g in messages.GroupBy(m => m.CaseId))
        {
            var (side, since) = Classify(g.Select(m => (m.IsCustomer ? "CUSTOMER" : "SUPPORT", m.CreatedAt)));
            if (side == "" || !since.HasValue) continue;
            var c = cases.First(x => x.Id == g.Key);
            var last = g.OrderByDescending(m => m.CreatedAt).First();
            if (lastIds != null) lastIds[c.Id] = last.Id;
            bool old;
            if (side == Us)
            {
                var target = Sla.TargetOf(db, Scope.TenantOf(db, c), c.SlaLevel);
                old = target != null && target.ResponseHours > 0m
                    ? IsOld(since.Value, now, target.ResponseHours, target.BusinessHours)
                    : IsOld(since.Value, now, DefaultOurHours, true);
            }
            else old = IsOld(since.Value, now, CustomerHours, true);
            rows[c.Id] = new Row { Id = c.Id, Side = side, Since = since.Value, Old = old, LastAt = last.CreatedAt };
        }
        return rows;
    }

    public static void Forget(IBusinessContext ctx)
    {
        var prefix = $"{ctx?.User?.Id}|";
        foreach (var k in Cache.Keys.Where(k => k.StartsWith(prefix)).ToList()) Cache.TryRemove(k, out _);
    }

    public static IQueryable<Case> Cases(AppDatabase db, IBusinessContext ctx, IQueryable<Case> set, string side)
    {
        var ids = Get(db, ctx).Of(side).Select(r => r.Id).ToList();
        return set.Where(c => ids.Contains(c.Id)).ToList().AsQueryable();
    }

    public static Row RowOf(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && Get(db, ctx).Rows.TryGetValue(c.Id, out var r) ? r : new Row { Since = DateTime.MaxValue, LastAt = DateTime.MinValue };

    public static int Count(AppDatabase db, IBusinessContext ctx, string side) => Get(db, ctx).Of(side).Count();

    public static int OldCount(AppDatabase db, IBusinessContext ctx, string side) => Get(db, ctx).Of(side).Count(r => r.Old);

    public static string Oldest(AppDatabase db, IBusinessContext ctx, string side)
    {
        var s = Get(db, ctx);
        var rows = s.Of(side).ToList();
        return rows.Count == 0 ? "" : AgeText(s.At - rows.Min(r => r.Since), Cs);
    }

    public static string Age(AppDatabase db, IBusinessContext ctx, Case c)
    {
        var s = Get(db, ctx);
        return c != null && s.Rows.TryGetValue(c.Id, out var r) ? AgeText(s.At - r.Since, Cs) : "";
    }

    public static string When(AppDatabase db, IBusinessContext ctx, Case c)
    {
        var r = RowOf(db, ctx, c);
        return r.LastAt == DateTime.MinValue ? "" : r.LastAt.ToString("d MMM yyyy H:mm", System.Globalization.CultureInfo.InvariantCulture);
    }

    public static string TabLabel(AppDatabase db, IBusinessContext ctx, string side) =>
        (side == Us ? "Waiting for us" : "Waiting for the customer") + $" ({Count(db, ctx, side)})";

    public static string Subtitle(AppDatabase db, IBusinessContext ctx)
    {
        var us = Count(db, ctx, Us); var them = Count(db, ctx, Customer);
        var oldUs = OldCount(db, ctx, Us);
        return $"Open cases with a conversation: {us} wait for our answer ({oldUs} too long), {them} for the customer's. Oldest first.";
    }

    public static string UsLine(AppDatabase db, IBusinessContext ctx) =>
        $"The customer wrote last and nobody answered. Highlighted: longer than the SLA response time of the case, without an SLA {DefaultOurHours:0} business hours (1 working day). Internal notes and automatic mails do not count.";

    public static string CustomerLine(AppDatabase db, IBusinessContext ctx) =>
        $"We wrote last and wait for the customer's answer. Highlighted: longer than {CustomerComms.WaitingReminderDays} working days (the customer then gets a reminder when we marked that we wait).";

    public static string OverviewOldest(AppDatabase db, IBusinessContext ctx)
    {
        var o = Oldest(db, ctx, Us);
        return o == "" ? "nothing waits" : "oldest " + o;
    }
}
