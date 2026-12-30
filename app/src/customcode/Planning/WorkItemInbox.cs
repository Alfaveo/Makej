namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

public partial class WorkItem : ITenantOwned { }

public static class WorkItemInbox
{
    public const string SourceSystem = "SYSTEM";
    public const string SourceAi = "AI";
    public const string SourceHuman = "HUMAN";
    public const string AiNoteMarker = "\n\nAI note: ";

    public static WorkItemKind[] OverKinds => new[] { WorkItemKind.ESTIMATE_100, WorkItemKind.OVER_ESTIMATE };

    public static WorkItemKind[] RetiredKinds => new[] { WorkItemKind.PLAN_CONFLICT, WorkItemKind.PLAN_OVERLOAD, WorkItemKind.PLAN_NO_DATE,
        WorkItemKind.PLAN_PROPOSAL, WorkItemKind.TRIAGE_REVIEW, WorkItemKind.HOURS_100, WorkItemKind.HOURS_OVER };
    public const string RetiredKeyPrefix = "mm:";

    public static readonly DateTime Cutoff = new DateTime(2026, 10, 1);

    public static bool IsInternal(Case p) => (p?.Company != null && p.Company.ServiceProvider) || Billing.IsInternal(p);

    public static DateTime LastTouch(AppDatabase db, Case p)
    {
        var pid = p.Id;
        var last = db.ActivitySet.Where(a => a.Case.Id == pid).Select(a => (DateTime?)a.DateStart).Max();
        return last.HasValue && last.Value > p.CreatedDate ? last.Value : p.CreatedDate;
    }

    public static bool IsLive(Case p) =>
        p.Status == CaseStatus.NEW || p.Status == CaseStatus.SENT || p.Status == CaseStatus.OPEN || p.Status == CaseStatus.TESTING;

    public sealed class Spec
    {
        public string Key = "";
        public WorkItemKind Kind;
        public string Title = "";
        public string Body = "";
        public Case Project;
        public Product Application;
        public Company Company;
        public Employee Assignee;
        public DateTime? Due;
        public string Source = SourceSystem;

        public Severity Severity;
        public Tenant Tenant;
        public MailCommunication Mail;
        public string SenderEmail = "";
        public string Subject = "";
        public string Message = "";

        public bool Reopen;

        public string LegacyKey;
    }

    public static WorkItem Raise(AppDatabase db, Spec s, out bool created)
    {
        created = false;
        var key = s.Key ?? "";
        var rows = key == "" ? new List<WorkItem>() : db.WorkItemSet.Where(x => x.Key == key).ToList();
        var legacy = s.LegacyKey ?? "";
        if (rows.Count == 0 && legacy != "" && legacy != key)
        {
            rows = db.WorkItemSet.Where(x => x.Key == legacy).ToList();
            foreach (var x in rows) x.Key = key;
        }
        var open = rows.FirstOrDefault(x => x.State == WorkItemState.OPEN);
        if (open == null && rows.Count > 0 && !s.Reopen)
        {

            if (rows.Any(x => x.ClosedBy != SystemCloser)) return null;
            open = rows.OrderByDescending(x => x.ClosedAt).First();
            open.State = WorkItemState.OPEN;
            open.Reason = "";
            open.ClosedAt = null;
            open.ClosedBy = "";
        }
        var application = s.Application ?? s.Project?.Product;
        var company = s.Company ?? s.Project?.Company ?? application?.Company;
        if (open != null)
        {
            open.Title = s.Title ?? "";

            if (!string.IsNullOrEmpty(s.Body))
            {
                var note = (open.Body ?? "").IndexOf(AiNoteMarker, StringComparison.Ordinal);
                open.Body = s.Body + (note >= 0 ? open.Body.Substring(note) : "");
            }
            open.DueDate = s.Due;
            if (s.Assignee != null) open.Assignee = s.Assignee;
            if (s.Severity != null) open.Severity = s.Severity;
            return open;
        }
        created = true;

        var assignee = s.Assignee ?? (s.Kind == WorkItemKind.UNASSIGNED_REQUEST && company != null ? SupportOf(db, new[] { company }) : null);
        return db.WorkItemSet.Add(new WorkItem
        {
            Key = key,
            Kind = s.Kind,
            State = WorkItemState.OPEN,
            Title = s.Title ?? "",
            Body = s.Body ?? "",
            Source = s.Source ?? SourceSystem,
            Case = s.Project,
            Product = application,
            Company = company,
            Assignee = assignee,
            DueDate = s.Due,
            Severity = s.Severity ?? Severity.INFO,
            Priority = Priority.NONE,
            WaitingKind = WaitingKind.NONE,
            Tenant = s.Tenant ?? s.Project?.Tenant ?? application?.Tenant ?? company?.Tenant,
            Mail = s.Mail,
            SenderEmail = s.SenderEmail ?? "",
            Subject = s.Subject ?? "",
            Message = s.Message ?? "",
            Reason = "",
            ClosedBy = "",
        });
    }

    public static WorkItem Raise(AppDatabase db, Spec s) => Raise(db, s, out _);

    public const string SystemCloser = "Makej";

    public static bool Resolve(AppDatabase db, string key, string why)
    {
        var item = db.WorkItemSet.Where(x => x.Key == key && x.State == WorkItemState.OPEN).ToList().FirstOrDefault();
        if (item == null) return false;
        item.State = WorkItemState.DONE;
        item.Reason = "resolved: " + why;
        item.ClosedAt = DateTime.Now;
        item.ClosedBy = SystemCloser;
        return true;
    }

    public static void Close(AppDatabase db, IBusinessContext ctx, WorkItem item, bool done, string reason)
    {
        if (item == null) throw new BusinessException("No inbox item.");
        if (item.State != WorkItemState.OPEN) throw new BusinessException($"The item is {item.State?.Name} already.");
        if (!done && string.IsNullOrWhiteSpace(reason)) throw new BusinessException("Say why the item is dismissed.");
        if (ctx != null && !CanAct(db, ctx, item)) throw new BusinessException("This item is not yours to close.");

        if (done && item.Kind == WorkItemKind.TIME_MONTH_CONFIRM) MonthClose.OnDone(db, ctx, item);
        item.State = done ? WorkItemState.DONE : WorkItemState.DISMISSED;
        item.Reason = (reason ?? "").Trim();
        item.ClosedAt = DateTime.Now;
        item.ClosedBy = ctx?.User?.Name ?? "Makej";
        App.Log.Info($"[Inbox] {item.Kind?.Code} '{item.Title}' {(done ? "done" : "dismissed")} by {item.ClosedBy}: {item.Reason}");
    }

    public static bool CanReach(AppDatabase db, IBusinessContext ctx, WorkItem item)
    {
        if (item == null || ctx?.User == null) return false;
        if (TenantContext.IsTechnical(ctx)) return true;
        var id = item.Id;
        return Visible(db, ctx, db.WorkItemSet).Any(x => x.Id == id) || IsMineElsewhere(db, ctx, item);
    }

    public static bool CanAct(AppDatabase db, IBusinessContext ctx, WorkItem item)
    {
        if (!CanReach(db, ctx, item)) return false;
        if (TenantContext.IsTechnical(ctx)) return true;
        if (Scope.InCurrentTenant(db, ctx, item)) return Access.CanWrite(db, ctx);
        var role = TenantContext.Membership(db, ctx, item.Tenant)?.Role;
        return role != null && role != TenantRole.READONLY && role != TenantRole.CUSTOMER;
    }

    private static bool IsMineElsewhere(AppDatabase db, IBusinessContext ctx, WorkItem item) =>
        item.Tenant != null && item.Assignee != null && item.Assignee.Account == ctx.User && TenantContext.IsMember(db, ctx.User, item.Tenant)
        && TenantContext.Membership(db, ctx, item.Tenant)?.Role != TenantRole.CUSTOMER;

    public static bool CanSee(AppDatabase db, IBusinessContext ctx, WorkItem item)
    {
        if (item == null || ctx?.User == null) return false;
        var id = item.Id;
        return Visible(db, ctx, db.WorkItemSet).Any(x => x.Id == id);
    }

    public static bool CanOpen(AppDatabase db, IBusinessContext ctx, WorkItem item)
    {
        if (item == null || ctx?.User == null) return false;
        if (TenantContext.IsTechnical(ctx)) return true;
        var id = item.Id;
        if (Visible(db, ctx, db.WorkItemSet).Any(x => x.Id == id)) return true;
        if (!IsMineElsewhere(db, ctx, item)) return false;
        TenantContext.OpenIn(db, ctx, item.Tenant);
        return true;
    }

    public static IQueryable<WorkItem> InTenant(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set)
    {
        if (TenantContext.IsTechnical(ctx) && TenantContext.PayloadOf(ctx) == null) return set;
        var tenant = TenantContext.Current(db, ctx);
        if (tenant == null || (!TenantContext.IsTechnical(ctx) && TenantContext.Membership(db, ctx, tenant) == null)) return set.Where(x => false);

        if (Access.IsCustomer(db, ctx)) return set.Where(x => false);
        return set.Where(x => x.Tenant == tenant);
    }

    public static IQueryable<WorkItem> Visible(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set)
    {
        var q = InTenant(db, ctx, set);
        if (TenantContext.IsTechnical(ctx)) return q;
        var user = ctx.User;
        var projectIds = Scope.Projects(db, ctx, db.CaseSet).Select(p => p.Id).ToList();
        var desk = IsDesk(db, ctx);
        var manager = Access.IsManager(db, ctx);
        var unassigned = WorkItemKind.UNASSIGNED_REQUEST;
        return q.Where(x => (x.Assignee != null && x.Assignee.Account == user)
            || (x.Case != null && projectIds.Contains(x.Case.Id))
            || (desk && x.Kind == unassigned && (manager || x.Assignee == null))
            || (manager && x.Case == null && x.Kind != unassigned));
    }

    public static IQueryable<WorkItem> Open(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set)
    {
        var work = WorkItemKind.WORK;
        return Visible(db, ctx, set).Where(x => x.State == WorkItemState.OPEN && x.Kind != work);
    }

    public static IQueryable<WorkItem> Mine(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set)
    {
        var user = ctx.User;
        var open = WorkItemState.OPEN;
        if (TenantContext.IsTechnical(ctx))
            return Open(db, ctx, set).Where(x => x.Assignee != null && x.Assignee.Account == user).OrderBy(x => x.DueDate);
        var ids = Scope.MyTenantIds(db, user);
        var q = set.Where(x => ids.Contains(x.Tenant.Id));
        var work = WorkItemKind.WORK;
        return q.Where(x => x.State == open && x.Kind != work && x.Assignee != null && x.Assignee.Account == user).OrderBy(x => x.DueDate);
    }

    public static List<WorkItem> MineToResolve(AppDatabase db, IBusinessContext ctx) =>
        Mine(db, ctx, db.WorkItemSet).ToList().Where(w => CanAct(db, ctx, w)).ToList();

    public static IQueryable<WorkItem> Team(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set)
    {
        var user = ctx.User;
        var unassigned = WorkItemKind.UNASSIGNED_REQUEST;
        return Open(db, ctx, set).Where(x => (x.Assignee == null || x.Assignee.Account != user) && x.Kind != unassigned).OrderBy(x => x.DueDate);
    }

    public static IQueryable<WorkItem> Unassigned(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set)
    {
        var unassigned = WorkItemKind.UNASSIGNED_REQUEST;
        return Open(db, ctx, set).Where(x => x.Kind == unassigned).OrderBy(x => x.CreatedDate);
    }

    public static IQueryable<Employee> TeamPeople(AppDatabase db, IBusinessContext ctx, IQueryable<Employee> set)
    {
        var ids = Team(db, ctx, db.WorkItemSet).Where(x => x.Assignee != null).Select(x => x.Assignee.Id).Distinct().ToList();
        return set.Where(e => ids.Contains(e.Id)).OrderBy(e => e.Name);
    }

    public static WorkItem RequestOf(AppDatabase db, MailCommunication mail)
    {
        if (mail == null) return null;
        var mid = mail.Id;
        var unassigned = WorkItemKind.UNASSIGNED_REQUEST;
        var open = WorkItemState.OPEN;
        return db.WorkItemSet.Where(x => x.Mail.Id == mid && x.Kind == unassigned && x.State == open).OrderByDescending(x => x.CreatedDate).FirstOrDefault();
    }

    public static bool IsDesk(AppDatabase db, IBusinessContext ctx) =>
        ctx?.User != null && (ctx.User.HasClaim(App.Security.Claims.Support) || Access.IsManager(db, ctx)) && Access.CanWrite(db, ctx) && !Access.IsExternal(db, ctx);

    public static Employee SupportOf(AppDatabase db, IEnumerable<Company> companies)
    {
        var list = (companies ?? Enumerable.Empty<Company>()).Where(c => c != null).GroupBy(c => c.Id).Select(g => g.First()).ToList();
        if (list.Count == 0) return null;
        var ids = list.Select(c => c.Id).ToList();
        var closed = AppStatus.CLOSED;
        var apps = db.ProductSet.Where(a => ids.Contains(a.Company.Id) && a.AppStatus != closed).ToList();
        var people = apps.SelectMany(a => new[] { a.Owner, a.BackupOwner })
            .Where(e => e != null && e.Status == EmployeeStatus.ACTIVE && e.Account != null && e.Account.HasClaim(App.Security.Claims.Support))
            .GroupBy(e => e.Id).Select(g => g.First())
            .Where(e => list.Any(c => TenantContext.IsMember(db, e.Account, c.Tenant)))
            .ToList();
        return people.Count == 1 ? people[0] : null;
    }

    public static string RefreshAll(AppDatabase db, DateTime now)
    {
        var lines = new List<string>();
        foreach (var t in db.TenantSet.Where(t => t.Active).OrderBy(t => t.Code).ToList())
        {
            try { lines.Add($"{t.Code}: " + Refresh(db, t, now)); }
            catch (Exception ex) { App.Log.Error($"[Inbox] {t.Code}: the refresh failed", ex); lines.Add($"{t.Code}: {ex.Message}"); }
        }
        return string.Join(" | ", lines);
    }

    public static string Refresh(AppDatabase db, Tenant tenant, DateTime now)
    {
        if (tenant == null) return "Inbox: no tenant.";
        RetireObsolete(db, now);
        var openItems = Scope.TenantWorkItems(db, tenant, db.WorkItemSet).Where(x => x.State == WorkItemState.OPEN && x.Case != null).ToList();

        var withItems = openItems.Select(x => x.Case.Id).Distinct().ToList();
        var projects = Scope.TenantProjects(db, tenant, db.CaseSet)
            .Where(p => (p.Status != CaseStatus.CANCELED && p.Status != CaseStatus.REJECTED) || withItems.Contains(p.Id))
            .ToList();
        int raised = 0, resolved = 0;
        foreach (var p in projects)
        {
            var wanted = new Dictionary<string, Spec>();
            foreach (var s in Derive(db, p, now)) wanted[s.Key] = s;
            foreach (var s in wanted.Values)
            {
                var item = Raise(db, s, out var created);
                if (created)
                {
                    raised++;
                    if (s.Kind == WorkItemKind.SLA_AT_RISK) AiNote(db, item, p, "SLA_AT_RISK", now);
                    if (s.Kind == WorkItemKind.ESTIMATE_100) AiNote(db, item, p, "ESTIMATE_100", now);
                }
            }
            var pid = p.Id;
            foreach (var item in openItems.Where(x => x.Case != null && x.Case.Id == pid && IsDerived(x.Key) && !wanted.ContainsKey(x.Key)))
            {
                item.State = WorkItemState.DONE;
                item.Reason = "resolved: " + (Sla.IsOpen(p) ? "no longer needed" : "the project is " + p.Status?.Name);
                item.ClosedAt = now;
                item.ClosedBy = SystemCloser;
                resolved++;
            }
        }
        db.SaveChanges();
        return $"Inbox: {raised} raised, {resolved} resolved over {projects.Count} project(s).";
    }

    public static int RetireObsolete(AppDatabase db, DateTime now)
    {
        var kinds = RetiredKinds;
        var prefix = RetiredKeyPrefix;
        var items = db.WorkItemSet.Where(x => x.State == WorkItemState.OPEN && (kinds.Contains(x.Kind) || x.Key.StartsWith(prefix))).ToList();
        foreach (var item in items)
        {
            item.State = WorkItemState.DISMISSED;
            item.Reason = "Retired notification";
            item.ClosedAt = now;
            item.ClosedBy = SystemCloser;
        }
        if (items.Count > 0) App.Log.Info($"[Inbox] {items.Count} item(s) of retired kinds closed.");
        return items.Count;
    }

    private static bool IsDerived(string key) => key != null && (key.StartsWith("act:") || key.StartsWith("sla:") || key.StartsWith("est:") || key.StartsWith("wait:") || key.StartsWith("plan:"));

    public static IEnumerable<Spec> Derive(AppDatabase db, Case p, DateTime now)
    {
        var owner = p.Owner;
        var worker = p.Owner;
        var name = ProjectLabel(p);
        var st = p.Status;
        var touched = IsLive(p) ? LastTouch(db, p) : p.CreatedDate;
        var idleDays = (now - touched).TotalDays;
        var current = p.CreatedDate >= Cutoff || idleDays <= 30;
        var customerWork = !IsInternal(p);
        var band = p.BacklogBand ?? BacklogBand.LATER;
        var inFocus = band == BacklogBand.NOW || band == BacklogBand.SOON;
        var watched = customerWork ? current : inFocus;
        if (watched && st == CaseStatus.NEW && p.EstimatedHours <= 0m)
            yield return new Spec
            {
                Key = "act:estimate:" + p.Id,
                Kind = WorkItemKind.ACTION_ESTIMATE,
                Title = "Estimate: " + name,
                Project = p,
                Assignee = owner,
                Due = p.ResponseDue,
                Body = customerWork ? "The request has no estimate yet. Estimate it, then send it to the customer for approval."
                    : "The case has no estimate yet. Estimate it, then send it for approval (the product's approver) or start it."
            };

        if (customerWork && current && st == CaseStatus.NEW && p.EstimatedHours > 0m && !Approval.NotNeeded(p))
            yield return new Spec { Key = "act:send:" + p.Id, Kind = WorkItemKind.ACTION_SEND, Title = "Send for approval: " + name, Body = $"Estimate {p.EstimatedHours:0.##} h{(Billing.IsWithinSla(p) ? " within the SLA (100 % discount)" : "")}. Send it to the customer for approval (an offer in FlowERP, or Makej's approval link).", Project = p, Assignee = owner };

        if (!customerWork && inFocus && (st == CaseStatus.NEW || st == CaseStatus.SENT) && Limits.Watched(p) && p.ActualHours >= Limits.HoursBeforeApproval(p))
            yield return new Spec
            {
                Key = "act:blocked:" + p.Id,
                Kind = WorkItemKind.ACTION_SEND,
                Title = "Time blocked until approval: " + name,
                Project = p,
                Assignee = owner,
                Body = $"{p.ActualHours:0.##} h logged before approval (at most {Limits.HoursBeforeApproval(p):0.##} h): no more time until the estimate ({p.EstimatedHours:0.##} h) is approved. Send it for approval, or have it started."
            };

        if (st == CaseStatus.SENT)
            foreach (var spec in ManagementApproval.Specs(db, p)) yield return spec;
        if (st == CaseStatus.TESTING && idleDays <= 60)
        {
            if (customerWork)
                yield return new Spec { Key = "act:accept:" + p.Id, Kind = WorkItemKind.ACTION_ACCEPT, Title = "Accept the work: " + name, Body = "The project is in testing" + (p.TestingDate.HasValue ? $" since {Lang.Date(Lang.CsOf(p.Tenant), p.TestingDate.Value)}" : "") + ": the customer confirms on the request page (or record the acceptance and resolve it).", Project = p, Assignee = owner };
            else
                yield return new Spec
                {
                    Key = "act:accept:" + p.Id,
                    Kind = WorkItemKind.ACTION_ACCEPT,
                    Title = "After the release, verify and resolve: " + name,
                    Project = p,
                    Assignee = Approval.ApproverEmployee(db, p) ?? owner,
                    Body = "The work is done" + (p.TestingDate.HasValue ? $" (testing since {Lang.Date(Lang.CsOf(p.Tenant), p.TestingDate.Value)})" : "") + " and waits for the release of the product. After the release, verify it and resolve the case (or send it back to development)."
                };
        }

        if (IsLive(p) && (p.PromisedDate.HasValue ? p.PromisedDate.Value.Date < now.Date
                : band == BacklogBand.NOW && p.EstimatedFinish.HasValue && p.EstimatedFinish.Value.Date < now.Date))
        {
            var watchedDate = PromisedDates.Watched(p).Value;
            yield return new Spec
            {
                Key = "act:due:" + p.Id,
                Kind = WorkItemKind.TASK,
                Title = "Promised date passed: " + name,
                Project = p,
                Assignee = owner,
                Due = watchedDate,
                Severity = Severity.CRITICAL,
                Body = p.PromisedDate.HasValue
                    ? $"The promised date {Lang.Date(Lang.CsOf(p.Tenant), watchedDate)} has passed. Finish the case, or agree a new date with the customer and change the promised date (with the reason)."
                    : $"The end {Lang.Date(Lang.CsOf(p.Tenant), watchedDate)} has passed. Finish the case, or agree a new date and change End."
            };
        }

        if (IsLive(p) && (CaseProcesses.ProjectManagement(p) || band != BacklogBand.NOW) && !p.PromisedDate.HasValue && p.EstimatedFinish.HasValue && p.EstimatedFinish.Value.Date < now.Date)
            yield return new Spec
            {
                Key = "plan:end:" + p.Id,
                Kind = WorkItemKind.PLAN_END_PASSED,
                Title = "Planned end passed: " + name,
                Project = p,
                Assignee = owner,
                Due = now.Date.AddDays(3),
                Severity = Severity.WARNING,
                Body = $"The planned end {Lang.Date(Lang.CsOf(p.Tenant), p.EstimatedFinish.Value)} is in the past. Set a new planned end or finish the project."
            };

        if ((st == CaseStatus.OPEN || st == CaseStatus.NEW) && p.WaitingForCustomerSince.HasValue
            && Sla.AddHours(p.WaitingForCustomerSince.Value, CustomerComms.WaitingCloseDays * (Sla.BusinessDayEnd - Sla.BusinessDayStart), true) <= now)
            yield return new Spec { Key = "wait:" + p.Id, Kind = WorkItemKind.ACTION_CLOSE, Title = "No answer from the customer: " + name, Body = $"We have waited for the customer since {Lang.Date(Lang.CsOf(p.Tenant), p.WaitingForCustomerSince.Value)} (a reminder went after {CustomerComms.WaitingReminderDays} working days). Close the request, or write to the customer again.", Project = p, Assignee = worker };
        if (st == CaseStatus.OPEN)
        {

            if (customerWork && worker != null && idleDays > 7 && idleDays <= 30 && TenantModules.On(db, p, TenantModule.Time))
                yield return new Spec { Key = "act:time:" + p.Id, Kind = WorkItemKind.ACTION_REPORT_TIME, Title = "Report time: " + name, Body = $"No time was logged on this open project since {Lang.Date(Lang.CsOf(p.Tenant), touched)}. Log the work done (Log time) or close the project.", Project = p, Assignee = worker };
        }
        if (st == CaseStatus.RESOLVED && Billing.IsBillable(p) && string.IsNullOrWhiteSpace(p.FlowERPOrderID) && !p.BilledDate.HasValue && p.ActualHours > 0m
            && p.ClosedDate.HasValue && p.ClosedDate.Value >= now.AddDays(-60))
        {

            if (FlowErpApiClient.IsEnabledFor(p.Tenant) && TenantModules.On(db, p, TenantModule.Billing))
                yield return new Spec { Key = "act:invoice:" + p.Id, Kind = WorkItemKind.ACTION_INVOICE, Title = "Invoice in FlowERP: " + name, Body = $"Resolved without a FlowERP order ({p.EstimatedHours:0.##} h approved, {p.ActualHours:0.##} h worked): nobody invoices it by itself. Invoice it in FlowERP by hand, then dismiss this item.", Project = p, Assignee = owner };
        }

        if (Sla.IsOpen(p) && HelpdeskModule.IsOnFor(db, p))
        {
            var risk = Sla.AtRisk(db, p, now);
            if (risk.HasValue)
                yield return new Spec
                {
                    Key = $"sla:{risk.Value.Which}:{p.Id}",
                    Kind = WorkItemKind.SLA_AT_RISK,
                    Title = $"SLA {risk.Value.Which} {(risk.Value.Due < now ? "overdue" : "at risk")}: {name}",
                    Body = $"{Sla.Describe(p, now)}. " + (risk.Value.Which == "response" ? "Answer the customer (a support message) or accept the request." : "Resolve the request or agree a new date with the customer."),
                    Project = p,
                    Assignee = worker,
                    Due = risk.Value.Due,
                };
        }

        if ((customerWork || inFocus) && idleDays <= 30 && p.EstimatedHours > 0m && Limits.Watched(p) && (st == CaseStatus.OPEN || st == CaseStatus.TESTING))
        {
            if (p.ActualHours >= p.EstimatedHours && p.ActualHours <= p.EstimatedHours * Limits.OverEstimateFactor(p))
                yield return new Spec { Key = "est:100:" + p.Id, Kind = WorkItemKind.ESTIMATE_100, Title = "Estimate reached: " + name, Body = $"{p.ActualHours:0.##} h of {p.EstimatedHours:0.##} h estimated ({Percent(p.ActualHours, p.EstimatedHours)}). Above {Limits.OverEstimateText(p)} no more time can be logged.", Project = p, Assignee = owner };
            if (p.ActualHours > p.EstimatedHours * Limits.OverEstimateFactor(p))
                yield return new Spec { Key = "est:120:" + p.Id, Kind = WorkItemKind.OVER_ESTIMATE, Title = "Over estimate - new project for approval: " + name, Body = $"{p.ActualHours:0.##} h of {p.EstimatedHours:0.##} h ({Percent(p.ActualHours, p.EstimatedHours)}): no more time can be logged on this project. Create a follow-up project with its own estimate and send it for approval (internally or to the customer).", Project = p, Assignee = owner };
        }

        var stale = ApprovalWatch.Stale(db, p, now);
        if (stale != null) yield return stale;
    }

    public static void AiNote(AppDatabase db, WorkItem item, Case p, string promptCode, DateTime now)
    {
        if (item == null) return;
        var tenant = Scope.TenantOf(db, p);
        if (!AiService.IsConfigured(db, tenant, promptCode)) return;
        var pid = p.Id;
        var activities = db.ActivitySet.Where(a => a.Case.Id == pid).ToList().OrderByDescending(a => a.DateStart).Take(15)
            .Select(a => $"- {a.DateStart:yyyy-MM-dd} {a.Employee?.Name}: {a.Hours:0.##} h {a.Name}").ToList();
        var lastMessages = Requests.MessagesOf(db.CaseMessageSet, p).ToList().OrderByDescending(m => m.CreatedAt).Take(3)
            .Select(m => $"- {m.CreatedAt:yyyy-MM-dd HH:mm} {m.Type?.Code} {m.SentBy}: {Plain(m.Body, 400)}").ToList();
        var values = new Dictionary<string, string>
        {
            ["project"] = p.Name,
            ["number"] = p.Number ?? "",
            ["application"] = p.Product?.Name ?? "",
            ["company"] = p.Company?.Name ?? "",
            ["kind"] = p.Kind?.Code ?? "",
            ["priority"] = p.Priority?.Code ?? "",
            ["status"] = p.Status?.Code ?? "",
            ["estimate"] = p.EstimatedHours.ToString("0.##", CultureInfo.InvariantCulture),
            ["actual"] = p.ActualHours.ToString("0.##", CultureInfo.InvariantCulture),
            ["sla"] = Sla.Describe(p, now),
            ["summary"] = Plain(p.Summary, 1500),
            ["activities"] = string.Join("\n", activities),
            ["messages"] = string.Join("\n", lastMessages),
        };
        var result = AiService.Call(db, tenant, promptCode, values, p);
        if (result.Ok && !string.IsNullOrWhiteSpace(result.Text))
        {
            item.Body = (item.Body ?? "") + AiNoteMarker + result.Text.Trim();
            item.Source = SourceAi;
        }
        else if (!result.Ok && result.Configured)
            item.Body = (item.Body ?? "") + "\n\n(The AI note could not be made: " + result.Error + ")";
    }

    public static void AfterActivity(AppDatabase db, Case project, DateTime now)
    {
        if (project == null) return;
        foreach (var s in Derive(db, project, now).Where(x => x.Key.StartsWith("est:")))
        {
            var item = Raise(db, s, out var created);
            if (created && s.Kind == WorkItemKind.ESTIMATE_100) AiNote(db, item, project, "ESTIMATE_100", now);
        }
        Resolve(db, "act:time:" + project.Id, "time logged");
    }

    public static decimal RecomputeHours(AppDatabase db, Case project, decimal pending = 0m)
    {
        var pid = project.Id;
        var booked = db.ActivitySet.Where(a => a.Case.Id == pid && a.ActivityStatus != ActivityStatus.START).ToList();
        project.ActualHours = booked.Sum(a => a.Hours) + pending;
        project.ActualCost = booked.Sum(DeveloperRate.CostOf);
        return project.ActualHours;
    }

    public static Activity LogTime(AppDatabase db, IBusinessContext ctx, WorkItem item, decimal hours, string note)
    {
        if (item?.Case == null) throw new BusinessException("This item has no project to log time on.");
        if (hours <= 0m || hours > 24m) throw new BusinessException("Log between 0 and 24 hours.");
        if (!CanAct(db, ctx, item)) throw new BusinessException("This item is not yours.");

        var whyNot = ActivityRules.WhyNotAdd(db, ctx, item.Case);
        if (whyNot != null) throw new BusinessException(whyNot);
        var employee = TenantContext.EmployeeOf(db, ctx) ?? throw new BusinessException("Your account has no person in Makej. Ask an administrator to create one.");
        return LogTimeAs(db, employee, item.Case, hours, note, item, checkLimit: !MyDayFocus.Full(db, ctx));
    }

    public static Activity LogTimeAs(AppDatabase db, Employee employee, Case project, decimal hours, string note, WorkItem item = null, bool checkLimit = true)
    {
        var actual = RecomputeHours(db, project);

        if (checkLimit && !DbHelper.IsWithinHoursLimit(project))
            throw new BusinessException(project.Status == CaseStatus.NEW || project.Status == CaseStatus.SENT
                ? $"The project is not approved and has {actual:0.##} h already (at most {Limits.HoursBeforeApproval(project):0.##} h before approval)."
                : $"Over {Limits.OverEstimateText(project)} of the estimate ({actual:0.##} h of {project.EstimatedHours:0.##} h): no more time on this project - create a follow-up project for approval.");
        var now = DateTime.Now;
        var activity = new Activity
        {
            Case = project,
            Employee = employee,
            Product = project.Product,
            Company = project.Company,
            ActivityStatus = ActivityStatus.STOP,
            Name = string.IsNullOrWhiteSpace(note) ? "Work on " + project.Name : note.Trim(),
            Week = Utils.GetWeekNumber(now),
            Hours = hours,
            DateStart = now.AddHours(-(double)hours),
            DateStop = now,
            ProjectStatus = project.Status,
            WorkItem = WorkItems.IsWork(item) ? item : null,
        };

        if (!MonthClose.MayCreate(db, activity))
            throw new BusinessException("The month is closed; time cannot be logged into it.");
        db.ActivitySet.Add(activity);
        activity.Hours = hours;
        DeveloperRate.Stamp(db, activity);
        project.ActualHours = actual + hours;
        project.ActualCost += DeveloperRate.CostOf(activity);
        if (project.ActualStart == null) project.ActualStart = now.Date;
        AfterActivity(db, project, now);
        if (item != null && item.State == WorkItemState.OPEN && item.Kind == WorkItemKind.ACTION_REPORT_TIME)
        {
            item.State = WorkItemState.DONE; item.Reason = $"{hours:0.##} h logged by {employee.Name}"; item.ClosedAt = now; item.ClosedBy = SystemCloser;
        }
        App.Log.Info($"[Inbox] {hours:0.##} h logged on {project.Name} by {employee.Name} ({project.ActualHours:0.##} h in total).");
        return activity;
    }

    public static void CustomerMessage(AppDatabase db, Case project, CaseMessage message)
    {
        Raise(db, new Spec
        {
            Key = "msg:" + project.Id,
            Kind = WorkItemKind.CUSTOMER_MESSAGE,
            Title = "Customer message: " + ProjectLabel(project),
            Body = Plain(message.Body, 1500),
            Project = project,
            Assignee = project.Owner,
            SenderEmail = message.SentBy ?? "",
            Subject = message.Subject ?? "",
            Source = SourceHuman,
            Reopen = true,
        });
    }

    public static int ResolveCustomerMessages(AppDatabase db, Case project, string why)
    {
        if (project == null) return 0;
        var pid = project.Id;
        var kind = WorkItemKind.CUSTOMER_MESSAGE;
        var items = db.WorkItemSet.Where(x => x.State == WorkItemState.OPEN && x.Kind == kind && x.Case.Id == pid).ToList()
            .Where(x => !(x.Key ?? "").StartsWith("rating:")).ToList();
        foreach (var item in items)
        {
            item.State = WorkItemState.DONE;
            item.Reason = "resolved: " + why;
            item.ClosedAt = DateTime.Now;
            item.ClosedBy = SystemCloser;
        }
        return items.Count;
    }

    public static string ProjectLabel(Case p) => string.IsNullOrWhiteSpace(p?.Number) ? (p?.Name ?? "") : $"{p.Number} {p.Name}";
    public static string Percent(decimal actual, decimal estimate) => estimate <= 0m ? "-" : $"{actual / estimate * 100m:0} %";

    public static string Plain(string html, int max)
    {
        if (string.IsNullOrEmpty(html)) return "";
        var sb = new StringBuilder();
        var inTag = false;
        foreach (var c in html) { if (c == '<') inTag = true; else if (c == '>') { inTag = false; sb.Append(' '); } else if (!inTag) sb.Append(c); }
        var text = WebUtility.HtmlDecode(sb.ToString());
        text = string.Join(" ", text.Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= max ? text : text.Substring(0, max) + "...";
    }

    private const string Ink = "#1f2937";
    private const string Muted = "#6b7280";
    private const string Red = "#b91c1c";
    private const string Amber = "#b45309";
    private const string Blue = "#2563eb";
    private const string Green = "#047857";
    private static string E(string s) => WebUtility.HtmlEncode(s ?? "");

    public const string Css = @"
.ibx{color:var(--jv-surface-primary-primaryText,#1f2937)}
.ibx .who{color:var(--jv-surface-primary-secondaryText,#6b7280);font-size:12px;margin-bottom:6px}
.ibx .empty{padding:28px 12px;text-align:center}
.ibx .big{font-size:20px;font-weight:700}
.ibx .muted{color:var(--jv-surface-primary-secondaryText,#6b7280);font-size:13px;margin-top:4px}
.ibx .head{margin:0 0 10px}
.ibx .chips{display:flex;gap:8px;flex-wrap:wrap}
.ibx .chip{display:inline-block;padding:4px 10px;border-radius:12px;border:1px solid var(--jv-component-layout-borderColor,#e5e7eb);color:var(--jv-surface-primary-secondaryText,#6b7280);font-weight:600;font-size:13px}
.ibx .chip.blue{border-color:var(--jv-link-color,#2563eb);color:var(--jv-link-color,#2563eb)}.ibx .chip.amber{border-color:#b45309;color:#b45309}
.ibx .chip.green{border-color:#047857;color:#047857}.ibx .chip.red{border-color:#b91c1c;color:#b91c1c}
.itm{white-space:pre-wrap;line-height:1.45}
.itm hr{border:none;border-top:1px solid var(--jv-component-layout-borderColor,#e5e7eb);margin:10px 0}
.itm .from{color:var(--jv-surface-primary-secondaryText,#6b7280)}
";

    public static string Html(AppDatabase db, IBusinessContext ctx)
    {
        var sb = new StringBuilder();
        sb.Append("<div class=\"ibx\">");
        sb.Append("<div class=\"who\">").Append(E(TenantContext.Describe(db, ctx))).Append("</div>");
        var mineItems = Mine(db, ctx, db.WorkItemSet).ToList();
        var mine = mineItems.Count;
        var team = Team(db, ctx, db.WorkItemSet).Count();
        var unassigned = IsDesk(db, ctx) ? Unassigned(db, ctx, db.WorkItemSet).Count() : 0;
        var overKinds = OverKinds;
        var sla = mineItems.Count(x => x.Kind != null && x.Kind.Id == WorkItemKind.SLA_AT_RISK.Id);
        var over = mineItems.Count(x => x.Kind != null && overKinds.Any(o => o.Id == x.Kind.Id));
        if (mine + team + unassigned == 0)
        {
            sb.Append("<div class=\"empty\"><div class=\"big\">").Append(E(App.Translations.InboxEmpty)).Append("</div>")
              .Append("<div class=\"muted\">").Append(E(App.Translations.InboxEmptyText)).Append("</div></div></div>");
            return sb.ToString();
        }
        var waiting = mine == 1 ? App.Translations.InboxWaiting1 : mine >= 2 && mine <= 4 ? App.Translations.InboxWaiting2 : App.Translations.InboxWaiting5;
        var hint = TenantModules.OnCurrent(db, ctx, TenantModule.Time) ? App.Translations.InboxHintTime : App.Translations.InboxHint;
        sb.Append("<div class=\"head\"><div class=\"big\">").Append(E(string.Format(waiting, mine))).Append("</div>")
          .Append("<div class=\"muted\">").Append(E(hint)).Append("</div></div>");
        sb.Append("<div class=\"chips\">");
        Chip(sb, App.Translations.InboxChipMine, mine, "blue");
        if (IsDesk(db, ctx)) Chip(sb, App.Translations.InboxChipUnassigned, unassigned, "amber");
        Chip(sb, App.Translations.InboxChipTeam, team, "green");
        if (sla > 0) Chip(sb, App.Translations.InboxChipSla, sla, "red");
        if (over > 0) Chip(sb, App.Translations.InboxChipOver, over, "red");
        sb.Append("</div></div>");
        return sb.ToString();
    }

    private static void Chip(StringBuilder sb, string label, int count, string color)
    {
        sb.Append("<span class=\"chip").Append(count > 0 ? " " + color : "").Append("\">").Append(E(label)).Append(" ").Append(count).Append("</span>");
    }

    public static List<string> BodyLines(string body) =>
        (body ?? "").Replace("\r", "").Split('\n').SelectMany(l => l.Split(" · ")).Select(l => l.Trim()).Where(l => l != "").ToList();

    public static string BodyMarkdown(string body)
    {
        var lines = BodyLines(body).Select(Md).ToList();
        return lines.Count <= 1 ? string.Join("", lines) : string.Join("\n", lines.Select(l => "- " + l));
    }

    static string Md(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s ?? "")
        {
            if ("\\`*_[]<>#|~".IndexOf(ch) >= 0) sb.Append('\\');
            sb.Append(ch);
        }
        return sb.ToString();
    }

    public static string ItemHtml(WorkItem item)
    {
        if (item == null) return "";
        var sb = new StringBuilder("<div class=\"itm\">");
        sb.Append(E(string.Join("\n", BodyLines(item.Body))));
        if (!string.IsNullOrWhiteSpace(item.Message))
            sb.Append("<hr/><div class=\"from\">")
              .Append(E((item.SenderEmail ?? "") + (string.IsNullOrWhiteSpace(item.Subject) ? "" : " - " + item.Subject))).Append("</div>")
              .Append(E(Plain(item.Message, 4000)));
        sb.Append("</div>");
        return sb.ToString();
    }
}
