using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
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
