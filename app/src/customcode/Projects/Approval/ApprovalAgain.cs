namespace AppNow.Platform.Packages.Makej.ai;

public static class ApprovalAgain
{
    static string L(string en, string cs) => Lang.L(en, cs);

    public static bool Shows(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null || project.Status != CaseStatus.SENT) return false;
        if (Access.IsCustomer(db, ctx) || !Scope.CanView(db, ctx, project) || !Access.CanWrite(db, ctx) || Access.IsExternal(db, ctx)) return false;
        if (ProductApprovals.Pending(db, project) != null) return Access.LeadsProject(db, ctx, project);
        return TenantModules.On(db, project, TenantModule.Billing) && CaseTransitions.CanSend(db, ctx, project)
            && Access.WorkflowButton(db, ctx, project, true)
            && (Approval.IsInternal(Approval.ModeOf(project)) || Access.Can(ctx, db, Permission.OfferSend));
    }

    public static string WhyNot(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null) return "No project.";
        if (ProductApprovals.Pending(db, project) != null) return "";
        return Approval.WhyNotSend(project) ?? "";
    }

    public static string Send(AppDatabase db, IBusinessContext ctx, Case project)
    {
        if (project == null || project.Status != CaseStatus.SENT)
            throw new BusinessException("Only a project sent for approval can be sent again.");
        var pending = ProductApprovals.Pending(db, project);
        if (pending == null && !Approval.IsInternal(Approval.ModeOf(project)))
            Access.Require(ctx, db, Permission.OfferSend);
        if (!Shows(db, ctx, project))
            throw new BusinessException("You cannot send the approval of this project again.");
        if (pending != null) return ProductApprovals.Remind(db, project);
        Approval.Send(db, project, true);
        db.SaveChanges();
        var to = Approval.IsInternal(Approval.ModeOf(project)) ? project.ApprovalContact : null;
        return to != null
            ? $"The approval went to {to.Name} again."
            : "The approval was sent again.";
    }
}
