namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.Extensions.Hosting;

public class RoleSplit(IAppDatabaseProvider database, IJetveoLogger logger) : IHostedService
{

    public static readonly DateTime Marked = new DateTime(1900, 1, 1);

    public System.Threading.Tasks.Task StartAsync(System.Threading.CancellationToken cancellationToken)
    {
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                using var db = database.CreateDbContextForUser(App.Security.TechnicalUsers.Scheduler);
                var text = Run(db);
                if (text != "") logger.Info("[RoleSplit] " + text);
            }
            catch (Exception ex) { logger.Error("[RoleSplit] failed, the next start tries again: " + ex.Message, ex); }
        });
        return System.Threading.Tasks.Task.CompletedTask;
    }

    public System.Threading.Tasks.Task StopAsync(System.Threading.CancellationToken cancellationToken) => System.Threading.Tasks.Task.CompletedTask;

    public static Guid CopyId(Guid role, Guid tenant) => new Guid(MD5.HashData(role.ToByteArray().Concat(tenant.ToByteArray()).ToArray()));

    static string KeyOf(Role r) => (string.IsNullOrWhiteSpace(r.Code) ? r.Name ?? "" : r.Code).Trim().ToLowerInvariant();

    static HashSet<Guid> PermissionsOf(Role r) => (r.Permissions ?? new List<Permission>()).Select(p => p.Id).ToHashSet();

    public static Role Copy(AppDatabase db, Role from, Tenant tenant, string code, string name)
    {
        var made = db.RoleSet.Add(new Role { Tenant = tenant, Code = code, Name = name });
        db.SaveChanges();
        var id = made.Id;
        made = db.RoleSet.First(x => x.Id == id);
        foreach (var p in from.Permissions ?? new List<Permission>()) made.Permissions.Add(p);
        db.SaveChanges();
        return made;
    }

    public static string Run(AppDatabase db)
    {
        var mark = Marked;
        var roles = db.RoleSet.ToList();
        var filled = 0;
        foreach (var copy in roles.Where(r => r.ModifiedDate == mark))
        {
            var from = roles.FirstOrDefault(r => r.Id != copy.Id && CopyId(r.Id, copy.Tenant.Id) == copy.Id);
            if (from == null) App.Log.Warning($"[RoleSplit] {copy.Tenant.Code}: the role {copy.Code} was copied from a role that is gone; set its permissions by hand.");
            else foreach (var p in from.Permissions ?? new List<Permission>()) if (!copy.Permissions.Any(x => x.Id == p.Id)) copy.Permissions.Add(p);
            copy.ModifiedDate = DateTime.Now;
            filled++;
        }
        if (filled > 0) db.SaveChanges();

        var moved = 0; var made = 0;
        foreach (var m in db.TenantMembershipSet.Where(m => m.Roles.Any(r => r.Tenant != m.Tenant)).ToList())
        {
            foreach (var foreign in m.Roles.Where(r => r.Tenant.Id != m.Tenant.Id).ToList())
            {
                var key = KeyOf(foreign); var wanted = PermissionsOf(foreign);
                var own = roles.FirstOrDefault(r => r.Tenant.Id == m.Tenant.Id && (KeyOf(r) == key || KeyOf(r) == key + "_shared") && PermissionsOf(r).SetEquals(wanted));
                if (own == null)
                {

                    var taken = roles.Any(r => r.Tenant.Id == m.Tenant.Id && KeyOf(r) == key);
                    own = Copy(db, foreign, m.Tenant, taken ? KeyOf(foreign).ToUpperInvariant() + "_SHARED" : foreign.Code ?? "", foreign.Name ?? "");
                    roles.Add(own);
                    made++;
                    if (taken) App.Log.Warning($"[RoleSplit] {m.Tenant.Code}: its role {foreign.Code} gives other permissions than the shared one; the shared one was copied as {own.Code}.");
                }
                m.Roles.Remove(foreign);
                if (!m.Roles.Any(r => r.Id == own.Id)) m.Roles.Add(own);
                moved++;
            }
        }
        if (moved > 0) db.SaveChanges();
        return filled + moved == 0 ? "" : $"{filled} role(s) got their permissions, {moved} membership role(s) moved to the own company's role, {made} more copied.";
    }
}
