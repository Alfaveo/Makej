namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

public class InvoiceUtilsNew
{

    public static string DefaultName(AppDatabase db, IBusinessContext ctx, Invoice invoice)
    {
        var tid = (invoice.Tenant ?? invoice.CompanyPay?.Tenant ?? TenantContext.Current(db, ctx))?.Id;
        var year = DateTime.Today.Year;
        return year + (db.InvoiceSet.Count(x => x.CreatedDate.Year == year && x.Tenant.Id == tid) + 1).ToString("D4");
    }

    public static List<Invoice> GenerateEmployeeInvoices(AppDatabase db, DateTime billingDate, ref int invoiceCount, Tenant tenant) =>
        ContractorStatement.Generate(db, billingDate, ref invoiceCount, tenant);

    public static string NameFor(AppDatabase db, Tenant tenant, DateTime billingDate, int invoiceCount) =>
        NumberSeriesService.Next(db, tenant, NumberSeriesService.Invoice, billingDate) ?? $"{billingDate.Year:D4}{billingDate.Month:D2}{invoiceCount:D4}";

    public static (List<Invoice> Invoices, List<(Invoice Invoice, PersonalInvoiceResult Result)> Sent) GenerateMonth(AppDatabase db, DateTime billingDate, Tenant only = null)
    {
        var tenants = only != null ? new List<Tenant> { only }
            : db.TenantSet.Where(t => t.Active).ToList().OrderBy(t => t.Code).ToList();
        var invoices = new List<Invoice>();
        foreach (var tenant in tenants)
        {

            if (!TenantModules.On(tenant, TenantModule.Time)) continue;

            foreach (var date in MonthClose.On(tenant) ? MonthClose.StatementDates(db, tenant, billingDate) : new List<DateTime> { billingDate })
            {

                var count = Scope.TenantInvoices(db, tenant, db.InvoiceSet).Count(x => x.DateOfIssue.Year == date.Year) + invoices.Count(i => i.Tenant == tenant) + 1;
                invoices.AddRange(GenerateEmployeeInvoices(db, date, ref count, tenant));
                db.SaveChanges();
            }
        }
        return (invoices, FinishAndSend(db, invoices));
    }

    static List<(Invoice Invoice, PersonalInvoiceResult Result)> FinishAndSend(AppDatabase db, List<Invoice> invoices)
    {
        ProcessFinalization(db, invoices);
        db.SaveChanges();
        var sent = new List<(Invoice, PersonalInvoiceResult)>();
        foreach (var invoice in invoices.Where(i => i.TotalAmountWithVAT > 0 && i.EmployeeGet != null))
        {
            var result = PersonalInvoicing.Send(db, invoice);
            sent.Add((invoice, result));
            db.SaveChanges();
        }
        return sent;
    }

    public static bool RunsToday(DateTime today, bool scheduled) => !scheduled || today.Date == MonthClose.LastDay(today);

    public static string GenerateLockedMonth(AppDatabase db, IBusinessContext ctx, DateTime? month)
    {
        var cs = false;

        var tenant = TenantContext.Current(db, ctx);
        if (!MonthClose.CanGenerate(db, ctx, month))
            throw new BusinessException("Only a manager who may issue statements generates them, only for a locked month and with the Time module.");
        var m = MonthClose.MonthOf(db, ctx, month);
        var date = MonthClose.LastDay(m);
        var count = Scope.TenantInvoices(db, tenant, db.InvoiceSet).Count(x => x.DateOfIssue.Year == date.Year) + 1;
        var invoices = GenerateEmployeeInvoices(db, date, ref count, tenant);
        db.SaveChanges();
        var sent = FinishAndSend(db, invoices);
        int zero = 0, internalOnes = 0;
        foreach (var invoice in invoices.Where(i => i.InvoiceStatus == InvoiceStatus.NEW))
        {
            SystemState.Mark(invoice);
            if (invoice.TotalAmountWithVAT == 0) { invoice.InvoiceStatus = InvoiceStatus.CANCELED; zero++; }
            else if (invoice.PersonaType == PersonaType.INTERNAL && invoice.TotalAmountWithVAT > 0) { invoice.InvoiceStatus = InvoiceStatus.INTERNAL; internalOnes++; }
        }
        db.SaveChanges();
        foreach (var s in sent)
            App.Log.Info($"Statement {s.Invoice.Name} of {s.Invoice.EmployeeGet?.Name}: {s.Result.App} - {s.Result.Message}");
        var made = invoices.Count - zero;
        App.Log.Info($"[Statement] {tenant?.Code} {MonthClose.Period(m)} by {ctx.User?.Name}: {invoices.Count} statement(s); {zero} zero canceled, {internalOnes} internal, {sent.Count(x => x.Result.Sent)} sent.");
        var name = MonthClose.MonthName(m, cs);
        return made == 0
            ? $"{name}: no new statements - everything of the month is on a statement already (or nobody has a rate)."
            : $"{name}: {made} statement(s) generated, {sent.Count(x => x.Result.Sent)} sent to the invoicing apps. They are in Invoices.";
    }

    public static void ProcessFinalization(AppDatabase db, IEnumerable<Invoice> invoicesToFinalize)
    {
        var log = new StringBuilder();
        log.AppendLine("--- START: ProcessFinalization ---");

        var newInvoices = invoicesToFinalize.ToList();
        log.AppendLine($"Finalizuji {newInvoices.Count} faktur.");

        foreach (var invoice in newInvoices)
        {
            invoice.TotalAmountWithoutVAT = invoice.InvoiceItems?.Sum(i => i.TotalAmountWithoutVAT) ?? 0;
            invoice.TotalVAT = invoice.InvoiceItems?.Sum(i => i.TotalVAT) ?? 0;
            invoice.TotalAmountWithVAT = invoice.InvoiceItems?.Sum(i => i.TotalAmountWithVAT) ?? 0;

        }

        log.AppendLine("--- END: ProcessFinalization ---");
        App.Log.Debug(log.ToString());
    }
}
