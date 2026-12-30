namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class SettingsExport
{
    public const string Shared = "SHARED";

    public static List<Tenant> TenantsOf(AppDatabase db, IBusinessContext ctx, bool allManaged = false)
    {
        var current = TenantContext.Current(db, ctx);
        var list = allManaged || current == null ? Scope.ManagedTenants(db, ctx, db.TenantSet).ToList() : new List<Tenant>();
        if (current != null && list.All(t => t.Id != current.Id)) list.Add(current);
        return list.OrderBy(t => t.Code).ToList();
    }

    public static bool ManagesOthers(AppDatabase db, IBusinessContext ctx)
    {
        var current = TenantContext.Current(db, ctx)?.Id;
        return Scope.ManagedTenants(db, ctx, db.TenantSet).Any(t => t.Id != current);
    }

    public static SettingsFileDto Build(AppDatabase db, IReadOnlyList<Tenant> tenants, DateTime now, Tenant planTenant = null, Func<Tenant, bool> seesSecret = null)
    {
        planTenant = PlanTenant(tenants, planTenant);
        var ids = new HashSet<Guid>(tenants.Select(t => t.Id));
        bool Mine(Tenant t) => t != null && ids.Contains(t.Id);
        string Code(Tenant t) => t == null ? Shared : t.Code;

        var providers = db.CompanySet.Where(c => c.ServiceProvider).ToList().Where(c => Mine(c.Tenant)).OrderBy(c => c.Name).ToList();
        var memberUsers = new HashSet<Guid>(db.TenantMembershipSet.Where(m => m.Active).ToList()
            .Where(m => m.Tenant != null && ids.Contains(m.Tenant.Id) && m.User != null).Select(m => m.User.Id));
        bool PersonMine(Employee e) => e.Account == null
            ? (e.CurrentTenant != null && ids.Contains(e.CurrentTenant.Id))
            : memberUsers.Contains(e.Account.Id);

        return new SettingsFileDto
        {
            Kind = YamlIo.SettingsKind,
            ExportedAt = now,
            EnumOptions = EnumOptions(),

            Plan = planTenant != null ? PlanImport.ExportSettings(db, planTenant) : null,
            Tenants = tenants.Select(t => new TenantSettingsDto
            {
                Code = t.Code,
                Name = t.Name,
                IdentificationNumber = t.IdentificationNumber,
                VatIdentificationNumber = t.VatIdentificationNumber,
                Street = t.Street,
                City = t.City,
                PostalCode = t.PostalCode,
                Country = t.Country,
                BankAccount = seesSecret != null && seesSecret(t) ? t.BankAccount : null,
                DefaultLanguage = t.DefaultLanguage,
                DefaultCurrency = t.DefaultCurrency,
                Active = t.Active,
                SmtpServer = t.SmtpServer,
                SmtpPort = t.SmtpPort,
                SmtpSecurity = t.SmtpSecurity?.Code,
                SmtpLogin = t.SmtpLogin,
                SmtpPassword = Secrets.Exported(t.SmtpPassword),
                MailFromEmail = t.MailFromEmail,
                MailFromName = t.MailFromName,
                ReportDailyActivity = t.ReportDailyActivity,
                ReportOpenProjects = t.ReportOpenProjects,
                DocLogo = t.DocLogo,
                DocAccentColor = t.DocAccentColor,
                DocTextColor = t.DocTextColor,
                DocCss = YamlIo.Text(t.DocCss),
                DailySummary = t.DailySummary,
                DailySummaryHour = t.DailySummaryHour,
                DailySummaryPrivateEmail = t.DailySummaryPrivateEmail,
                DailySummaryTaskLinks = t.DailySummaryTaskLinks,
                TaskChangeMail = t.TaskChangeMail,
                AutoSendStatus = t.AutoSendStatus,
                NumberSeries = db.NumberSeriesSet.Where(s => s.Tenant.Id == t.Id).ToList().OrderBy(s => s.DocType)
                    .Select(s => new NumberSeriesDto { DocType = s.DocType, Prefix = s.Prefix, Pattern = s.Pattern, Counter = s.Counter, YearReset = s.YearReset }).ToList(),
                Roles = db.RoleSet.Where(r => r.Tenant.Id == t.Id).ToList().OrderBy(r => r.Code)
                    .Select(r => new RoleDto { Code = r.Code, Name = r.Name, Permissions = (r.Permissions ?? new List<Permission>()).Select(p => p.Code).OrderBy(c => c).ToList() }).ToList(),
                Integrations = db.TenantIntegrationSet.Where(i => i.Tenant.Id == t.Id).ToList().OrderBy(i => i.Partner?.Code)
                    .Select(i => new IntegrationDto { Partner = i.Partner?.Code, Url = i.Url, RemoteTenantCode = i.RemoteTenantCode, Enabled = i.Enabled, Note = i.Note, ApiKey = Secrets.Exported(i.ApiKey) }).ToList(),
                Members = db.TenantMembershipSet.Where(m => m.Tenant.Id == t.Id).ToList().Where(m => m.User != null)
                    .Select(m => new MemberDto
                    {
                        User = YamlIo.Has(m.User.Email) ? m.User.Email : m.User.Login,
                        Role = m.Role?.Code,
                        Active = m.Active,
                        Rate = m.Rate,
                        RateMonthly = m.RateMonthly,
                        RateCurrency = m.RateCurrency?.Code,
                        RateValidFrom = m.RateValidFrom,
                        Payer = m.Payer?.Name,
                        Roles = (m.Roles ?? new List<Role>()).Select(x => x.Code).OrderBy(x => x).ToList(),
                    }).OrderBy(m => m.User).ToList(),
            }).ToList(),
            Providers = providers.Select(c => new ProviderDto
            {
                Id = c.Id,
                Tenant = c.Tenant?.Code ?? "",
                Name = c.Name,
                Ico = c.ICO,
                Vat = c.VAT,
                PayVat = c.PayVAT,
                Street = c.Street,
                City = c.City,
                Zip = c.ZIP,
                Country = c.Country,
                Domain = c.Domain,
                BillingEmail = c.BillingEmail,
                Language = c.Language?.Code,
                CompanyStatus = c.CompanyStatus?.Code,
            }).ToList(),
            People = db.EmployeeSet.ToList().Where(e => PersonMine(e)).OrderBy(e => e.Name).Select(e => new PersonDto
            {
                Id = e.Id,
                Name = e.Name,
                ShortName = e.ShortName,
                AccountEmail = e.Account == null ? null : (YamlIo.Has(e.Account.Email) ? e.Account.Email : e.Account.Login),
                Color = e.Color,
                Status = e.Status?.Code,
                EmployeeType = e.EmployeeType?.Code,
                WeeklyHours = e.WeeklyHours,
                Notifications = e.Notifications,
                DailySummaryOff = e.DailySummaryOff ? true : (bool?)null,
                PrivateEmail = e.PrivateEmail,
                Ico = e.ICO,
                Vat = e.VAT,
                PayVat = e.PayVAT,
                InvoicingApp = e.InvoicingApp,
                CurrentTenant = e.CurrentTenant?.Code,
                StartDate = e.StartDate,
                EndDate = e.EndDate,
                Discipline = e.Discipline?.Code,
                DailyProjectHours = e.DailyProjectHours,
            }).ToList(),
            SlaTargets = db.SlaTargetSet.ToList().Where(x => Mine(x.Tenant)).OrderBy(x => Code(x.Tenant)).ThenBy(x => x.Level?.Code).Select(x => new SlaTargetDto
            {
                Id = x.Id,
                Tenant = Code(x.Tenant),
                Level = x.Level?.Code,
                ResponseHours = x.ResponseHours,
                ResolutionHours = x.ResolutionHours,
                AtRiskHours = x.AtRiskHours,
                BusinessHours = x.BusinessHours,
                Note = x.Note,
            }).ToList(),
            AiModels = db.AiModelSet.ToList().Where(x => Mine(x.Tenant)).OrderBy(x => Code(x.Tenant)).ThenBy(x => x.Name).Select(x => new AiModelDto
            {
                Id = x.Id,
                Tenant = Code(x.Tenant),
                Name = x.Name,
                Provider = x.Provider,
                Endpoint = x.Endpoint,
                Model = x.ModelName,
                MaxTokens = x.MaxTokens,
                Active = x.Active,
                ApiKey = Secrets.Exported(x.ApiKey),
                BackupModel = x.BackupModel == null ? null : x.BackupModel.Name,
            }).ToList(),
            AiPrompts = db.AiPromptSet.ToList().Where(x => Mine(x.Tenant)).OrderBy(x => Code(x.Tenant)).ThenBy(x => x.Code).Select(x => new AiPromptDto
            {
                Id = x.Id,
                Tenant = Code(x.Tenant),
                Code = x.Code,
                Name = x.Name,
                Model = x.Model?.Name,
                Active = x.Active,
                SystemPrompt = YamlIo.Text(x.SystemPrompt),
                UserTemplate = YamlIo.Text(x.UserTemplate),
            }).ToList(),

            Mailboxes = db.MailboxSet.ToList().Where(m => Mine(m.Tenant)).OrderBy(m => m.Name).Select(m => new MailboxDto
            {
                Id = m.Id,
                Name = m.Name,
                Tenant = Code(m.Tenant),
                Server = m.Server,
                SmtpServer = m.SmtpServer,
                Email = m.Email,
                MailboxType = m.MailboxType?.Code,
                Autoprocessing = m.Autoprocessing,
                TimeIntervalCheckInMinutes = m.TimeIntervalCheckInMinutes,
                Password = Secrets.Exported(m.Password),
            }).ToList(),
        };
    }

    public static string Yaml(AppDatabase db, IReadOnlyList<Tenant> tenants, DateTime now, out SettingsFileDto dto, Tenant planTenant = null, Func<Tenant, bool> seesSecret = null)
    {
        planTenant = PlanTenant(tenants, planTenant);
        dto = Build(db, tenants, now, planTenant, seesSecret);
        return YamlIo.Serialize(dto, Header(tenants, planTenant, now));
    }

    static Tenant PlanTenant(IReadOnlyList<Tenant> tenants, Tenant planTenant) =>
        planTenant != null && tenants.Any(t => t.Id == planTenant.Id) ? planTenant : tenants.FirstOrDefault();

    public static string Summary(SettingsFileDto d) =>
        $"{d.Tenants?.Count ?? 0} tenant(s) with {d.Tenants?.Sum(t => t.Members?.Count ?? 0) ?? 0} member(s), {d.Providers?.Count ?? 0} provider(s), {d.People?.Count ?? 0} person(s), " +
        $"{d.SlaTargets?.Count ?? 0} SLA target(s), {d.AiModels?.Count ?? 0} AI model(s), {d.AiPrompts?.Count ?? 0} AI prompt(s), {d.Mailboxes?.Count ?? 0} mailbox(es)";

    public static Dictionary<string, List<string>> EnumOptions() => new Dictionary<string, List<string>>
    {
        ["permission"] = YamlIo.Codes<Permission>(),
        ["integrationPartner"] = YamlIo.Codes<IntegrationPartner>(),
        ["docType"] = new List<string> { NumberSeriesService.Project, NumberSeriesService.Invoice },
        ["companyStatus"] = YamlIo.Codes<CompanyStatus>(),
        ["language"] = YamlIo.Codes<Language>(),
        ["currency"] = YamlIo.Codes<Currency>().Where(c => c != "PERCENT").ToList(),
        ["tenantRole"] = YamlIo.Codes<TenantRole>(),
        ["employeeStatus"] = YamlIo.Codes<EmployeeStatus>(),
        ["employeeType"] = YamlIo.Codes<EmployeeType>(),
        ["slaLevel"] = YamlIo.Codes<SlaLevel>().Where(c => c != "NONE").ToList(),
        ["aiProvider"] = new List<string> { AiService.Anthropic, AiService.OpenAi },
        ["mailboxType"] = YamlIo.Codes<MailboxType>(),
        ["smtpSecurity"] = YamlIo.Codes<SmtpSecurity>(),
    };

    private static IEnumerable<string> Header(IReadOnlyList<Tenant> tenants, Tenant planTenant, DateTime now) => new[]
    {
        "Makej settings export (Settings > Import & Export > Import settings reads it back).",
        $"Exported {now:yyyy-MM-dd HH:mm} for the tenants: {(tenants.Count == 0 ? "(none - tenancy not configured)" : string.Join(", ", tenants.Select(t => t.Code)))}"
            + (tenants.Count > 1 && planTenant != null ? $" (every tenant the person manages; `plan:` is of {planTenant.Code}, the tenant the export ran in)." : "."),
        "",
        "How the import reads this file (it never deletes anything and refuses the whole file on any error):",
        "  - records match on `id`, then on their key: tenant code; number series docType, role code, integration partner",
        "    within the tenant; member by user e-mail within the tenant; provider ico, then name; person (accountEmail,",
        "    shortName, name) and mailbox by name;",
        "    SLA target level, AI model name and AI prompt code within their tenant;",
        "  - a missing field leaves the stored value alone; lists (permissions, skills) replace the stored list when present;",
        "  - codebook values are codes - the allowed ones are in `_enumOptions`;",
        "  - `tenant:` empty = the tenant the import runs in, SHARED = the row shared by every tenant;",
        "  - secrets are never exported, only env:VARIABLE references to them (the instance's environment variable):",
        "    add `apiKey:` (integrations, AI models), `password:` (mailboxes), `smtpPassword:` (a tenant's mail) to set",
        "    them - the value itself or env:VARIABLE; a missing one keeps the stored secret;",
        "  - a tenant's smtp* / mailFrom* fields are its outgoing mail (Settings > Mail); a mailbox's `tenant:` is the",
        "    tenant code of a company's mailbox or SHARED (missing: a new mailbox is shared, an existing one keeps its tenant);",
        "  - a tenant's reportDailyActivity / reportOpenProjects switch its automatic reports (Settings > Mail > Automatic",
        "    reports); they go out only with the Reports module on (`plan: modules: reports`);",
        "  - a tenant's doc* fields are its document look (Settings > Templates > Document look): docLogo a data URI",
        "    (data:image/png;base64,...), docAccentColor / docTextColor #rrggbb, docCss extra CSS; empty = the default look;",
        "  - a state (company, person status) is written when the record is created, never changed on an existing one;",
        "  - a member's rate (rate, rateMonthly, rateCurrency, rateValidFrom, payer) is what the person is paid in that tenant;",
        "    time already logged keeps the rate it was stamped with (Set rate on the member re-prices the unpaid time);",
        "  - number series `counter:` is written only when the series is created.",
        "  - `plan:` is the plan configuration of the tenant the export ran in (modules, weekly hours, overload, task size",
        "    hours, process templates with gates, rules, disciplines, holidays, priority labels, document templates; files",
        "    from earlier versions with several tenants: of the first one); the import writes it into the tenant of a",
        "    file with one tenant (also on a fresh instance), into the tenant it runs in for a file with several tenants.",
        "    `plan: timeMonthClose` is the tenant's month close of time logs (Settings > Modules > Time, off by default);",
        "    the locked months themselves are data and are not exported.",
        "    `plan: projectOverview` / `projectCapacities` show the tabs Overview and Capacity of a project",
        "    (Settings > Modules > Plan, on by default).",
        "    `plan: processes` carry the defaults of a new project (billing, approval, customerVisible); `projectSources`",
        "    are the sources of requests and projects (process = the process a new project gets), matched by code.",
        "Not in this file (set them in the platform / by hand): features (FlowErpAPI, OutgoingEmailOverride), configuration items,",
        "platform users and their claims, API tokens, secrets of people (API URL / key), documents (logos, contracts).",
        "People's absences are in the project management export (makej-pm). A platform user sees a company only with a",
        "membership in it (members of the tenant); the import gives none by itself.",
        "Customers, applications and projects are in the data export (Export data), project management in makej-pm,",
        "statements, mails, Inbox items, project messages and logged time in makej-records.",
    };
}
