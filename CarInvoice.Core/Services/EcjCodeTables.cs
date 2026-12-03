using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CarInvoice.Core.Services;

/// <summary>Deterministic JP→EN maps loaded from embedded ecj-code-tables.json.</summary>
public static class EcjCodeTables
{
    private static readonly Lazy<TablesDoc> Doc = new(Load);

    public static string DefaultNote => Doc.Value.DefaultNote;
    public static string DefaultAuthorityLine => Doc.Value.DefaultAuthorityLine;
    public static string DefaultTransportBranchDirector => Doc.Value.DefaultTransportBranchDirector;

    public static IReadOnlyList<(string Japanese, string English)> Terms => Doc.Value.TermPairs;
    public static IReadOnlyDictionary<string, string> Localities => Doc.Value.Localities;
    public static IReadOnlyDictionary<string, string> Places => Doc.Value.Places;
    public static IReadOnlyDictionary<string, string> MakersByCode => Doc.Value.MakersByCode;
    public static IReadOnlyDictionary<string, string> NoteBranchPrefixes => Doc.Value.NoteBranchPrefixes;
    public static IReadOnlyList<CompanySuffixRule> CompanySuffixRules => Doc.Value.CompanySuffixRules;

    /// <summary>Official number-plate offices (地名) → romanized name.</summary>
    public static IReadOnlyDictionary<string, string> PlateOffices => Doc.Value.PlateOffices;

    /// <summary>Known engine model codes used to snap OCR confusions (e.g. 37R → 3ZR).</summary>
    public static IReadOnlyList<string> EngineCodes => Doc.Value.EngineCodes;

    /// <summary>Company-name glossary tokens (brands, places, common words) for clean company romanization.</summary>
    public static IReadOnlyDictionary<string, string> CompanyTokens => Doc.Value.CompanyTokens;

    public sealed class CompanySuffixRule
    {
        public string Prefix { get; set; } = string.Empty;
        public string EnglishSuffix { get; set; } = string.Empty;
    }

    private sealed class TablesDoc
    {
        public string DefaultNote { get; set; } = string.Empty;
        public string DefaultAuthorityLine { get; set; } = string.Empty;
        public string DefaultTransportBranchDirector { get; set; } = string.Empty;
        public Dictionary<string, string> NoteBranchPrefixes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string[]> Terms { get; set; } = new();
        public Dictionary<string, string> MakersByCode { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Localities { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Places { get; set; } = new(StringComparer.Ordinal);
        public List<CompanySuffixRule> CompanySuffixRules { get; set; } = new();
        public Dictionary<string, string> PlateOffices { get; set; } = new(StringComparer.Ordinal);
        public List<string> EngineCodes { get; set; } = new();
        public Dictionary<string, string> CompanyTokens { get; set; } = new(StringComparer.Ordinal);

        [JsonIgnore]
        public List<(string Japanese, string English)> TermPairs { get; set; } = new();
    }

    private static TablesDoc Load()
    {
        var asm = typeof(EcjCodeTables).Assembly;
        var name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("ecj-code-tables.json", StringComparison.OrdinalIgnoreCase));
        if (name is null)
            return Fallback();

        using var stream = asm.GetManifestResourceStream(name)!;
        var doc = JsonSerializer.Deserialize<TablesDoc>(stream, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? Fallback();

        doc.TermPairs = doc.Terms
            .Where(a => a.Length >= 2)
            .Select(a => (a[0], a[1]))
            .OrderByDescending(t => t.Item1.Length)
            .ToList();

        // Ensure case-insensitive lookups
        doc.Localities = new Dictionary<string, string>(doc.Localities, StringComparer.Ordinal);
        doc.Places = new Dictionary<string, string>(doc.Places, StringComparer.Ordinal);
        doc.PlateOffices = new Dictionary<string, string>(doc.PlateOffices, StringComparer.Ordinal);
        doc.CompanyTokens = new Dictionary<string, string>(doc.CompanyTokens, StringComparer.Ordinal);
        doc.MakersByCode = new Dictionary<string, string>(doc.MakersByCode, StringComparer.OrdinalIgnoreCase);
        doc.NoteBranchPrefixes = new Dictionary<string, string>(doc.NoteBranchPrefixes, StringComparer.OrdinalIgnoreCase);
        return doc;
    }

    private static TablesDoc Fallback() => new()
    {
        DefaultNote = "[TOYAMA] Export-scheduled notification.",
        DefaultAuthorityLine = "Director-General of the District Transport Bureau, Ministry of Land, Infrastructure, Transport and Tourism, Japan",
        DefaultTransportBranchDirector = "Director-General of the Transport Branch of the District Transport Bureau, Ministry of Land, Infrastructure, Transport and Tourism, Japan",
        TermPairs = new List<(string, string)> { ("普通", "Regular"), ("小型", "Small"), ("ガソリン", "Petrol") }
    };

    /// <summary>Convert prefixed Japanese company forms to trailing English suffixes.</summary>
    public static string FormatCompanyName(string? japaneseOrMixed)
    {
        if (string.IsNullOrWhiteSpace(japaneseOrMixed))
            return string.Empty;

        var t = japaneseOrMixed.Trim();
        foreach (var rule in CompanySuffixRules.OrderByDescending(r => r.Prefix.Length))
        {
            if (t.StartsWith(rule.Prefix, StringComparison.Ordinal))
            {
                var body = t[rule.Prefix.Length..].Trim();
                return string.IsNullOrWhiteSpace(body) ? rule.EnglishSuffix : $"{body} {rule.EnglishSuffix}";
            }
            if (t.EndsWith(rule.Prefix, StringComparison.Ordinal))
            {
                var body = t[..^rule.Prefix.Length].Trim();
                return string.IsNullOrWhiteSpace(body) ? rule.EnglishSuffix : $"{body} {rule.EnglishSuffix}";
            }
        }

        return t;
    }

    public static string ResolveMakerByCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return string.Empty;
        return MakersByCode.TryGetValue(code.Trim(), out var m) ? m : string.Empty;
    }

    public static string BuildNoteForBranch(string? branchHint)
    {
        if (string.IsNullOrWhiteSpace(branchHint))
            return DefaultNote;

        foreach (var (key, prefix) in NoteBranchPrefixes.OrderByDescending(kv => kv.Key.Length))
        {
            if (branchHint.Contains(key, StringComparison.OrdinalIgnoreCase))
                return DefaultNote.Replace("[TOYAMA]", prefix, StringComparison.Ordinal);
        }

        return DefaultNote;
    }
}
