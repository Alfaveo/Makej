namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class MeetingCases
{

    public static List<Case> Of(Meeting m) =>
        m?.Projects == null ? new List<Case>() : m.Projects.Where(c => c != null).GroupBy(c => c.Id).Select(g => g.First()).OrderBy(c => c.Name).ToList();

    public static bool IsGeneral(Meeting m) => m != null && Of(m).Count == 0;

    public static Case Single(Meeting m)
    {
        var list = Of(m);
        return list.Count == 1 ? list[0] : null;
    }

    public static Case First(Meeting m) => Of(m).FirstOrDefault();

    public static bool Has(Meeting m, Case c) => m != null && c != null && Of(m).Any(x => x.Id == c.Id);

    public static Tenant TenantOf(Meeting m) => m?.Tenant ?? First(m)?.Tenant;

    public static bool Add(Meeting m, Case c)
    {
        if (m == null || c == null || Has(m, c)) return false;
        m.Projects ??= new List<Case>();
        m.Projects.Add(c);
        return true;
    }

    public static string Label(Meeting m)
    {
        var list = Of(m);
        return string.Join(", ", list.Select(c => c.Name));
    }

    public static List<Case> Options(AppDatabase db, IBusinessContext ctx, Meeting m)
    {
        var tid = TenantOf(m)?.Id;
        var list = Scope.Projects(db, ctx, db.CaseSet).OrderBy(c => c.Name).ToList().Where(c => tid == null || c.Tenant.Id == tid).ToList();
        foreach (var c in Of(m)) if (!list.Any(x => x.Id == c.Id)) list.Add(c);
        return list;
    }

    public static IQueryable<Proposal> Proposals(AppDatabase db, IBusinessContext ctx, Meeting m)
    {
        if (m == null) return new List<Proposal>().AsQueryable();
        var id = m.Id;
        return db.ProposalSet.Where(p => p.Meeting.Id == id).ToList().Where(p => Scope.CanView(db, ctx, p)).ToList().AsQueryable();
    }

    public static bool CanDecideAny(AppDatabase db, IBusinessContext ctx, Meeting m) =>
        m != null && Proposals(db, ctx, m).Where(p => p.State == ProposalState.PROPOSED).ToList().Any(p => ProposalWindow.CanDecide(db, ctx, p));

    public static bool IsOpen(Case c) => c != null && c.Status != CaseStatus.RESOLVED && c.Status != CaseStatus.CANCELED && c.Status != CaseStatus.REJECTED;

    public static List<Case> For(AppDatabase db, IBusinessContext ctx, Meeting m, int max = 8)
    {
        if (m == null) return new List<Case>();
        var own = Of(m);
        if (own.Count > 0) return own.Where(c => ctx == null || Scope.CanView(db, ctx, c)).ToList();
        var tid = (m.Tenant ?? Scope.TenantOf(db, m))?.Id;
        var open = (ctx == null ? db.CaseSet : Scope.Projects(db, ctx, db.CaseSet))
            .Where(c => tid == null || (c.Tenant != null && c.Tenant.Id == tid)).ToList()
            .Where(IsOpen).OrderBy(c => c.Number).ToList();
        if (open.Count <= max) return open;
        var soon = DateTime.Today.AddDays(28);
        var busy = open.Where(c =>
        {
            var cid = c.Id; var proposed = ProposalState.PROPOSED; var decision = ProposalKind.DECISION;
            if (db.ProposalSet.Any(p => p.Case.Id == cid && p.State == proposed && p.Kind == decision)) return true;
            if (Risks.Open(db, c).Any()) return true;
            var g = Gates.CurrentGate(db, c);
            return g?.DueDate != null && g.DueDate.Value <= soon;
        }).ToList();
        return (busy.Count > 0 ? busy : open).Take(max * 2).ToList();
    }

    public static bool Share(Meeting a, Meeting b)
    {
        var ids = Of(a).Select(c => c.Id).ToHashSet();
        return Of(b).Any(c => ids.Contains(c.Id));
    }

    public static List<Meeting> Earlier(AppDatabase db, Meeting m)
    {
        if (m == null) return new List<Meeting>();
        var id = m.Id; var date = m.Date;
        var tid = TenantOf(m)?.Id;
        var general = IsGeneral(m);
        return db.MeetingSet.Where(x => x.Id != id && x.Date < date && (tid == null || x.Tenant.Id == tid)).ToList()
            .Where(x => general ? IsGeneral(x) && x.Tenant?.Id == tid : Share(m, x))
            .OrderByDescending(x => x.Date).ToList();
    }
}
