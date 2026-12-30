namespace AppNow.Platform.Packages.Makej.ai;

using System.Linq;

public static class MenuBadges
{
    private static string Count(int n) => n > 0 ? n.ToString() : "";

    public static string Tasks(AppDatabase db, IBusinessContext ctx)
    {
        if (!Access.CanWrite(db, ctx) && !Access.SeesAll(db, ctx)) return "";

        return Count(WorkItems.Mine(db, ctx, WorkItemInbox.InTenant(db, ctx, db.WorkItemSet)).Count());
    }

    public static string Backlog(AppDatabase db, IBusinessContext ctx)
    {
        if (!Requests.ShowBacklog(db, ctx)) return "";
        var fresh = RequestState.NEW;
        return Count(Scope.Requests(db, ctx, db.RequestSet).Count(r => r.State == fresh));
    }

    public static string Meetings(AppDatabase db, IBusinessContext ctx)
    {
        if (!TenantModules.OnCurrent(db, ctx, TenantModule.Meetings) || Access.IsCustomer(db, ctx)) return "";
        return Count(MeetingsOverview.Meetings(db, ctx, null, onlyWaiting: true).Count());
    }
}
