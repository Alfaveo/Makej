namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public static class MeetingsOverview
{

    public static IQueryable<Meeting> Meetings(AppDatabase db, IBusinessContext ctx, System.Collections.Generic.IEnumerable<Case> projects, bool onlyWaiting)
    {
        var q = Scope.Meetings(db, ctx, db.MeetingSet);
        var pids = (projects ?? Enumerable.Empty<Case>()).Where(c => c != null).Select(c => c.Id).ToList();
        if (pids.Count > 0) q = q.Where(m => m.Projects.Any(c => pids.Contains(c.Id)));
        if (onlyWaiting)
        {
            var proposed = ProposalState.PROPOSED;
            q = q.Where(m => db.ProposalSet.Any(p => p.Meeting.Id == m.Id && p.State == proposed));
        }
        return q;
    }

    public static System.Collections.Generic.List<Case> ProjectsFor(AppDatabase db, IBusinessContext ctx, Case current)
    {
        var list = Projects(db, ctx);
        if (current != null && !list.Any(c => c.Id == current.Id) && MeetingFlow.CanCreate(db, ctx, current)) list.Insert(0, current);
        return list;
    }

    public static Case OnlyProject(AppDatabase db, IBusinessContext ctx)
    {
        var list = Projects(db, ctx);
        return list.Count == 1 ? list[0] : null!;
    }

    public static System.Collections.Generic.List<Case> Projects(AppDatabase db, IBusinessContext ctx) =>
        Scope.Projects(db, ctx, db.CaseSet).OrderBy(c => c.Name).ToList()
            .Where(c => TenantModules.On(db, c, TenantModule.Meetings) && (CaseProcesses.ProjectManagement(c) || Live(c))).ToList();

    static bool Live(Case c) => c.Status != CaseStatus.RESOLVED && c.Status != CaseStatus.CANCELED && c.Status != CaseStatus.REJECTED;

    public static bool CanCreate(AppDatabase db, IBusinessContext ctx) => Access.CanWrite(db, ctx) && !Access.IsExternal(db, ctx);

    public static long Waiting(AppDatabase db, Meeting m)
    {
        if (m == null) return 0;
        var id = m.Id;
        var proposed = ProposalState.PROPOSED;
        return db.ProposalSet.Count(p => p.Meeting.Id == id && p.State == proposed);
    }

    public static string CountText(long? n) => n.HasValue && n.Value > 0 ? n.Value.ToString() : "";

    public static string AiState(Meeting m)
    {
        if (m == null) return "";
        var what = m.AiJob == MeetingJobs.Transcribe ? App.Translations.MeetingJobTranscribe : App.Translations.MeetingJobDigest;
        if (m.AiJobState == MeetingJobs.Queued || m.AiJobState == MeetingJobs.Running)
            return string.Format(MeetingJobs.Busy(m) ? App.Translations.MeetingStateRunning : App.Translations.MeetingStateStuck, what);
        if (m.AiJobState == MeetingJobs.Error) return string.Format(App.Translations.MeetingStateFailed, what);
        if (m.DigestedAt.HasValue) return App.Translations.MeetingStateDigested;
        if (!string.IsNullOrWhiteSpace(m.Transcript)) return App.Translations.MeetingStateNotProcessed;
        if (m.Audio != null && m.Audio.HasAnyRevision()) return App.Translations.MeetingStateRecording;
        return "";
    }

    public static double SortKey(Meeting m)
    {
        var days = (m.Date - DateTime.Today).TotalDays;
        return days >= 0 ? days : 1_000_000 - days;
    }
}
