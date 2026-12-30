namespace AppNow.Platform.Packages.Makej.ai;

using System.Linq;

public static class MakejSearch
{
    public static bool CanOpen(AppDatabase db, IBusinessContext ctx) =>
        TenantContext.CurrentMembership(db, ctx) != null && !Access.IsCustomer(db, ctx);

    private static string Term(string text) => (text ?? "").Trim().ToLowerInvariant();

    public static string Excerpt(string value, string text)
    {
        var term = Term(text);
        if (string.IsNullOrEmpty(value) || term.Length < 2) return "";
        var index = value.IndexOf(term, System.StringComparison.OrdinalIgnoreCase);
        if (index < 0) return "";
        var start = System.Math.Max(0, index - 36);
        var end = System.Math.Min(value.Length, start + 110);
        return (start > 0 ? "…" : "") + value[start..end].Replace('\r', ' ').Replace('\n', ' ').Trim()
            + (end < value.Length ? "…" : "");
    }

    public static IQueryable<Case> Projects(AppDatabase db, IBusinessContext ctx, string text)
    {
        var q = Term(text);
        if (q.Length < 2) return db.CaseSet.Where(x => false);
        return Scope.Projects(db, ctx, db.CaseSet).Where(x => x.Number.ToLower().Contains(q)
            || x.Name.ToLower().Contains(q) || x.Goal.ToLower().Contains(q));
    }

    public static IQueryable<WorkItem> Tasks(AppDatabase db, IBusinessContext ctx, string text)
    {
        var q = Term(text);
        if (q.Length < 2 || !(Access.CanWrite(db, ctx) || Access.SeesAll(db, ctx)))
            return db.WorkItemSet.Where(x => false);
        return WorkItems.Visible(db, ctx, db.WorkItemSet).Where(x => x.Code.ToLower().Contains(q)
            || x.Name.ToLower().Contains(q) || x.Body.ToLower().Contains(q));
    }

    public static IQueryable<Meeting> Meetings(AppDatabase db, IBusinessContext ctx, string text)
    {
        var q = Term(text);
        if (q.Length < 2 || !TenantModules.OnCurrent(db, ctx, TenantModule.Meetings))
            return db.MeetingSet.Where(x => false);
        return Scope.Meetings(db, ctx, db.MeetingSet).Where(x => x.Name.ToLower().Contains(q)
            || x.Summary.ToLower().Contains(q));
    }

    public static IQueryable<Request> Tickets(AppDatabase db, IBusinessContext ctx, string text)
    {
        var q = Term(text);
        if (q.Length < 2 || !Requests.ShowBacklog(db, ctx)) return db.RequestSet.Where(x => false);
        return Scope.Requests(db, ctx, db.RequestSet).Where(x => x.Number.ToLower().Contains(q)
            || x.Subject.ToLower().Contains(q) || x.Text.ToLower().Contains(q));
    }

    private static bool HasDirectory(AppDatabase db, IBusinessContext ctx) =>
        !TenantModules.SimpleOnCurrent(db, ctx) || TenancyUi.IsDeveloperAdmin(ctx);

    public static IQueryable<Company> Companies(AppDatabase db, IBusinessContext ctx, string text)
    {
        var q = Term(text);
        if (q.Length < 2 || !HasDirectory(db, ctx)) return db.CompanySet.Where(x => false);
        return Scope.Companies(db, ctx, db.CompanySet).Where(x => x.Name.ToLower().Contains(q)
            || x.ICO.ToLower().Contains(q) || x.City.ToLower().Contains(q));
    }

    public static IQueryable<Contact> Contacts(AppDatabase db, IBusinessContext ctx, string text)
    {
        var q = Term(text);
        if (q.Length < 2 || !HasDirectory(db, ctx)
            || !(ctx.User.HasClaim(App.Security.Claims.Manager) || ctx.User.HasClaim(App.Security.Claims.Support)))
            return db.ContactSet.Where(x => false);
        return Scope.Contacts(db, ctx, db.ContactSet).Where(x => x.Name.ToLower().Contains(q)
            || x.Email.ToLower().Contains(q) || x.Phone.Contains(q));
    }

    public static bool NoResults(AppDatabase db, IBusinessContext ctx, string text) =>
        Term(text).Length >= 2 && !Projects(db, ctx, text).Any() && !Tasks(db, ctx, text).Any()
        && !Meetings(db, ctx, text).Any() && !Tickets(db, ctx, text).Any()
        && !Companies(db, ctx, text).Any() && !Contacts(db, ctx, text).Any();
}
