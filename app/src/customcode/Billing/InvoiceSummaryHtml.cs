namespace AppNow.Platform.Packages.Makej.ai;

using System.Net;
using System.Text;

public static class InvoiceSummaryHtml
{
    static string E(string s) => WebUtility.HtmlEncode(s ?? "");
    static string L(string en, string cs) => Lang.L(en, cs);

    public static string Render(Invoice invoice, AppDatabase db, IBusinessContext ctx)
    {
        if (invoice == null) return "";
        var sb = new StringBuilder();
        sb.Append("<div class=\"inv-sum\">");
        Fig(sb, "Without VAT", PeopleUi.Money(invoice.TotalAmountWithoutVAT, invoice.Currency), "");
        Fig(sb, "VAT", PeopleUi.Money(invoice.TotalVAT, invoice.Currency), "");
        Fig(sb, "Total", PeopleUi.Money(invoice.TotalAmountWithVAT, invoice.Currency), " total");
        sb.Append("</div>");
        return sb.ToString();
    }

    static void Fig(StringBuilder sb, string label, string value, string cls) =>
        sb.Append("<div class=\"inv-fig").Append(cls).Append("\"><span class=\"inv-fig-lbl\">").Append(E(label))
          .Append("</span><span class=\"inv-fig-num\">").Append(E(value)).Append("</span></div>");

    public const string Css = @"
.inv-sum{--inv-ink:var(--jv-surface-primary-primaryText,#1d2433);--inv-muted:var(--jv-surface-primary-secondaryText,#5b6475);--inv-line:var(--jv-component-layout-borderColor,#e7e9ee);--inv-card:var(--jv-component-layout-surface-background,#ffffff);--inv-radius:var(--jv-component-layout-borderRadius,.75rem);--inv-small:calc(var(--jv-component-datagrid-fontSize,.875rem) * .86);display:grid;grid-template-columns:repeat(3,minmax(0,1fr));border-radius:var(--inv-radius);background:var(--inv-card);box-shadow:var(--jv-component-layout-surface-boxShadow,0 1px 3px 0 rgb(16 24 40 / 0.06),0 1px 2px -1px rgb(16 24 40 / 0.04));margin:0 0 var(--jv-component-layout-elementGap,.5rem) 0;font-family:inherit;color:var(--inv-ink);container-type:inline-size}
.inv-fig{display:flex;flex-direction:column;justify-content:center;gap:2px;min-width:0;padding:.75rem 1rem;border-left:1px solid var(--inv-line)}
.inv-fig:first-child{border-left:0}
.inv-fig-lbl{font-size:var(--inv-small);font-weight:normal;color:var(--inv-muted)}
.inv-fig-num{font-family:var(--jv-font-heading,inherit);font-size:1.25rem;line-height:1.2;font-weight:500;letter-spacing:-.01em;font-variant-numeric:tabular-nums;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.inv-fig.total .inv-fig-num{font-size:1.375rem;font-weight:600;color:var(--jv-color-primary-dark,var(--inv-ink))}
@container (max-width:420px){.inv-sum{grid-template-columns:1fr}.inv-fig,.inv-fig:first-child{border-left:0;border-top:1px solid var(--inv-line)}.inv-fig:first-child{border-top:0}}
";
}
