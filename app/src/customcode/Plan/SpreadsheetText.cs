namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

public static class SpreadsheetText
{
    const int MaxRows = 3000;

    public static string Read(string fileName, byte[] content)
    {
        if (content == null || content.Length == 0) return "";
        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        if (ext == ".xls")
            throw new BusinessException("The old .xls format cannot be read: save the table in Excel as .xlsx.");
        if (ext == ".xlsx" || ext == ".xlsm" || (content.Length > 4 && content[0] == 'P' && content[1] == 'K'))
        {
            try { return Xlsx(content); }
            catch (BusinessException) { throw; }
            catch (Exception) { throw new BusinessException("The file is not a readable Excel table (.xlsx)."); }
        }
        return Plain(content);
    }

    static bool Cs => false;

    static string Plain(byte[] b)
    {
        try { return new UTF8Encoding(false, true).GetString(b).TrimStart('﻿'); }
        catch (DecoderFallbackException)
        {
            try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); return Encoding.GetEncoding(1250).GetString(b); }
            catch (Exception) { return Encoding.Latin1.GetString(b); }
        }
    }

    static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";

    static XDocument Load(ZipArchive zip, string path)
    {
        var e = zip.GetEntry(path) ?? zip.Entries.FirstOrDefault(x => string.Equals(x.FullName, path, StringComparison.OrdinalIgnoreCase));
        if (e == null) return null;

        const long Max = 20L * 1024 * 1024;

        BusinessException tooLarge() => new BusinessException("The table is too large.");
        if (e.Length > Max) throw tooLarge();
        using var s = e.Open();
        using var m = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0)
        {
            if (m.Length + n > Max) throw tooLarge();
            m.Write(buf, 0, n);
        }
        m.Position = 0;
        return XDocument.Load(m);
    }

    static string Xlsx(byte[] content)
    {
        using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
        var wb = Load(zip, "xl/workbook.xml") ?? throw new BusinessException("The file is not an Excel table (.xlsx).");
        var rels = Load(zip, "xl/_rels/workbook.xml.rels");
        var shared = (Load(zip, "xl/sharedStrings.xml")?.Root?.Elements(S + "si") ?? Enumerable.Empty<XElement>())
            .Select(si => string.Concat(si.Descendants(S + "t").Select(t => t.Value))).ToList();
        var dateStyles = DateStyles(Load(zip, "xl/styles.xml"));

        var sb = new StringBuilder();
        foreach (var sheet in wb.Root?.Element(S + "sheets")?.Elements(S + "sheet") ?? Enumerable.Empty<XElement>())
        {
            var rid = (string)sheet.Attribute(R + "id");
            var target = rels?.Root?.Elements(P + "Relationship").FirstOrDefault(r => (string)r.Attribute("Id") == rid)?.Attribute("Target")?.Value;
            if (string.IsNullOrEmpty(target)) continue;
            var path = target.StartsWith("/") ? target.TrimStart('/') : "xl/" + target;
            var ws = Load(zip, path);
            var rows = ws?.Root?.Element(S + "sheetData")?.Elements(S + "row").Take(MaxRows).ToList();
            if (rows == null || rows.Count == 0) continue;
            sb.Append("## ").Append((string)sheet.Attribute("name")).Append('\n');
            foreach (var row in rows)
            {
                var cells = new List<string>();
                foreach (var c in row.Elements(S + "c"))
                {
                    var col = Column((string)c.Attribute("r"));
                    while (col >= 0 && cells.Count < col) cells.Add("");
                    cells.Add(Value(c, shared, dateStyles));
                }
                while (cells.Count > 0 && cells[^1] == "") cells.RemoveAt(cells.Count - 1);
                if (cells.Count > 0) sb.Append(string.Join("\t", cells)).Append('\n');
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    static int Column(string r)
    {
        if (string.IsNullOrEmpty(r)) return -1;
        var n = 0; var any = false;
        foreach (var ch in r)
        {
            if (ch < 'A' || ch > 'Z') break;
            n = n * 26 + (ch - 'A' + 1); any = true;
        }
        return any ? n - 1 : -1;
    }

    static string Value(XElement c, List<string> shared, HashSet<int> dateStyles)
    {
        var t = (string)c.Attribute("t") ?? "";
        var v = c.Element(S + "v")?.Value ?? "";
        string text;
        if (t == "s") text = int.TryParse(v, out var i) && i >= 0 && i < shared.Count ? shared[i] : "";
        else if (t == "inlineStr") text = string.Concat(c.Descendants(S + "t").Select(x => x.Value));
        else if (t == "b") text = v == "1" ? "TRUE" : "FALSE";
        else if (t == "str" || t == "e") text = v;
        else
        {
            text = v;
            var style = int.TryParse((string)c.Attribute("s"), out var si) ? si : -1;
            if (style >= 0 && dateStyles.Contains(style) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial > 0 && serial < 2958466)
            {
                var d = DateTime.FromOADate(serial);
                text = d.TimeOfDay == TimeSpan.Zero ? d.ToString("d. M. yyyy") : d.ToString("d. M. yyyy H:mm");
            }
        }
        return (text ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Trim();
    }

    static HashSet<int> DateStyles(XDocument styles)
    {
        var result = new HashSet<int>();
        if (styles?.Root == null) return result;
        var custom = (styles.Root.Element(S + "numFmts")?.Elements(S + "numFmt") ?? Enumerable.Empty<XElement>())
            .ToDictionary(f => (int?)f.Attribute("numFmtId") ?? -1, f => (string)f.Attribute("formatCode") ?? "");
        var i = 0;
        foreach (var xf in styles.Root.Element(S + "cellXfs")?.Elements(S + "xf") ?? Enumerable.Empty<XElement>())
        {
            var id = (int?)xf.Attribute("numFmtId") ?? 0;
            if ((id >= 14 && id <= 22) || (id >= 45 && id <= 47) || (custom.TryGetValue(id, out var code) && IsDateFormat(code))) result.Add(i);
            i++;
        }
        return result;
    }

    public static bool IsDateFormat(string code)
    {
        var plain = Regex.Replace(code ?? "", "\"[^\"]*\"|\\[[^\\]]*\\]|\\\\.", "");
        return Regex.IsMatch(plain, "[dmy]", RegexOptions.IgnoreCase) && !Regex.IsMatch(plain, "^[#0.,% ]*$");
    }
}
