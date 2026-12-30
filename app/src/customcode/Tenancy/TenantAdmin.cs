namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

public static class TenantAdmin
{

    public static Tenant Ensure(AppDatabase db, string code, string name)
    {
        code = (code ?? "").Trim().ToUpperInvariant();
        if (code == "") throw new BusinessException("A tenant needs a code.");
        var tenant = db.TenantSet.FirstOrDefault(t => t.Code == code);
        if (tenant == null)
        {
            tenant = db.TenantSet.Add(new Tenant
            {
                Code = code,
                Name = string.IsNullOrWhiteSpace(name) ? code : name.Trim(),
                IdentificationNumber = "",
                VatIdentificationNumber = "",
                Street = "",
                City = "",
                PostalCode = "",
                Country = "CZ",
                BankAccount = "",
                DefaultLanguage = "en",
                DefaultCurrency = "CZK",
                Active = true,
            });
            PublicPortal.EnsureLinkSecret(tenant);
            App.Log.Info($"Tenant {code} created.");
        }
        return tenant;
    }

    public static NumberSeries EnsureSeries(AppDatabase db, Tenant tenant, string docType, string prefix, string pattern)
    {
        var existing = NumberSeriesService.SeriesOf(db, tenant, docType);
        if (existing != null) return existing;
        return db.NumberSeriesSet.Add(new NumberSeries
        {
            Tenant = tenant,
            DocType = docType,
            Prefix = prefix,
            Pattern = pattern,
            Counter = 0,
            YearReset = true,
            LastYear = DateTime.Today.Year,
        });
    }

    public static string MoveCompaniesToTenant(AppDatabase db, string companies, Tenant tenant, bool dryRun)
    {
        if (tenant == null) throw new BusinessException("Choose the tenant to move the companies to.");
        var keys = (companies ?? "").Split(new[] { '\n', '\r', ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x != "").ToList();
        if (keys.Count == 0) throw new BusinessException($"Name the companies to move to {tenant.Code} (names or company ID).");
        var tid = tenant.Id;
        var all = db.CompanySet.ToList();
        var picked = new List<Company>();
        var missing = new List<string>();
        foreach (var key in keys)
        {
            var hits = all.Where(c => string.Equals((c.ICO ?? "").Trim(), key, StringComparison.OrdinalIgnoreCase) || string.Equals((c.Name ?? "").Trim(), key, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 0) missing.Add(key);
            if (hits.Count > 1) throw new BusinessException($"'{key}' names {hits.Count} companies ({string.Join(", ", hits.Select(c => c.Name + " " + (c.Tenant?.Code ?? "-")))}) - use the company ID.");
            picked.AddRange(hits.Where(c => !picked.Contains(c)));
        }
        if (missing.Count > 0) throw new BusinessException("No company " + string.Join(", ", missing.Select(m => "'" + m + "'")) + ".");
        var moving = picked.Where(c => c.Tenant == null || c.Tenant.Id != tid).ToList();
        var already = picked.Count - moving.Count;
        var ids = moving.Select(c => c.Id).ToList();

        var apps = db.ProductSet.Where(a => ids.Contains(a.Company.Id)).ToList();
        var appIds = apps.Select(a => a.Id).ToList();
        var projects = db.CaseSet.Where(p => ids.Contains(p.Company.Id) || appIds.Contains(p.Product.Id)).ToList();
        var projectIds = projects.Select(p => p.Id).ToList();
        var activities = db.ActivitySet.Where(a => projectIds.Contains(a.Case.Id) || appIds.Contains(a.Product.Id)).ToList();
        var items = db.WorkItemSet.Where(i => projectIds.Contains(i.Case.Id) || appIds.Contains(i.Product.Id) || ids.Contains(i.Company.Id)).ToList();

        var people = projects.Select(p => p.Owner).Concat(apps.Select(a => a.Owner)).Concat(apps.Select(a => a.BackupOwner))
            .Concat(activities.Where(a => !a.EmployeeInvoiced).Select(a => a.Employee))
            .Where(e => e != null && e.Status == EmployeeStatus.ACTIVE).Distinct().OrderBy(e => e.Name).ToList();
        var noMember = people.Where(e => e.Account == null || !TenantContext.IsMember(db, e.Account, tenant)).Select(e => e.Name).ToList();
        var noRate = people.Where(e => !noMember.Contains(e.Name) && !DeveloperRate.HasRate(DeveloperRate.MembershipOf(db, e, tenant))).Select(e => e.Name).ToList();

        var unpaid = activities.Where(a => !a.EmployeeInvoiced).ToList();
        var restamped = 0;
        if (!dryRun)
        {
            foreach (var c in moving) c.Tenant = tenant;
            foreach (var a in apps) a.Tenant = tenant;
            foreach (var p in projects) p.Tenant = tenant;
            foreach (var a in activities) a.Tenant = tenant;
            foreach (var i in items) i.Tenant = tenant;
            foreach (var a in unpaid)
            {
                var m = DeveloperRate.MembershipOf(db, a.Employee, tenant);
                if (!DeveloperRate.HasRate(m) || !m.RateValidFrom.HasValue || a.DateStart < m.RateValidFrom.Value) continue;
                DeveloperRate.Stamp(db, a);
                restamped++;
            }
            db.SaveChanges();
        }
        var text = (dryRun ? "Dry run - nothing was written. Would move to " : "Moved to ") + $"{tenant.Code}: {moving.Count} company(ies) ({string.Join(", ", moving.Select(c => c.Name))}), " +
            $"{apps.Count} application(s), {projects.Count} project(s), {activities.Count} activit(ies) ({unpaid.Count} not paid yet" + (dryRun ? "" : $", {restamped} at the rate of {tenant.Code} from its valid-from date") + $"), {items.Count} Inbox item(s)." +
            (already > 0 ? $" {already} company(ies) already in {tenant.Code}." : "") +
            (noMember.Count > 0 ? $" No membership in {tenant.Code}: {string.Join(", ", noMember)}." : "") +
            (noRate.Count > 0 ? $" No rate in {tenant.Code}: {string.Join(", ", noRate)} (their time keeps the old rate)." : "");
        App.Log.Info("[Move companies] " + text);
        return text;
    }

    public static void OnCreated(AppDatabase db, Tenant tenant, BusinessUser creator, Tenant templateTenant = null)
    {
        if (tenant == null) return;
        var user = tenant.CreatedBy ?? creator;
        var tid = tenant.Id;
        if (user != null && user.Type != BusinessUserType.TechnicalUser && !db.TenantMembershipSet.Any(m => m.Tenant.Id == tid && m.User == user))
        {
            Member(db, user, tenant, TenantRole.OWNER);
            App.Log.Info($"Tenant {tenant.Code}: {user.Name} is its OWNER (created it).");
        }
        EnsureSeries(db, tenant, NumberSeriesService.Project, (tenant.Code ?? "").Trim().ToUpperInvariant() + "-P", "{prefix}{yy}-{seq:4}");
        PublicPortal.EnsureLinkSecret(tenant);
        db.SaveChanges();

        if (user != null && user.Type != BusinessUserType.TechnicalUser)
        {
            var copied = SharedConfigSplit.CopyDefaults(db, tenant, templateTenant);
            if (copied != "") App.Log.Info("Tenant " + copied);

            if (ProjectSettings.FullCompany(tenant) && ProjectSettings.EnsureDefaults(db, tenant) > 0) db.SaveChanges();
        }
    }

    public static string WhyNotDelete(AppDatabase db, Tenant tenant)
    {
        if (tenant == null) return "No tenant.";
        var id = tenant.Id;
        var used = new List<string>();
        void Count(string what, int n) { if (n > 0) used.Add($"{n} {what}"); }
        Count("company(ies)", db.CompanySet.Count(x => x.Tenant.Id == id));
        Count("application(s)", db.ProductSet.Count(x => x.Tenant.Id == id));
        Count("project(s)", db.CaseSet.Count(x => x.Tenant.Id == id));
        Count("activit(ies)", db.ActivitySet.Count(x => x.Tenant.Id == id));
        Count("statement(s)", db.InvoiceSet.Count(x => x.Tenant.Id == id));
        Count("Inbox item(s)", db.WorkItemSet.Count(x => x.Tenant.Id == id));
        Count("request(s)", db.RequestSet.Count(x => x.Tenant.Id == id));
        Count("meeting(s)", db.MeetingSet.Count(x => x.Tenant.Id == id));
        Count("document(s)", db.CaseDocumentSet.Count(x => x.Tenant.Id == id));
        Count("mailbox(es)", db.MailboxSet.Count(x => x.Tenant.Id == id));
        Count("personal note(s)", db.PersonalNoteSet.Count(x => x.Tenant.Id == id));
        Count("closed month(s)", db.TimeMonthSet.Count(x => x.Tenant.Id == id));
        Count("AI call(s)", db.AiCallLogSet.Count(x => x.Tenant.Id == id));
        var people = db.EmployeeSet.Where(x => x.Account == null && x.CurrentTenant != null && x.CurrentTenant.Id == id).Select(x => x.Name).ToList().OrderBy(n => n).ToList();
        if (people.Count > 0) used.Add($"{people.Count} person(s) without an account ({string.Join(", ", people.Take(10))}{(people.Count > 10 ? ", ..." : "")})");
        return used.Count == 0 ? null : $"{tenant.Code} still has {string.Join(", ", used)} - move or delete them first.";
    }

    public static string Delete(AppDatabase db, IBusinessContext ctx, Tenant tenant)
    {
        if (!TenancyUi.IsDeveloperAdmin(ctx)) throw new BusinessException("Only a developer with the Admin claim deletes a tenant.");
        var why = WhyNotDelete(db, tenant);
        if (why != null) throw new BusinessException(why);
        var id = tenant.Id;
        var code = tenant.Code;
        db.TenantMembershipSet.DeleteRange(db.TenantMembershipSet.Where(x => x.Tenant.Id == id).ToList());
        db.TenantIntegrationSet.DeleteRange(db.TenantIntegrationSet.Where(x => x.Tenant.Id == id).ToList());
        db.ApiTokenSet.DeleteRange(db.ApiTokenSet.Where(x => x.Tenant.Id == id).ToList());
        db.NumberSeriesSet.DeleteRange(db.NumberSeriesSet.Where(x => x.Tenant.Id == id).ToList());
        db.DayBriefSet.DeleteRange(db.DayBriefSet.Where(x => x.Tenant.Id == id).ToList());
        db.TimeLogProposalSet.DeleteRange(db.TimeLogProposalSet.Where(x => x.Tenant.Id == id).ToList());
        db.TimeDescribeRunSet.DeleteRange(db.TimeDescribeRunSet.Where(x => x.Tenant.Id == id).ToList());
        DeleteConfig(db, id);
        foreach (var e in db.EmployeeSet.Where(x => x.CurrentTenant.Id == id).ToList()) e.CurrentTenant = null;
        db.TenantSet.DeleteRange(new[] { tenant });
        db.SaveChanges();
        App.Log.Info($"Tenant {code} deleted by {ctx.User.Name}.");
        return $"Tenant {code} deleted.";
    }

    static void DeleteConfig(AppDatabase db, Guid id)
    {
        var disciplines = db.DisciplineSet.Where(x => x.Tenant.Id == id).ToList();
        var dids = disciplines.Select(x => x.Id).ToList();
        foreach (var e in db.EmployeeSet.Where(x => x.Discipline != null && dids.Contains(x.Discipline.Id)).ToList()) e.Discipline = null;
        foreach (var w in db.WorkItemSet.Where(x => x.Discipline != null && dids.Contains(x.Discipline.Id)).ToList()) w.Discipline = null;

        db.ProjectSourceSet.DeleteRange(db.ProjectSourceSet.Where(x => x.Tenant.Id == id).ToList());
        db.LoadCellSet.DeleteRange(db.LoadCellSet.Where(x => x.Tenant.Id == id).ToList());
        db.LoadRunSet.DeleteRange(db.LoadRunSet.Where(x => x.Tenant.Id == id).ToList());
        db.ProcessRuleSet.DeleteRange(db.ProcessRuleSet.Where(x => x.Tenant.Id == id).ToList());
        db.DocumentTemplateSet.DeleteRange(db.DocumentTemplateSet.Where(x => x.Tenant.Id == id).ToList());
        var processes = db.CaseProcessSet.Where(x => x.Tenant.Id == id).ToList();
        var pids = processes.Select(x => x.Id).ToList();
        db.ProcessGateSet.DeleteRange(db.ProcessGateSet.Where(g => pids.Contains(g.Process.Id)).ToList());
        db.CaseProcessSet.DeleteRange(processes);
        db.DisciplineSet.DeleteRange(disciplines);
        db.AiPromptSet.DeleteRange(db.AiPromptSet.Where(x => x.Tenant.Id == id).ToList());
        var models = db.AiModelSet.Where(x => x.Tenant.Id == id).ToList();
        foreach (var m in models) m.BackupModel = null;
        db.AiModelSet.DeleteRange(models);
        db.SlaTargetSet.DeleteRange(db.SlaTargetSet.Where(x => x.Tenant.Id == id).ToList());
        db.RoleSet.DeleteRange(db.RoleSet.Where(x => x.Tenant.Id == id).ToList());
        db.HolidaySet.DeleteRange(db.HolidaySet.Where(x => x.Tenant.Id == id).ToList());
        db.PriorityLabelSet.DeleteRange(db.PriorityLabelSet.Where(x => x.Tenant.Id == id).ToList());
    }

    public static TenantMembership Member(AppDatabase db, BusinessUser user, Tenant tenant, TenantRole role, bool active = true)
    {
        var tid = tenant.Id;
        var u = user;
        var m = db.TenantMembershipSet.FirstOrDefault(x => x.User == u && x.Tenant.Id == tid);
        if (m == null)
            m = db.TenantMembershipSet.Add(new TenantMembership { User = user, Tenant = tenant, Role = role, Active = active });
        else { m.Role = role; m.Active = active; }
        return m;
    }

}
