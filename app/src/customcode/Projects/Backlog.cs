namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class Backlog
{
    public const long Step = 10;

    public static IQueryable<Case> Open(IQueryable<Case> set) =>
        set.Where(p => p.Status == CaseStatus.NEW || p.Status == CaseStatus.SENT ||
                       p.Status == CaseStatus.OPEN || p.Status == CaseStatus.TESTING);

    public static int BandOrder(BacklogBand band) => band == BacklogBand.NOW ? 0 : band == BacklogBand.SOON ? 1 : 2;

    public static readonly BacklogBand[] Bands = { BacklogBand.NOW, BacklogBand.SOON, BacklogBand.LATER };

    public static BacklogBand BandOf(string code)
    {
        var c = (code ?? "").Trim();
        return Bands.FirstOrDefault(b => string.Equals(b.Code, c, StringComparison.OrdinalIgnoreCase));
    }

    private static BacklogBand BandOfProject(Case p) => p.BacklogBand ?? BacklogBand.LATER;

    private static List<Case> Band(AppDatabase db, Product application, BacklogBand band)
    {
        var aid = application.Id;

        return Open(Scope.TenantProjects(db, Scope.TenantOf(db, application), db.CaseSet)).Where(p => p.Product.Id == aid && p.BacklogBand == band).ToList()
            .OrderBy(p => p.BacklogRank > 0 ? p.BacklogRank : long.MaxValue).ThenBy(p => p.CreatedDate).ToList();
    }

    private static void Renumber(List<Case> list) => Renumber(list, p => p.BacklogRank, (p, r) => p.BacklogRank = r);

    private static void Renumber<T>(List<T> list, Func<T, long> get, Action<T, long> set)
    {
        for (var i = 0; i < list.Count; i++)
            if (get(list[i]) != (i + 1) * Step) set(list[i], (i + 1) * Step);
    }

    public static long RankKey(long rank) => rank > 0 ? rank : long.MaxValue;

    private static void Guard(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null) throw new BusinessException("No case.");
        if (!Access.CanWrite(db, ctx) || Access.IsExternal(db, ctx) || !Scope.CanView(db, ctx, project)) throw new BusinessException("You can't change the backlog.");
        if (project.Product == null) throw new BusinessException("The case has no product.");
    }

    public static string Move(AppDatabase db, IBusinessContext ctx, Case project, long direction)
    {
        Guard(db, ctx, project);
        return MoveAs(db, project, direction);
    }

    public static string SetBand(AppDatabase db, IBusinessContext ctx, Case project, string code)
    {
        Guard(db, ctx, project);
        var band = BandOf(code) ?? throw new BusinessException("Choose a band: NOW, SOON or LATER.");
        return SetBandAs(db, project, band);
    }

    public static string MoveAs(AppDatabase db, Case project, long direction)
    {
        if (project?.Product == null) throw new BusinessException("The case has no product.");
        var band = BandOfProject(project);
        var list = Band(db, project.Product, band);
        if (!list.Contains(project)) list.Add(project);
        var i = list.IndexOf(project);
        var j = i + Math.Sign(direction);
        if (j >= 0 && j < list.Count)
        {
            list[i] = list[j];
            list[j] = project;
            Renumber(list);
            db.SaveChanges();
            return direction < 0 ? "Moved up." : "Moved down.";
        }
        var b = Array.IndexOf(Bands, band) + Math.Sign(direction);
        if (b < 0 || b >= Bands.Length) return direction < 0 ? "Already first." : "Already last.";
        var target = Bands[b];
        list.Remove(project);
        Renumber(list);
        var next = Band(db, project.Product, target);
        next.Remove(project);
        project.BacklogBand = target;
        if (direction < 0) next.Add(project); else next.Insert(0, project);
        Renumber(next);
        db.SaveChanges();
        return $"Moved to {target.Name}.";
    }

    public static string SetBandAs(AppDatabase db, Case project, BacklogBand band)
    {
        if (project?.Product == null) throw new BusinessException("The case has no product.");
        if (band == null) throw new BusinessException("Choose a band.");
        if (project.BacklogBand == band && project.BacklogRank > 0) return $"Already in {band.Name}.";
        return Place(db, project, band, null);
    }

    public static string Place(AppDatabase db, Case project, BacklogBand band, long? rank)
    {
        if (project?.Product == null) throw new BusinessException("The case has no product.");
        var target = band ?? BandOfProject(project);
        var old = BandOfProject(project);
        if (old != target)
        {
            var before = Band(db, project.Product, old);
            before.Remove(project);
            Renumber(before);
        }
        var list = Band(db, project.Product, target);
        list.Remove(project);
        var at = rank.HasValue ? list.FindIndex(p => (p.BacklogRank > 0 ? p.BacklogRank : long.MaxValue) >= rank.Value) : -1;
        if (at < 0) list.Add(project); else list.Insert(at, project);
        project.BacklogBand = target;
        Renumber(list);
        db.SaveChanges();
        return $"{target.Name}, rank {project.BacklogRank}.";
    }

    public static IEnumerable<Request> Ordered(IEnumerable<Request> set) =>
        set.OrderBy(r => RankKey(r.BacklogRank)).ThenBy(PriorityKey).ThenBy(r => r.ReceivedAt);

    private static long PriorityKey(Request r) => r.CustomerPriority?.Rank ?? 9;

    private static readonly DateTime Epoch = new DateTime(2020, 1, 1);

    public static long SortKey(Request r)
    {
        if (r == null) return long.MaxValue;
        var rank = Math.Min(9_999_999L, r.BacklogRank > 0 ? r.BacklogRank : 9_999_999L);
        var priority = Math.Max(0L, Math.Min(9L, PriorityKey(r)));
        var seconds = (long)Math.Max(0, Math.Min(999_999_999d, (r.ReceivedAt - Epoch).TotalSeconds));
        return rank * 10_000_000_000L + priority * 1_000_000_000L + seconds;
    }

    public static long ListKey(Request r)
    {
        if (r == null) return long.MaxValue;
        if (r.State == RequestState.NEW) return SortKey(r);
        var seconds = (long)Math.Max(0, Math.Min(999_999_999d, (r.ReceivedAt - Epoch).TotalSeconds));
        return 1_000_000_000_000_000_000L + (999_999_999L - seconds);
    }

    private static List<Request> RequestBacklog(AppDatabase db, Tenant tenant)
    {
        var tid = tenant?.Id; var fresh = RequestState.NEW;
        return Ordered(db.RequestSet.Where(r => r.Tenant.Id == tid && r.State == fresh).ToList()).ToList();
    }

    private static void Renumber(List<Request> list) => Renumber(list, r => r.BacklogRank, (r, v) => r.BacklogRank = v);

    private static void Guard(AppDatabase db, IBusinessContext ctx, Request r)
    {
        if (r == null) throw new BusinessException("No request.");
        if (!Requests.CanDecide(db, ctx, r)) throw new BusinessException("You cannot change the backlog.");
        if (r.State != RequestState.NEW) throw new BusinessException("Only a new request is in the backlog.");
    }

    public static string Move(AppDatabase db, IBusinessContext ctx, Request r, long direction)
    {
        Guard(db, ctx, r);
        var list = RequestBacklog(db, r.Tenant);
        if (!list.Contains(r)) list.Add(r);
        var i = list.IndexOf(r);
        var j = i + Math.Sign(direction);
        if (j < 0 || j >= list.Count) return direction < 0 ? "Already first." : "Already last.";
        list[i] = list[j];
        list[j] = r;
        Renumber(list);
        db.SaveChanges();
        return direction < 0 ? "Moved up." : "Moved down.";
    }
}
