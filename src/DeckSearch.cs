using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens;

namespace DeckUtil;

[HarmonyPatch(typeof(NCardGrid), nameof(NCardGrid.SetCards))]
internal static class DeckSearch
{
    private static readonly ConditionalWeakTable<NDeckViewScreen, SearchSession> Sessions = new();
    private static readonly Lazy<Dictionary<string, string>> JapaneseReadings = new(() =>
    {
        using var stream = typeof(DeckSearch).Assembly.GetManifestResourceStream("DeckUtil.JapaneseCardReadings.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    });

    public static LineEdit Attach(NDeckViewScreen screen, HBoxContainer row, Font font, int fontSize, Action refreshCards)
    {
        var search = new NMegaLineEdit
        {
            Name = "DeckUtilSearch",
            PlaceholderText = new LocString("card_library", "SEARCH_PLACEHOLDER").GetRawText(),
            ClearButtonEnabled = true,
            CustomMinimumSize = new Vector2(260, 42),
        };
        search.AddThemeFontOverride("font", font);
        search.AddThemeFontSizeOverride("font_size", fontSize);
        row.AddChild(search);

        var noResults = new Label
        {
            Name = "DeckUtilNoMatchingCards",
            Text = new LocString("card_library", "NO_RESULTS").GetRawText(),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        noResults.AddThemeFontOverride("font", font);
        noResults.AddThemeFontSizeOverride("font_size", fontSize);
        screen.AddChild(noResults);
        noResults.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var delay = new Timer { OneShot = true, WaitTime = 0.15 };
        search.AddChild(delay);
        delay.Timeout += refreshCards;
        var session = new SearchSession(delay, noResults);
        Sessions.Add(screen, session);
        search.TextChanged += text =>
        {
            string query = Normalize(text);
            if (query != session.Query)
            {
                session.Query = query;
                delay.Start();
            }
        };
        search.TextSubmitted += _ =>
        {
            if (!delay.IsStopped())
            {
                refreshCards();
            }
        };
        return search;
    }

    [HarmonyPrefix]
    private static void FilterBeforeDisplay(NCardGrid __instance, ref IReadOnlyList<CardModel> __0)
    {
        if (__instance.GetParent() is not NDeckViewScreen screen || !Sessions.TryGetValue(screen, out var session))
        {
            return;
        }

        session.Delay.Stop();
        string query = session.Query;
        if (query.Length == 0)
        {
            session.NoResults.Hide();
            return;
        }

        bool japanese = LocManager.Instance.Language == "jpn";
        __0 = __0.Where(card => MatchesName(card.Title, card.Id.Entry, query, japanese)).ToArray();
        session.NoResults.Visible = __0.Count == 0;
    }

    private static bool MatchesName(string title, string cardId, string query, bool japanese)
    {
        return Normalize(title).Contains(query, StringComparison.OrdinalIgnoreCase) ||
            (japanese && JapaneseReadings.Value.TryGetValue(cardId, out string? reading) &&
                reading.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private static string Normalize(string text)
    {
        var kana = text.Normalize(NormalizationForm.FormKC).Trim().ToCharArray();
        for (int index = 0; index < kana.Length; index++)
        {
            if (kana[index] is (>= 'ァ' and <= 'ヶ') or 'ヽ' or 'ヾ')
            {
                kana[index] = (char)(kana[index] - 0x60);
            }
        }
        return new string(kana);
    }

    private sealed record SearchSession(Timer Delay, Label NoResults)
    {
        public string Query { get; set; } = "";
    }
}
