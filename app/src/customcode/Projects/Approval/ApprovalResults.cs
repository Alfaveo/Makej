namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class ApprovalResults
{
    const string Prefix = "seen:";

    public static bool RejectedResult(Case c) => c.RejectedDate.HasValue && (!c.ApprovedDate.HasValue || c.RejectedDate > c.ApprovedDate);

    static DateTime? DecidedAt(Case c) => RejectedResult(c) ? c.RejectedDate : c.ApprovedDate;

    static string Key(Case c) => "apr:" + c.Id.ToString("N") + ":" + (RejectedResult(c) ? "R" : "A") + (DecidedAt(c)?.Ticks ?? 0);

    static string Key(ProductApproval a) => "papr:" + a.Id.ToString("N");

    static string Personal(string key, Employee me) => Prefix + key + ":" + me.Id.ToString("N");

    public static HashSet<string> Taken(AppDatabase db, IBusinessContext ctx)
    {
        var user = ctx?.User;
        if (user == null) return new HashSet<string>();
        return new HashSet<string>(db.WorkItemSet.Where(w => w.Key.StartsWith(Prefix) && w.Assignee != null && w.Assignee.Account == user)
            .Select(w => w.Key).ToList());
    }

    public static bool IsTaken(HashSet<string> taken, Employee me, Case c) => me != null && taken.Contains(Personal(Key(c), me));

    public static bool IsTaken(HashSet<string> taken, Employee me, ProductApproval a) => me != null && taken.Contains(Personal(Key(a), me));

    public static bool FromProductApproval(Case c, IEnumerable<ProductApproval> answers)
    {
        var at = DecidedAt(c);
        return at.HasValue && answers.Any(a => a.Case != null && a.Case.Id == c.Id && a.AnsweredAt.HasValue
            && Math.Abs((a.AnsweredAt.Value - at.Value).TotalMinutes) < 5);
    }

    public static string KindLabel(Case c)
    {
        var internalOne = (c.FinancialApproval != null && c.FinancialApproval.Id == FinancialApproval.INTERNAL.Id)
            || Approval.IsInternal(Approval.ModeOf(c));
        return internalOne ? "Internal approval" : "Customer's approval";
    }

    public static bool CanTake(AppDatabase db, IBusinessContext ctx, Case project, ProductApproval answer)
    {
        if (ctx?.User == null || Access.IsCustomer(db, ctx)) return false;
        var c = answer?.Case ?? project;
        if (c == null || !Scope.CanView(db, ctx, c)) return false;
        var me = TenantContext.EmployeeOf(db, ctx);
        if (me == null) return false;
        var user = ctx.User;
        var leads = (c.Owner != null && c.Owner.Account == user) || (c.Deputy != null && c.Deputy.Account == user);
        if (answer != null) return leads || (answer.SentBy != null && answer.SentBy.Id == me.Id);
        return leads && (c.ApprovedDate.HasValue || c.RejectedDate.HasValue);
    }

    public static string Take(AppDatabase db, IBusinessContext ctx, Case project, ProductApproval answer)
    {
        if (!CanTake(db, ctx, project, answer)) throw new BusinessException("This result is not yours to take in.");
        var me = TenantContext.EmployeeOf(db, ctx);
        var c = answer?.Case ?? project;
        var key = Personal(answer != null ? Key(answer) : Key(c), me);
        var title = (answer != null ? "Product approval" : KindLabel(c)) + ": " + WorkItemInbox.ProjectLabel(c);
        var item = WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = key, Kind = WorkItemKind.CHANGE_REQUEST_DECIDED, Project = c, Assignee = me, Source = WorkItemInbox.SourceHuman,
            Title = title, Body = "Taken in on My day.",
        });
        if (item != null) Close(item, ctx);

        var decided = answer != null
            ? new[] { "papr-agreed:" + answer.Id, "papr-rejected:" + answer.Id }
            : new[] { "cr:" + c.Id + ":" + c.Status?.Code };
        var mid = me.Id;
        foreach (var open in db.WorkItemSet.Where(w => decided.Contains(w.Key) && w.State == WorkItemState.OPEN && w.Assignee != null && w.Assignee.Id == mid).ToList())
            Close(open, ctx);
        db.SaveChanges();
        MorningOverview.Forget(ctx);
        return "Taken in.";
    }

    internal static void Close(WorkItem item, IBusinessContext ctx)
    {
        item.State = WorkItemState.DONE;
        item.Reason = "acknowledged";
        item.ClosedAt = DateTime.Now;
        item.ClosedBy = ctx.User.Name;
    }
}
