namespace AppNow.Platform.Packages.Makej.ai;
using System;
using System.Collections.Generic;
using System.Linq;

public static class HelpdeskOverview
{
    static string L(string en, string cs) => Lang.L(en, cs);

    public static string Origin(AppDatabase db, Case c)
    {
        if (c == null) return "";
        switch ((c.RequestSource ?? "").ToUpperInvariant())
        {
            case "MAIL": return "E-mail";
            case "PORTAL": return "Customer page";
            case "PRODUCT": return c.Product == null ? "Product" : c.Product.Name;
            case "MANUAL": return "By hand";
            case "ERP": return "FlowERP";
            case "CLOSEVEO": return "Closeveo";
            case "MEETING": return "Meeting";
            case "AGENT": return "AI agent";
        }

        var customer = MessageType.CUSTOMER; var decision = CustomerComms.EstimateDecisionId;

        return Requests.MessagesOf(db.CaseMessageSet, c).Any(m => m.Type == customer && m.ExternalId != null && m.ExternalId != "" && m.ExternalId != decision) ? "E-mail" : "";
    }

    public static string AppAndCompany(Case c)
    {
        if (c == null) return "";
        var parts = new List<string>();
        if (c.Product != null) parts.Add(c.Product.Name);
        var company = c.Company ?? c.Product?.Company;
        if (company != null) parts.Add(company.Name);
        return string.Join(" · ", parts);
    }

    public static string Age(DateTime? since) =>
        since.HasValue ? Conversations.AgeText(DateTime.Now - since.Value, Lang.Cs) : "";

    public static IQueryable<WorkItem> New(AppDatabase db, IBusinessContext ctx)
    {

        if (!Conversations.CanOpen(db, ctx)) return Enumerable.Empty<WorkItem>().AsQueryable();
        var kind = WorkItemKind.UNASSIGNED_REQUEST; var open = WorkItemState.OPEN;
        var tenant = TenantContext.Current(db, ctx);
        if (tenant == null) return Enumerable.Empty<WorkItem>().AsQueryable();
        return Scope.TenantWorkItems(db, tenant, db.WorkItemSet).Where(w => w.Kind == kind && w.State == open)
            .OrderBy(w => w.CreatedDate).ToList().AsQueryable();
    }

    public static string NewTitle(WorkItem w) =>
        w == null ? "" : !string.IsNullOrWhiteSpace(w.Subject) ? w.Subject : (w.Title ?? w.Name ?? "");

    public static string NewFrom(WorkItem w) => w == null ? "" : (w.SenderEmail ?? w.Mail?.Sender ?? "");

    public static string NewOrigin(WorkItem w) =>
        w == null ? "" : w.Mail != null || !string.IsNullOrWhiteSpace(w.SenderEmail) ? "E-mail" : "By hand";

    public static IQueryable<Case> Resolved(AppDatabase db, IBusinessContext ctx)
    {
        if (!Conversations.CanOpen(db, ctx)) return Enumerable.Empty<Case>().AsQueryable();
        var resolved = CaseStatus.RESOLVED; var canceled = CaseStatus.CANCELED; var rejected = CaseStatus.REJECTED;
        var since = DateTime.Today.AddDays(-90); var customer = MessageType.CUSTOMER; var fresh = RequestState.NEW;

        return Scope.Projects(db, ctx, db.CaseSet)
            .Where(c => (c.Status == resolved || c.Status == canceled || c.Status == rejected)
                && db.CaseMessageSet.Any(m => (m.Case.Id == c.Id || (m.Request != null && m.Request.State != fresh && m.Request.Case.Id == c.Id)) && m.Type == customer && m.CreatedAt >= since))
            .ToList().OrderByDescending(c => c.ClosedDate ?? DateTime.MinValue).AsQueryable();
    }

    public static string ResolvedOn(Case c) => c?.ClosedDate == null ? "" : Lang.Date(c.ClosedDate);

    public static IQueryable<CaseMessage> ProjectMessages(AppDatabase db, Case c)
    {
        if (c == null) return Enumerable.Empty<CaseMessage>().AsQueryable();
        return Requests.MessagesOf(db.CaseMessageSet, c).OrderByDescending(m => m.CreatedAt).ToList().AsQueryable();
    }

    public static string MessageKind(CaseMessage m)
    {
        if (m == null || m.Type == null) return "";
        if (m.Type == MessageType.CUSTOMER) return "Customer";
        if (m.Type == MessageType.SUPPORT) return "We";
        if (m.Type == MessageType.INTERNAL) return "Shared note";
        if (m.Type == MessageType.NOTICE) return "Notice";
        return m.Type.Name;
    }

    public static string MessageFiles(AppDatabase db, CaseMessage m)
    {
        if (m == null) return "";
        var id = m.Id;
        return string.Join(", ", db.AttachmentSet.Where(a => a.ProjectMessage != null && a.ProjectMessage.Id == id).Select(a => a.Name).ToList());
    }

    public static IQueryable<Attachment> MessageAttachments(AppDatabase db, CaseMessage m)
    {
        if (m == null) return Enumerable.Empty<Attachment>().AsQueryable();
        var id = m.Id;
        return db.AttachmentSet.Where(a => a.ProjectMessage != null && a.ProjectMessage.Id == id).OrderBy(a => a.Name);
    }

    public static string NewLabel(AppDatabase db, IBusinessContext ctx) => "New" + $" ({New(db, ctx).Count() + Requests.New(db, ctx).Count()})";

    public static string ResolvedLabel => "Resolved";
}
