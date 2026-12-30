namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;
using Microsoft.Extensions.Hosting;

public class ProjectSettingsBackfill(IAppDatabaseProvider database, IJetveoLogger logger) : IHostedService
{
    public System.Threading.Tasks.Task StartAsync(System.Threading.CancellationToken cancellationToken)
    {
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try
            {

                using var db = database.CreateDbContextForUser(App.Security.TechnicalUsers.Scheduler);
                var text = Run(db);
                if (text != "") logger.Info("[ProjectSettings] " + text);
            }
            catch (Exception ex) { logger.Warning("[ProjectSettings] backfill failed: " + ex.Message); }
        });
        return System.Threading.Tasks.Task.CompletedTask;
    }

    public System.Threading.Tasks.Task StopAsync(System.Threading.CancellationToken cancellationToken) => System.Threading.Tasks.Task.CompletedTask;

    public static string Run(AppDatabase db)
    {
        var done = new System.Collections.Generic.List<string>();
        foreach (var t in db.TenantSet.ToList())
        {
            if (!ProjectSettings.FullCompany(t)) continue;
            if (TenantConfig.Of(t, db.ProjectSourceSet).Any()) continue;
            var tid = t.Id;

            if (!db.CaseSet.Any(c => c.Tenant.Id == tid)) continue;
            var made = ProjectSettings.EnsureDefaults(db, t);
            if (made == 0) continue;
            db.SaveChanges();
            var projects = db.CaseSet.Where(c => c.Tenant.Id == tid).ToList();
            foreach (var c in projects) c.ProjectSource ??= ProjectSettings.SourceOf(db, t, c.RequestSource);
            foreach (var r in db.RequestSet.Where(x => x.Tenant.Id == tid).ToList())
                r.ProjectSource ??= ProjectSettings.SourceOf(db, t, r.Source);
            db.SaveChanges();
            done.Add($"{t.Code}: {made} default sources and process defaults, {projects.Count} projects");
        }
        foreach (var t in db.TenantSet.ToList())
        {
            if (!ProjectSettings.FullCompany(t) || !TenantConfig.Of(t, db.ProjectSourceSet).Any()) continue;
            var tid = t.Id;
            var missing = db.RequestSet.Where(x => x.ProjectSource == null && x.Tenant.Id == tid).ToList();
            var set = 0;
            foreach (var r in missing)
            {
                r.ProjectSource = Requests.SourceFor(db, t, r.Source);
                if (r.ProjectSource != null) set++;
            }
            if (set == 0) continue;
            db.SaveChanges();
            done.Add($"{t.Code}: the source of {set} requests");
        }
        return string.Join("; ", done);
    }
}
