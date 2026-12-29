using System.Text.Json;

namespace Intranet.Data;

// The same catalog is available during first run, before the database exists.
public static class UiLabels
{
    private static readonly Dictionary<string, Dictionary<string, string>> Catalog = Load();

    private static Dictionary<string, Dictionary<string, string>> Load()
    {
        using var input = typeof(UiLabels).Assembly.GetManifestResourceStream("Intranet.UiLabels.json")
            ?? throw new InvalidOperationException("Missing interface label catalog.");
        var labels = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(input)!;
        return new(labels, StringComparer.OrdinalIgnoreCase);
    }

    public static string Language(string locale) => locale.Split('-', 2)[0].ToLowerInvariant();

    public static Dictionary<string, string> For(string locale)
    {
        var language = Language(locale);
        return Catalog.ToDictionary(pair => pair.Key,
            pair => pair.Value.GetValueOrDefault(language, pair.Key), StringComparer.OrdinalIgnoreCase);
    }

    public static bool Supports(string locale) => Language(locale) is "en" or "ar" or "fr" or "es";
}
