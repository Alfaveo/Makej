namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

public static class YamlIo
{
    public const int MaxBytes = 10 * 1024 * 1024;
    public const string SettingsKind = "makej-settings";
    public const string DataKind = "makej-data";

    public const int FormatVersion = 2;

    public static string Serialize<T>(T dto, IEnumerable<string> header)
    {
        var serializer = new SerializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
            .Build();
        var lines = (header ?? Enumerable.Empty<string>()).ToList();
        if (lines.Count > 0) lines.Add("");
        lines.Add($"`_formatVersion` is the format of this file ({FormatVersion}). The import converts a file of an older format, takes a");
        lines.Add("file without it as format 1 and refuses a file of a newer format (update Makej first).");
        var sb = new StringBuilder();
        foreach (var line in lines)
            sb.Append(line.Length == 0 ? "#" : "# " + line).Append('\n');
        sb.Append('\n');
        var body = serializer.Serialize(dto);
        var version = $"_formatVersion: {FormatVersion}\n";
        var kindLine = KindLine.Match(body);
        sb.Append(kindLine.Success ? body.Insert(kindLine.Index + kindLine.Length, version) : version + body);
        return sb.ToString();
    }

    static readonly Regex KindLine = new Regex("^_kind:[^\n]*\n", RegexOptions.Multiline);
    static readonly Regex VersionLine = new Regex("^_formatVersion:[ \t]*['\"]?([^'\"\\s#]*)", RegexOptions.Multiline);

    public static int? FormatVersionOf(string yaml, out string error)
    {
        error = null;
        var m = VersionLine.Match(Clean(yaml));
        if (!m.Success) return 1;
        if (!int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version < 1)
        {
            error =
                    $"Invalid file format version '_formatVersion: {m.Groups[1].Value}' (a whole number from 1)";
            return null;
        }
        if (version > FormatVersion)
        {
            error =
                    $"The file is from a newer Makej version (format {version}); this version reads at most {FormatVersion}. Update the application";
            return null;
        }
        return version;
    }

    public static YamlMappingNode Upgrade(string kind, int version, YamlMappingNode root)
    {
        switch (version)
        {
            case 1:

                break;
        }
        return root;
    }

    static bool Rewrites(string kind, int version) => false;

    static string UpgradeYaml(string kind, int version, string yaml)
    {
        if (version >= FormatVersion || !Rewrites(kind, version)) return yaml;
        var stream = new YamlStream();
        using (var reader = new System.IO.StringReader(Clean(yaml))) stream.Load(reader);
        if (stream.Documents.Count == 0 || !(stream.Documents[0].RootNode is YamlMappingNode root)) return yaml;
        for (var v = version; v < FormatVersion; v++) root = Upgrade(kind, v, root);
        root.Children[new YamlScalarNode("_formatVersion")] = new YamlScalarNode(FormatVersion.ToString(CultureInfo.InvariantCulture));
        using var writer = new System.IO.StringWriter();
        new YamlStream(new YamlDocument(root)).Save(writer, false);
        return writer.ToString();
    }

    public static T Deserialize<T>(string yaml) where T : class =>
        new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build()
            .Deserialize<T>(Clean(yaml));

    public static T Parse<T>(string yaml, string expectedKind, string otherKindHint, out string error, int maxBytes = MaxBytes) where T : class
    {
        error = null;
        if (string.IsNullOrWhiteSpace(yaml)) { error = "The file is empty."; return null; }
        if (Encoding.UTF8.GetByteCount(yaml) > maxBytes) { error = $"The file is larger than {maxBytes / 1024 / 1024} MB."; return null; }
        var kind = KindOf(yaml);
        if (kind != null && kind != expectedKind)
        {
            error = $"This is a '{kind}' file, not '{expectedKind}'. {otherKindHint}";
            return null;
        }
        var version = FormatVersionOf(yaml, out error);
        if (version == null) return null;
        try
        {
            var data = Deserialize<T>(UpgradeYaml(expectedKind, version.Value, yaml));
            if (data == null) error = "The file is empty.";
            return data;
        }
        catch (Exception ex)
        {
            error = "The file is not valid YAML: " + (ex.InnerException?.Message ?? ex.Message);
            return null;
        }
    }

    public static string KindOf(string yaml)
    {
        var m = Regex.Match(Clean(yaml), "^_kind:[ \\t]*['\"]?([A-Za-z0-9_-]+)", RegexOptions.Multiline);
        return m.Success ? m.Groups[1].Value : null;
    }

    public static string Clean(string text) => (text ?? "").Replace("\r", "").TrimStart('\uFEFF');

    public static string Text(string text) => text == null ? null : text.Replace("\r", "");

    public static string ReadUpload(IDocument document, out string fileName, int maxBytes = MaxBytes)
    {
        fileName = "";
        if (document == null || !document.HasAnyRevision()) throw new BusinessException("Choose a YAML file.");
        var revision = document.GetLatestRevision();
        fileName = revision.FileName ?? "";
        if (revision.Content == null || revision.Content.Length == 0) throw new BusinessException("The file is empty.");
        if (revision.Content.Length > maxBytes) throw new BusinessException($"The file is larger than {maxBytes / 1024 / 1024} MB.");
        return Encoding.UTF8.GetString(revision.Content);
    }

    public static string FileName(string prefix, DateTime now) =>
        prefix + "-" + now.ToString("yyyy.MM.dd-HH.mm", CultureInfo.InvariantCulture) + ".yaml";

    public static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text ?? "");

    public static List<string> Codes<T>() where T : class, ICodebookEntry<T> =>
        T.AllEntries.ToList().Select(e => e.Code)
            .Where(c => c != null && !c.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)).ToList();

    public static T Code<T>(string code) where T : class, ICodebookEntry<T>
    {
        var c = (code ?? "").Trim();
        if (c == "" || c.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)) return null;
        return T.AllEntries.ToList().FirstOrDefault(e => string.Equals(e.Code, c, StringComparison.OrdinalIgnoreCase));
    }

    public static bool Same(string a, string b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

    public static bool Has(string s) => !string.IsNullOrWhiteSpace(s);

    public static bool HasSecret(string s) => Has(s) && !(s.Trim().StartsWith("<") && s.Trim().EndsWith(">"));
}

public sealed class ImportReport
{
    public sealed class Section
    {
        public string Name = "";
        public int InFile;
        public int Created;
        public int Updated;
        public int Failed;
    }

    public bool DryRun;
    public bool Refused;
    public string FileName = "";
    public readonly List<string> Errors = new List<string>();
    public readonly List<string> Warnings = new List<string>();
    public readonly List<string> Notes = new List<string>();
    public readonly List<Section> Sections = new List<Section>();

    public bool Ok => !Refused && Errors.Count == 0 && Sections.All(s => s.Failed == 0);
    public int Created => Sections.Sum(s => s.Created);
    public int Updated => Sections.Sum(s => s.Updated);

    public Section Of(string name)
    {
        var s = Sections.FirstOrDefault(x => x.Name == name);
        if (s == null) { s = new Section { Name = name }; Sections.Add(s); }
        return s;
    }

    public void Count(string section, bool created)
    {
        var s = Of(section);
        if (created) s.Created++; else s.Updated++;
    }

    public string Message(string what, string tenantLabel)
    {
        var sb = new StringBuilder();
        if (Refused || Errors.Count > 0)
        {
            sb.Append($"{what} not imported - nothing was written. {Errors.Count} error(s): ");
            sb.Append(string.Join("; ", Errors.Take(30)));
            if (Errors.Count > 30) sb.Append($"; ... {Errors.Count - 30} more");
            sb.Append('.');
            return sb.ToString();
        }
        sb.Append(DryRun ? $"Dry run - nothing was written. {what} would be imported for {tenantLabel}: {Created} to create, {Updated} to update"
                         : $"{what} imported for {tenantLabel}: {Created} created, {Updated} updated");
        var parts = Sections.Where(s => s.InFile > 0 || s.Created + s.Updated > 0)
            .Select(s => $"{s.Name} {s.Created + s.Updated}/{s.InFile}" + (s.Failed > 0 ? $" ({s.Failed} failed)" : "")).ToList();
        if (parts.Count > 0) sb.Append("; ").Append(string.Join(", ", parts));
        sb.Append('.');
        foreach (var note in Notes) sb.Append(' ').Append(note);
        if (Warnings.Count > 0)
            sb.Append($" {Warnings.Count} warning(s): ").Append(string.Join("; ", Warnings.Take(20))).Append(Warnings.Count > 20 ? "; ..." : "").Append('.');
        return sb.ToString();
    }
}
