namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public sealed class PersonalInvoiceResult
{
    public bool Sent { get; set; }
    public string App { get; set; } = "";
    public string ExternalId { get; set; } = "";
    public string Message { get; set; } = "";
}

public interface IPersonalInvoicingAdapter
{
    string App { get; }
    PersonalInvoiceResult Send(AppDatabase db, Invoice invoice, Employee person);
}

public sealed class FaktAppPersonalAdapter : IPersonalInvoicingAdapter
{
    public string App => PersonalInvoicing.FaktApp;

    public PersonalInvoiceResult Send(AppDatabase db, Invoice invoice, Employee person)
    {
        if (string.IsNullOrWhiteSpace(person.APIURL) || string.IsNullOrWhiteSpace(person.APIKEY))
            return new PersonalInvoiceResult { App = App, Message = $"{person.Name} has no FaktApp address or key (API URL / API KEY)." };
        try
        {
            var id = FaktAppSetup.CreateInvoiceAsync(person.APIURL, person.APIKEY, invoice).GetAwaiter().GetResult();
            return new PersonalInvoiceResult { Sent = true, App = App, ExternalId = id ?? "", Message = $"Created in FaktApp ({id})." };
        }
        catch (Exception ex)
        {
            PersonalInvoicing.LogWarning($"[PersonalInvoicing] FaktApp refused {invoice.Name} of {person.Name}: {ex.Message}");
            return new PersonalInvoiceResult { App = App, Message = "FaktApp: " + ex.Message };
        }
    }
}

public sealed class FakturoidPersonalAdapter : IPersonalInvoicingAdapter
{
    public string App => PersonalInvoicing.Fakturoid;

    public PersonalInvoiceResult Send(AppDatabase db, Invoice invoice, Employee person)
    {
        PersonalInvoicing.LogInfo($"[PersonalInvoicing] Fakturoid (stub): {invoice.Name} of {person.Name} stays in Makej for the person to issue.");
        return new PersonalInvoiceResult { App = App, Message = "Fakturoid is not connected yet (stub): issue the invoice in Fakturoid by hand." };
    }
}

public sealed class NonePersonalAdapter : IPersonalInvoicingAdapter
{
    public string App => PersonalInvoicing.None;
    public PersonalInvoiceResult Send(AppDatabase db, Invoice invoice, Employee person) =>
        new PersonalInvoiceResult { App = App, Message = "No invoicing app: the invoice stays in Makej." };
}

public static class PersonalInvoicing
{
    public const string FaktApp = "FAKTAPP";
    public const string Fakturoid = "FAKTUROID";
    public const string None = "NONE";
    public static readonly string[] Apps = { FaktApp, Fakturoid, None };

    public static string AppOf(Employee person)
    {
        var app = (person?.InvoicingApp ?? "").Trim().ToUpperInvariant();
        return Apps.Contains(app) ? app : None;
    }

    public static IPersonalInvoicingAdapter For(Employee person) => AppOf(person) switch
    {
        FaktApp => new FaktAppPersonalAdapter(),
        Fakturoid => new FakturoidPersonalAdapter(),
        _ => new NonePersonalAdapter(),
    };

    public static PersonalInvoiceResult Send(AppDatabase db, Invoice invoice)
    {
        var person = invoice?.EmployeeGet ?? throw new BusinessException("Not a contractor's invoice (no Employee Get).");
        var result = For(person).Send(db, invoice, person);
        if (result.Sent && SystemState.Mark(invoice).CanChangeState(InvoiceStatus.ISSUED))
            invoice.InvoiceStatus = InvoiceStatus.ISSUED;
        return result;
    }

    public static void SendToFaktApp(AppDatabase db, Invoice invoice)
    {
        if (invoice == null) throw new BusinessException("No invoice.");
        if (invoice.EmployeeGet != null && AppOf(invoice.EmployeeGet) != None)
        {
            var personal = Send(db, invoice);
            if (!personal.Sent) throw new BusinessException(personal.Message);
            return;
        }
        var owner = HasKey(invoice.EmployeeGet?.APIURL, invoice.EmployeeGet?.APIKEY) ? (invoice.EmployeeGet.APIURL, invoice.EmployeeGet.APIKEY)
            : (null, null);
        if (owner.Item1 == null)
            throw new BusinessException($"{invoice.Name}: neither the person nor the issuing company has a FaktApp address and key (API URL / API KEY).");
        try
        {
            FaktAppSetup.CreateInvoiceAsync(owner.Item1, owner.Item2, invoice).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            throw new BusinessException($"Sending {invoice.Name} to FaktApp failed: {e.Message}", e);
        }
        if (SystemState.Mark(invoice).CanChangeState(InvoiceStatus.ISSUED))
            invoice.InvoiceStatus = InvoiceStatus.ISSUED;
    }

    private static bool HasKey(string url, string key) => !string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(key);

    public static void LogWarning(string message) => App.Log.Warning(message);
    public static void LogInfo(string message) => App.Log.Info(message);
}
