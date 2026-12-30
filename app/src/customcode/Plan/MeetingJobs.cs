namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public static class MeetingJobs
{
    public const string Transcribe = "TRANSCRIBE";
    public const string Digest = "DIGEST";
    public const string Queued = "QUEUED";
    public const string Running = "RUNNING";
    public const string Done = "DONE";
    public const string Error = "ERROR";
    public static readonly TimeSpan StuckAfter = TimeSpan.FromMinutes(30);

    public static bool Busy(Meeting m) =>
        m != null && (m.AiJobState == Queued || m.AiJobState == Running) && m.AiJobAt.HasValue && DateTime.Now - m.AiJobAt.Value < StuckAfter;

    public static string Queue(AppDatabase db, IBusinessContext ctx, Meeting m, string job)
    {
        if (m == null) throw new BusinessException("No meeting.");
        if (Busy(m)) throw new BusinessException(App.Translations.MeetingJobBusy);
        if (job == Transcribe && (m.Audio == null || !m.Audio.HasAnyRevision())) throw new BusinessException("The meeting has no recording.");
        if (job == Digest && string.IsNullOrWhiteSpace(m.Transcript)) throw new BusinessException(App.Translations.MeetingJobNoTranscript);
        m.AiJob = job;
        m.AiJobMessage = "";
        m.AiJobAt = DateTime.Now;
        m.AiJobBy = TenantContext.EmployeeOf(db, ctx);
        WorkItemInbox.Resolve(db, NoticeKey(m), "a new AI job");
        m.AiJobState = Queued;
        return job == Transcribe ? App.Translations.MeetingJobQueuedTranscribe : App.Translations.MeetingJobQueuedDigest;
    }

    public static void Wake()
    {
        try { App.Commands.RunMeetingAiJob.InvokeAsync(App.Security.TechnicalUsers.Scheduler); }
        catch (Exception ex) { App.Log.Warning($"[Meeting job] the background command did not start: {ex.Message}"); }
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, byte> Claimed = new();

    public static void Drain(AppDatabase db)
    {
        var ran = false;
        for (var tries = 0; ; )
        {
            var queued = db.MeetingSet.Where(x => x.AiJobState == Queued).OrderBy(x => x.AiJobAt).ToList();
            var m = queued.FirstOrDefault(x => Claimed.TryAdd(x.Id, 0));
            if (m == null)
            {
                if (ran || queued.Count > 0 || ++tries > 10) return;
                System.Threading.Thread.Sleep(500);
                continue;
            }
            try { Run(db, m); }
            finally { Claimed.TryRemove(m.Id, out _); }
            ran = true;
        }
    }

    public static void Run(AppDatabase db, Meeting m)
    {
        if (m == null || m.AiJobState != Queued) return;
        m.AiJobState = Running;
        m.AiJobAt = DateTime.Now;
        db.SaveChanges();
        var job = m.AiJob;
        try
        {
            var message = job == Transcribe ? MeetingAudio.Transcribe(db, m) : PlanAi.Digest(db, m);

            if (job == Digest && MeetingFeedback.Enabled(db, m))
                try { MeetingFeedback.Write(db, m); }
                catch (Exception ex) { App.Log.Warning($"[Meeting job] {m.Name}: feedback not written: {ex.Message}"); }
            m.AiJobState = Done;
            m.AiJobMessage = message ?? "";
        }
        catch (Exception ex)
        {
            m.AiJobState = Error;
            m.AiJobMessage = ex is BusinessException ? ex.Message : ex.GetType().Name + ": " + ex.Message;
            App.Log.Warning($"[Meeting job] {m.Name} {job}: {ex.Message}");
        }
        try { Notify(db, m); }
        catch (Exception ex) { App.Log.Warning($"[Meeting job] {m.Name}: notice not raised: {ex.Message}"); }
        db.SaveChanges();
    }

    public static string NoticeKey(Meeting m) => "meeting:" + m.Id.ToString("N");

    public static Meeting MeetingOf(AppDatabase db, WorkItem item)
    {
        if (item == null || item.Kind != WorkItemKind.MEETING_AI || item.Key == null || !item.Key.StartsWith("meeting:")) return null;
        if (!Guid.TryParseExact(item.Key.Substring("meeting:".Length), "N", out var id)) return null;
        return db.MeetingSet.Where(x => x.Id == id).ToList().FirstOrDefault();
    }

    static void Notify(AppDatabase db, Meeting m)
    {
        if (m.AiJobBy == null) return;
        var tenant = MeetingCases.TenantOf(m);
        var ok = m.AiJobState == Done;
        var transcribe = m.AiJob == Transcribe;
        var what = transcribe ? "Transcript" : "AI processing";
        var title = ok
            ? $"{what} of the meeting {m.Name} is done"
            : $"{what} of the meeting {m.Name} failed";
        var next = ok
            ? (transcribe ? "Open the meeting and process it with AI."
                          : "Open the meeting and go through the proposals.")
            : "Open the meeting and try again.";
        WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = NoticeKey(m),
            Kind = WorkItemKind.MEETING_AI,
            Severity = ok ? Severity.INFO : Severity.WARNING,
            Title = title,
            Body = (m.AiJobMessage ?? "") + "\n\n" + next,
            Project = MeetingCases.Single(m),
            Assignee = m.AiJobBy,
            Tenant = tenant,
            Due = DateTime.Today,
            Reopen = true,
        });
    }

    public static string StateText(Meeting m)
    {
        if (m == null || string.IsNullOrEmpty(m.AiJobState)) return "";
        var what = m.AiJob == Transcribe ? App.Translations.MeetingJobTranscribe : App.Translations.MeetingJobDigest;
        var at = m.AiJobAt.HasValue ? m.AiJobAt.Value.ToString("H:mm") : "";
        return m.AiJobState switch
        {
            Queued or Running when Busy(m) => string.Format(App.Translations.MeetingJobRunning, what, at),
            Queued or Running => string.Format(App.Translations.MeetingJobStuck, what, at),
            Done => what + ": " + m.AiJobMessage,
            _ => string.Format(App.Translations.MeetingJobFailed, what, m.AiJobMessage),
        };
    }
}
