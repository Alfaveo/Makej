namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

public static class DataImport
{
    public sealed class Options
    {
        public string FileName = "";

        public bool DryRun;
    }

    public const int MaxCompanies = 2000;
    public const int MaxProjects = 5000;

    private static readonly ConcurrentDictionary<Guid, DateTime> imported = new ConcurrentDictionary<Guid, DateTime>();

    public static void MarkImported(Guid id)
    {
        var cut = DateTime.UtcNow.AddHours(-2);
        foreach (var old in imported.Where(x => x.Value < cut).Select(x => x.Key).ToList()) imported.TryRemove(old, out _);
        imported[id] = DateTime.UtcNow;
    }

    public static bool IsImported(Guid id) => imported.ContainsKey(id);

    private static readonly ConcurrentDictionary<Guid, DateTime> estimates = new ConcurrentDictionary<Guid, DateTime>();

    public static void MarkEstimate(Guid id)
    {
        var cut = DateTime.UtcNow.AddHours(-2);
        foreach (var old in estimates.Where(x => x.Value < cut).Select(x => x.Key).ToList()) estimates.TryRemove(old, out _);
        estimates[id] = DateTime.UtcNow;
    }

    public static bool HasImportedEstimate(Guid id) => IsImported(id) || estimates.ContainsKey(id);

    public static DataFileDto Parse(string yaml, out string error) =>
        YamlIo.Parse<DataFileDto>(yaml, YamlIo.DataKind, "Settings (tenants, members, people, AI) go through Import settings.", out error);

    public static ImportReport Run(AppDatabase db, Tenant tenant, string yaml, Options options = null)
    {
        options ??= new Options();
        var report = new ImportReport { DryRun = options.DryRun, FileName = options.FileName ?? "" };
        var data = Parse(yaml, out var error);
        if (data == null) { report.Refused = true; report.Errors.Add(error); return report; }
        data.Companies ??= new List<CompanyDto>();
        data.Applications ??= new List<ProductDto>();
        data.Projects ??= new List<CaseDto>();
        foreach (var c in data.Companies) c.Contacts ??= new List<ContactDto>();
        if (data.Companies.Count + data.Applications.Count + data.Projects.Count == 0)
        {
            report.Refused = true;
            report.Errors.Add("the file carries no companies, applications or projects - a settings file goes through Import settings");
            return report;
        }
        if (tenant == null)
        {
            report.Refused = true;
            report.Errors.Add("you work in no tenant - choose one (Tenancy > Switch tenant) first");
            return report;
        }

        var w = new Writer(db, tenant, report, options.DryRun);
        w.Validate(data);
        if (report.Errors.Count > 0) { report.Refused = true; Log(report, tenant); return report; }
        w.Companies(data.Companies);
        w.Applications(data.Applications);
        w.Projects(data.Projects);
        Log(report, tenant);
        return report;
    }

    private static void Log(ImportReport report, Tenant tenant)
    {
        var text = $"Data import ({report.FileName}): " + report.Message("Data", SettingsImport.Label(tenant));
        if (report.Refused) App.Log.Warning(text); else App.Log.Info(text);
    }

    private sealed class Writer
    {
        private readonly AppDatabase db;
        private readonly Tenant tenant;
        private readonly ImportReport r;
        private readonly bool dry;
        private readonly List<Company> companies;
        private readonly List<Contact> contacts;
        private readonly List<Product> applications;
        private readonly List<Case> projects;
        private readonly List<Employee> people;

        public Writer(AppDatabase db, Tenant tenant, ImportReport report, bool dry)
        {
            this.db = db; this.tenant = tenant; r = report; this.dry = dry;
            companies = Scope.TenantCompanies(db, tenant, db.CompanySet).ToList();
            var companyIds = new HashSet<Guid>(companies.Select(c => c.Id));
            contacts = db.ContactSet.Where(c => c.Company != null).ToList().Where(c => companyIds.Contains(c.Company.Id)).ToList();
            applications = Scope.TenantApplications(db, tenant, db.ProductSet).ToList();
            projects = Scope.TenantProjects(db, tenant, db.CaseSet).ToList();
            people = db.EmployeeSet.ToList();
            var appIds = new HashSet<Guid>(applications.Select(a => a.Id));
        }

        private static bool IsId(string key, Guid id) => Guid.TryParse((key ?? "").Trim(), out var g) && g == id;

        private Company CompanyRef(string key) =>
            !YamlIo.Has(key) ? null : companies.FirstOrDefault(c => IsId(key, c.Id)) ?? companies.FirstOrDefault(c => YamlIo.Same(c.Name, key)) ?? companies.FirstOrDefault(c => YamlIo.Has(c.ICO) && YamlIo.Same(c.ICO, key));

        private Company FindCompany(CompanyDto d) =>
            (d.Id.HasValue ? companies.FirstOrDefault(c => c.Id == d.Id.Value) : null)
            ?? (YamlIo.Has(d.Ico) ? companies.FirstOrDefault(c => YamlIo.Same(c.ICO, d.Ico)) : null)
            ?? companies.FirstOrDefault(c => YamlIo.Same(c.Name, d.Name));

        private Employee Person(string key) =>
            !YamlIo.Has(key) ? null : people.FirstOrDefault(e => IsId(key, e.Id)) ?? people.FirstOrDefault(e => YamlIo.Same(e.Name, key))
                ?? people.FirstOrDefault(e => YamlIo.Has(e.ShortName) && YamlIo.Same(e.ShortName, key))
                ?? people.FirstOrDefault(e => e.Account != null && (YamlIo.Same(e.Account.Email, key) || YamlIo.Same(e.Account.Login, key)));

        private Product ApplicationRef(Company c, string key)
        {
            if (!YamlIo.Has(key)) return null;
            var byId = applications.FirstOrDefault(a => IsId(key, a.Id));
            if (byId != null) return byId;
            var named = applications.Where(a => YamlIo.Same(a.Name, key) && (c == null || (a.Company != null && a.Company.Id == c.Id))).ToList();
            return named.Count == 1 ? named[0] : null;
        }

        private Contact ContactRef(Company c, string key) =>
            !YamlIo.Has(key) || c == null ? null : contacts.Where(x => x.Company != null && x.Company.Id == c.Id)
                .FirstOrDefault(x => YamlIo.Same(x.Email, key)) ?? contacts.Where(x => x.Company != null && x.Company.Id == c.Id).FirstOrDefault(x => YamlIo.Same(x.Name, key));

        public void Validate(DataFileDto d)
        {
            void E(string m) => r.Errors.Add(m);
            void W(string m) => r.Warnings.Add(m);
            void Cb<T>(string value, string where, string field) where T : class, ICodebookEntry<T>
            {
                if (YamlIo.Has(value) && YamlIo.Code<T>(value) == null) E($"{where}: unknown {field} '{value}'");
            }
            if (d.Companies.Count > MaxCompanies) E($"the file has {d.Companies.Count} companies, at most {MaxCompanies} per file");
            if (d.Projects.Count > MaxProjects) E($"the file has {d.Projects.Count} projects, at most {MaxProjects} per file");

            var fileCompanies = d.Companies.Where(c => YamlIo.Has(c.Name)).Select(c => c.Name.Trim()).ToList();
            bool CompanyKnown(string key) => fileCompanies.Any(n => YamlIo.Same(n, key)) || CompanyRef(key) != null;

            foreach (var g in d.Companies.Where(c => YamlIo.Has(c.Name)).GroupBy(c => c.Name.Trim().ToUpperInvariant()).Where(g => g.Count() > 1))
                E($"company '{g.First().Name}' is in the file {g.Count()} times");
            foreach (var c in d.Companies)
            {
                if (!YamlIo.Has(c.Name)) { E("companies: a company without a name"); continue; }
                var w = "companies " + c.Name;
                Cb<CompanyStatus>(c.CompanyStatus, w, "companyStatus");
                Cb<Language>(c.Language, w, "language");
                Cb<ApprovalMode>(c.ApprovalMode, w, "approvalMode");
                foreach (var rel in c.Relations ?? new List<string>()) Cb<CompanyRelation>(rel, w, "relation");
                foreach (var x in c.Contacts)
                {
                    if (!YamlIo.Has(x.Name) && !YamlIo.Has(x.Email)) E($"{w}: a contact without a name and e-mail");
                    Cb<ContactRole>(x.ContactRole, w + " contact " + (x.Name ?? x.Email), "contactRole");
                }
            }

            foreach (var g in d.Applications.Where(a => YamlIo.Has(a.Name)).GroupBy(a => (a.Company ?? "").Trim().ToUpperInvariant() + "/" + a.Name.Trim().ToUpperInvariant()).Where(g => g.Count() > 1))
                E($"application '{g.First().Name}' of '{g.First().Company}' is in the file {g.Count()} times");
            foreach (var a in d.Applications)
            {
                if (!YamlIo.Has(a.Name)) { E("applications: an application without a name"); continue; }
                var w = "applications " + a.Name;
                if (!YamlIo.Has(a.Company)) E($"{w}: no company");
                else if (!CompanyKnown(a.Company)) E($"{w}: company '{a.Company}' is neither in the file nor in the tenant");
                Cb<AppStatus>(a.AppStatus, w, "appStatus");
                Cb<SlaLevel>(a.SlaLevel, w, "slaLevel");
                Cb<ApprovalMode>(a.ApprovalMode, w, "approvalMode");
                foreach (var person in new[] { a.Owner, a.BackupOwner }.Concat(a.Team ?? new List<string>()))
                    if (YamlIo.Has(person) && Person(person) == null) W($"{w}: person '{person}' is not in the instance - left out");
            }
            var fileApps = d.Applications.Where(a => YamlIo.Has(a.Name)).ToList();

            foreach (var p in d.Projects)
            {
                if (!YamlIo.Has(p.Name)) { E("projects: a project without a name"); continue; }
                var w = "projects " + (YamlIo.Has(p.Number) ? p.Number + " " : "") + p.Name;
                if (!YamlIo.Has(p.Application)) { E($"{w}: no application"); continue; }
                var inFile = fileApps.Where(a => YamlIo.Same(a.Name, p.Application) && (!YamlIo.Has(p.Company) || YamlIo.Same(a.Company, p.Company))).ToList();
                var inDb = ApplicationRef(YamlIo.Has(p.Company) ? CompanyRef(p.Company) : null, p.Application);
                if (inFile.Count == 0 && inDb == null) E($"{w}: application '{p.Application}'" + (YamlIo.Has(p.Company) ? $" of '{p.Company}'" : "") + " is neither in the file nor in the tenant (or the name is ambiguous - add company)");
                if (YamlIo.Has(p.Owner) && Person(p.Owner) == null) W($"{w}: owner '{p.Owner}' is not in the instance - the application's owner is used");
                if (YamlIo.Has(p.Deputy) && Person(p.Deputy) == null) W($"{w}: deputy '{p.Deputy}' is not in the instance - left out");
                if (YamlIo.Has(p.Process) && PlanImport.TemplateOf(db, tenant, p.Process) == null) W($"{w}: process '{p.Process}' is not among the process templates (import the settings first) - the tenant's rules decide");
                foreach (var person in p.Team ?? new List<string>())
                    if (YamlIo.Has(person) && Person(person) == null) W($"{w}: person '{person}' is not in the instance - left out");
                Cb<CaseStatus>(p.ProjectStatus, w, "projectStatus");
                Cb<CaseType>(p.Type, w, "type");
                Cb<Priority>(p.Priority, w, "priority");
                Cb<BillingType>(p.ProjectBillingType, w, "projectBillingType");
                if (YamlIo.Has(p.Billing) && ProjectSettings.BillingByCode(p.Billing) == null) E($"{w}: unknown billing '{p.Billing}'");
                Cb<FinancialApproval>(p.FinancialApproval, w, "financialApproval");
                Cb<SlaLevel>(p.SlaLevel, w, "slaLevel");
                Cb<RequestKind>(p.Kind, w, "kind");
                Cb<BacklogBand>(p.BacklogBand, w, "backlogBand");
            }
            foreach (var g in d.Projects.Where(p => YamlIo.Has(p.Number)).GroupBy(p => p.Number.Trim().ToUpperInvariant()).Where(g => g.Count() > 1))
                E($"project number '{g.First().Number}' is in the file {g.Count()} times");
            foreach (var g in d.Applications.Concat<object>(d.Projects).Concat(d.Companies)
                .Select(o => (Guid?)o.GetType().GetProperty("Id").GetValue(o)).Where(x => x.HasValue).GroupBy(x => x.Value).Where(g => g.Count() > 1))
                E($"id {g.Key} is in the file {g.Count()} times");
        }

        private void Guard(string section, string what, Action write)
        {
            try { write(); if (!dry) db.SaveChanges(); }
            catch (Exception ex)
            {
                r.Of(section).Failed++;
                r.Warnings.Add($"{section} {what}: {ex.Message}");
                App.Log.Error($"Data import: {section} {what} failed", ex);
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

        private static void Set<T>(string code, Action<T> set) where T : class, ICodebookEntry<T>
        {
            if (YamlIo.Has(code)) set(YamlIo.Code<T>(code));
        }

        private void SetPeople(ICollection<Employee> target, List<string> names)
        {
            if (names == null || target == null) return;
            target.Clear();
            foreach (var n in names)
            {
                var e = Person(n);
                if (e != null && !target.Any(x => x.Id == e.Id)) target.Add(e);
            }
        }

        public void Companies(List<CompanyDto> rows)
        {
            r.Of("companies").InFile = rows.Count;
            r.Of("contacts").InFile = rows.Sum(c => c.Contacts.Count);
            foreach (var dto in rows)
            {
                var company = FindCompany(dto);
                r.Count("companies", company == null);
                if (dry)
                {
                    foreach (var x in dto.Contacts) r.Count("contacts", company == null || FindContact(company, x) == null);
                    continue;
                }
                Guard("companies", dto.Name, () =>
                {
                    if (company == null)
                    {
                        company = db.CompanySet.Add(new Company { Tenant = tenant, Name = dto.Name.Trim(), ICO = dto.Ico ?? "", Country = dto.Country ?? "CZ" });
                        NewState("company", company.Name, company.ImportState(YamlIo.Code<CompanyStatus>(dto.CompanyStatus) ?? CompanyStatus.ACTIVE));
                        MarkImported(company.Id);
                        companies.Add(company);
                    }
                    else StateNote("companies", dto.Name, company.CompanyStatus?.Code, dto.CompanyStatus);
                    company.Name = dto.Name.Trim();
                    if (dto.Ico != null) company.ICO = dto.Ico.Trim();
                    if (dto.Vat != null) company.VAT = dto.Vat.Trim();
                    if (dto.PayVat.HasValue) company.PayVAT = dto.PayVat.Value;
                    if (dto.Street != null) company.Street = dto.Street;
                    if (dto.HomeNumber != null) company.HomeNumber = dto.HomeNumber;
                    if (dto.City != null) company.City = dto.City;
                    if (dto.MunicipalDistrict != null) company.MunicipalDistrict = dto.MunicipalDistrict;
                    if (dto.Zip != null) company.ZIP = dto.Zip;
                    if (dto.Country != null) company.Country = dto.Country;
                    if (dto.Adress != null) company.Adress = dto.Adress;
                    if (dto.CourtMark != null) company.CourtMark = dto.CourtMark;
                    if (dto.ReferenceNumber != null) company.ReferenceNumber = dto.ReferenceNumber;
                    if (dto.Domain != null) company.Domain = dto.Domain;
                    if (dto.BillingEmail != null) company.BillingEmail = dto.BillingEmail;
                    if (dto.ServiceProvider.HasValue) company.ServiceProvider = dto.ServiceProvider.Value;
                    if (dto.Relations != null)
                    {
                        company.Relations ??= new List<CompanyRelation>();
                        foreach (var code in dto.Relations)
                        {
                            var rel = YamlIo.Code<CompanyRelation>(code);
                            if (rel != null && !company.Relations.Any(x => x.Id == rel.Id)) company.Relations.Add(rel);
                        }
                    }
                    if (dto.InternalNote != null) company.InternalNote = YamlIo.Text(dto.InternalNote);
                    if (dto.FlowErpId != null) company.FlowErpId = dto.FlowErpId;
                    Set<Language>(dto.Language, v => company.Language = v);
                    Set<ApprovalMode>(dto.ApprovalMode, v => company.ApprovalMode = v);

                    if (dto.Processes != null)
                    {
                        var wanted = new List<CaseProcess>();
                        foreach (var key in dto.Processes.Where(YamlIo.Has))
                        {
                            var process = ProjectSettings.ProcessOf(db, tenant, key);
                            if (process == null) r.Warnings.Add($"companies {dto.Name}: process '{key}' is not among the process templates (import the settings first) - left out");
                            else if (!wanted.Contains(process)) wanted.Add(process);
                        }
                        var cid = company.Id;
                        var stored = db.CompanyProcessSet.Where(x => x.Company.Id == cid).ToList();
                        if (stored.Count > 0) db.CompanyProcessSet.DeleteRange(stored);
                        for (var i = 0; i < wanted.Count; i++)
                            db.CompanyProcessSet.Add(new CompanyProcess { Company = company, Process = wanted[i], Order = (i + 1) * 10 });
                    }
                });
                if (company == null || !companies.Contains(company)) continue;
                var c0 = company;
                foreach (var x in dto.Contacts)
                {
                    var contact = FindContact(c0, x);
                    r.Count("contacts", contact == null);
                    Guard("contacts", $"{dto.Name} {x.Name ?? x.Email}", () =>
                    {
                        if (contact == null)
                        {
                            contact = db.ContactSet.Add(new Contact
                            {
                                Company = c0,
                                Name = YamlIo.Has(x.Name) ? x.Name.Trim() : x.Email.Trim(),
                                Email = x.Email ?? "",
                                ContactRole = YamlIo.Code<ContactRole>(x.ContactRole) ?? ContactRole.DEFAULT,
                            });
                            contacts.Add(contact);
                        }
                        if (YamlIo.Has(x.Name)) contact.Name = x.Name.Trim();
                        if (x.Email != null) contact.Email = x.Email.Trim();
                        if (x.Phone != null) contact.Phone = x.Phone;
                        if (x.Title != null) contact.Title = x.Title;
                        if (x.LinkedIn != null) contact.LinkedIn = x.LinkedIn;
                        if (x.Note != null) contact.Note = YamlIo.Text(x.Note);
                        if (x.DailyActivityReport.HasValue) contact.DailyActivityReport = x.DailyActivityReport.Value;
                        Set<ContactRole>(x.ContactRole, v => contact.ContactRole = v);
                    });
                }

                if (YamlIo.Has(dto.Approver))
                    Guard("companies", dto.Name + " approver", () =>
                    {
                        var approver = ContactRef(c0, dto.Approver);
                        if (approver == null) r.Warnings.Add($"companies {dto.Name}: approver '{dto.Approver}' is not a contact of the company - left out");
                        else c0.Approver = approver;
                    });
            }
        }

        private Contact FindContact(Company c, ContactDto x)
        {
            var mine = contacts.Where(k => k.Company != null && k.Company.Id == c.Id).ToList();
            return (x.Id.HasValue ? mine.FirstOrDefault(k => k.Id == x.Id.Value) : null)
                ?? (YamlIo.Has(x.Email) ? mine.FirstOrDefault(k => YamlIo.Same(k.Email, x.Email)) : null)
                ?? (YamlIo.Has(x.Name) ? mine.FirstOrDefault(k => YamlIo.Same(k.Name, x.Name)) : null);
        }

        public void Applications(List<ProductDto> rows)
        {
            r.Of("applications").InFile = rows.Count;
            foreach (var dto in rows)
            {
                var company = CompanyRef(dto.Company);
                var app = (dto.Id.HasValue ? applications.FirstOrDefault(a => a.Id == dto.Id.Value) : null)
                    ?? (company == null ? null : applications.FirstOrDefault(a => a.Company != null && a.Company.Id == company.Id && YamlIo.Same(a.Name, dto.Name)));
                r.Count("applications", app == null);
                if (dry) continue;
                Guard("applications", dto.Name, () =>
                {
                    if (company == null) throw new BusinessException($"company '{dto.Company}' was not created");
                    if (app == null)
                    {
                        app = db.ProductSet.Add(new Product
                        {
                            Tenant = tenant,
                            Name = dto.Name.Trim(),
                            Company = company,
                            Description = "",
                            AppStatus = YamlIo.Code<AppStatus>(dto.AppStatus) ?? AppStatus.ACTIVE,
                        });
                        applications.Add(app);
                    }
                    app.Name = dto.Name.Trim();
                    app.Company = company;
                    if (dto.Description != null) app.Description = YamlIo.Text(dto.Description);
                    if (dto.Goals != null) app.Goals = YamlIo.Text(dto.Goals);
                    if (dto.RepoUrl != null) app.RepoUrl = dto.RepoUrl;
                    Set<AppStatus>(dto.AppStatus, v => app.AppStatus = v);
                    if (YamlIo.Has(dto.Owner) && Person(dto.Owner) != null) app.Owner = Person(dto.Owner);
                    if (YamlIo.Has(dto.BackupOwner) && Person(dto.BackupOwner) != null) app.BackupOwner = Person(dto.BackupOwner);
                    Set<SlaLevel>(dto.SlaLevel, v => app.SlaLevel = v);
                    if (dto.SlaValidTo.HasValue) app.SlaValidTo = dto.SlaValidTo.Value.Date;
                    if (dto.FlowErpSaleId != null) app.FlowErpSaleId = dto.FlowErpSaleId;
                    if (dto.CrmId != null) app.CrmId = dto.CrmId;
                    Set<ApprovalMode>(dto.ApprovalMode, v => app.ApprovalMode = v);
                    if (dto.FlatRate.HasValue) app.FlatRate = dto.FlatRate.Value;
                    if (dto.FlatRateValidTo.HasValue) app.FlatRateValidTo = dto.FlatRateValidTo.Value.Date;
                    if (YamlIo.Has(dto.Approver))
                    {
                        var approver = ContactRef(company, dto.Approver);
                        if (approver == null) r.Warnings.Add($"applications {dto.Name}: approver '{dto.Approver}' is not a contact of '{company.Name}' - left out");
                        else app.Approver = approver;
                    }
                });
                if (app == null || !applications.Contains(app)) continue;
                var a0 = app;
                if (dto.Team != null) Guard("applications", dto.Name + " team", () => SetPeople(a0.Team, dto.Team));
            }
        }

        public void Projects(List<CaseDto> rows)
        {
            r.Of("projects").InFile = rows.Count;
            var written = new List<(CaseDto Dto, Case Project)>();
            foreach (var dto in rows)
            {
                var company = YamlIo.Has(dto.Company) ? CompanyRef(dto.Company) : null;
                var app = ApplicationRef(company, dto.Application);
                var project = (dto.Id.HasValue ? projects.FirstOrDefault(p => p.Id == dto.Id.Value) : null)
                    ?? (YamlIo.Has(dto.Number) ? projects.FirstOrDefault(p => YamlIo.Same(p.Number, dto.Number)) : null)
                    ?? (app == null ? null : projects.FirstOrDefault(p => p.Product != null && p.Product.Id == app.Id && YamlIo.Same(p.Name, dto.Name)));
                r.Count("projects", project == null);
                if (dry) continue;
                var created = false;
                Guard("projects", dto.Name, () =>
                {
                    if (app == null) throw new BusinessException($"application '{dto.Application}' was not created");
                    var appCompany = app.Company;
                    var owner = Person(dto.Owner) ?? app.Owner ?? FlowErpResolver.DefaultOwner(db, tenant);
                    if (project == null)
                    {
                        if (owner == null) throw new BusinessException("no owner: name one or give the application an owner");
                        project = db.CaseSet.Add(new Case
                        {
                            Tenant = tenant,
                            Number = dto.Number ?? "",
                            Name = dto.Name.Trim(),
                            Product = app,
                            Company = appCompany,
                            Owner = owner,
                            Type = YamlIo.Code<CaseType>(dto.Type) ?? CaseType.FEATURE,
                            Priority = YamlIo.Code<Priority>(dto.Priority) ?? Priority.MID,
                            BillingType = YamlIo.Code<BillingType>(dto.ProjectBillingType) ?? Billing.Resolve(app, YamlIo.Code<RequestKind>(dto.Kind) ?? RequestKind.CHANGE),
                            RequestSource = dto.RequestSource ?? "",
                            ExternalRef = dto.ExternalRef ?? "",
                        });

                        var template = YamlIo.Has(dto.Process) ? PlanImport.TemplateOf(db, tenant, dto.Process) : null;
                        if (template != null) project.Process = template.ProjectManagement ? CaseProcesses.CopyFor(db, project, template) : template;
                        NewState("project", project.Name, project.ImportState(YamlIo.Code<CaseStatus>(dto.ProjectStatus) ?? CaseStatus.NEW));
                        MarkImported(project.Id);
                        projects.Add(project);
                        created = true;
                    }
                    else
                    {
                        StateNote("projects", dto.Name, project.Status?.Code, dto.ProjectStatus);
                        if (YamlIo.Has(dto.Owner) && Person(dto.Owner) != null) project.Owner = owner;
                        project.Product = app;
                        project.Company = appCompany;
                    }
                    Apply(project, dto, appCompany, app);
                    Settings(project, dto, created);
                    ApprovalContact(project, dto, appCompany);
                });
                if (project != null && projects.Contains(project)) written.Add((dto, project));
                if (created && project != null && !YamlIo.Has(project.Number))
                {
                    var p0 = project;
                    Guard("projects", dto.Name + " number", () => NumberSeriesService.AssignProjectNumber(db, p0));
                }
            }

            foreach (var (dto, project) in written.Where(x => YamlIo.Has(x.Dto.ChangeRequestOf)))
            {
                var target = projects.FirstOrDefault(p => YamlIo.Same(p.Number, dto.ChangeRequestOf)) ?? projects.FirstOrDefault(p => YamlIo.Same(p.Name, dto.ChangeRequestOf));
                if (target == null) { r.Warnings.Add($"projects {dto.Name}: changeRequestOf '{dto.ChangeRequestOf}' not found - left out"); continue; }
                Guard("projects", dto.Name + " changeRequestOf", () => project.ChangeRequestOf = target);
            }

            foreach (var (dto, project) in written.Where(x => x.Dto.CreatedAt.HasValue && x.Project.CreatedDate != x.Dto.CreatedAt.Value))
                if (Math.Abs((project.CreatedDate - dto.CreatedAt.Value).TotalSeconds) >= 1)
                    Guard("projects", dto.Name + " createdAt", () => project.CreatedDate = dto.CreatedAt.Value);

            if (!dry) Guard("projects", "processes", () => CaseProcesses.Normalize(db));
        }

        private void Settings(Case p, CaseDto d, bool created)
        {

            var sourceKey = YamlIo.Has(d.ProjectSource) ? d.ProjectSource : d.RequestSource;
            if (YamlIo.Has(sourceKey)) p.ProjectSource = ProjectSettings.SourceOf(db, tenant, sourceKey) ?? p.ProjectSource;
            var billing = ProjectSettings.BillingByCode(d.Billing)
                ?? (YamlIo.Has(d.ProjectBillingType) ? ProjectSettings.FromLegacy(d.ProjectBillingType, ProjectSettings.HasOrder(d.FlowErpOrderId, d.ErpLineId, d.ExternalRef)) : null);
            if (billing != null) { p.ProjectBilling = billing; p.BillingType = ProjectSettings.ToLegacy(billing); }
            else if (created) p.ProjectBilling = ProjectSettings.FromLegacy(p);
            var approval = YamlIo.Code<FinancialApproval>(d.FinancialApproval);
            if (approval != null) p.FinancialApproval = approval;
            else if (created || billing != null) p.FinancialApproval = ProjectSettings.DefaultApproval(p.ProjectBilling, p.Product, p.Company);
            if (d.CustomerVisible.HasValue) p.CustomerVisible = d.CustomerVisible.Value;
            else if (created) p.CustomerVisible = ProjectSettings.TemplateOf(p.Process)?.CustomerVisible ?? true;
        }

        private void ApprovalContact(Case p, CaseDto d, Company company)
        {
            var internalOne = Approval.InternalApproval(p);
            if (YamlIo.Has(d.ApprovalContact))
                p.ApprovalContact = (internalOne ? OwnContactRef(p, d.ApprovalContact) : null) ?? ContactRef(company, d.ApprovalContact);
            if (internalOne) Approval.EnsureInternalContact(db, p);
        }

        private Contact OwnContactRef(Case p, string key)
        {
            var own = contacts.Where(x => Approval.IsOwnContact(db, p, x)).ToList();
            return own.FirstOrDefault(x => YamlIo.Same(x.Email, key)) ?? own.FirstOrDefault(x => YamlIo.Same(x.Name, key));
        }

        private void Apply(Case p, CaseDto d, Company company, Product app)
        {
            if (d.Number != null && YamlIo.Has(d.Number)) p.Number = d.Number.Trim();
            p.Name = d.Name.Trim();
            if (d.Team != null) SetPeople(p.Team, d.Team);
            if (YamlIo.Has(d.Deputy) && Person(d.Deputy) != null) p.Deputy = Person(d.Deputy);
            if (d.DemoUrl != null) p.DemoUrl = d.DemoUrl;
            if (d.CustomerRating.HasValue) p.CustomerRating = d.CustomerRating.Value;
            if (d.CustomerRatingNote != null) p.CustomerRatingNote = d.CustomerRatingNote;
            if (d.WaitingForCustomerSince.HasValue) p.WaitingForCustomerSince = d.WaitingForCustomerSince;
            if (d.ExcludeFromPlanning.HasValue) p.ExcludeFromPlanning = d.ExcludeFromPlanning.Value;
            if (YamlIo.Has(d.TestingContact)) p.TestingContact = ContactRef(company, d.TestingContact);
            Set<CaseType>(d.Type, v => p.Type = v);
            Set<Priority>(d.Priority, v => p.Priority = v);
            Set<BillingType>(d.ProjectBillingType, v => p.BillingType = v);
            Set<SlaLevel>(d.SlaLevel, v => p.SlaLevel = v);
            Set<RequestKind>(d.Kind, v => p.Kind = v);
            Set<BacklogBand>(d.BacklogBand, v => p.BacklogBand = v);
            if (d.BacklogRank.HasValue) p.BacklogRank = d.BacklogRank.Value;
            if (d.EstimatedHours.HasValue && p.EstimatedHours != d.EstimatedHours.Value
                && (d.EstimatedHoursAnalysis ?? d.EstimatedHoursDevelopment ?? d.EstimatedHoursTesting ?? d.EstimatedHoursCommunication ?? d.EstimatedHoursBugFixing).HasValue)
                MarkEstimate(p.Id);
            if (d.EstimatedHours.HasValue) p.EstimatedHours = d.EstimatedHours.Value;
            if (d.EstimatedHoursAnalysis.HasValue) p.EstimatedHoursAnalysis = d.EstimatedHoursAnalysis.Value;
            if (d.EstimatedHoursDevelopment.HasValue) p.EstimatedHoursDevelopment = d.EstimatedHoursDevelopment.Value;
            if (d.EstimatedHoursTesting.HasValue) p.EstimatedHoursTesting = d.EstimatedHoursTesting.Value;
            if (d.EstimatedHoursCommunication.HasValue) p.EstimatedHoursCommunication = d.EstimatedHoursCommunication.Value;
            if (d.EstimatedHoursBugFixing.HasValue) p.EstimatedHoursBugFixing = d.EstimatedHoursBugFixing.Value;
            if (d.ActualHours.HasValue) p.ActualHours = d.ActualHours.Value;
            if (d.ActualCost.HasValue) p.ActualCost = d.ActualCost.Value;
            if (d.InvoicedHours.HasValue) p.InvoicedHours = d.InvoicedHours.Value;
            if (d.EstimatedStart.HasValue) p.EstimatedStart = d.EstimatedStart;
            if (d.EstimatedFinish.HasValue) p.EstimatedFinish = d.EstimatedFinish;
            if (d.Goal != null) p.Goal = YamlIo.Text(d.Goal);
            if (d.Sponsor != null) p.Sponsor = d.Sponsor;
            if (d.PromisedDate.HasValue) p.PromisedDate = d.PromisedDate.Value.Date;
            if (d.ActualStart.HasValue) p.ActualStart = d.ActualStart;
            if (d.ActualFinish.HasValue) p.ActualFinish = d.ActualFinish;
            if (d.ApprovedDate.HasValue) p.ApprovedDate = d.ApprovedDate;
            if (d.RejectedDate.HasValue) p.RejectedDate = d.RejectedDate;
            if (d.TestingDate.HasValue) p.TestingDate = d.TestingDate;
            if (d.ProjectClosedDate.HasValue) p.ClosedDate = d.ProjectClosedDate;
            if (d.BilledDate.HasValue) p.BilledDate = d.BilledDate;
            if (d.ResponseDue.HasValue) p.ResponseDue = d.ResponseDue;
            if (d.ResolutionDue.HasValue) p.ResolutionDue = d.ResolutionDue;
            if (d.FirstResponseAt.HasValue) p.FirstResponseAt = d.FirstResponseAt;
            if (d.OriginalRequest != null) p.OriginalRequest = YamlIo.Text(d.OriginalRequest);
            if (d.Summary != null) p.Summary = YamlIo.Text(d.Summary);
            if (d.BusinessSummary != null) p.BusinessSummary = YamlIo.Text(d.BusinessSummary);
            if (d.AcceptanceCriteria != null) p.AcceptanceCriteria = YamlIo.Text(d.AcceptanceCriteria);
            if (d.DeveloperNotes != null) p.DeveloperNotes = YamlIo.Text(d.DeveloperNotes);
            if (d.ReasonRejected != null) p.ReasonRejected = YamlIo.Text(d.ReasonRejected);
            if (d.ReasonCanceled != null) p.ReasonCanceled = YamlIo.Text(d.ReasonCanceled);
            if (d.RequestSource != null) p.RequestSource = d.RequestSource;
            if (d.ExternalRef != null) p.ExternalRef = d.ExternalRef;
            if (d.FlowErpOrderId != null) p.FlowERPOrderID = d.FlowErpOrderId;
            if (d.FlowErpOfferId != null) p.FlowERPOfferID = d.FlowErpOfferId;
            if (d.ErpInvoiceNumber != null) p.ErpInvoiceNumber = d.ErpInvoiceNumber;
            if (d.ErpInvoiceStatus != null) p.ErpInvoiceStatus = d.ErpInvoiceStatus;
            if (d.ErpLineId != null) p.ErpLineId = d.ErpLineId;
        }
    }
}
