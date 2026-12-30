namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

public static class DocLook
{

    public const int MaxLogoBytes = 300 * 1024;

    static readonly Regex HexColor = new Regex("^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$");
    static readonly Regex LogoUri = new Regex("^data:image/(png|jpeg|gif|webp|svg\\+xml);base64,[A-Za-z0-9+/=]+$");

    static bool Has(string s) => !string.IsNullOrWhiteSpace(s);

    public static string Color(string value)
    {
        var v = (value ?? "").Trim();
        if (!HexColor.IsMatch(v)) return null;
        if (v.Length == 4) v = "#" + v[1] + v[1] + v[2] + v[2] + v[3] + v[3];
        return v.ToLowerInvariant();
    }

    public static bool ColorOk(string value) => !Has(value) || Color(value) != null;

    public static string CleanLogo(string value) => Has(value) ? Regex.Replace(value, "\\s+", "") : null;

    public static bool LogoOk(string value) => !Has(value) || LogoUri.IsMatch(CleanLogo(value));

    public static string Logo(Tenant t) => t != null && Has(t.DocLogo) && LogoOk(t.DocLogo) ? CleanLogo(t.DocLogo) : null;
    public static string Accent(Tenant t) => Color(t?.DocAccentColor);
    public static string Text(Tenant t) => Color(t?.DocTextColor);

    public static string ExtraCss(Tenant t) => Has(t?.DocCss) ? Regex.Replace(t.DocCss, "</", "<\\/") : "";

    public static bool IsSet(Tenant t) => t != null && (Logo(t) != null || Accent(t) != null || Text(t) != null || Has(t.DocCss));

    public static string Tint(string hex, double amount)
    {
        var c = Color(hex);
        if (c == null) return null;
        int Mix(int i)
        {
            var v = int.Parse(c.Substring(i, 2), NumberStyles.HexNumber);
            return (int)Math.Round(255 - (255 - v) * amount);
        }
        return $"#{Mix(1):x2}{Mix(3):x2}{Mix(5):x2}";
    }

    public static string FromUpload(IDocument document)
    {
        if (document == null || !document.HasAnyRevision()) return null;
        var rev = document.GetLatestRevision();
        var bytes = rev.Content;
        if (bytes == null || bytes.Length == 0) throw new BusinessException("The logo file is empty.");
        if (bytes.Length > MaxLogoBytes) throw new BusinessException($"The logo is larger than {MaxLogoBytes / 1024} kB - use a smaller image (about 320 px wide is enough).");
        var mime = MimeOf(rev.FileName) ?? throw new BusinessException("The logo must be a PNG, JPG, GIF, WEBP or SVG image.");
        return "data:" + mime + ";base64," + Convert.ToBase64String(bytes);
    }

    public static string MimeOf(string fileName)
    {
        var ext = (System.IO.Path.GetExtension(fileName ?? "") ?? "").TrimStart('.').ToLowerInvariant();
        return ext switch
        {
            "png" => "image/png",
            "jpg" or "jpeg" => "image/jpeg",
            "gif" => "image/gif",
            "webp" => "image/webp",
            "svg" => "image/svg+xml",
            _ => null,
        };
    }

    public static string Css(Tenant t)
    {
        if (!IsSet(t)) return "";
        var accent = Accent(t);
        var text = Text(t);
        var sb = new StringBuilder();
        sb.Append(".jv-doc{font-family:Arial,Helvetica,sans-serif;-webkit-print-color-adjust:exact;print-color-adjust:exact");
        if (text != null) sb.Append(";color:").Append(text);
        sb.Append("}\n");
        sb.Append(".jv-doc-head{display:flex;align-items:center;justify-content:space-between;gap:16px;padding:0 0 10px;margin:0 0 18px;border-bottom:")
          .Append(accent != null ? "2px solid " + accent : "1px solid #d1d5db").Append("}\n");
        sb.Append(".jv-doc-logo{display:block;max-height:40px;max-width:220px;height:auto;width:auto}\n");
        sb.Append(".jv-doc-meta{margin-left:auto;text-align:right;font-size:11px;line-height:1.4;letter-spacing:.08em;text-transform:uppercase")
          .Append(text != null ? ";color:" + text : "").Append("}\n");
        sb.Append(".jv-doc-meta b{display:block;font-size:13px;letter-spacing:.12em}\n");

        sb.Append(".jv-doc table{border-collapse:collapse;width:100%;margin:6px 0 14px}.jv-doc th,.jv-doc td{border:1px solid #d1d5db;padding:4px 6px;text-align:left;vertical-align:top}\n");
        if (accent != null)
        {
            sb.Append(".jv-doc h1,.jv-doc h2,.jv-doc h3{color:").Append(accent)
              .Append(";text-transform:uppercase;letter-spacing:.12em;font-weight:700}\n");
            sb.Append(".jv-doc h1{font-size:20px}.jv-doc h2{font-size:16px;margin:20px 0 8px}.jv-doc h3{font-size:13px;margin:16px 0 6px}\n");
            sb.Append(".jv-doc th{background:").Append(Tint(accent, 0.12)).Append(";color:").Append(text ?? "#1f2937")
              .Append(";border-bottom:2px solid ").Append(accent).Append(";text-transform:uppercase;letter-spacing:.06em;font-size:11px}\n");
            sb.Append(".jv-doc a{color:").Append(accent).Append("}\n");
        }
        sb.Append(ExtraCss(t));
        return sb.ToString();
    }

    public static string Header(Tenant t, string title, string number)
    {
        if (!IsSet(t)) return "";
        var logo = Logo(t);
        var sb = new StringBuilder("<div class=\"jv-doc-head\">");
        sb.Append(logo != null ? "<img class=\"jv-doc-logo\" src=\"" + logo + "\" alt=\"" + CaseDocuments.Html(t.Name) + "\">" : "<span></span>");
        sb.Append("<div class=\"jv-doc-meta\"><b>").Append(CaseDocuments.Html(title)).Append("</b>");
        if (Has(number)) sb.Append(CaseDocuments.Html(number));
        sb.Append("</div></div>");
        return sb.ToString();
    }

    public static string Wrap(Tenant t, string title, string number, string body) =>
        IsSet(t) ? "<div class=\"jv-doc\">" + Header(t, title, number) + (body ?? "") + "</div>" : body ?? "";

    public static string Footer(Tenant t, string number)
    {
        if (!IsSet(t)) return null;
        var accent = Accent(t) ?? "#d1d5db";
        var text = Text(t) ?? "#6b7280";
        return "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><style>"
            + "html,body{margin:0;padding:0;width:100%;-webkit-print-color-adjust:exact;print-color-adjust:exact}"
            + ".f{box-sizing:border-box;width:100%;padding:4px 40px 0;display:flex;justify-content:space-between;font-family:Arial,Helvetica,sans-serif;font-size:8px;letter-spacing:.08em;color:" + text + ";border-top:1px solid " + accent + "}"
            + "</style></head><body><div class=\"f\"><span>" + CaseDocuments.Html(t.Name) + (Has(number) ? " · " + CaseDocuments.Html(number) : "")
            + "</span><span><span class=\"pageNumber\"></span> / <span class=\"totalPages\"></span></span></div></body></html>";
    }

    public static bool IsWholePage(string body) => (body ?? "").IndexOf("<html", StringComparison.OrdinalIgnoreCase) >= 0;

    static Tenant TenantOf(CaseDocument d) => d?.Case?.Tenant ?? d?.Tenant;

    public static string DocumentHtml(CaseDocument d) =>
        d == null ? "" : IsWholePage(d.Body) ? d.Body ?? "" : Wrap(TenantOf(d), d.Name, d.Number, d.Body);

    public static string DocumentCss(CaseDocument d) =>
        d == null || IsWholePage(d.Body) ? "" : Css(TenantOf(d)) + MeetingScript.OutcomeCss;

    public const string PaperCss = @"
.jv-doc-sample{width:50%;min-width:320px;aspect-ratio:1.414/1;overflow:hidden;box-sizing:border-box;background:#fff;color:#1f2937;
padding:28px 32px;border:1px solid #e5e7eb;border-radius:2px;box-shadow:0 1px 3px rgba(0,0,0,.10),0 10px 28px rgba(0,0,0,.08);font-size:12px;margin:8px 0 16px}
.jv-doc-sample p{margin:6px 0}
";

    public static string Sample(Tenant t)
    {
        if (t == null) return "";
        if (!IsSet(t))
            return "<p>" + CaseDocuments.Html("No document look yet: documents use the plain default look. Edit it to add the logo and colours.") + "</p>";
        var cs = ProjectWatch.Czech(t);
        var body = "<h2>" + ("Project status") + "</h2>"
            + "<p>" + ("A sample of a document's text with a table.") + "</p>"
            + "<table><tr><th>" + ("Milestone") + "</th><th>" + ("Due") + "</th><th>" + ("State") + "</th></tr>"
            + "<tr><td>F2</td><td>31. 12. 2026</td><td>" + ("on track") + "</td></tr></table>";
        return "<div class=\"jv-doc-sample\">" + Wrap(t, "Sample document", "DOC-001", body) + "</div>";
    }

    public static string Summary(Tenant t, bool ui = false)
    {
        if (t == null) return "";

        var parts = new[]
        {
            ("Logo", Logo(t) != null ? $"{CleanLogo(t.DocLogo).Length / 1024} kB" : (Has(t.DocLogo) ? "invalid" : "–")),
            ("Accent", Accent(t) ?? "–"),
            ("Text", Text(t) ?? "–"),
            ("Extra CSS", Has(t.DocCss) ? "yes" : "–"),
        };
        return string.Join(" · ", parts.Select(p => p.Item1 + ": " + p.Item2));
    }
}
