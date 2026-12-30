namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

public static class AiCustomer
{

    static readonly ConditionalWeakTable<AppDatabase, Dictionary<Guid, (bool Is, DateTime At)>> known = new();

    public static bool Is(AppDatabase db, IBusinessContext ctx)
    {
        if (db == null || ctx?.User == null) return false;
        var map = known.GetOrCreateValue(db);
        var id = ctx.User.Id; var now = DateTime.UtcNow;
        lock (map)
        {
            if (map.TryGetValue(id, out var v) && (now - v.At).TotalSeconds < 5) return v.Is;
        }
        var result = Access.IsCustomer(db, ctx);
        lock (map) map[id] = (result, now);
        return result;
    }

    public static bool Staff(AppDatabase db, IBusinessContext ctx) => !Is(db, ctx);

    public static IQueryable<Case> Cases(AppDatabase db, IBusinessContext ctx, IQueryable<Case> set) =>
        Is(db, ctx) ? CustomerAccess.Projects(db, ctx, set) : AiScope.Cases(db, ctx, set);

    public static IQueryable<WorkItem> Tasks(AppDatabase db, IBusinessContext ctx, IQueryable<WorkItem> set) =>
        Is(db, ctx) ? CustomerAccess.Tasks(db, ctx, set) : AiScope.Tasks(db, ctx, set);

    public static IQueryable<Milestone> Milestones(AppDatabase db, IBusinessContext ctx, IQueryable<Milestone> set) =>
        Is(db, ctx) ? CustomerAccess.AllMilestones(db, ctx, set) : AiScope.Milestones(db, ctx, set);

    public static IQueryable<Meeting> Meetings(AppDatabase db, IBusinessContext ctx, IQueryable<Meeting> set) =>
        Is(db, ctx) ? CustomerAccess.Meetings(db, ctx, set) : AiScope.Meetings(db, ctx, set);

    public static IQueryable<CaseDocument> Documents(AppDatabase db, IBusinessContext ctx, IQueryable<CaseDocument> set) =>
        Is(db, ctx) ? CustomerAccess.AllMinutes(db, ctx, set) : AiScope.CaseDocuments(db, ctx, set);

    public static IQueryable<Attachment> Attachments(AppDatabase db, IBusinessContext ctx, IQueryable<Attachment> set) =>
        Is(db, ctx) ? CustomerAccess.Files(db, ctx, set) : AiScope.Attachments(db, ctx, set);

    public static IQueryable<CaseMessage> Messages(AppDatabase db, IBusinessContext ctx, IQueryable<CaseMessage> set) =>
        Is(db, ctx) ? CustomerAccess.AllMessages(db, ctx, set) : AiScope.CaseMessages(db, ctx, set);

    public static IQueryable<Request> Requests(AppDatabase db, IBusinessContext ctx, IQueryable<Request> set) =>
        Is(db, ctx) ? CustomerAccess.Requests(db, ctx, set) : AiScope.Requests(db, ctx, set);

    public static IQueryable<Employee> Employees(AppDatabase db, IBusinessContext ctx, IQueryable<Employee> set) =>
        Is(db, ctx) ? CustomerAccess.Solvers(db, ctx, set) : AiScope.Employees(db, ctx, set);

    public static IQueryable<Product> Products(AppDatabase db, IBusinessContext ctx, IQueryable<Product> set) =>
        Is(db, ctx) ? CustomerAccess.Applications(db, ctx, set) : AiScope.Products(db, ctx, set);
}
