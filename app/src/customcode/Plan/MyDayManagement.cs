namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class MyDayManagement
{

    public static bool Applies(AppDatabase db, IBusinessContext ctx) =>
        ctx?.User != null && !TenantContext.IsTechnical(ctx) && !Access.IsCustomer(db, ctx)
        && (Access.IsManager(db, ctx) || Access.SeesAll(db, ctx));

    public static bool Hidden(AppDatabase db, IBusinessContext ctx)
    {
        if (!Applies(db, ctx)) return false;
        var me = TenantContext.EmployeeOf(db, ctx);
        return me != null && !me.MyDayManagement;
    }

    public static bool OwnProposal(IBusinessContext ctx, Proposal p)
    {
        if (p == null || p.Case == null || p.Kind == ProposalKind.PROJECT) return false;
        var user = ctx.User;
        return (p.Case.Owner != null && p.Case.Owner.Account == user) || (p.Case.Deputy != null && p.Case.Deputy.Account == user);
    }

    public static IQueryable<Request> OwnRequests(AppDatabase db, IBusinessContext ctx, IQueryable<Request> set)
    {
        if (ctx.User.HasClaim(App.Security.Claims.Support) && Access.CanWrite(db, ctx)) return set;
        var me = TenantContext.EmployeeOf(db, ctx);
        if (me == null) return set.Where(x => false);
        var mid = me.Id;
        return set.Where(x => (x.Owner != null && x.Owner.Id == mid) || (x.Assignee != null && x.Assignee.Id == mid) || x.Product == null
            || (x.Product.Owner != null && x.Product.Owner.Id == mid) || (x.Product.BackupOwner != null && x.Product.BackupOwner.Id == mid)
            || x.Product.Team.Any(t => t.Id == mid));
    }

    public static HashSet<Guid> OwnRequestIds(AppDatabase db, IBusinessContext ctx, IEnumerable<Request> list)
    {
        var ids = list.Where(r => r != null).Select(r => r.Id).Distinct().ToList();
        if (ids.Count == 0) return new HashSet<Guid>();
        return OwnRequests(db, ctx, db.RequestSet.Where(r => ids.Contains(r.Id))).Select(r => r.Id).ToList().ToHashSet();
    }

    public static List<Meeting> OwnMeetings(AppDatabase db, IBusinessContext ctx, List<Meeting> list)
    {
        var ids = list.Select(m => m.Id).ToList();
        if (ids.Count == 0) return list;
        var user = ctx.User;
        var projects = Scope.Projects(db, ctx, db.CaseSet).Where(x => x.Company.CompanyStatus == CompanyStatus.ACTIVE &&
            (x.Owner.Account == user || x.Deputy.Account == user || x.Product.Owner.Account == user || x.Product.BackupOwner.Account == user ||
             x.Team.Any(t => t.Account == user) || x.Product.Team.Any(t => t.Account == user))).Select(c => c.Id).ToList();
        var own = db.MeetingSet.Where(m => ids.Contains(m.Id)
                && (m.Projects.Any(c => projects.Contains(c.Id)) || m.Participants.Any(e => e.Account == user) || m.CreatedBy == user))
            .Select(m => m.Id).ToList().ToHashSet();
        return list.Where(m => own.Contains(m.Id)).ToList();
    }
}
