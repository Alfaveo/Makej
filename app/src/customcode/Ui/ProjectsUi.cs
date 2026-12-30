namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class ProjectsUi
{
    static bool Cs => false;
    static string L(string en, string cs) => en;

    public static string EventReason(string reason) =>
        reason == "assigned by the rules of the tenant" ? "assigned by the company's rules" : reason;

    public static string PortfolioTitle(AppDatabase db, IBusinessContext ctx) => "Projects";

    public static string D(DateTime? d) => Lang.Date(d);

    public static string Join(params string[] parts) =>
        string.Join(" · ", (parts ?? Array.Empty<string>()).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));

    static string Days(long? n) => n.HasValue ? "slack " + n.Value + " d" : "";

    public static string CaseSubtitle(AppDatabase db, IBusinessContext ctx, Case c) =>
        c == null ? "" : Join(c.Number, CaseLabels.State(db, ctx, c), CaseUi.Subtitle(c));

    public static string CaseEditSubtitle(AppDatabase db, IBusinessContext ctx, Case c) =>
        c == null ? "" : Join(c.Number, TenantModules.SimpleOnCurrent(db, ctx) ? "" : c.Company?.Name, c.Product?.Name);

    public static string CaseFacts(Case c)
    {
        if (c == null) return "";
        var rating = c.CustomerRating > 0
            ? "rating " + c.CustomerRating.ToString("0.#") + (string.IsNullOrWhiteSpace(c.CustomerRatingNote) ? "" : " (" + c.CustomerRatingNote.Trim() + ")")
            : "";

        var hours = TenantModules.On(c.Tenant, TenantModule.Time) ? "Actual " + c.ActualHours.ToString("0.#") + " h" : "";
        return Join(hours,
            c.ActualStart.HasValue ? "started " + D(c.ActualStart) : "",
            c.ActualFinish.HasValue ? "finished " + D(c.ActualFinish) : "",
            c.WaitingForCustomerSince.HasValue ? "waits for the customer since " + D(c.WaitingForCustomerSince) : "",
            rating);
    }

    public static Company OwnCompany(AppDatabase db, IBusinessContext ctx) =>
        Scope.Providers(db, ctx, db.CompanySet).OrderBy(x => x.Name).FirstOrDefault();

    public const string DefaultProductName = "Projekty";

    public static Product EnsureDefaultProduct(AppDatabase db, Tenant tenant)
    {
        if (tenant == null) return null!;
        if (TenantModules.On(tenant, TenantModule.Time) || TenantModules.On(tenant, TenantModule.Helpdesk) || TenantModules.On(tenant, TenantModule.Billing)) return null!;
        var tid = tenant.Id;
        var own = db.CompanySet.Where(c => c.Tenant != null && c.Tenant.Id == tid && c.ServiceProvider).OrderBy(c => c.Name).FirstOrDefault();
        if (own == null) return null!;
        var oid = own.Id;
        var existing = db.ProductSet.FirstOrDefault(p => p.Company != null && p.Company.Id == oid && p.Name == DefaultProductName);
        if (existing != null) return existing;
        return db.ProductSet.Add(new Product
        {
            Tenant = tenant,
            Name = DefaultProductName,
            Company = own,
            AppStatus = AppStatus.ACTIVE,
            Owner = FlowErpResolver.DefaultOwner(db, tenant),
            Description = "The default product for the company's projects.",
        });
    }

    public static Product DefaultProduct(AppDatabase db, IBusinessContext ctx)
    {
        if (!TenantModules.SimpleOnCurrent(db, ctx)) return null!;
        var own = OwnCompany(db, ctx);
        if (own == null) return null!;
        var id = own.Id;
        var tenant = TenantContext.Current(db, ctx);
        if (tenant == null) return null!;

        return Scope.TenantApplications(db, tenant, db.ProductSet)
            .Where(p => p.Company != null && p.Company.Id == id && p.Name == DefaultProductName)
            .FirstOrDefault()!;
    }

    public static string InboxClosed(WorkItem w)
    {
        if (w?.ClosedAt == null) return "";
        var cs = false;
        var text = ("Closed ") + Lang.Date(cs, w.ClosedAt.Value);
        if (!string.IsNullOrWhiteSpace(w.ClosedBy)) text += (" by ") + w.ClosedBy.Trim() + ("");
        if (!string.IsNullOrWhiteSpace(w.Reason)) text += ": " + w.Reason.Trim();
        return text;
    }

    public static string ProductSubtitle(Product p) =>
        p == null ? "" : Join(p.Company?.Name, p.Owner?.Name);

    public static string ProductSubtitleFull(Product p) =>
        p == null ? "" : Join(p.Company?.Name, p.Owner?.Name, p.AppStatus?.Name);

    public static string AttachmentSubtitle(Attachment a) =>
        a == null ? "" : Join(a.Company?.Name, a.Product?.Name, a.Case?.Name);

    public static string WorkItemSubtitle(WorkItem w)
    {
        if (w == null) return "";
        if (!WorkItems.IsWork(w)) return Join(w.Kind?.Name, w.State?.Name, w.Case?.Name, D(w.DueDate));

        var shifted = w.DueDate.HasValue && w.OriginalDueDate.HasValue && w.OriginalDueDate.Value.Date != w.DueDate.Value.Date
            ? "originally due " + D(w.OriginalDueDate) : "";
        return Join(w.Case?.Name, shifted, Days(w.SlackDays));
    }

    public static string CaseFoundSubtitle(Case c) =>
        c == null ? "" : Join(c.Number, c.Company?.Name, c.Status?.Name, c.Owner?.Name, D(c.EstimatedFinish));

    public static string WorkItemFoundSubtitle(WorkItem w) =>
        w == null ? "" : Join(w.Code, w.State?.Name, w.Case?.Name, w.Assignee?.Name, D(w.DueDate));

    public static bool WorkItemLate(WorkItem w) =>
        w != null && WorkItems.IsWork(w) && WorkItems.IsOpen(w) && w.DueDate.HasValue && w.DueDate.Value.Date < DateTime.Today;

    public static string WaitingStrip(WorkItem w)
    {
        var t = TasksPage.Waiting(w);
        return t == "" ? "" : "Waits for " + t;
    }

    public static string ProjectOf(Case c) => c?.Name ?? "";

    public static void OrderNewMilestone(AppDatabase db, Milestone m)
    {
        if (m == null || m.Order != 0 || m.Case == null) return;
        var cid = m.Case.Id;
        var id = m.Id;
        var max = db.MilestoneSet.Where(x => x.Case.Id == cid && x.Id != id).Select(x => (long?)x.Order).Max();
        m.Order = (max ?? 0) + 1;
    }

    public static string MilestoneSubtitle(Milestone m)
    {
        if (m == null) return "";
        var state = m.CancelledAt.HasValue ? "cancelled " + D(m.CancelledAt)
            : m.ReachedAt.HasValue ? "reached " + D(m.ReachedAt) + (string.IsNullOrWhiteSpace(m.ReachedBy) ? "" : " (" + m.ReachedBy.Trim() + ")")
            : "";
        var open = !m.CancelledAt.HasValue && !m.ReachedAt.HasValue;
        return Join(m.Case?.Name, m.Kind?.Name,
            m.DueDate.HasValue ? "due " + D(m.DueDate) : "",
            open && m.Forecast.HasValue ? "forecast " + D(m.Forecast) : "",
            open ? Days(m.SlackDays) : "", state);
    }

    public static string MilestoneReached(Milestone m) =>
        m == null || !m.ReachedAt.HasValue ? "" : "Reached " + D(m.ReachedAt) + (string.IsNullOrWhiteSpace(m.ReachedBy) ? "" : " (" + m.ReachedBy.Trim() + ")");

    public static bool MilestoneLate(Milestone m) =>
        m != null && !m.ReachedAt.HasValue && !m.CancelledAt.HasValue && m.DueDate.HasValue
        && (m.DueDate.Value.Date < DateTime.Today || (m.Forecast.HasValue && m.Forecast.Value.Date > m.DueDate.Value.Date));

    public static string MeetingSubtitle(Meeting m) =>
        m == null ? "" : Join(Lang.Stamp(m.Date), MeetingCases.Label(m),
            m.DigestedAt.HasValue ? "processed by AI " + D(m.DigestedAt) : "");

    public static string ProposalSubtitle(Proposal p) =>
        p == null ? "" : Join(p.Kind?.Name, p.State?.Name, p.Case?.Name, p.Meeting == null ? "" : "from " + p.Meeting.Name);

    public static string ProposalDecision(Proposal p)
    {
        if (p == null || p.State == null || p.State == ProposalState.PROPOSED) return "";
        var text = "Decided" + (string.IsNullOrWhiteSpace(p.DecidedBy) ? "" : " " + p.DecidedBy.Trim())
            + (p.DecidedAt.HasValue ? " " + D(p.DecidedAt) : "");
        return string.IsNullOrWhiteSpace(p.Reason) ? text : text + ": " + p.Reason.Trim();
    }

    public static string ProposalQuote(Proposal p)
    {
        if (p == null || string.IsNullOrWhiteSpace(p.Quote)) return "";

        var q = ("“" + p.Quote.Trim() + "”");
        var at = (p.QuoteAt ?? "").Trim().Trim('[', ']').Trim();
        return at == "" ? q : q + " (" + at + ")";
    }

    public static string RiskSubtitle(Risk r) =>
        r == null ? "" : Join(r.Case?.Name, r.Level?.Name, r.State?.Name, r.Source);

    public static string DocumentSubtitle(CaseDocument d)
    {
        if (d == null) return "";
        var period = d.PeriodFrom.HasValue || d.PeriodTo.HasValue ? (D(d.PeriodFrom) + " – " + D(d.PeriodTo)).Trim(' ', '–') : "";
        var sent = d.SentAt.HasValue ? "sent " + D(d.SentAt) + (string.IsNullOrWhiteSpace(d.SentTo) ? "" : " to " + d.SentTo.Trim())
            + (string.IsNullOrWhiteSpace(d.SentCc) ? "" : ", cc: " + d.SentCc.Trim()) : "";

        var meeting = d.Meeting == null ? "" : "meeting " + MeetingMinutes.OptionLabel(d.Meeting);
        return Join(d.Number, d.Case?.Name, meeting, period, d.Template?.Name, sent);
    }

    public static string ActionWeekSubtitle(ActionWeek w) =>
        w == null ? "" : Join(w.Case?.Name, D(w.Date));

    public static string ChangeState(AppDatabase db, IBusinessContext ctx, Case c, CaseStatus to)
    {

        if (c == null || to == null) throw new BusinessException("No project or state.");
        if (!Access.LeadsProject(db, ctx, c))
            throw new BusinessException("Only the project's leader, its deputy or a manager of the company changes the state of the project.");
        if (c.Status == to) return "The project is in this state already.";
        if (!c.CanChangeState(to)) throw new BusinessException("The project cannot change to this state now.");
        c.Status = to;
        db.SaveChanges();
        return to == CaseStatus.RESOLVED ? "The project is finished."
            : to == CaseStatus.CANCELED ? "The project is cancelled."
            : "The project is open again.";
    }
}
