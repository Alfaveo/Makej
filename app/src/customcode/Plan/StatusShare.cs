namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public static class StatusShare
{
    static bool Cs => false;
    static string L(string en, string cs) => en;

    public static bool HasPdf(CaseDocument d) => d?.File != null && d.File.HasAnyRevision();

    public static string PdfUrl(CaseDocument d) => HasPdf(d) ? App.Urls.Documents.Generate(d.File) : "";

    public static string MakePdf(AppDatabase db, CaseDocument d)
    {
        if (d == null) throw new BusinessException("No document.");
        if (HasPdf(d)) return "The PDF is ready: it is in the File field.";
        if (string.IsNullOrWhiteSpace(d.Body)) throw new BusinessException("The document has no text to make a PDF of.");
        var html = d.Kind == StatusReports.StatusKind ? d.Body : CaseDocuments.PdfHtml(d.Tenant ?? d.Case?.Tenant, d.Name, d.Number, d.Body);
        var pdf = StatusReports.TryPdf(() => StatusReports.Pdf(html), d.Number);
        if (pdf == null || pdf.Length == 0)
            throw new BusinessException("The PDF could not be made now (the PDF tool does not run on this instance, e.g. a local one). Print the page to PDF in the browser.");
        var stem = new string((d.Number ?? "dokument").Select(ch => char.IsLetterOrDigit(ch) || ch == '-' ? ch : '-').ToArray());
        d.File.AddRevision(stem + ".pdf", pdf);
        return "The PDF is made: it is in the File field (click to download).";
    }

    public static string Subject(CaseDocument d) => d == null ? "" : ((d.Case?.Name ?? "") + " – " + (d.Name ?? "")).Trim(' ', '–');

    public static string MailTo(AppDatabase db, CaseDocument d)
    {
        if (d == null) return "mailto:";
        var body = WorkItemInbox.Plain(d.Body ?? "", 1500);
        return "mailto:" + (StatusReports.RecipientsFor(db, d) ?? "").Replace(" ", "")
            + "?subject=" + Uri.EscapeDataString(Subject(d)) + "&body=" + Uri.EscapeDataString(body);
    }
}
