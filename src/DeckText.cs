using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using MegaCrit.Sts2.Core.Localization;

namespace DeckUtil;

internal static class DeckText
{
    private const string English = "eng";
    private static readonly Dictionary<string, Dictionary<string, string>> Catalogs = new();

    internal static string Get(string key) => Get(key, LocManager.Instance.Language);

    internal static string Get(string key, string language) =>
        Find(key, language) ?? throw new KeyNotFoundException($"Missing DeckUtil translation: {key}");

    internal static string? Find(string key, string language)
    {
        if (GetCatalog(language).TryGetValue(key, out string? text))
        {
            return text;
        }
        return GetCatalog(English).GetValueOrDefault(key);
    }

    internal static string Format(string key, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), arguments);

    internal static string GetKeywordPattern(string term, string language)
    {
        string escaped = Regex.Escape(term);
        return (language, term) switch
        {
            ("jpn", "毒") => "毒(?!素)",
            ("jpn" or "zhs" or "zht" or "tha", _) => escaped,
            ("kor", _) => $@"\b{escaped}(?:[은는이가을를와과의도만]|에게|에서|부터|까지)?\b",
            ("ara", _) => $@"\b(?:ال)?{escaped}\b",
            _ => $@"\b{escaped}\b",
        };
    }

    private static Dictionary<string, string> GetCatalog(string language)
    {
        if (!Catalogs.TryGetValue(language, out var catalog))
        {
            using var stream = typeof(DeckText).Assembly.GetManifestResourceStream(
                $"DeckUtil.Localization.{language}.json");
            catalog = stream is null ? new() : JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
            Catalogs.Add(language, catalog);
        }
        return catalog;
    }
}
