namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class PeopleUi
{
    static bool Cs => false;
    static string L(string en, string cs) => en;

    static string Join(params string[] parts) =>
        string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    static string D(DateTime? d) => d.HasValue ? Lang.Date(d.Value) : null;

    static string N(decimal d) => d.ToString("0.##");

    public static string CompanySubtitle(Company c)
    {
        if (c == null) return "";
        var relations = c.Relations == null ? null : string.Join(", ", c.Relations.Select(r => r.Name));
        return Join(string.IsNullOrWhiteSpace(c.ICO) ? null : "ID " + c.ICO, c.City, relations);
    }

    public static string EmployeeSubtitle(Employee e)
    {
        if (e == null) return "";
        return Join(
            e.Discipline?.Name,
            e.WeeklyHours > 0 ? N(e.WeeklyHours) + " h/week" : null,
            e.StartDate.HasValue ? "from " + D(e.StartDate) : null,
            e.EndDate.HasValue ? "until " + D(e.EndDate) : null);
    }

    public static int AbsenceDays(Vacation v) =>
        v == null || v.DateTo < v.DateFrom ? 0 : (v.DateTo.Date - v.DateFrom.Date).Days + 1;

    public static string AbsenceTitle(Vacation v)
    {
        if (v == null) return "Vacation";
        var t = Join(v.Employee?.Name, v.Kind?.Name);
        return string.IsNullOrEmpty(t) ? "Vacation" : t;
    }

    public static decimal AbsenceHours(Vacation v) => AbsenceDays(v) * 7;

    public static void ComputeAbsence(Vacation v, bool created)
    {
        if (v == null) return;
        if (!created || string.IsNullOrWhiteSpace(v.Name)) v.Name = AbsenceTitle(v);
        if (!created || (v.Days == 0 && v.Hours == 0))
        {
            v.Days = AbsenceDays(v);
            v.Hours = AbsenceHours(v);
        }
    }

    public static string AbsenceSubtitle(Vacation v)
    {
        if (v == null) return "";
        var days = AbsenceDays(v);
        var unit = ((days == 1 ? "day" : "days"));
        return Join(D(v.DateFrom) + " - " + D(v.DateTo), days > 0 ? days + " " + unit : null);
    }

    public static string Money(decimal amount, Currency currency) =>
        amount.ToString("N2") + (currency == null ? "" : " " + currency.Name);

    public static string InvoiceTitle(Invoice i) =>
        "Invoice" + (i == null || string.IsNullOrWhiteSpace(i.Name) ? "" : " " + i.Name);

    public static string InvoiceSubtitle(Invoice i)
    {
        if (i == null) return "";
        return Join(
            i.CompanyPay?.Name,
            i.PaymentDueDate == default ? null : "due " + D(i.PaymentDueDate),
            Money(i.TotalAmountWithVAT, i.Currency),
            i.InvoiceStatus?.Name);
    }

    public static string InvoiceTotalLine(Invoice i) =>
        i == null ? "" : "Total " + Money(i.TotalAmountWithVAT, i.Currency);

    public static string ContactSubtitle(Contact c) =>
        c == null ? "" : Join(c.ContactRole?.Name, c.Company?.Name);

    public static string ActivityTitle(Activity a) =>
        a == null || string.IsNullOrWhiteSpace(a.Name) ? "Activity" : a.Name;

    public static string ActivitySubtitle(Activity a)
    {
        if (a == null) return "";
        return Join(
            a.Employee?.Name,
            a.DateStart == default ? null : D(a.DateStart),
            a.Week > 0 ? Lang.Week((int)a.Week) : null,
            N(a.Hours) + " h");
    }

    public static string InvoiceItemTitle(InvoiceItem i) =>
        i == null || string.IsNullOrWhiteSpace(i.Name) ? "Invoice item" : i.Name;

    public static string InvoiceItemSubtitle(InvoiceItem i)
    {
        if (i == null) return "";
        return Join(
            i.Invoice == null ? null : InvoiceTitle(i.Invoice),
            i.CreatedBy?.Name,
            Money(i.TotalAmountWithVAT, i.Currency) + " with VAT");
    }

    public static string MailTitle(MailCommunication m) =>
        m == null || string.IsNullOrWhiteSpace(m.Subject) ? "E-mail" : m.Subject;

    public static string MailSubtitle(MailCommunication m)
    {
        if (m == null) return "";
        var route = string.IsNullOrWhiteSpace(m.Sender) && string.IsNullOrWhiteSpace(m.To) ? null : (m.Sender ?? "") + " → " + (m.To ?? "");
        return Join(
            m.MailDirection?.Name,
            route,
            m.ReceivedAt.HasValue ? Lang.Date(m.ReceivedAt.Value) + m.ReceivedAt.Value.ToString(" H:mm") : null,
            m.TaskStatus?.Name);
    }

    public static string MailboxTitle(Mailbox m) =>
        m == null ? "Mailbox" : !string.IsNullOrWhiteSpace(m.Name) ? m.Name : !string.IsNullOrWhiteSpace(m.Email) ? m.Email : "Mailbox";

    public static string MailboxSubtitle(Mailbox m)
    {
        if (m == null) return "";
        return Join(
            m.Email == m.Name ? null : m.Email,
            m.MailboxType?.Name,
            m.LastCheckedAt.HasValue ? "checked " + Lang.Date(m.LastCheckedAt.Value) + m.LastCheckedAt.Value.ToString(" H:mm") : null);
    }
}
