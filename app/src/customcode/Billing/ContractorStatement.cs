namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

public static class ContractorStatement
{
    public const string OtherWork = "Other work";

    public static List<Invoice> Generate(AppDatabase db, DateTime billingDate, ref int invoiceCount, Tenant tenant)
    {
        var log = new StringBuilder();
        var monthStart = new DateTime(billingDate.Year, billingDate.Month, 1);
        var nextMonth = monthStart.AddMonths(1);
        var label = $"{monthStart:yyyy}/{monthStart:MM}";
        var home = tenant;
        if (home == null) return new List<Invoice>();
        log.AppendLine($"--- ContractorStatement {label}{(home != null ? " " + home.Code : "")} ---");
        var created = new List<Invoice>();
        var activitySet = Scope.TenantActivities(db, tenant, db.ActivitySet);

        foreach (var person in db.EmployeeSet.Where(e => e.Status == EmployeeStatus.ACTIVE).ToList())
        {
            var activities = activitySet.Where(a => a.Employee == person && a.ActivityStatus != ActivityStatus.START && !a.EmployeeInvoiced
                && a.DateStop >= monthStart && a.DateStop < nextMonth).ToList();
            var member = DeveloperRate.MembershipOf(db, person, home);
            var monthly = DeveloperRate.IsMonthly(member);

            var feeRuns = monthly && member.Active && (!member.RateValidFrom.HasValue || member.RateValidFrom.Value < nextMonth);
            if (activities.Count == 0 && !feeRuns) continue;
            if (!DeveloperRate.HasRate(member) && activities.All(a => a.CostRate == 0m))
            {
                log.AppendLine($"  {person.Name}: {activities.Count} activities, NO RATE in {home?.Code} - skipped (set the rate on the member).");
                App.Log.Warning($"[Statement] {person.Name} has {activities.Count} activities in {label} and no rate in {home?.Code} - no statement. Set the rate (Settings > Users and roles) and run it again.");
                continue;
            }
            var payer = DeveloperRate.PayerOf(db, member);
            if (payer == null)
            {
                log.AppendLine($"  {person.Name}: no paying company in {home?.Code} - skipped.");
                App.Log.Warning($"[Statement] {person.Name}: no own company pays the work in {home?.Code} ({label}) - set Payer on the member.");
                continue;
            }
            var feeDue = feeRuns && !FeePaid(db, person, payer, label);
            if (activities.Count == 0 && !feeDue) continue;

            foreach (var a in activities.Where(a => a.CostRate == 0m)) DeveloperRate.Stamp(db, a);

            var currency = member?.RateCurrency ?? activities.Select(a => a.CostCurrency).FirstOrDefault(c => c != null) ?? Currency.CZK;
            var invoice = NewInvoice(db, person, payer, currency, billingDate, ref invoiceCount, home ?? payer.Tenant);
            created.Add(invoice);
            log.AppendLine($"  {person.Name} / {payer.Name}: {invoice.Name}");

            if (feeDue)
            {
                var fee = Line(db, invoice, person, $"{FeeName(label)} - Development", null, 1m, member.Rate, InvoiceUnit.MONTH);
                log.AppendLine($"    fee {fee.TotalAmountWithoutVAT:N2}");
            }
            foreach (var byRate in activities.GroupBy(a => monthly ? 0m : a.CostRate))
            {
                foreach (var byProject in byRate.GroupBy(a => a.Case).OrderBy(g => g.Key?.Number ?? "~").ThenBy(g => g.Key?.Name))
                {
                    var project = byProject.Key;
                    var hours = byProject.Sum(a => a.Hours);
                    var name = project == null ? OtherWork : $"{WorkItemInbox.ProjectLabel(project)}{(project.Product != null ? " (" + project.Product.Name + ")" : "")}";
                    if (monthly) name += " - in the monthly fee";
                    var line = Line(db, invoice, person, name, project, hours, byRate.Key, InvoiceUnit.HOUR);
                    foreach (var a in byProject)
                    {
                        a.EmployeeInvoice = invoice;
                        a.EmployeeInvoiceItem = line;
                        a.EmployeeInvoiced = true;
                    }
                    log.AppendLine($"    {name}: {hours:0.##} h x {line.UnitAmount:0.##} = {line.TotalAmountWithoutVAT:N2}");
                }
            }
        }
        log.AppendLine("--- end ---");
        App.Log.Debug(log.ToString());
        return created;
    }

    public static string FeeName(string label) => "Monthly fee " + label;

    private static bool FeePaid(AppDatabase db, Employee person, Company payer, string label)
    {
        var name = FeeName(label);
        var canceled = InvoiceStatus.CANCELED;
        return db.InvoiceItemSet.Any(i => i.Name.StartsWith(name) && i.Invoice.EmployeeGet == person && i.Invoice.CompanyPay == payer
            && i.Invoice.InvoiceStatus != canceled);
    }

    private static bool IsEmployee(Employee person) => person.EmployeeType != null && person.EmployeeType.Id == EmployeeType.EMPLOYEE.Id;

    private static Invoice NewInvoice(AppDatabase db, Employee person, Company payer, Currency currency, DateTime billingDate, ref int invoiceCount, Tenant tenant)
    {
        var employee = IsEmployee(person);
        var invoice = db.InvoiceSet.Add(new Invoice
        {
            Tenant = tenant,
            EmployeeGet = person,
            CompanyPay = payer,
            Currency = currency,
            InvoiceType = employee ? InvoiceType.INTERNAL : InvoiceType.EXPENSE,
            PersonaType = employee ? PersonaType.INTERNAL : PersonaType.CONTRACTORS,
            TaxCategory = person.PayVAT ? TaxCategory.STANDARD_RATE_21 : TaxCategory.EXEMPT_FROM_TAX,
            DateOfIssue = billingDate,
            DateOfSupply = billingDate,
            PaymentDueDate = billingDate.AddDays(14),
            InvoiceStatus = InvoiceStatus.NEW,
            Name = InvoiceUtilsNew.NameFor(db, tenant, billingDate, invoiceCount),
            PurchaseOrder = "",
            InvoiceItems = new List<InvoiceItem>(),
            TaxItems = new List<TaxItem>(),
        });
        invoiceCount++;
        return invoice;
    }

    private static InvoiceItem Line(AppDatabase db, Invoice invoice, Employee person, string name, Case project, decimal count, decimal unit, InvoiceUnit invoiceUnit)
    {
        var item = db.InvoiceItemSet.Add(new InvoiceItem
        {
            Name = name.Length > 250 ? name.Substring(0, 250) : name,
            Invoice = invoice,
            Case = project,
            Currency = invoice.Currency,
            InvoiceUnit = invoiceUnit,
            TaxType = person.PayVAT ? TaxType.CZ_VAT_STANDARD : TaxType.NON_VAT,
            TaxCategory = invoice.TaxCategory,
            Count = count,
            UnitAmount = unit,
        });
        item.TotalAmountWithoutVAT = item.Count * item.UnitAmount;
        item.TotalVAT = item.TotalAmountWithoutVAT * (item.TaxType.Rate / 100);
        item.TotalAmountWithVAT = item.TotalAmountWithoutVAT + item.TotalVAT;
        invoice.InvoiceItems.Add(item);
        return item;
    }
}
