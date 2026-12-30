namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

public static class MorningOverview
{

    static bool Cs => false;
    static string L(string en, string cs) => en;
    static string D(DateTime d) => d.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture);
    static string H(decimal h) => Math.Round(h, 1).ToString("0.#") + " h";
    static string Days(int n) => $"{n} {(n == 1 ? "day" : "days")}";
    static string Day(DateTime d) => (d.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture) + " " + D(d));

    public static bool Show(AppDatabase db, IBusinessContext ctx) =>
        ctx?.User != null && !TenantContext.IsTechnical(ctx) && Access.Can(ctx, db, Permission.ReportsView);

    public static bool ShowTime(AppDatabase db, IBusinessContext ctx) => Show(db, ctx) && TenantModules.OnCurrent(db, ctx, TenantModule.Time);
    public static bool ShowDesk(AppDatabase db, IBusinessContext ctx) => Show(db, ctx) && HelpdeskModule.IsOnCurrent(db, ctx);
    public static bool ShowMoney(AppDatabase db, IBusinessContext ctx) => Show(db, ctx) && TenantModules.OnCurrent(db, ctx, TenantModule.Billing);
    public static bool ShowPlan(AppDatabase db, IBusinessContext ctx) => Show(db, ctx) && TenantModules.OnCurrent(db, ctx, TenantModule.Plan);
    public static bool ShowMilestones(AppDatabase db, IBusinessContext ctx) => Show(db, ctx) && Get(db, ctx).Pm(db).HasProjects;

    public sealed class Row
    {
        public Guid Id;
        public int Rank;
        public string Why = "";
        public bool Alarm;
    }

    public sealed class PersonTime
    {
        public Guid Id;
        public int Rank;
        public string Now = "";
        public decimal Today, Prev;
        public bool AbsentPrev, NothingPrev;
    }

    public sealed class TimeBlock
    {
        public Dictionary<Guid, PersonTime> People = new Dictionary<Guid, PersonTime>();
        public int Running, NothingPrev;
        public decimal TodayHours, PrevHours;
    }

    public sealed class DeskBlock
    {
        public Dictionary<Guid, Row> Cases = new Dictionary<Guid, Row>();
        public Dictionary<Guid, Row> Unassigned = new Dictionary<Guid, Row>();
        public int Breached, AtRisk, Waiting;
    }

    public sealed class MoneyBlock
    {
        public Dictionary<Guid, Row> Cases = new Dictionary<Guid, Row>();
        public int Approval, Invoice, Over;
    }

    public sealed class PersonLoad
    {
        public Guid Id;
        public int Rank;
        public decimal? ThisPct, NextPct;
        public decimal Free;
        public string Absence = "";
        public bool Overloaded, HasFree;
    }

    public sealed class PlanBlock
    {
        public Dictionary<Guid, PersonLoad> People = new Dictionary<Guid, PersonLoad>();
        public Dictionary<Guid, Row> Overdue = new Dictionary<Guid, Row>();
        public int Overloaded, Free, Absent;
        public decimal Limit;
        public DateTime? ComputedAt;
        public bool HasCells;
    }

    public sealed class PmBlock
    {
        public bool HasProjects;
        public Dictionary<Guid, Row> Milestones = new Dictionary<Guid, Row>();
        public int AtRisk, Gates;
    }

    public sealed class MineBlock
    {
        public Dictionary<Guid, Row> Proposals = new Dictionary<Guid, Row>();
        public Dictionary<Guid, Row> Items = new Dictionary<Guid, Row>();
    }

    public sealed class Snapshot
    {
        public DateTime At, Now, Today, PrevDay;
        public Guid? TenantId;
        TimeBlock time; DeskBlock desk; MoneyBlock money; PlanBlock plan; PmBlock pm; MineBlock mine;

        Tenant T(AppDatabase db) => TenantId == null ? null : db.TenantSet.FirstOrDefault(t => t.Id == TenantId.Value);
        public TimeBlock Time(AppDatabase db) => time ??= ComputeTime(db, this, T(db));
        public DeskBlock Desk(AppDatabase db, IBusinessContext ctx) => desk ??= ComputeDesk(db, ctx, this, T(db));
        public MoneyBlock Money(AppDatabase db) => money ??= ComputeMoney(db, this, T(db));
        public PlanBlock Plan(AppDatabase db, IBusinessContext ctx) => plan ??= ComputePlan(db, ctx, this, T(db));
        public PmBlock Pm(AppDatabase db) => pm ??= ComputePm(db, this, T(db));
        public MineBlock Mine(AppDatabase db, IBusinessContext ctx) => mine ??= ComputeMine(db, ctx, this, T(db));
    }

    static readonly ConcurrentDictionary<string, Snapshot> Cache = new ConcurrentDictionary<string, Snapshot>();
    public static readonly TimeSpan KeepFor = TimeSpan.FromSeconds(15);

    public static Snapshot Get(AppDatabase db, IBusinessContext ctx)
    {
        var tenant = TenantContext.Current(db, ctx);
        var key = $"{ctx.User?.Id}|{tenant?.Id}|{("en")}";
        var now = DateTime.Now;
        if (Cache.TryGetValue(key, out var hit) && now - hit.At < KeepFor && hit.Today == now.Date) return hit;
        if (Cache.Count > 500)
            foreach (var k in Cache.Where(kv => now - kv.Value.At > KeepFor).Select(kv => kv.Key).ToList()) Cache.TryRemove(k, out _);
        var holidays = PlanCalendar.Holidays(db, tenant, now.Date.AddDays(-21), now.Date);
        var prev = now.Date.AddDays(-1);
        for (var i = 0; i < 14 && !PlanCalendar.IsWorkday(prev, holidays); i++) prev = prev.AddDays(-1);
        var s = new Snapshot { At = now, Now = now, Today = now.Date, PrevDay = prev, TenantId = tenant?.Id };
        Cache[key] = s;
        return s;
    }

    public static void Forget(IBusinessContext ctx)
    {
        var prefix = $"{ctx?.User?.Id}|";
        foreach (var k in Cache.Keys.Where(k => k.StartsWith(prefix)).ToList()) Cache.TryRemove(k, out _);
    }

    static IQueryable<Case> Cases(AppDatabase db, Tenant tenant) => Scope.TenantProjects(db, tenant, db.CaseSet);

    static IQueryable<Case> OpenCases(AppDatabase db, Tenant tenant)
    {
        var resolved = CaseStatus.RESOLVED; var canceled = CaseStatus.CANCELED; var rejected = CaseStatus.REJECTED;
        return Cases(db, tenant).Where(c => c.Status != resolved && c.Status != canceled && c.Status != rejected);
    }

    static List<Employee> People(AppDatabase db, Tenant tenant) => Load.PeopleOf(db, tenant).OrderBy(e => e.Name).ToList();

    static TimeBlock ComputeTime(AppDatabase db, Snapshot s, Tenant tenant)
    {
        var b = new TimeBlock();
        var people = People(db, tenant).Where(e => e.Account != null).ToList();
        var ids = people.Select(e => e.Id).ToList();
        var start = ActivityStatus.START;
        var from = s.PrevDay; var to = s.Today.AddDays(1);
        var q = Scope.TenantActivities(db, tenant, db.ActivitySet).Where(a => a.Employee != null && ids.Contains(a.Employee.Id));
        var acts = q.Where(a => a.ActivityStatus == start)
            .Select(a => new { Emp = a.Employee.Id, a.Hours, a.DateStart, Running = true, Number = a.Case.Number, CaseName = a.Case.Name }).ToList()
            .Concat(q.Where(a => a.ActivityStatus != start && a.DateStart >= from && a.DateStart < to)
                .Select(a => new { Emp = a.Employee.Id, a.Hours, a.DateStart, Running = false, Number = a.Case.Number, CaseName = a.Case.Name }).ToList())
            .ToList();
        var prev = s.PrevDay;
        var away = db.VacationSet.Where(v => ids.Contains(v.Employee.Id) && v.DateFrom <= prev && v.DateTo >= prev).Select(v => v.Employee.Id).ToList();
        foreach (var e in people)
        {
            var mine = acts.Where(a => a.Emp == e.Id).ToList();
            var run = mine.Where(a => a.Running).OrderByDescending(a => a.DateStart).FirstOrDefault();
            var p = new PersonTime
            {
                Id = e.Id,
                Today = mine.Where(a => !a.Running && a.DateStart.Date == s.Today).Sum(a => a.Hours),
                Prev = mine.Where(a => !a.Running && a.DateStart.Date == prev).Sum(a => a.Hours),
                AbsentPrev = away.Contains(e.Id),
            };
            var working = (e.StartDate == null || e.StartDate.Value.Date <= prev) && (e.EndDate == null || e.EndDate.Value.Date >= prev);
            p.NothingPrev = p.Prev <= 0m && !p.AbsentPrev && working;
            if (run != null)
            {
                var what = string.IsNullOrWhiteSpace(run.Number) ? (run.CaseName ?? "") : $"{run.Number} {run.CaseName}";
                p.Now = $"{what.Trim()} ({"since"} {(run.DateStart.Date == s.Today ? run.DateStart.ToString("H:mm") : Day(run.DateStart) + " " + run.DateStart.ToString("H:mm"))})";
            }
            p.Rank = run != null ? 0 : p.NothingPrev ? 1 : p.Today > 0m ? 2 : 3;
            b.People[e.Id] = p;
            if (run != null) b.Running++;
            if (p.NothingPrev) b.NothingPrev++;
            b.TodayHours += p.Today;
            b.PrevHours += p.Prev;
        }
        return b;
    }

    public static int WaitingDays => CustomerComms.WaitingReminderDays;

    static DeskBlock ComputeDesk(AppDatabase db, IBusinessContext ctx, Snapshot s, Tenant tenant)
    {
        var b = new DeskBlock();
        var now = s.Now;
        var open = OpenCases(db, tenant).ToList();

        var conversations = Conversations.RowsOf(db, open, now);
        var cases = open.Where(c => c.ResponseDue != null || c.ResolutionDue != null || c.WaitingForCustomerSince != null || conversations.ContainsKey(c.Id)).ToList();
        foreach (var c in cases)
        {
            if (conversations.TryGetValue(c.Id, out var talk) && talk.Side == Conversations.Customer && talk.Old)
            {
                var days = (int)Math.Floor((now - talk.Since).TotalDays);
                b.Waiting++;
                b.Cases[c.Id] = new Row { Id = c.Id, Rank = 2000 - Math.Min(days, 999), Why = $"waiting for the customer {Days(days)}" };
                continue;
            }

            if (c.WaitingForCustomerSince.HasValue) continue;
            if (c.ResponseDue == null && c.ResolutionDue == null) continue;
            var risk = Sla.AtRisk(db, c, now);
            if (!risk.HasValue) continue;
            var which = risk.Value.Which == "response" ? "response" : "resolution";
            var hours = (risk.Value.Due - now).TotalHours;
            if (hours < 0)
            {
                b.Breached++;
                b.Cases[c.Id] = new Row { Id = c.Id, Rank = (int)Math.Max(0, 999 - Math.Min(999, -hours)), Alarm = true, Why = $"SLA {which} overdue by {Ago(-hours)}" };
            }
            else
            {
                b.AtRisk++;
                b.Cases[c.Id] = new Row { Id = c.Id, Rank = 1000 + (int)Math.Min(999, hours), Why = $"SLA {which} due in {Ago(hours)}" };
            }
        }
        foreach (var w in WorkItemInbox.Unassigned(db, ctx, db.WorkItemSet).Select(x => new { x.Id, x.CreatedDate }).ToList())
        {
            var hours = (now - w.CreatedDate).TotalHours;
            b.Unassigned[w.Id] = new Row { Id = w.Id, Rank = -(int)Math.Min(100000, hours), Why = $"received {Ago(hours)} ago" };
        }
        return b;
    }

    static string Ago(double hours) => hours >= 48 ? Days((int)Math.Floor(hours / 24)) : $"{Math.Max(0, hours):0} h";

    public const int InvoiceWithinDays = 90;

    static MoneyBlock ComputeMoney(AppDatabase db, Snapshot s, Tenant tenant)
    {
        var b = new MoneyBlock();
        var sent = CaseStatus.SENT; var resolved = CaseStatus.RESOLVED; var closeveo = ProjectBilling.ERP_ORDER; var estimate = ProjectBilling.ESTIMATE;
        var canceled = CaseStatus.CANCELED; var rejected = CaseStatus.REJECTED;
        var since = s.Today.AddDays(-InvoiceWithinDays);
        var cases = Cases(db, tenant).Where(c => c.Status == sent
                || (c.Status == resolved && (c.ProjectBilling == closeveo || c.ProjectBilling == estimate) && c.BilledDate == null && c.ActualHours > 0m && c.ClosedDate != null && c.ClosedDate >= since)
                || (c.Status != resolved && c.Status != canceled && c.Status != rejected && c.EstimatedHours > 0m && c.ActualHours > c.EstimatedHours))
            .ToList();
        foreach (var c in cases)
        {
            var why = new List<string>(); var rank = int.MaxValue; var alarm = false;
            if (c.Status == CaseStatus.SENT && !WorkItemInbox.IsInternal(c))
            {
                var days = Math.Max(0, (int)(s.Today - ApprovalWatch.Waiting(db, c).Since.Date).TotalDays);
                why.Add($"waiting for approval {Days(days)}");
                rank = Math.Min(rank, 1000 - Math.Min(days, 999));
                alarm |= days > TenantModules.ApprovalStaleDays(c.Tenant ?? db.TenantSet.FirstOrDefault(t => t.Id == s.TenantId));
                b.Approval++;
            }
            if (c.Status == CaseStatus.RESOLVED && string.IsNullOrWhiteSpace(c.ErpInvoiceNumber))
            {
                why.Add($"done, not invoiced ({H(c.ActualHours)})");
                rank = Math.Min(rank, 2000);
                b.Invoice++;
            }
            if (EstimateReport.HasEstimate(c) && EstimateReport.Over(c) && EstimateReport.IsOpen(c))
            {
                why.Add($"over the estimate: {H(c.ActualHours)} of {H(c.EstimatedHours)} ({EstimateReport.Pct(EstimateReport.Percent(c))})");
                rank = Math.Min(rank, 3000 - (int)Math.Min(999m, EstimateReport.Percent(c) - 100m));
                alarm = true;
                b.Over++;
            }
            if (why.Count > 0) b.Cases[c.Id] = new Row { Id = c.Id, Rank = rank, Alarm = alarm, Why = string.Join(" · ", why) };
        }
        return b;
    }

    public const decimal FreeBelowPercent = 50m;

    static PlanBlock ComputePlan(AppDatabase db, IBusinessContext ctx, Snapshot s, Tenant tenant)
    {
        var b = new PlanBlock { Limit = TenantModules.OverloadPercent(tenant) };
        var monday = Load.Monday(s.Today); var next = monday.AddDays(7); var sunday = monday.AddDays(6);
        var people = People(db, tenant);
        var ids = people.Select(e => e.Id).ToList();
        var tid = tenant?.Id;
        var cells = db.LoadCellSet.Where(c => c.Employee != null && (c.WeekStart == monday || c.WeekStart == next) && c.Tenant.Id == tid)
            .Select(c => new { Emp = c.Employee.Id, c.WeekStart, c.Hours, c.Capacity, c.Percent, c.ComputedAt }).ToList();
        b.HasCells = cells.Any(c => c.WeekStart == monday);
        b.ComputedAt = cells.Select(c => (DateTime?)c.ComputedAt).Max();
        var away = db.VacationSet.Where(v => ids.Contains(v.Employee.Id) && v.DateFrom <= sunday && v.DateTo >= monday).ToList()
            .Select(v => new { Emp = v.Employee.Id, v.DateFrom, v.DateTo, Kind = v.Kind?.Code ?? "" }).ToList();
        foreach (var e in people)
        {
            var mine = cells.Where(c => c.Emp == e.Id).ToList();
            var w1 = mine.FirstOrDefault(c => c.WeekStart == monday);
            var w2 = mine.FirstOrDefault(c => c.WeekStart == next);
            var p = new PersonLoad { Id = e.Id, ThisPct = w1?.Percent, NextPct = w2?.Percent };
            p.Overloaded = (w1 != null && w1.Capacity > 0m && w1.Percent > b.Limit) || (w2 != null && w2.Capacity > 0m && w2.Percent > b.Limit);
            if (w1 != null && w1.Capacity > 0m && w1.Hours < w1.Capacity * FreeBelowPercent / 100m)
            {
                p.Free = Math.Round(w1.Capacity - w1.Hours, 1);
                p.HasFree = true;
            }
            var abs = away.Where(a => a.Emp == e.Id).OrderBy(a => a.DateFrom).ToList();
            if (abs.Count > 0)
                p.Absence = string.Join(", ", abs.Select(a => (a.Kind == "SICK" ? "sick" : a.Kind == "VACATION" ? "vacation" : "away")
                    + " " + (a.DateFrom.Date == a.DateTo.Date ? D(a.DateFrom) : D(a.DateFrom) + "–" + D(a.DateTo))));
            if (!p.Overloaded && !p.HasFree && abs.Count == 0 && w1 == null && w2 == null) continue;
            p.Rank = p.Overloaded ? 0 : abs.Count > 0 ? 1 : p.HasFree ? 2 : 3;
            b.People[e.Id] = p;
            if (p.Overloaded) b.Overloaded++;
            if (p.HasFree) b.Free++;
            if (abs.Count > 0) b.Absent++;
        }
        var today = s.Today;
        foreach (var w in WorkItems.OpenWork(WorkItemInbox.InTenant(db, ctx, db.WorkItemSet)).Where(w => w.DueDate != null && w.DueDate < today)
                     .Select(w => new { w.Id, w.DueDate }).ToList())
        {
            var late = (int)(today - w.DueDate.Value.Date).TotalDays;
            b.Overdue[w.Id] = new Row { Id = w.Id, Rank = -late, Alarm = late > 7, Why = $"{Days(late)} late" };
        }
        return b;
    }

    public const int MilestoneDays = 28;

    static PmBlock ComputePm(AppDatabase db, Snapshot s, Tenant tenant)
    {
        var b = new PmBlock();
        var ids = OpenCases(db, tenant).Where(c => c.Process != null && c.Process.ProjectManagement).Select(c => c.Id).ToList();
        b.HasProjects = ids.Count > 0;
        if (!b.HasProjects) return b;
        var horizon = s.Today.AddDays(MilestoneDays);
        var list = db.MilestoneSet.Where(m => ids.Contains(m.Case.Id) && m.ReachedAt == null && m.CancelledAt == null && m.DueDate != null && m.DueDate <= horizon)
            .ToList().Select(m => new { m.Id, m.DueDate, m.Forecast, m.SlackDays, Kind = m.Kind?.Code ?? "" }).ToList();
        foreach (var m in list)
        {
            var (_, tone) = ManagementSummary.MilestoneState(false, m.DueDate, m.Forecast, m.SlackDays, s.Today);
            var gate = m.Kind == "GATE";
            if (tone == "ok" && !gate) continue;
            var due = m.DueDate.Value.Date;
            string why;
            if (due < s.Today) why = $"overdue since {D(due)}";
            else if (m.Forecast.HasValue && m.Forecast.Value.Date > due) why = $"forecast {D(m.Forecast.Value)} after the date {D(due)}";
            else if (m.SlackDays.HasValue && m.SlackDays.Value <= 0) why = "no slack";
            else if (tone == "risk") why = $"slack {m.SlackDays} working day{(m.SlackDays == 1 ? "" : "s")}";
            else why = $"gate due {D(due)}";
            if (gate && tone != "ok") why = "gate: " + why;
            if (tone != "ok") b.AtRisk++;
            if (gate) b.Gates++;
            b.Milestones[m.Id] = new Row { Id = m.Id, Rank = (int)(due - s.Today).TotalDays + (tone == "late" ? -1000 : tone == "risk" ? -500 : 0), Alarm = tone == "late", Why = why };
        }
        return b;
    }

    public static WorkItemKind[] DecisionKinds => new[]
    {
        WorkItemKind.ACTION_SEND, WorkItemKind.ACTION_ACCEPT, WorkItemKind.ACTION_CLOSE, WorkItemKind.ACTION_INVOICE, WorkItemKind.APPROVAL_STALE,
        WorkItemKind.OVER_ESTIMATE, WorkItemKind.CAPACITY_CONFLICT, WorkItemKind.CAPACITY_OVERLOAD, WorkItemKind.CHANGE_REQUEST_DECIDED, WorkItemKind.MEETING_AI,
    };

    static MineBlock ComputeMine(AppDatabase db, IBusinessContext ctx, Snapshot s, Tenant tenant)
    {
        var b = new MineBlock();
        var me = TenantContext.EmployeeOf(db, ctx);
        if (me != null)
        {
            var eid = me.Id;
            var led = OpenCases(db, tenant).Where(c => (c.Owner != null && c.Owner.Id == eid) || (c.Deputy != null && c.Deputy.Id == eid)).Select(c => c.Id).ToList();
            var proposed = ProposalState.PROPOSED;
            foreach (var p in db.ProposalSet.Where(p => p.State == proposed && p.Case != null && led.Contains(p.Case.Id)).Select(p => new { p.Id, p.CreatedDate }).ToList())
            {
                var days = (int)(s.Today - p.CreatedDate.Date).TotalDays;
                b.Proposals[p.Id] = new Row { Id = p.Id, Rank = -days, Why = days <= 0 ? "today" : $"{Days(days)} old" };
            }

            var tid = tenant?.Id;
            var reopen = ProposalKind.REOPEN;

            var mayCreate = MeetingProposals.CanCreateProjects(db, ctx);
            foreach (var p in db.ProposalSet.Where(p => p.State == proposed && (p.Case == null || p.Kind == reopen) && p.Meeting != null
                    && (p.Meeting.AiJobBy.Id == eid || p.Meeting.Participants.Any(e => e.Id == eid))
                    && p.Tenant.Id == tid).Select(p => new { p.Id, p.CreatedDate, NoProject = p.Case == null }).ToList()
                    .Where(p => !p.NoProject || mayCreate))
            {
                var days = (int)(s.Today - p.CreatedDate.Date).TotalDays;
                b.Proposals[p.Id] = new Row { Id = p.Id, Rank = -days, Why = days <= 0 ? "today" : $"{Days(days)} old" };
            }
        }
        var kinds = DecisionKinds.Select(k => k.Id).ToList();
        var user = ctx.User;
        foreach (var w in WorkItemInbox.Open(db, ctx, db.WorkItemSet).Where(x => x.Assignee != null && x.Assignee.Account == user).ToList()
                     .Where(x => x.Kind != null && kinds.Contains(x.Kind.Id)))
        {
            var days = (int)(s.Today - w.CreatedDate.Date).TotalDays;
            b.Items[w.Id] = new Row { Id = w.Id, Rank = w.DueDate.HasValue ? (int)(w.DueDate.Value.Date - s.Today).TotalDays : 1000 - days, Why = days <= 0 ? "today" : $"{Days(days)} old" };
        }
        return b;
    }

    public static string Kpi(AppDatabase db, IBusinessContext ctx, string what)
    {
        var s = Get(db, ctx);
        switch (what)
        {
            case "time.running": return s.Time(db).Running.ToString();
            case "time.today": return H(s.Time(db).TodayHours);
            case "time.prev": return H(s.Time(db).PrevHours);
            case "time.nothing": return s.Time(db).NothingPrev.ToString();
            case "desk.breached": return s.Desk(db, ctx).Breached.ToString();
            case "desk.risk": return s.Desk(db, ctx).AtRisk.ToString();
            case "desk.unassigned": return s.Desk(db, ctx).Unassigned.Count.ToString();
            case "desk.waiting": return s.Desk(db, ctx).Waiting.ToString();
            case "money.approval": return s.Money(db).Approval.ToString();
            case "money.invoice": return s.Money(db).Invoice.ToString();
            case "money.over": return s.Money(db).Over.ToString();
            case "plan.overloaded": return s.Plan(db, ctx).Overloaded.ToString();
            case "plan.free": return s.Plan(db, ctx).Free.ToString();
            case "plan.overdue": return s.Plan(db, ctx).Overdue.Count.ToString();
            case "plan.absent": return s.Plan(db, ctx).Absent.ToString();
            case "pm.risk": return s.Pm(db).AtRisk.ToString();
            case "pm.gates": return s.Pm(db).Gates.ToString();
            case "mine.proposals": return s.Mine(db, ctx).Proposals.Count.ToString();
            case "mine.items": return s.Mine(db, ctx).Items.Count.ToString();
            default: return "";
        }
    }

    public static string Subtitle(AppDatabase db, IBusinessContext ctx)
    {
        var s = Get(db, ctx);
        return $"The company today, {Day(s.Today)} {s.Now:H:mm}. The numbers count everything, the lists show the most urgent first.";
    }

    public static string TimeLine(AppDatabase db, IBusinessContext ctx)
    {
        var s = Get(db, ctx);
        var prev = s.PrevDay == s.Today.AddDays(-1) ? "yesterday" : "on the last working day" + $" ({Day(s.PrevDay)})";
        return $"Running timers now, time logged today and {prev}.";
    }

    public static string PrevLabel(AppDatabase db, IBusinessContext ctx)
    {
        var s = Get(db, ctx);
        return s.PrevDay == s.Today.AddDays(-1) ? "Yesterday" : Day(s.PrevDay);
    }

    public static string NothingLabel(AppDatabase db, IBusinessContext ctx)
    {
        var s = Get(db, ctx);
        return s.PrevDay == s.Today.AddDays(-1) ? "logged nothing yesterday" : $"logged nothing on {Day(s.PrevDay)}";
    }

    public static string DeskLine(AppDatabase db, IBusinessContext ctx) =>
        $"SLA breached or at risk, requests nobody took, and requests where we wrote last and the customer has not answered for {WaitingDays}+ working days.";

    public static string MoneyLine(AppDatabase db, IBusinessContext ctx) =>
        $"Waiting for the customer's approval, done and not invoiced (last {InvoiceWithinDays} days), open projects over their estimate.";

    public static string PlanLine(AppDatabase db, IBusinessContext ctx)
    {
        var b = Get(db, ctx).Plan(db, ctx);
        var computed = b.ComputedAt.HasValue ? $" Load computed {D(b.ComputedAt.Value)} {b.ComputedAt.Value:H:mm}."
            : " The load has not been computed yet (Capacities › Recompute).";
        return $"Overloaded this or next week (over {b.Limit:0} %), free capacity this week (under {FreeBelowPercent:0} %), absences this week." + computed;
    }

    public static string PmLine(AppDatabase db, IBusinessContext ctx) =>
        $"Milestones overdue, forecast after their date or with little slack, and gates due in the next {MilestoneDays / 7} weeks.";

    public static string MineLine(AppDatabase db, IBusinessContext ctx) =>
        "Proposals on the projects you lead, and your approvals and decisions in the Inbox.";

    static readonly ICollection<Guid> None = new Guid[0];
    static IQueryable<Employee> Of(IQueryable<Employee> set, ICollection<Guid> ids) { var list = ids.ToList(); return set.Where(x => list.Contains(x.Id)).ToList().AsQueryable(); }
    static IQueryable<Case> Of(IQueryable<Case> set, ICollection<Guid> ids) { var list = ids.ToList(); return set.Where(x => list.Contains(x.Id)).ToList().AsQueryable(); }
    static IQueryable<WorkItem> Of(IQueryable<WorkItem> set, ICollection<Guid> ids) { var list = ids.ToList(); return set.Where(x => list.Contains(x.Id)).ToList().AsQueryable(); }
    static IQueryable<Milestone> Of(IQueryable<Milestone> set, ICollection<Guid> ids) { var list = ids.ToList(); return set.Where(x => list.Contains(x.Id)).ToList().AsQueryable(); }
    static IQueryable<Proposal> Of(IQueryable<Proposal> set, ICollection<Guid> ids) { var list = ids.ToList(); return set.Where(x => list.Contains(x.Id)).ToList().AsQueryable(); }

    public static IQueryable<Employee> TimePeople(AppDatabase db, IBusinessContext ctx, IQueryable<Employee> set) =>
        Of(set, ShowTime(db, ctx) ? Get(db, ctx).Time(db).People.Keys : None);
    public static PersonTime TimeOf(AppDatabase db, IBusinessContext ctx, Employee e) =>
        e != null && Get(db, ctx).Time(db).People.TryGetValue(e.Id, out var p) ? p : new PersonTime { Rank = 9 };
    public static string TimeSort(AppDatabase db, IBusinessContext ctx, Employee e) { var p = TimeOf(db, ctx, e); return $"{p.Rank}|{1000m - p.Today:0000.00}|{e?.Name}"; }
    public static string PrevText(AppDatabase db, IBusinessContext ctx, Employee e)
    {
        var p = TimeOf(db, ctx, e);
        if (p.Prev > 0m) return H(p.Prev);
        return p.AbsentPrev ? "absent" : p.NothingPrev ? "nothing" : "–";
    }
    public static string TodayText(AppDatabase db, IBusinessContext ctx, Employee e) { var p = TimeOf(db, ctx, e); return p.Today > 0m ? H(p.Today) : "–"; }

    public static bool AnyDesk(AppDatabase db, IBusinessContext ctx) => Get(db, ctx).Desk(db, ctx).Cases.Count > 0;
    public static IQueryable<Case> DeskCases(AppDatabase db, IBusinessContext ctx, IQueryable<Case> set) => Of(set, ShowDesk(db, ctx) ? Get(db, ctx).Desk(db, ctx).Cases.Keys : None);
    public static Row DeskRow(AppDatabase db, IBusinessContext ctx, Case c) => c != null && Get(db, ctx).Desk(db, ctx).Cases.TryGetValue(c.Id, out var r) ? r : new Row { Rank = int.MaxValue };
    public static bool AnyUnassigned(AppDatabase db, IBusinessContext ctx) => Get(db, ctx).Desk(db, ctx).Unassigned.Count > 0;
    public static IQueryable<WorkItem> UnassignedItems(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set) => Of(set, ShowDesk(db, ctx) ? Get(db, ctx).Desk(db, ctx).Unassigned.Keys : None);
    public static Row UnassignedRow(AppDatabase db, IBusinessContext ctx, WorkItem w) => w != null && Get(db, ctx).Desk(db, ctx).Unassigned.TryGetValue(w.Id, out var r) ? r : new Row { Rank = int.MaxValue };
    public static bool DeskCalm(AppDatabase db, IBusinessContext ctx) { var b = Get(db, ctx).Desk(db, ctx); return b.Cases.Count == 0 && b.Unassigned.Count == 0; }

    public static bool AnyMoney(AppDatabase db, IBusinessContext ctx) => Get(db, ctx).Money(db).Cases.Count > 0;
    public static IQueryable<Case> MoneyCases(AppDatabase db, IBusinessContext ctx, IQueryable<Case> set) => Of(set, ShowMoney(db, ctx) ? Get(db, ctx).Money(db).Cases.Keys : None);
    public static Row MoneyRow(AppDatabase db, IBusinessContext ctx, Case c) => c != null && Get(db, ctx).Money(db).Cases.TryGetValue(c.Id, out var r) ? r : new Row { Rank = int.MaxValue };

    public static bool AnyLoad(AppDatabase db, IBusinessContext ctx) => Get(db, ctx).Plan(db, ctx).People.Count > 0;
    public static IQueryable<Employee> LoadPeople(AppDatabase db, IBusinessContext ctx, IQueryable<Employee> set) => Of(set, ShowPlan(db, ctx) ? Get(db, ctx).Plan(db, ctx).People.Keys : None);
    public static PersonLoad LoadOf(AppDatabase db, IBusinessContext ctx, Employee e) =>
        e != null && Get(db, ctx).Plan(db, ctx).People.TryGetValue(e.Id, out var p) ? p : new PersonLoad { Rank = 9 };
    public static string LoadSort(AppDatabase db, IBusinessContext ctx, Employee e)
    {
        var p = LoadOf(db, ctx, e);
        var top = Math.Max(p.ThisPct ?? 0m, p.NextPct ?? 0m);
        return $"{p.Rank}|{(p.Rank == 0 ? 10000m - top : p.Rank == 2 ? 10000m - p.Free : 0m):00000.0}|{e?.Name}";
    }
    public static string DateText(DateTime? d) => d.HasValue ? D(d.Value) + " " + d.Value.Year : "";
    public static string Pct(decimal? p) => p.HasValue ? $"{p.Value:0} %" : "–";
    public static string FreeText(AppDatabase db, IBusinessContext ctx, Employee e) { var p = LoadOf(db, ctx, e); return p.HasFree ? H(p.Free) : "–"; }
    public static bool AnyOverdue(AppDatabase db, IBusinessContext ctx) => Get(db, ctx).Plan(db, ctx).Overdue.Count > 0;
    public static IQueryable<WorkItem> OverdueTasks(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set) => Of(set, ShowPlan(db, ctx) ? Get(db, ctx).Plan(db, ctx).Overdue.Keys : None);
    public static Row OverdueRow(AppDatabase db, IBusinessContext ctx, WorkItem w) => w != null && Get(db, ctx).Plan(db, ctx).Overdue.TryGetValue(w.Id, out var r) ? r : new Row { Rank = int.MaxValue };

    public static bool AnyMilestones(AppDatabase db, IBusinessContext ctx) => Get(db, ctx).Pm(db).Milestones.Count > 0;
    public static IQueryable<Milestone> Milestones(AppDatabase db, IBusinessContext ctx, IQueryable<Milestone> set) => Of(set, ShowMilestones(db, ctx) ? Get(db, ctx).Pm(db).Milestones.Keys : None);
    public static Row MilestoneRow(AppDatabase db, IBusinessContext ctx, Milestone m) => m != null && Get(db, ctx).Pm(db).Milestones.TryGetValue(m.Id, out var r) ? r : new Row { Rank = int.MaxValue };

    public static bool AnyProposals(AppDatabase db, IBusinessContext ctx) => Get(db, ctx).Mine(db, ctx).Proposals.Count > 0;
    public static IQueryable<Proposal> Proposals(AppDatabase db, IBusinessContext ctx, IQueryable<Proposal> set)
    {
        var proposed = ProposalState.PROPOSED;
        return Of(set, Get(db, ctx).Mine(db, ctx).Proposals.Keys).Where(p => p.State == proposed);
    }
    public static Row ProposalRow(AppDatabase db, IBusinessContext ctx, Proposal p) => p != null && Get(db, ctx).Mine(db, ctx).Proposals.TryGetValue(p.Id, out var r) ? r : new Row { Rank = int.MaxValue };
    public static bool AnyItems(AppDatabase db, IBusinessContext ctx) => Get(db, ctx).Mine(db, ctx).Items.Count > 0;
    public static IQueryable<WorkItem> Items(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set)
    {
        var open = WorkItemState.OPEN;
        return Of(set, Get(db, ctx).Mine(db, ctx).Items.Keys).Where(w => w.State == open);
    }
    public static Row ItemRow(AppDatabase db, IBusinessContext ctx, WorkItem w) => w != null && Get(db, ctx).Mine(db, ctx).Items.TryGetValue(w.Id, out var r) ? r : new Row { Rank = int.MaxValue };
    public static bool NothingForMe(AppDatabase db, IBusinessContext ctx) { var b = Get(db, ctx).Mine(db, ctx); return b.Proposals.Count == 0 && b.Items.Count == 0; }
}
