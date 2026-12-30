namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class CapacityWatch
{
    public const string KeyPrefix = "cap0:";
    public const int HorizonDays = 28;
    public const int LongAbsenceWorkdays = 5;

    static string D(DateTime d) => d.ToString("d. M. yyyy");
    static string DShort(DateTime d) => d.ToString("d. M.");

    public static string Tasks(int n) => n == 1 ? "task" : "tasks";

    public static Employee PersonOf(AppDatabase db, WorkItem item)
    {
        var key = item?.Key ?? "";
        if (!key.StartsWith(KeyPrefix)) return null;
        var parts = key.Split(':');
        if (parts.Length < 2 || !Guid.TryParse(parts[1], out var id)) return null;
        return db.EmployeeSet.FirstOrDefault(e => e.Id == id);
    }

    public static bool HandsOverCode(string code) => code == "inactive" || code == "ended";

    public static bool HandsOver(WorkItem item)
    {
        var parts = (item?.Key ?? "").Split(':');
        return item?.Kind == WorkItemKind.PERSON_NO_CAPACITY && parts.Length >= 3 && parts[0] + ":" == KeyPrefix && HandsOverCode(parts[2]);
    }

    public static List<WorkItem> TasksOf(AppDatabase db, WorkItem item)
    {
        var p = item?.Kind == WorkItemKind.PERSON_NO_CAPACITY ? PersonOf(db, item) : null;
        if (p == null) return new List<WorkItem>();
        var today = DateTime.Today;
        var horizon = today.AddDays(HorizonDays);
        var caseIds = Load.CasesInWork(db, Scope.TenantOf(db, item)).Select(c => c.Id).ToList();
        var pid = p.Id;

        var ended = (item.Key ?? "").Split(':').Length >= 3 && item.Key.Split(':')[2] == "ended" && p.EndDate.HasValue;
        return WorkItems.OpenWork(db.WorkItemSet.Where(w => w.Case != null && caseIds.Contains(w.Case.Id))).ToList()
            .Where(t => (t.Assignee != null && t.Assignee.Id == pid) || (t.CoOwnerPeople ?? new List<Employee>()).Any(e => e != null && e.Id == pid))
            .Where(t => ProjectPlan.StartOf(t) <= horizon && ProjectPlan.EndOf(t) >= today)
            .Where(t => !ended || ProjectPlan.EndOf(t) > p.EndDate.Value.Date)
            .OrderBy(t => ProjectPlan.EndOf(t)).ToList();
    }

    public static List<Employee> Managers(AppDatabase db, Tenant tenant, List<Employee> people)
    {
        if (tenant == null) return new List<Employee>();
        var claim = App.Security.Claims.Manager;
        var tid = tenant.Id; var owner = TenantRole.OWNER; var admin = TenantRole.ADMIN;
        var users = db.TenantMembershipSet.Where(m => m.Active && m.Tenant.Id == tid && (m.Role == owner || m.Role == admin)).ToList()
            .Select(m => m.User).Where(u => u != null).ToList();
        return people.Where(e => e.Account != null && users.Contains(e.Account) && e.Account.HasClaim(claim)).ToList();
    }

    sealed class Finding
    {
        public Employee Person;
        public string Code;
        public string ReasonEn;
        public bool Away;
        public List<WorkItem> Tasks = new List<WorkItem>();
    }

    static List<Finding> Find(AppDatabase db, Tenant tenant, DateTime today)
    {
        var horizon = today.AddDays(HorizonDays);
        var cases = Load.CasesInWork(db, tenant);
        var caseIds = cases.Select(c => c.Id).ToList();
        var tasks = WorkItems.OpenWork(db.WorkItemSet.Where(w => w.Case != null && caseIds.Contains(w.Case.Id))).ToList()
            .Where(t => ProjectPlan.StartOf(t) <= horizon && ProjectPlan.EndOf(t) >= today).ToList();
        var byPerson = new Dictionary<Guid, (Employee Person, List<WorkItem> Tasks)>();
        foreach (var t in tasks)
        {
            var people = new List<Employee>();
            if (t.Assignee != null) people.Add(t.Assignee);
            people.AddRange((t.CoOwnerPeople ?? new List<Employee>()).Where(e => e != null));
            foreach (var p in people.GroupBy(e => e.Id).Select(g => g.First()))
            {
                if (!byPerson.TryGetValue(p.Id, out var x)) byPerson[p.Id] = x = (p, new List<WorkItem>());
                x.Tasks.Add(t);
            }
        }
        if (byPerson.Count == 0) return new List<Finding>();
        var holidays = PlanCalendar.Holidays(db, tenant, today.AddYears(-1), today.AddYears(2));
        var findings = new List<Finding>();
        foreach (var (p, own) in byPerson.Values)
        {
            var f = new Finding { Person = p };
            var daily = p.DailyProjectHours ?? p.Discipline?.DailyProjectHours;
            if (p.Status != EmployeeStatus.ACTIVE)
            { f.Code = "inactive"; f.ReasonEn = "the person is not active"; f.Tasks = own; }
            else if (p.WeeklyHours <= 0m)
            { f.Code = "weekly"; f.ReasonEn = "weekly hours 0 h"; f.Tasks = own; }
            else if (daily.HasValue && daily.Value <= 0m)
            { f.Code = "daily"; f.ReasonEn = "0 project hours a day"; f.Tasks = own; }
            else
            {
                var last = own.Max(t => ProjectPlan.EndOf(t));
                var limit = today.AddDays(400);
                var cap = Capacity.ForPerson(db, p, tenant, today, last < limit ? last : limit, holidays);
                var eid = p.Id;
                var absences = db.VacationSet.Where(v => v.Employee.Id == eid && v.DateTo >= today).ToList();
                var zero = new List<WorkItem>(); var away = new List<(WorkItem T, Vacation V)>();
                foreach (var t in own)
                {
                    var from = ProjectPlan.StartOf(t) < today ? today : ProjectPlan.StartOf(t);
                    var end = ProjectPlan.EndOf(t);
                    var sum = cap.Where(kv => kv.Key >= from && kv.Key <= end).Sum(kv => kv.Value);
                    if (sum <= 0m) { zero.Add(t); continue; }
                    var due = PlanCalendar.IsWorkday(end, holidays) ? end : PlanCalendar.AddWorkdays(end, -1, holidays);
                    var v = absences.FirstOrDefault(a => a.DateFrom.Date <= due && a.DateTo.Date >= due
                        && PlanCalendar.CountWorkdays(a.DateFrom, a.DateTo, holidays) >= LongAbsenceWorkdays
                        && Capacity.AbsenceFraction(due, a.DateFrom, a.DateTo, a.Days, holidays) >= 1m);
                    if (v != null) away.Add((t, v));
                }
                if (zero.Count == 0 && away.Count == 0) continue;
                f.Tasks = zero.Concat(away.Select(x => x.T)).ToList();
                if (zero.Count > 0 && p.EndDate.HasValue && zero.Any(t => ProjectPlan.EndOf(t) > p.EndDate.Value.Date))
                {

                    var gone = p.EndDate.Value.Date < today;
                    f.Code = gone ? "ended" : "ending";
                    f.ReasonEn = gone ? $"left on {Lang.Date(false, p.EndDate.Value)}" : $"works here until {Lang.Date(false, p.EndDate.Value)}";

                }
                else if (zero.Count > 0 && p.StartDate.HasValue && zero.Any(t => ProjectPlan.StartOf(t) < p.StartDate.Value.Date))
                { f.Code = "notstarted"; f.ReasonEn = $"starts only on {Lang.Date(false, p.StartDate.Value)}"; }
                else if (zero.Count > 0)
                { f.Code = "absent"; f.ReasonEn = "absent for the whole time of the tasks"; }
                else
                {
                    var v = away.Select(x => x.V).OrderBy(a => a.DateFrom).First();
                    f.Code = "away"; f.Away = true;
                    f.ReasonEn = $"absent {Lang.Day(false, v.DateFrom)}–{Lang.Date(false, v.DateTo)}, over the due date";

                }
            }
            findings.Add(f);
        }
        return findings;
    }

    public static string Run(AppDatabase db, Tenant tenant, DateTime now)
    {

        if (!TenantModules.On(tenant, TenantModule.Plan)) return "no capacity: the Plan module is off";
        var today = now.Date;
        var findings = Find(db, tenant, today);
        var people = findings.Count > 0 ? Load.PeopleOf(db, tenant) : new List<Employee>();
        var managers = findings.Count > 0 ? Managers(db, tenant, people) : new List<Employee>();
        var wanted = new Dictionary<string, WorkItemInbox.Spec>();
        foreach (var f in findings)
        {
            var p = f.Person;
            var n = f.Tasks.Count;
            var leaders = f.Tasks.Select(t => t.Case?.Owner).Where(e => e != null && e.Id != p.Id && e.Status == EmployeeStatus.ACTIVE)
                .GroupBy(e => e.Id).Select(g => g.First()).ToList();
            var to = leaders.Count > 0 ? leaders : managers.Where(e => e.Id != p.Id).ToList();

            var left = HandsOverCode(f.Code);
            var title = left && f.Code == "ended"
                ? $"{p.Name} left on {Lang.Date(false, p.EndDate.Value)} but has {n} open task{(n == 1 ? "" : "s")} due later: hand {(n == 1 ? "it" : "them")} over"
                : left
                ? $"{p.Name} no longer works here but has {n} open task{(n == 1 ? "" : "s")} ({f.ReasonEn}): hand {(n == 1 ? "it" : "them")} over"
                : f.Away
                ? $"{p.Name} has {n} task{(n == 1 ? "" : "s")} but is away at the due date ({f.ReasonEn})"
                : $"{p.Name} has {n} task{(n == 1 ? "" : "s")} but zero capacity ({f.ReasonEn})";
            var list = f.Tasks.OrderBy(t => ProjectPlan.EndOf(t)).Take(12)
                .Select(t => $"• {((t.Code ?? "") + " " + (t.Name ?? "")).Trim()} – {t.Case?.Name} ({"due"} {Lang.Date(Lang.CsOf(tenant), ProjectPlan.EndOf(t))})").ToList();
            if (n > 12) list.Add($"… (+{n - 12})");
            var hint = f.Code == "weekly" && p.WeeklyHours <= 0m
                ? $" The load counts with the company's default {TenantModules.DefaultWeeklyHours(tenant):0.#} h a week meanwhile."
                : "";
            var body = left
                ? $"{p.Name}: {f.ReasonEn}. Tasks in the next {HorizonDays / 7} weeks:"
                    + "\n" + string.Join("\n", list) + "\n\n"
                    + "Open each task below and choose another assignee; the alert closes once the person has no open task."
                : $"{p.Name}: {f.ReasonEn}.{hint} Tasks in the next {HorizonDays / 7} weeks:"
                + "\n" + string.Join("\n", list) + "\n\n"
                + "Set the capacity on the person (Open the person: weekly hours, project hours a day, start and end, absences), or hand the tasks over to somebody else.";
            var due = f.Tasks.Min(t => ProjectPlan.EndOf(t));
            var severity = due <= PlanCalendar.AddWorkdays(today, 5, null) ? Severity.CRITICAL : Severity.WARNING;
            foreach (var r in to.Count > 0 ? to.Cast<Employee>() : new Employee[] { null })
            {
                var key = $"{KeyPrefix}{p.Id:N}:{f.Code}:{(r == null ? "-" : r.Id.ToString("N"))}";
                wanted[key] = new WorkItemInbox.Spec
                {
                    Key = key, Kind = WorkItemKind.PERSON_NO_CAPACITY, Severity = severity, Title = title, Body = body,
                    Assignee = r, Tenant = tenant, Due = due,
                };
            }
        }
        int raised = 0, closed = 0;
        foreach (var s in wanted.Values) { WorkItemInbox.Raise(db, s, out var created); if (created) raised++; }
        var tid = tenant?.Id; var open = WorkItemState.OPEN; var kind = WorkItemKind.PERSON_NO_CAPACITY;
        foreach (var item in db.WorkItemSet.Where(x => x.State == open && x.Kind == kind && x.Tenant.Id == tid).ToList().Where(x => !wanted.ContainsKey(x.Key)))
        {
            item.State = WorkItemState.DONE;
            item.Reason = "resolved: the capacity is set or the tasks are handed over";
            item.ClosedAt = now; item.ClosedBy = WorkItemInbox.SystemCloser; closed++;
        }
        return $"no capacity: {raised} new, {closed} resolved";
    }

    public static string AfterPersonChanged(AppDatabase db, Employee e, DateTime now)
    {
        if (e == null) return null;
        var customer = TenantRole.CUSTOMER;
        var ids = e.Account == null ? new List<Guid>() : db.TenantMembershipSet.Where(m => m.Active && m.User == e.Account && m.Role != customer).Select(m => m.Tenant.Id).ToList();
        if (e.CurrentTenant != null) ids.Add(e.CurrentTenant.Id);
        var tenants = db.TenantSet.Where(t => t.Active && ids.Contains(t.Id)).ToList();
        var lines = new List<string>();
        foreach (var t in tenants)
        {
            try { lines.Add($"{t?.Code ?? "-"}: " + Run(db, t, now)); }
            catch (Exception ex) { App.Log.Warning($"[Expert] capacity of {e.Name} in {t?.Code}: {ex.Message}"); }
        }
        db.SaveChanges();
        return string.Join(" | ", lines);
    }
}

public static class ApprovalWatch
{
    public const string KeyPrefix = "act:stale:";

    static string D(DateTime d) => d.ToString("d. M. yyyy");
    public static string Days(int n) => n == 1 ? "day" : "days";

    public static (DateTime Since, DateTime LastAsk) Waiting(AppDatabase db, Case p)
    {
        var pid = p.Id;
        var events = db.CaseEventSet.Where(e => e.Case.Id == pid).ToList();
        var since = events.Where(e => e.Kind != null && e.Kind.Id == CaseEventKind.STATE.Id && e.To == "SENT").Select(e => (DateTime?)e.CreatedDate).Max() ?? p.CreatedDate;
        var asked = events.Where(e => e.Kind != null && e.Kind.Id == CaseEventKind.APPROVAL_SENT.Id && e.CreatedDate >= since.AddMinutes(-5)).Select(e => (DateTime?)e.CreatedDate).Max();
        return (since, asked.HasValue && asked.Value > since ? asked.Value : since);
    }

    public static WorkItemInbox.Spec Stale(AppDatabase db, Case p, DateTime now)
    {
        if (p == null || p.Status != CaseStatus.SENT || WorkItemInbox.IsInternal(p) || !TenantModules.On(db, p, TenantModule.Billing)) return null;
        var tenant = p.Tenant;
        var limit = TenantModules.ApprovalStaleDays(tenant);
        var (since, lastAsk) = Waiting(db, p);
        if ((now - lastAsk).TotalDays <= limit) return null;

        var days = Math.Max(1, (int)(now.Date - since.Date).TotalDays);
        var contact = p.ApprovalContact == null ? "" : $" ({p.ApprovalContact.Name}{(string.IsNullOrWhiteSpace(p.ApprovalContact.Email) ? "" : ", " + p.ApprovalContact.Email)})";
        var reminded = lastAsk > since.AddMinutes(5) ? $", last reminded {Lang.Date(false, lastAsk)}" : "";
        return new WorkItemInbox.Spec
        {
            Key = $"{KeyPrefix}{p.Id}:{lastAsk:yyyyMMdd}",
            Kind = WorkItemKind.APPROVAL_STALE,
            Severity = days > 2 * limit ? Severity.CRITICAL : Severity.WARNING,
            Title = $"Approval waiting {days} days – remind the customer, or cancel the project",
            Body = ($"{WorkItemInbox.ProjectLabel(p)}: sent for approval {Lang.Date(false, since)}{contact}{reminded}; estimate {p.EstimatedHours:0.##} h. The alert comes after {limit} days (Settings › Modules). "
                     + "Remind the customer (sends the approval again), or cancel the project with a reason. It resolves itself when the project is approved or cancelled."),
            Project = p, Assignee = p.Owner, Tenant = p.Tenant, Due = now.Date,
        };
    }

    public static int ResolveAll(AppDatabase db, Case p, string why)
    {
        if (p == null) return 0;
        var prefix = KeyPrefix + p.Id + ":";
        var open = WorkItemState.OPEN;
        var items = db.WorkItemSet.Where(x => x.State == open && x.Key.StartsWith(prefix)).ToList();
        foreach (var item in items)
        {
            item.State = WorkItemState.DONE;
            item.Reason = "resolved: " + why;
            item.ClosedAt = DateTime.Now;
            item.ClosedBy = WorkItemInbox.SystemCloser;
        }
        return items.Count;
    }

    public static void AfterState(AppDatabase db, Case p, CaseStatus previous)
    {
        if (p == null || previous == null || previous.Id != CaseStatus.SENT.Id || p.Status == CaseStatus.SENT) return;
        ResolveAll(db, p, "the project is " + p.Status?.Name);
    }

    public static string Remind(AppDatabase db, IBusinessContext ctx, WorkItem item)
    {
        var p = item?.Case ?? throw new BusinessException("The item has no project.");

        if (!WorkItemInbox.CanAct(db, ctx, item)) throw new BusinessException("This item is not yours.");
        if (!Access.CanWrite(db, ctx)) throw new BusinessException("You cannot change data in this company.");
        if (p.Status != CaseStatus.SENT) throw new BusinessException("The project no longer waits for approval.");

        if (ProductApprovals.Pending(db, p) != null)
        {
            var again = ProductApprovals.Remind(db, p);
            ResolveAll(db, p, "the recipient was reminded");
            return again;
        }
        if (!Approval.IsInternal(Approval.ModeOf(p))) Access.Require(ctx, db, Permission.OfferSend);
        Approval.Send(db, p, true);
        ResolveAll(db, p, "the customer was reminded");
        App.Log.Info($"[Expert] {p.Name}: approval reminded by {ctx?.User?.Name}.");
        return "The approval was sent to the customer again.";
    }

    public static string Cancel(AppDatabase db, IBusinessContext ctx, WorkItem item, string reason)
    {
        var p = item?.Case ?? throw new BusinessException("The item has no project.");

        if (!WorkItemInbox.CanAct(db, ctx, item)) throw new BusinessException("This item is not yours.");
        if (!Access.CanWrite(db, ctx) || !(TenantContext.IsTechnical(ctx) || Access.IsManager(db, ctx) || (p.Owner != null && p.Owner.Account == ctx.User)))
            throw new BusinessException("Only the project owner or a manager cancels the project.");
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Say why the project is cancelled.");
        if (p.Status != CaseStatus.SENT) throw new BusinessException("The project no longer waits for approval.");

        SystemState.Mark(p);
        if (!p.CanChangeState(CaseStatus.CANCELED)) throw new BusinessException("The project cannot be cancelled now.");
        p.ReasonCanceled = reason.Trim();
        p.Status = CaseStatus.CANCELED;
        ResolveAll(db, p, "the project is cancelled");
        App.Log.Info($"[Expert] {p.Name}: cancelled from the approval alert by {ctx?.User?.Name}: {reason.Trim()}");
        return "The project is cancelled.";
    }
}
