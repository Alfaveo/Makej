namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class AiScope
{

    private sealed class Current
    {
        public bool NoFilter;
        public bool Nothing;
        public Guid TenantId;
    }

    private static Current Resolve(AppDatabase db, IBusinessContext ctx)
    {
        if (ctx?.User == null) return new Current { Nothing = true };
        if (TenantContext.IsTechnical(ctx) && TenantContext.PayloadOf(ctx) == null)
            return new Current { NoFilter = true };
        var tenant = TenantContext.Current(db, ctx);
        if (tenant == null || (!TenantContext.IsTechnical(ctx) && TenantContext.Membership(db, ctx, tenant) == null))
            return new Current { Nothing = true };

        if (Access.IsCustomer(db, ctx)) return new Current { Nothing = true };
        return new Current { TenantId = tenant.Id };
    }

    private static List<Guid> CaseIds(AppDatabase db, IBusinessContext ctx) =>
        Scope.Projects(db, ctx, db.CaseSet).Select(c => c.Id).ToList();

    public static IQueryable<Case> Cases(AppDatabase db, IBusinessContext ctx, IQueryable<Case> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        var ids = Scope.Projects(db, ctx, db.CaseSet).Select(x => x.Id).ToList(); var nf = c.NoFilter; var t = c.TenantId;
        return set.Where(x => ids.Contains(x.Id) || (!db.CaseSet.Any(o => o.Id == x.Id) && (nf || x.Tenant.Id == t)));
    }

    public static IQueryable<Product> Products(AppDatabase db, IBusinessContext ctx, IQueryable<Product> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        var ids = Scope.Applications(db, ctx, db.ProductSet).Select(x => x.Id).ToList(); var nf = c.NoFilter; var t = c.TenantId;
        return set.Where(x => ids.Contains(x.Id) || (!db.ProductSet.Any(o => o.Id == x.Id) && (nf || x.Tenant.Id == t)));
    }

    public static IQueryable<Company> Companies(AppDatabase db, IBusinessContext ctx, IQueryable<Company> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        var ids = Scope.Companies(db, ctx, db.CompanySet).Select(x => x.Id).ToList(); var nf = c.NoFilter; var t = c.TenantId;
        return set.Where(x => ids.Contains(x.Id) || (!db.CompanySet.Any(o => o.Id == x.Id) && (nf || x.Tenant.Id == t)));
    }

    public static IQueryable<Contact> Contacts(AppDatabase db, IBusinessContext ctx, IQueryable<Contact> set)
    {
        var ids = Scope.Contacts(db, ctx, db.ContactSet).Select(x => x.Id).ToList();
        var companies = Scope.Companies(db, ctx, db.CompanySet).Select(x => x.Id).ToList();
        return set.Where(x => ids.Contains(x.Id) || (!db.ContactSet.Any(o => o.Id == x.Id) && x.Company != null && companies.Contains(x.Company.Id)));
    }

    public static IQueryable<Activity> Activities(AppDatabase db, IBusinessContext ctx, IQueryable<Activity> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        var ids = Scope.Activities(db, ctx, db.ActivitySet).Select(x => x.Id).ToList(); var nf = c.NoFilter; var t = c.TenantId;
        return set.Where(x => ids.Contains(x.Id) || (!db.ActivitySet.Any(o => o.Id == x.Id) && (nf || x.Tenant.Id == t)));
    }

    public static IQueryable<Invoice> Invoices(AppDatabase db, IBusinessContext ctx, IQueryable<Invoice> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        var ids = Scope.Invoices(db, ctx, db.InvoiceSet).Select(x => x.Id).ToList(); var nf = c.NoFilter; var t = c.TenantId;
        return set.Where(x => ids.Contains(x.Id) || (!db.InvoiceSet.Any(o => o.Id == x.Id) && (nf || x.Tenant.Id == t)));
    }

    public static IQueryable<Employee> Employees(AppDatabase db, IBusinessContext ctx, IQueryable<Employee> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        var ids = Scope.Employees(db, ctx, db.EmployeeSet).Select(x => x.Id).ToList();
        return set.Where(x => ids.Contains(x.Id) || !db.EmployeeSet.Any(o => o.Id == x.Id));
    }

    public static IQueryable<Vacation> Vacations(AppDatabase db, IBusinessContext ctx, IQueryable<Vacation> set)
    {
        var ids = Scope.Vacations(db, ctx, db.VacationSet).Select(x => x.Id).ToList();
        var people = Scope.Employees(db, ctx, db.EmployeeSet).Select(x => x.Id).ToList();
        return set.Where(x => ids.Contains(x.Id) || (!db.VacationSet.Any(o => o.Id == x.Id) && x.Employee != null && people.Contains(x.Employee.Id)));
    }

    public static IQueryable<WorkItem> Tasks(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        var ids = TaskIds(db, ctx); var nf = c.NoFilter; var t = c.TenantId;
        return set.Where(x => ids.Contains(x.Id) || (!db.WorkItemSet.Any(o => o.Id == x.Id) && (nf || x.Tenant.Id == t)));
    }

    public static IQueryable<MailCommunication> Mails(AppDatabase db, IBusinessContext ctx, IQueryable<MailCommunication> set)
    {
        var ids = Scope.MailCommunications(db, ctx, db.MailCommunicationSet).Select(x => x.Id).ToList();
        var cases = CaseIds(db, ctx);
        return set.Where(x => ids.Contains(x.Id) || (!db.MailCommunicationSet.Any(o => o.Id == x.Id) && x.Case != null && cases.Contains(x.Case.Id)));
    }

    public static IQueryable<Discipline> Disciplines(AppDatabase db, IBusinessContext ctx, IQueryable<Discipline> set)
    { var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false); if (c.NoFilter) return set; var t = c.TenantId; return set.Where(x => x.Tenant.Id == t); }

    public static IQueryable<LoadCell> LoadCells(AppDatabase db, IBusinessContext ctx, IQueryable<LoadCell> set)
    { var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false); if (c.NoFilter) return set; var t = c.TenantId; return set.Where(x => x.Tenant.Id == t); }

    public static IQueryable<TimeMonth> TimeMonths(AppDatabase db, IBusinessContext ctx, IQueryable<TimeMonth> set)
    { var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false); if (c.NoFilter) return set; var t = c.TenantId; return set.Where(x => x.Tenant.Id == t); }

    public static IQueryable<TimeMonthConfirmation> TimeMonthConfirmations(AppDatabase db, IBusinessContext ctx, IQueryable<TimeMonthConfirmation> set)
    { var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false); if (c.NoFilter) return set; var t = c.TenantId; return set.Where(x => x.TimeMonth.Tenant.Id == t); }

    public static IQueryable<Request> Requests(AppDatabase db, IBusinessContext ctx, IQueryable<Request> set)
    { var ids = Scope.Requests(db, ctx, db.RequestSet).Select(x => x.Id).ToList(); return set.Where(x => ids.Contains(x.Id)); }

    public static IQueryable<PersonalNote> PersonalNotes(AppDatabase db, IBusinessContext ctx, IQueryable<PersonalNote> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        var me = TenantContext.EmployeeOf(db, ctx); if (me == null) return set.Where(x => false);
        var eid = me.Id; var t = c.TenantId; var nf = c.NoFilter;
        return set.Where(x => x.Employee.Id == eid && (nf || x.Tenant.Id == t));
    }

    public static IQueryable<WorkItemPersonal> MyTaskMarks(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItemPersonal> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        var me = TenantContext.EmployeeOf(db, ctx); if (me == null) return set.Where(x => false);
        var eid = me.Id; var t = c.TenantId; var nf = c.NoFilter;

        return set.Where(x => x.Employee.Id == eid && (nf || x.Tenant.Id == t)
            && (x.Star || x.Watch || x.MyDueDate != null || x.Tags.Any() || x.MyNote != ""));
    }

    public static IQueryable<PersonalTag> MyTags(AppDatabase db, IBusinessContext ctx, IQueryable<PersonalTag> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        var me = TenantContext.EmployeeOf(db, ctx); if (me == null) return set.Where(x => false);
        var eid = me.Id; var t = c.TenantId; var nf = c.NoFilter;
        return set.Where(x => x.Owner.Id == eid && (nf || x.Tenant.Id == t));
    }

    public static IQueryable<LoadCell> Load(AppDatabase db, IBusinessContext ctx, IQueryable<LoadCell> set) =>
        TenantModules.OnCurrent(db, ctx, TenantModule.Plan) && Access.Can(ctx, db, Permission.CapacityView)
            ? LoadCells(db, ctx, set) : set.Where(x => false);

    public static IQueryable<Contact> ManagedContacts(AppDatabase db, IBusinessContext ctx, IQueryable<Contact> set) =>
        Contacts(db, ctx, set);

    public static IQueryable<InvoiceItem> ManagedInvoiceItems(AppDatabase db, IBusinessContext ctx, IQueryable<InvoiceItem> set) =>
        Access.IsManager(db, ctx) ? InvoiceItems(db, ctx, set) : set.Where(x => false);

    public static IQueryable<TaxItem> ManagedTaxItems(AppDatabase db, IBusinessContext ctx, IQueryable<TaxItem> set) =>
        Access.IsManager(db, ctx) ? TaxItems(db, ctx, set) : set.Where(x => false);

    public static IQueryable<DayBrief> DayBriefs(AppDatabase db, IBusinessContext ctx, IQueryable<DayBrief> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        var user = ctx.User; var all = c.NoFilter || Access.SeesAll(db, ctx); var t = c.TenantId; var nf = c.NoFilter;
        return set.Where(x => (nf || x.Tenant.Id == t) && (all || x.Employee.Account == user));
    }

    public static IQueryable<Milestone> Milestones(AppDatabase db, IBusinessContext ctx, IQueryable<Milestone> set)
    { var ids = CaseIds(db, ctx); return set.Where(x => ids.Contains(x.Case.Id)); }

    public static IQueryable<GateItem> GateItems(AppDatabase db, IBusinessContext ctx, IQueryable<GateItem> set)
    { var ids = CaseIds(db, ctx); return set.Where(x => ids.Contains(x.Milestone.Case.Id)); }

    public static IQueryable<Risk> Risks(AppDatabase db, IBusinessContext ctx, IQueryable<Risk> set)
    { var ids = CaseIds(db, ctx); return set.Where(x => ids.Contains(x.Case.Id)); }

    public static IQueryable<ActionWeek> ActionWeeks(AppDatabase db, IBusinessContext ctx, IQueryable<ActionWeek> set)
    { var ids = CaseIds(db, ctx); return set.Where(x => ids.Contains(x.Case.Id)); }

    public static IQueryable<ActionWeekRow> ActionWeekRows(AppDatabase db, IBusinessContext ctx, IQueryable<ActionWeekRow> set)
    { var ids = CaseIds(db, ctx); return set.Where(x => ids.Contains(x.Week.Case.Id)); }

    public static IQueryable<CaseDocument> CaseDocuments(AppDatabase db, IBusinessContext ctx, IQueryable<CaseDocument> set)
    {
        var ids = CaseIds(db, ctx);
        var mids = Meetings(db, ctx, db.MeetingSet).Select(m => m.Id).ToList();

        var script = MeetingScript.Kind;
        var seen = set.Where(d => d.Kind == script && d.Meeting != null).Select(d => d.Meeting).Distinct().ToList()
            .Where(m => MeetingScript.CanSee(db, ctx, m)).Select(m => m.Id).ToList();
        return set.Where(x => (x.Case != null ? ids.Contains(x.Case.Id) : (x.Meeting != null && mids.Contains(x.Meeting.Id)))
            && (x.Kind != script || (x.Meeting != null && seen.Contains(x.Meeting.Id))));
    }

    public static IQueryable<CaseEvent> CaseEvents(AppDatabase db, IBusinessContext ctx, IQueryable<CaseEvent> set)
    { var ids = CaseIds(db, ctx); return set.Where(x => ids.Contains(x.Case.Id)); }

    public static IQueryable<CaseMessage> CaseMessages(AppDatabase db, IBusinessContext ctx, IQueryable<CaseMessage> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        var ids = CaseIds(db, ctx); var ext = Access.IsExternal(db, ctx); var note = MessageType.INTERNAL; var fresh = RequestState.NEW;
        var requests = Scope.Requests(db, ctx, db.RequestSet).Select(r => r.Id).ToList();
        return set.Where(x => ((x.Case != null && ids.Contains(x.Case.Id))
                || (x.Request != null && (requests.Contains(x.Request.Id) || (x.Request.State != fresh && x.Request.Case != null && ids.Contains(x.Request.Case.Id)))))
            && (!ext || x.Type != note));
    }

    public static IQueryable<AiEvent> AiEvents(AppDatabase db, IBusinessContext ctx, IQueryable<AiEvent> set)
    { var ids = CaseIds(db, ctx); return set.Where(x => x.Case != null && ids.Contains(x.Case.Id)); }

    public static IQueryable<Meeting> Meetings(AppDatabase db, IBusinessContext ctx, IQueryable<Meeting> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        if (c.NoFilter) return set;
        return Scope.Meetings(db, ctx, set);
    }

    public static IQueryable<Proposal> Proposals(AppDatabase db, IBusinessContext ctx, IQueryable<Proposal> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        var ids = CaseIds(db, ctx); var all = c.NoFilter || (!Access.IsExternal(db, ctx) && Access.SeesAll(db, ctx));
        var t = c.TenantId; var nf = c.NoFilter;
        return set.Where(x => x.Case != null ? ids.Contains(x.Case.Id) : (all && (nf || x.Tenant.Id == t)));
    }

    public static IQueryable<TriageProposal> TriageProposals(AppDatabase db, IBusinessContext ctx, IQueryable<TriageProposal> set)
    {
        var c = Resolve(db, ctx); if (c.Nothing) return set.Where(x => false);
        var ids = CaseIds(db, ctx); var all = c.NoFilter || (!Access.IsExternal(db, ctx) && Access.SeesAll(db, ctx));
        var t = c.TenantId; var nf = c.NoFilter;
        return set.Where(x => x.Case != null ? ids.Contains(x.Case.Id) : (all && (nf || x.Tenant.Id == t)));
    }

    private static List<Guid> TaskIds(AppDatabase db, IBusinessContext ctx) =>
        WorkItemInbox.Visible(db, ctx, db.WorkItemSet).Select(w => w.Id).ToList();

    public static IQueryable<WorkItemShift> TaskShifts(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItemShift> set)
    { var ids = TaskIds(db, ctx); return set.Where(x => ids.Contains(x.WorkItem.Id)); }

    public static IQueryable<WorkItemEvent> TaskEvents(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItemEvent> set)
    { var ids = TaskIds(db, ctx); return set.Where(x => ids.Contains(x.WorkItem.Id)); }

    public static IQueryable<InvoiceItem> InvoiceItems(AppDatabase db, IBusinessContext ctx, IQueryable<InvoiceItem> set)
    { var ids = Scope.Invoices(db, ctx, db.InvoiceSet).Select(i => i.Id).ToList(); return set.Where(x => ids.Contains(x.Invoice.Id)); }

    public static IQueryable<TaxItem> TaxItems(AppDatabase db, IBusinessContext ctx, IQueryable<TaxItem> set)
    { var ids = Scope.Invoices(db, ctx, db.InvoiceSet).Select(i => i.Id).ToList(); return set.Where(x => ids.Contains(x.Invoice.Id)); }

    public static IQueryable<Attachment> Attachments(AppDatabase db, IBusinessContext ctx, IQueryable<Attachment> set)
    {
        var cases = CaseIds(db, ctx);
        var products = Scope.Applications(db, ctx, db.ProductSet).Select(p => p.Id).ToList();
        var companies = Scope.Companies(db, ctx, db.CompanySet).Select(p => p.Id).ToList();
        var tasks = TaskIds(db, ctx);
        var requests = Scope.Requests(db, ctx, db.RequestSet).Select(r => r.Id).ToList();
        return set.Where(x =>
            (x.Case != null && cases.Contains(x.Case.Id)) ||
            (x.Product != null && products.Contains(x.Product.Id)) ||
            (x.Company != null && companies.Contains(x.Company.Id)) ||
            (x.WorkItem != null && tasks.Contains(x.WorkItem.Id)) ||
            (x.Milestone != null && cases.Contains(x.Milestone.Case.Id)) ||
            (x.Meeting != null && x.Meeting.Projects.Any(p => cases.Contains(p.Id))) ||
            (x.ProjectMessage != null && cases.Contains(x.ProjectMessage.Case.Id)) ||

            (x.ProjectMessage != null && x.ProjectMessage.Request != null && requests.Contains(x.ProjectMessage.Request.Id)));
    }

    public static bool MayWrite(AppDatabase db, IBusinessContext ctx) => Access.CanWrite(db, ctx);

}
