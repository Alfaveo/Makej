namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class SettingsImport
{
    public sealed class Options
    {
        public string FileName = "";

        public bool DryRun;

        public Func<Tenant, bool> MayChangeTenant;
    }

    public static SettingsFileDto Parse(string yaml, out string error) =>
        YamlIo.Parse<SettingsFileDto>(yaml, YamlIo.SettingsKind, "Customers, applications and projects go through Import data.", out error);

    public static string Label(Tenant tenant) => tenant?.Code ?? "all tenants";

    public static ImportReport Run(AppDatabase db, Tenant currentTenant, string yaml, Options options = null)
    {
        options ??= new Options();
        var report = new ImportReport { DryRun = options.DryRun, FileName = options.FileName ?? "" };
        var data = Parse(yaml, out var error);
        if (data == null) { report.Refused = true; report.Errors.Add(error); return report; }
        Normalize(data);
        if (data.Tenants.Count + data.Providers.Count + data.People.Count + data.SlaTargets.Count
            + data.AiModels.Count + data.AiPrompts.Count + data.Mailboxes.Count == 0 && data.Plan == null)
        {
            report.Refused = true;
            report.Errors.Add("the file carries no settings (no tenants, people, SLA targets, AI models, prompts or mailboxes) - a data export goes through Import data");
            return report;
        }

        Validate(db, data, report);
        if (options.MayChangeTenant != null)
        {
            foreach (var dto in data.Tenants.Where(t => YamlIo.Has(t.Code)))
            {
                var code = dto.Code.Trim().ToUpperInvariant();
                var existing = db.TenantSet.FirstOrDefault(t => t.Code == code);
                if (existing != null && (currentTenant == null || existing.Id != currentTenant.Id) && !options.MayChangeTenant(existing))
                    report.Errors.Add($"tenants {dto.Code}: you do not manage this company - switch to it first or ask its administrator");
            }
        }
        if (report.Errors.Count > 0) { report.Refused = true; LogResult(report, currentTenant); return report; }

        var w = new Writer(db, currentTenant, report, options.DryRun);
        w.Tenants(data.Tenants);
        w.Providers(data.Providers);

        var planTenant = currentTenant;
        if (data.Tenants.Count == 1 && YamlIo.Has(data.Tenants[0].Code))
        {
            var code = data.Tenants[0].Code.Trim();
            planTenant = db.TenantSet.Local.FirstOrDefault(t => t.Code == code) ?? db.TenantSet.FirstOrDefault(t => t.Code == code);
        }
        if (data.Plan != null) PlanImport.Settings(db, planTenant, data.Plan, report, options.DryRun);
        w.Members(data.Tenants);
        w.People(data.People);
        w.SlaTargets(data.SlaTargets);
        w.AiModels(data.AiModels);
        w.AiPrompts(data.AiPrompts);
        w.Mailboxes(data.Mailboxes);
        if (!options.DryRun && data.Tenants.Count > 0)
        {
            var secrets = db.TenantSet.ToList().Where(PublicPortal.EnsureLinkSecret).Select(t => t.Code).ToList();
            if (secrets.Count > 0)
            {
                db.SaveChanges();
                report.Notes.Add($"Public link secret made for {string.Join(", ", secrets)}.");
            }
        }
        LogResult(report, currentTenant);
        return report;
    }

    private static void LogResult(ImportReport report, Tenant tenant)
    {
        var text = $"Settings import ({report.FileName}): " + report.Message("Settings", Label(tenant));
        if (report.Refused) App.Log.Warning(text); else App.Log.Info(text);
    }

    private static void Normalize(SettingsFileDto d)
    {
        d.Tenants ??= new List<TenantSettingsDto>();
        d.Providers ??= new List<ProviderDto>();
        d.People ??= new List<PersonDto>();
        d.SlaTargets ??= new List<SlaTargetDto>();
        d.AiModels ??= new List<AiModelDto>();
        d.AiPrompts ??= new List<AiPromptDto>();
        d.Mailboxes ??= new List<MailboxDto>();
        foreach (var t in d.Tenants)
        {
            t.NumberSeries ??= new List<NumberSeriesDto>();
            t.Roles ??= new List<RoleDto>();
            t.Integrations ??= new List<IntegrationDto>();
            t.Members ??= new List<MemberDto>();
        }
    }

    public static void Validate(AppDatabase db, SettingsFileDto d, ImportReport r)
    {
        void E(string m) => r.Errors.Add(m);
        void CodeOk<T>(string value, string where, string field) where T : class, ICodebookEntry<T>
        {
            if (YamlIo.Has(value) && YamlIo.Code<T>(value) == null) E($"{where}: unknown {field} '{value}'");
        }
        void Unique<T>(IEnumerable<T> rows, Func<T, string> key, string what)
        {
            foreach (var g in rows.Select(key).Where(YamlIo.Has).GroupBy(k => k.Trim().ToUpperInvariant()).Where(g => g.Count() > 1))
                E($"{what} '{g.First()}' is in the file {g.Count()} times");
        }

        var dbTenants = db.TenantSet.ToList();
        var fileTenants = d.Tenants.Where(t => YamlIo.Has(t.Code)).Select(t => t.Code.Trim().ToUpperInvariant()).ToList();
        void TenantOk(string code, string where)
        {
            if (!YamlIo.Has(code) || YamlIo.Same(code, SettingsExport.Shared)) return;
            var c = code.Trim().ToUpperInvariant();
            if (!fileTenants.Contains(c) && dbTenants.All(t => t.Code != c)) E($"{where}: tenant '{code}' is neither in the file nor in the instance");
        }
        string TenantKey(string code) => YamlIo.Has(code) ? code.Trim().ToUpperInvariant() : "";

        foreach (var t in d.Tenants)
        {
            if (!YamlIo.Has(t.Code)) { E("tenants: a tenant without a code"); continue; }
            var w = "tenants " + t.Code;
            CodeOk<SmtpSecurity>(t.SmtpSecurity, w, "smtpSecurity");
            if (t.SmtpPort.HasValue && (t.SmtpPort.Value <= 0 || t.SmtpPort.Value > 65535)) E($"{w}: smtpPort {t.SmtpPort} is not a port (1-65535)");
            if (YamlIo.Has(t.MailFromEmail) && !t.MailFromEmail.Contains("@")) E($"{w}: mailFromEmail '{t.MailFromEmail}' is not an e-mail address");
            if (!DocLook.LogoOk(t.DocLogo)) E($"{w}: docLogo is not an image data URI (data:image/png;base64,...)");
            if (!DocLook.ColorOk(t.DocAccentColor)) E($"{w}: docAccentColor '{t.DocAccentColor}' is not a colour #rrggbb");
            if (!DocLook.ColorOk(t.DocTextColor)) E($"{w}: docTextColor '{t.DocTextColor}' is not a colour #rrggbb");
            foreach (var s in t.NumberSeries)
            {
                var dt = (s.DocType ?? "").Trim().ToUpperInvariant();
                if (dt != NumberSeriesService.Project && dt != NumberSeriesService.Invoice) E($"{w}: number series docType '{s.DocType}' must be PROJECT or INVOICE");
                if (YamlIo.Has(s.Pattern) && !s.Pattern.Contains("{seq")) E($"{w}: number series {dt} pattern '{s.Pattern}' has no {{seq}} token");
                if (s.Counter.HasValue && s.Counter.Value < 0) E($"{w}: number series {dt} counter must not be negative");
            }
            Unique(t.NumberSeries, s => s.DocType, w + ": number series");
            foreach (var role in t.Roles)
            {
                if (!YamlIo.Has(role.Code)) E($"{w}: a role without a code");
                foreach (var p in role.Permissions ?? new List<string>()) CodeOk<Permission>(p, $"{w} role {role.Code}", "permission");
            }
            Unique(t.Roles, x => x.Code, w + ": role");
            foreach (var i in t.Integrations)
            {
                if (!YamlIo.Has(i.Partner)) E($"{w}: an integration without a partner");
                else CodeOk<IntegrationPartner>(i.Partner, w, "integration partner");
            }
            Unique(t.Integrations, x => x.Partner, w + ": integration");
            foreach (var m in t.Members)
            {
                if (!YamlIo.Has(m.User)) { E($"{w}: a member without a user"); continue; }
                CodeOk<TenantRole>(m.Role, $"{w} member {m.User}", "role");
                CodeOk<Currency>(m.RateCurrency, $"{w} member {m.User}", "rateCurrency");
                if (m.Rate.HasValue && m.Rate.Value < 0m) E($"{w} member {m.User}: rate must not be negative");
                if (m.RateValidFrom.HasValue && m.RateValidFrom.Value.Date > DateTime.Today) E($"{w} member {m.User}: rateValidFrom is in the future (a rate starts today or earlier)");
            }
            Unique(t.Members, x => x.User, w + ": member");
        }
        Unique(d.Tenants, t => t.Code, "tenant");

        foreach (var p in d.Providers)
        {
            if (!YamlIo.Has(p.Name)) { E("providers: a provider without a name"); continue; }
            TenantOk(p.Tenant, "providers " + p.Name);
            CodeOk<CompanyStatus>(p.CompanyStatus, "providers " + p.Name, "companyStatus");
            CodeOk<Language>(p.Language, "providers " + p.Name, "language");
        }
        Unique(d.Providers, p => TenantKey(p.Tenant) + "/" + p.Name, "provider");

        var providerNames = d.Providers.Select(p => p.Name).Where(YamlIo.Has).ToList();
        var dbProviderNames = db.CompanySet.Where(c => c.ServiceProvider).Select(c => c.Name).ToList();
        foreach (var t in d.Tenants)
            foreach (var m in t.Members.Where(m => YamlIo.Has(m.Payer)))
                if (!providerNames.Any(n => YamlIo.Same(n, m.Payer)) && !dbProviderNames.Any(n => YamlIo.Same(n, m.Payer)))
                    E($"tenants {t.Code} member {m.User}: payer '{m.Payer}' is neither in providers nor an own company of the instance");

        foreach (var p in d.People)
        {
            if (!YamlIo.Has(p.Name)) { E("people: a person without a name"); continue; }
            var w = "people " + p.Name;
            CodeOk<EmployeeStatus>(p.Status, w, "status");
            CodeOk<EmployeeType>(p.EmployeeType, w, "employeeType");
            TenantOk(p.CurrentTenant, w + " currentTenant");
            if (p.WeeklyHours.HasValue && p.WeeklyHours.Value < 0m) E($"{w}: weeklyHours must not be negative");
        }
        Unique(d.People, p => p.Name, "person");

        foreach (var s in d.SlaTargets)
        {
            var code = (s.Level ?? "").Trim().ToUpperInvariant();
            if (YamlIo.Code<SlaLevel>(code) == null || code == "NONE") E($"slaTargets: unknown level '{code}'");
            if ((s.ResponseHours ?? 0m) <= 0m || (s.ResolutionHours ?? 0m) <= 0m) E($"slaTargets {code}: responseHours and resolutionHours must be positive");
            TenantOk(s.Tenant, "slaTargets " + code);
        }
        Unique(d.SlaTargets, s => TenantKey(s.Tenant) + "/" + s.Level, "SLA target");

        foreach (var m in d.AiModels)
        {
            if (!YamlIo.Has(m.Name)) { E("aiModels: a model without a name"); continue; }
            var provider = (m.Provider ?? AiService.Anthropic).Trim().ToUpperInvariant();
            if (provider != AiService.Anthropic && provider != AiService.OpenAi && provider != AiService.Gemini) E($"aiModels {m.Name}: provider must be ANTHROPIC, OPENAI or GEMINI");
            TenantOk(m.Tenant, "aiModels " + m.Name);
        }
        Unique(d.AiModels, m => TenantKey(m.Tenant) + "/" + m.Name, "AI model");
        var modelNames = d.AiModels.Select(m => m.Name).Where(YamlIo.Has).ToList();
        var dbModelNames = db.AiModelSet.Select(m => m.Name).ToList();
        foreach (var p in d.AiPrompts)
        {
            if (!YamlIo.Has(p.Code)) { E("aiPrompts: a prompt without a code"); continue; }
            if (YamlIo.Has(p.Model) && !modelNames.Any(n => YamlIo.Same(n, p.Model)) && !dbModelNames.Any(n => YamlIo.Same(n, p.Model)))
                E($"aiPrompts {p.Code}: model '{p.Model}' is neither in the file nor in the database");
            TenantOk(p.Tenant, "aiPrompts " + p.Code);
        }
        Unique(d.AiPrompts, p => TenantKey(p.Tenant) + "/" + p.Code, "AI prompt");

        foreach (var m in d.Mailboxes)
        {
            if (!YamlIo.Has(m.Name)) { E("mailboxes: a mailbox without a name"); continue; }
            CodeOk<MailboxType>(m.MailboxType, "mailboxes " + m.Name, "mailboxType");
            TenantOk(m.Tenant, "mailboxes " + m.Name);
        }
        Unique(d.Mailboxes, m => m.Name, "mailbox");
    }

    private sealed class Writer
    {
        private readonly AppDatabase db;
        private readonly Tenant current;
        private readonly ImportReport r;
        private readonly bool dry;

        public Writer(AppDatabase db, Tenant current, ImportReport report, bool dry)
        {
            this.db = db; this.current = current; this.r = report; this.dry = dry;
        }

        private Tenant TenantOf(string code, out bool missing)
        {
            missing = false;
            if (!YamlIo.Has(code) || YamlIo.Same(code, SettingsExport.Shared)) return current;
            var c = code.Trim().ToUpperInvariant();
            var t = db.TenantSet.FirstOrDefault(x => x.Code == c);
            missing = t == null;
            return t;
        }

        private static bool SameTenant(Tenant a, Tenant b) => a == null ? b == null : (b != null && a.Id == b.Id);

        private void Guard(string section, string what, Action write)
        {
            try { write(); if (!dry) db.SaveChanges(); }
            catch (Exception ex)
            {
                r.Of(section).Failed++;
                r.Warnings.Add($"{section} {what}: {ex.Message}");
                App.Log.Error($"Settings import: {section} {what} failed", ex);
            }
        }

        public void Tenants(List<TenantSettingsDto> rows)
        {
            r.Of("tenants").InFile = rows.Count;
            foreach (var dto in rows)
            {
                var code = dto.Code.Trim().ToUpperInvariant();
                var tenant = db.TenantSet.FirstOrDefault(t => t.Code == code);
                r.Count("tenants", tenant == null);
                r.Of("number series").InFile += dto.NumberSeries.Count;
                r.Of("roles").InFile += dto.Roles.Count;
                r.Of("integrations").InFile += dto.Integrations.Count;
                if (dry)
                {
                    var tid = tenant?.Id;
                    foreach (var s in dto.NumberSeries) r.Count("number series", tid == null || NumberSeriesService.SeriesOf(db, tenant, (s.DocType ?? "").Trim().ToUpperInvariant()) == null);
                    foreach (var role in dto.Roles)
                    {
                        var rc = (role.Code ?? "").Trim().ToUpperInvariant();
                        r.Count("roles", tid == null || !db.RoleSet.Any(x => x.Tenant.Id == tid && x.Code == rc));
                    }
                    foreach (var i in dto.Integrations)
                    {
                        var partner = YamlIo.Code<IntegrationPartner>(i.Partner);
                        r.Count("integrations", tid == null || !db.TenantIntegrationSet.Where(x => x.Tenant.Id == tid).ToList().Any(x => x.Partner != null && x.Partner.Id == partner.Id));
                    }
                    continue;
                }
                Guard("tenants", code, () =>
                {
                    tenant = TenantAdmin.Ensure(db, code, dto.Name);
                    if (dto.Name != null) tenant.Name = dto.Name.Trim();
                    if (dto.IdentificationNumber != null) tenant.IdentificationNumber = dto.IdentificationNumber.Trim();
                    if (dto.VatIdentificationNumber != null) tenant.VatIdentificationNumber = dto.VatIdentificationNumber.Trim();
                    if (dto.Street != null) tenant.Street = dto.Street.Trim();
                    if (dto.City != null) tenant.City = dto.City.Trim();
                    if (dto.PostalCode != null) tenant.PostalCode = dto.PostalCode.Trim();
                    if (dto.Country != null) tenant.Country = dto.Country.Trim().ToUpperInvariant();
                    if (dto.BankAccount != null) tenant.BankAccount = dto.BankAccount.Trim();
                    if (dto.DefaultLanguage != null) tenant.DefaultLanguage = dto.DefaultLanguage.Trim();
                    if (dto.DefaultCurrency != null) tenant.DefaultCurrency = dto.DefaultCurrency.Trim().ToUpperInvariant();
                    if (dto.Active.HasValue) tenant.Active = dto.Active.Value;

                    if (dto.SmtpServer != null) tenant.SmtpServer = dto.SmtpServer.Trim();
                    if (dto.SmtpPort.HasValue) tenant.SmtpPort = dto.SmtpPort.Value;
                    if (YamlIo.Has(dto.SmtpSecurity)) tenant.SmtpSecurity = YamlIo.Code<SmtpSecurity>(dto.SmtpSecurity);
                    if (dto.SmtpLogin != null) tenant.SmtpLogin = dto.SmtpLogin.Trim();
                    if (YamlIo.HasSecret(dto.SmtpPassword)) tenant.SmtpPassword = dto.SmtpPassword.Trim();
                    if (dto.MailFromEmail != null) tenant.MailFromEmail = dto.MailFromEmail.Trim();
                    if (dto.MailFromName != null) tenant.MailFromName = dto.MailFromName.Trim();

                    if (dto.ReportDailyActivity.HasValue) tenant.ReportDailyActivity = dto.ReportDailyActivity.Value;
                    if (dto.ReportOpenProjects.HasValue) tenant.ReportOpenProjects = dto.ReportOpenProjects.Value;

                    if (dto.DocLogo != null) tenant.DocLogo = DocLook.CleanLogo(dto.DocLogo) ?? "";
                    if (dto.DocAccentColor != null) tenant.DocAccentColor = DocLook.Color(dto.DocAccentColor) ?? "";
                    if (dto.DocTextColor != null) tenant.DocTextColor = DocLook.Color(dto.DocTextColor) ?? "";
                    if (dto.DocCss != null) tenant.DocCss = YamlIo.Text(dto.DocCss).Trim();

                    if (dto.DailySummary == true && !tenant.DailySummary) DailySummaryMail.StartFrom(db, tenant, DateTime.Now);
                    if (dto.DailySummary.HasValue) tenant.DailySummary = dto.DailySummary.Value;
                    if (dto.DailySummaryPrivateEmail.HasValue) tenant.DailySummaryPrivateEmail = dto.DailySummaryPrivateEmail.Value;
                    if (dto.DailySummaryTaskLinks.HasValue) tenant.DailySummaryTaskLinks = dto.DailySummaryTaskLinks.Value;
                    if (dto.TaskChangeMail.HasValue) tenant.TaskChangeMail = dto.TaskChangeMail.Value;
                    if (dto.DailySummaryHour.HasValue) tenant.DailySummaryHour = DailySummaryMail.Hour(dto.DailySummaryHour.Value);
                    if (dto.AutoSendStatus.HasValue) tenant.AutoSendStatus = dto.AutoSendStatus.Value;
                });
                if (tenant == null) continue;
                var t0 = tenant;
                foreach (var s in dto.NumberSeries)
                {
                    var docType = s.DocType.Trim().ToUpperInvariant();
                    var series = NumberSeriesService.SeriesOf(db, t0, docType);
                    r.Count("number series", series == null);
                    Guard("number series", $"{code} {docType}", () =>
                    {
                        series ??= db.NumberSeriesSet.Add(new NumberSeries
                        {
                            Tenant = t0,
                            DocType = docType,
                            Prefix = s.Prefix ?? "",
                            Pattern = YamlIo.Has(s.Pattern) ? s.Pattern : "{prefix}{yyyy}{seq:4}",
                            Counter = s.Counter ?? 0,
                            YearReset = s.YearReset ?? true,
                            LastYear = DateTime.Today.Year,
                        });
                        if (s.Prefix != null) series.Prefix = s.Prefix;
                        if (YamlIo.Has(s.Pattern)) series.Pattern = s.Pattern;
                        if (s.YearReset.HasValue) series.YearReset = s.YearReset.Value;
                        if (s.Counter.HasValue && s.Counter.Value < series.Counter)
                            r.Warnings.Add($"number series {code} {docType}: counter {s.Counter} is lower than the running {series.Counter} - kept");
                    });
                }
                foreach (var role in dto.Roles)
                {
                    var rc = role.Code.Trim().ToUpperInvariant();
                    var tid = t0.Id;
                    var existing = db.RoleSet.FirstOrDefault(x => x.Code == rc && x.Tenant.Id == tid);
                    r.Count("roles", existing == null);
                    Guard("roles", $"{code} {rc}", () =>
                    {
                        if (existing == null)
                        {

                            var id = db.RoleSet.Add(new Role { Code = rc, Name = YamlIo.Has(role.Name) ? role.Name.Trim() : rc, Tenant = t0 }).Id;
                            db.SaveChanges();
                            existing = db.RoleSet.First(x => x.Id == id);
                        }
                        if (YamlIo.Has(role.Name)) existing.Name = role.Name.Trim();
                        if (role.Permissions != null && existing.Permissions != null)
                        {
                            existing.Permissions.Clear();
                            foreach (var p in role.Permissions) existing.Permissions.Add(YamlIo.Code<Permission>(p));
                        }
                    });
                }
                foreach (var i in dto.Integrations)
                {
                    var partner = YamlIo.Code<IntegrationPartner>(i.Partner);
                    var tid = t0.Id;
                    var row = db.TenantIntegrationSet.Where(x => x.Tenant.Id == tid).ToList().FirstOrDefault(x => x.Partner != null && x.Partner.Id == partner.Id);
                    r.Count("integrations", row == null);
                    if (row == null && !YamlIo.HasSecret(i.ApiKey)) r.Warnings.Add($"integration {code} {partner.Code}: no apiKey in the file - set it in Tenancy > Integrations");
                    Guard("integrations", $"{code} {partner.Code}", () =>
                    {
                        row ??= db.TenantIntegrationSet.Add(new TenantIntegration { Tenant = t0, Partner = partner, Name = partner.Name, Url = "", ApiKey = "", RemoteTenantCode = "", Note = "", Enabled = true });
                        if (i.Url != null) row.Url = i.Url.Trim();
                        if (YamlIo.HasSecret(i.ApiKey)) row.ApiKey = i.ApiKey.Trim();
                        if (i.RemoteTenantCode != null) row.RemoteTenantCode = i.RemoteTenantCode.Trim();
                        if (i.Enabled.HasValue) row.Enabled = i.Enabled.Value;
                        if (i.Note != null) row.Note = i.Note;
                    });
                }
            }
        }

        public void Providers(List<ProviderDto> rows)
        {
            r.Of("providers").InFile = rows.Count;
            var all = db.CompanySet.Where(c => c.ServiceProvider).ToList();
            foreach (var dto in rows)
            {
                var tenant = TenantOf(dto.Tenant, out var missing);
                var company = (dto.Id.HasValue ? db.CompanySet.FirstOrDefault(c => c.Id == dto.Id.Value) : null)
                    ?? (missing ? null : all.FirstOrDefault(c => SameTenant(c.Tenant, tenant) && YamlIo.Has(dto.Ico) && YamlIo.Same(c.ICO, dto.Ico)))
                    ?? (missing ? null : all.FirstOrDefault(c => SameTenant(c.Tenant, tenant) && YamlIo.Same(c.Name, dto.Name)));
                r.Count("providers", company == null);
                if (dry) continue;
                Guard("providers", dto.Name, () =>
                {
                    if (company == null)
                    {
                        company = db.CompanySet.Add(new Company { Tenant = tenant, Name = dto.Name.Trim(), ServiceProvider = true, ICO = dto.Ico ?? "", Country = dto.Country ?? "CZ" });
                        NewState("company", company.Name, company.ImportState(YamlIo.Code<CompanyStatus>(dto.CompanyStatus) ?? CompanyStatus.ACTIVE));
                        all.Add(company);
                    }
                    else StateNote("providers", dto.Name, company.CompanyStatus?.Code, dto.CompanyStatus);
                    company.ServiceProvider = true;
                    company.Name = dto.Name.Trim();
                    if (dto.Ico != null) company.ICO = dto.Ico.Trim();
                    if (dto.Vat != null) company.VAT = dto.Vat.Trim();
                    if (dto.PayVat.HasValue) company.PayVAT = dto.PayVat.Value;
                    if (dto.Street != null) company.Street = dto.Street;
                    if (dto.City != null) company.City = dto.City;
                    if (dto.Zip != null) company.ZIP = dto.Zip;
                    if (dto.Country != null) company.Country = dto.Country;
                    if (dto.Domain != null) company.Domain = dto.Domain;
                    if (dto.BillingEmail != null) company.BillingEmail = dto.BillingEmail;
                    if (YamlIo.Has(dto.Language)) company.Language = YamlIo.Code<Language>(dto.Language);
                });
            }
        }

        public void People(List<PersonDto> rows)
        {
            r.Of("people").InFile = rows.Count;
            var users = App.Security.Users.ToList();
            foreach (var dto in rows)
            {
                var user = YamlIo.Has(dto.AccountEmail) ? users.FirstOrDefault(u => YamlIo.Same(u.Email, dto.AccountEmail) || YamlIo.Same(u.Login, dto.AccountEmail)) : null;
                if (YamlIo.Has(dto.AccountEmail) && user == null)
                    r.Warnings.Add($"people {dto.Name}: no platform user '{dto.AccountEmail}' - the person has no account until one is created and linked");
                var everyone = db.EmployeeSet.ToList();
                var byId = dto.Id.HasValue ? everyone.FirstOrDefault(e => e.Id == dto.Id.Value) : null;
                var byAccount = byId == null && user != null ? everyone.FirstOrDefault(e => e.Account != null && e.Account.Id == user.Id) : null;

                var keepName = byAccount != null && !YamlIo.Same(byAccount.Name, dto.Name);
                if (keepName)
                    r.Warnings.Add($"people {dto.Name}: the account '{dto.AccountEmail}' already has a person under another name; the import updates that person and keeps its name - remove accountEmail from the file if '{dto.Name}' is someone else");
                var person = byId ?? byAccount
                    ?? (YamlIo.Has(dto.ShortName) ? everyone.FirstOrDefault(e => YamlIo.Same(e.ShortName, dto.ShortName) && YamlIo.Same(e.Name, dto.Name)) : null)
                    ?? everyone.FirstOrDefault(e => YamlIo.Same(e.Name, dto.Name));
                r.Count("people", person == null);
                if (dry) continue;
                Guard("people", dto.Name, () =>
                {
                    if (person == null)
                    {
                        person = db.EmployeeSet.Add(new Employee
                        {
                            Name = dto.Name.Trim(),
                            ShortName = dto.ShortName ?? "",
                            EmployeeType = YamlIo.Code<EmployeeType>(dto.EmployeeType) ?? EmployeeType.CONTRACTOR,
                            PrivateEmail = dto.PrivateEmail ?? "",
                            InvoicingApp = dto.InvoicingApp ?? "NONE",
                        });
                        NewState("person", person.Name, person.ImportState(YamlIo.Code<EmployeeStatus>(dto.Status) ?? EmployeeStatus.ACTIVE));
                    }
                    else StateNote("people", dto.Name, person.Status?.Code, dto.Status);
                    if (!keepName) person.Name = dto.Name.Trim();
                    if (user != null && person.Account == null) person.Account = user;
                    if (dto.ShortName != null) person.ShortName = dto.ShortName;
                    if (dto.Color != null) person.Color = dto.Color;
                    if (YamlIo.Has(dto.EmployeeType)) person.EmployeeType = YamlIo.Code<EmployeeType>(dto.EmployeeType);
                    if (dto.WeeklyHours.HasValue) person.WeeklyHours = dto.WeeklyHours.Value;
                    if (dto.Notifications.HasValue) person.Notifications = dto.Notifications.Value;
                    if (dto.DailySummaryOff.HasValue) person.DailySummaryOff = dto.DailySummaryOff.Value;
                    if (dto.PrivateEmail != null) person.PrivateEmail = dto.PrivateEmail;
                    if (dto.Ico != null) person.ICO = dto.Ico;
                    if (dto.Vat != null) person.VAT = dto.Vat;
                    if (dto.PayVat.HasValue) person.PayVAT = dto.PayVat.Value;
                    if (dto.InvoicingApp != null) person.InvoicingApp = dto.InvoicingApp;
                    if (YamlIo.Has(dto.CurrentTenant)) person.CurrentTenant = TenantOf(dto.CurrentTenant, out _);

                    if (dto.StartDate.HasValue) person.StartDate = dto.StartDate.Value.Date;
                    if (dto.EndDate.HasValue) person.EndDate = dto.EndDate.Value.Date;
                    if (dto.DailyProjectHours.HasValue) person.DailyProjectHours = dto.DailyProjectHours.Value;

                    if (YamlIo.Has(dto.Discipline))
                        person.Discipline = PlanImport.DisciplineOf(db, current ?? person.CurrentTenant, dto.Discipline) ?? person.Discipline;
                    if (person.CurrentTenant == null && person.Account == null && current != null) person.CurrentTenant = current;
                });
            }
        }

        public void Members(List<TenantSettingsDto> tenants)
        {
            var users = App.Security.Users.ToList();
            foreach (var dto in tenants)
            {
                r.Of("members").InFile += dto.Members.Count;
                var code = dto.Code.Trim().ToUpperInvariant();
                var tenant = db.TenantSet.FirstOrDefault(t => t.Code == code);
                foreach (var m in dto.Members)
                {
                    var user = users.FirstOrDefault(u => YamlIo.Same(u.Email, m.User) || YamlIo.Same(u.Login, m.User));
                    if (user == null) { r.Warnings.Add($"members {code} {m.User}: no platform user - left out"); continue; }
                    var tid = tenant?.Id;
                    var row = tid == null ? null : db.TenantMembershipSet.FirstOrDefault(x => x.Tenant.Id == tid && x.User == user);
                    r.Count("members", row == null);
                    if (dry || tenant == null) continue;
                    var t0 = tenant;
                    Guard("members", $"{code} {m.User}", () =>
                    {
                        row ??= db.TenantMembershipSet.Add(new TenantMembership { User = user, Tenant = t0, Role = YamlIo.Code<TenantRole>(m.Role) ?? TenantRole.MEMBER, Active = m.Active ?? true });
                        if (YamlIo.Has(m.Role)) row.Role = YamlIo.Code<TenantRole>(m.Role);
                        if (m.Active.HasValue) row.Active = m.Active.Value;
                        if (m.Rate.HasValue) row.Rate = m.Rate.Value;
                        if (m.RateMonthly.HasValue) row.RateMonthly = m.RateMonthly.Value;
                        if (YamlIo.Has(m.RateCurrency)) row.RateCurrency = YamlIo.Code<Currency>(m.RateCurrency);
                        if (m.RateValidFrom.HasValue) row.RateValidFrom = m.RateValidFrom.Value.Date;
                        if (YamlIo.Has(m.Payer)) row.Payer = db.CompanySet.Where(c => c.ServiceProvider).ToList().FirstOrDefault(c => YamlIo.Same(c.Name, m.Payer));
                        if (m.Roles != null)
                        {

                            if (row.Roles == null) { db.SaveChanges(); var id = row.Id; row = db.TenantMembershipSet.First(x => x.Id == id); }
                            var tid0 = t0.Id;
                            var wanted = m.Roles.Select(c => (c ?? "").Trim().ToUpperInvariant()).ToList();
                            var roles = db.RoleSet.Where(x => x.Tenant.Id == tid0).ToList().Where(x => wanted.Contains(x.Code)).ToList();
                            foreach (var c in wanted.Where(c => roles.All(x => x.Code != c))) r.Warnings.Add($"members {code} {m.User}: role '{c}' not found");
                            if (row.Roles != null && !(row.Roles.Count == roles.Count && roles.All(x => row.Roles.Any(y => y.Id == x.Id))))
                            {
                                row.Roles.Clear();
                                foreach (var x in roles) row.Roles.Add(x);
                            }
                        }
                    });
                }
            }
        }

        public void SlaTargets(List<SlaTargetDto> rows)
        {
            r.Of("SLA targets").InFile = rows.Count;
            foreach (var dto in rows)
            {
                var tenant = TenantOf(dto.Tenant, out var missing);
                var level = YamlIo.Code<SlaLevel>(dto.Level);
                var target = (dto.Id.HasValue ? db.SlaTargetSet.Where(x => x.Id == dto.Id.Value).ToList().FirstOrDefault(x => SameTenant(x.Tenant, tenant)) : null)
                    ?? (missing ? null : db.SlaTargetSet.ToList().FirstOrDefault(x => x.Level != null && x.Level.Id == level.Id && SameTenant(x.Tenant, tenant)));
                r.Count("SLA targets", target == null);
                if (dry) continue;
                Guard("SLA targets", level.Code, () =>
                {
                    target ??= db.SlaTargetSet.Add(new SlaTarget { Tenant = tenant, Level = level, Name = level.Name, Note = "" });
                    target.Level = level;
                    target.ResponseHours = dto.ResponseHours.Value;
                    target.ResolutionHours = dto.ResolutionHours.Value;
                    target.AtRiskHours = dto.AtRiskHours ?? (target.AtRiskHours > 0m ? target.AtRiskHours : Sla.DefaultAtRiskHours);
                    if (dto.BusinessHours.HasValue) target.BusinessHours = dto.BusinessHours.Value;
                    if (dto.Note != null) target.Note = dto.Note;
                });
            }
        }

        public void AiModels(List<AiModelDto> rows)
        {
            r.Of("AI models").InFile = rows.Count;
            foreach (var dto in rows)
            {
                var tenant = TenantOf(dto.Tenant, out var missing);
                var model = (dto.Id.HasValue ? db.AiModelSet.Where(x => x.Id == dto.Id.Value).ToList().FirstOrDefault(x => SameTenant(x.Tenant, tenant)) : null)
                    ?? (missing ? null : db.AiModelSet.ToList().FirstOrDefault(x => YamlIo.Same(x.Name, dto.Name) && SameTenant(x.Tenant, tenant)));
                r.Count("AI models", model == null);
                if (model == null && !YamlIo.HasSecret(dto.ApiKey)) r.Warnings.Add($"AI model {dto.Name}: no apiKey in the file - set it in Helpdesk > AI models");
                if (dry) continue;
                Guard("AI models", dto.Name, () =>
                {
                    model ??= db.AiModelSet.Add(new AiModel { Tenant = tenant, Name = dto.Name.Trim(), ApiKey = "", Active = true, MaxTokens = 2048 });
                    model.Name = dto.Name.Trim();
                    if (dto.Provider != null) model.Provider = dto.Provider.Trim().ToUpperInvariant();
                    else if (!YamlIo.Has(model.Provider)) model.Provider = AiService.Anthropic;
                    if (dto.Endpoint != null) model.Endpoint = dto.Endpoint.Trim();
                    if (dto.Model != null) model.ModelName = dto.Model.Trim();
                    if (YamlIo.HasSecret(dto.ApiKey)) model.ApiKey = dto.ApiKey.Trim();
                    if (dto.MaxTokens.HasValue) model.MaxTokens = dto.MaxTokens.Value;
                    if (dto.Active.HasValue) model.Active = dto.Active.Value;
                });
            }

            if (dry) return;
            foreach (var dto in rows.Where(x => x.BackupModel != null))
            {
                var tenant = TenantOf(dto.Tenant, out _);
                var all = db.AiModelSet.Local.Concat(db.AiModelSet.ToList()).Distinct().Where(x => SameTenant(x.Tenant, tenant)).ToList();
                var model = all.FirstOrDefault(x => YamlIo.Same(x.Name, dto.Name));
                if (model == null) continue;
                if (!YamlIo.Has(dto.BackupModel)) { model.BackupModel = null; continue; }
                var backup = all.FirstOrDefault(x => YamlIo.Same(x.Name, dto.BackupModel));
                if (backup == null) r.Warnings.Add($"AI model {dto.Name}: backup model '{dto.BackupModel}' not found");
                else if (backup != model) model.BackupModel = backup;
            }
        }

        public void AiPrompts(List<AiPromptDto> rows)
        {
            r.Of("AI prompts").InFile = rows.Count;
            foreach (var dto in rows)
            {
                var tenant = TenantOf(dto.Tenant, out var missing);
                var code = dto.Code.Trim();
                var prompt = (dto.Id.HasValue ? db.AiPromptSet.Where(x => x.Id == dto.Id.Value).ToList().FirstOrDefault(x => SameTenant(x.Tenant, tenant)) : null)
                    ?? (missing ? null : db.AiPromptSet.ToList().FirstOrDefault(x => x.Code == code && SameTenant(x.Tenant, tenant)));
                r.Count("AI prompts", prompt == null);
                if (dry) continue;
                Guard("AI prompts", code, () =>
                {
                    prompt ??= db.AiPromptSet.Add(new AiPrompt { Tenant = tenant, Code = code, Name = code, Active = true, SystemPrompt = "", UserTemplate = "" });
                    if (dto.Name != null) prompt.Name = dto.Name;
                    if (dto.SystemPrompt != null) prompt.SystemPrompt = YamlIo.Text(dto.SystemPrompt).TrimEnd('\n');
                    if (dto.UserTemplate != null) prompt.UserTemplate = YamlIo.Text(dto.UserTemplate).TrimEnd('\n');
                    if (dto.Active.HasValue) prompt.Active = dto.Active.Value;
                    if (YamlIo.Has(dto.Model))
                    {

                        prompt.Model = db.AiModelSet.ToList().FirstOrDefault(x => YamlIo.Same(x.Name, dto.Model) && SameTenant(x.Tenant, tenant));
                        if (prompt.Model == null) r.Warnings.Add($"AI prompt {code}: model '{dto.Model}' not found");
                    }
                });
            }
        }

        public void Mailboxes(List<MailboxDto> rows)
        {
            r.Of("mailboxes").InFile = rows.Count;
            foreach (var dto in rows)
            {

                var boxTenant = TenantOf(dto.Tenant, out var tenantMissing);
                var box = tenantMissing ? null
                    : (dto.Id.HasValue ? db.MailboxSet.Where(x => x.Id == dto.Id.Value).ToList().FirstOrDefault(x => SameTenant(x.Tenant, boxTenant)) : null)
                        ?? db.MailboxSet.ToList().FirstOrDefault(x => YamlIo.Same(x.Name, dto.Name) && SameTenant(x.Tenant, boxTenant));
                r.Count("mailboxes", box == null);
                if (box == null && !YamlIo.Has(dto.Password)) r.Warnings.Add($"mailbox {dto.Name}: no password in the file - set it in Settings > Mail");
                if (dry) continue;
                if (tenantMissing) { r.Warnings.Add($"mailbox {dto.Name}: tenant '{dto.Tenant}' does not exist - the mailbox is skipped"); r.Of("mailboxes").Failed++; continue; }
                Guard("mailboxes", dto.Name, () =>
                {
                    box ??= db.MailboxSet.Add(new Mailbox { Tenant = boxTenant, Name = dto.Name.Trim(), Server = "", SmtpServer = "", Email = "", Password = "", MailboxType = MailboxType.TICKET });
                    box.Name = dto.Name.Trim();
                    if (dto.Server != null) box.Server = dto.Server;
                    if (dto.SmtpServer != null) box.SmtpServer = dto.SmtpServer;
                    if (dto.Email != null) box.Email = dto.Email;
                    if (YamlIo.Has(dto.MailboxType)) box.MailboxType = YamlIo.Code<MailboxType>(dto.MailboxType);
                    if (dto.Autoprocessing.HasValue) box.Autoprocessing = dto.Autoprocessing.Value;
                    if (dto.TimeIntervalCheckInMinutes.HasValue) box.TimeIntervalCheckInMinutes = dto.TimeIntervalCheckInMinutes.Value;
                    if (YamlIo.Has(dto.Password)) box.Password = dto.Password;
                });
            }
        }

        private void NewState(string what, string name, bool written)
        {
            if (!written) r.Warnings.Add($"{what} {name}: the state from the file could not be written on this platform version - the record is in its initial state");
        }

        private void StateNote(string section, string what, string stored, string inFile)
        {
            if (YamlIo.Has(inFile) && !YamlIo.Same(stored, inFile))
                r.Warnings.Add($"{section} {what}: state {stored} kept (the file says {inFile.Trim().ToUpperInvariant()}; states change through the workflow)");
        }
    }
}
