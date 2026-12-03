using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Screens;

namespace DeckUtil;

[HarmonyPatch]
internal static class DeckSearchHighlights
{
    private static readonly Color HighlightColor = new("9764e8a6");
    private static readonly ConditionalWeakTable<Label, TitleHighlight> Titles = new();
    private static readonly ConditionalWeakTable<MegaRichTextLabel, DescriptionHighlight> Descriptions = new();
    private static readonly AccessTools.FieldRef<NCard, MegaLabel> GetTitleLabel =
        AccessTools.FieldRefAccess<NCard, MegaLabel>("_titleLabel");
    private static readonly AccessTools.FieldRef<NCard, MegaRichTextLabel> GetDescriptionLabel =
        AccessTools.FieldRefAccess<NCard, MegaRichTextLabel>("_descriptionLabel");
    private static readonly AccessTools.FieldRef<NGridCardHolder, CardModel?> GetBaseCard =
        AccessTools.FieldRefAccess<NGridCardHolder, CardModel?>("_baseCard");

    [HarmonyPostfix, HarmonyPatch(typeof(NCardGrid), "InitGrid", new Type[] { })]
    private static void HighlightGrid(NCardGrid __instance, List<List<NGridCardHolder>> ____cardRows)
    {
        if (__instance.GetParent() is not NDeckViewScreen)
        {
            return;
        }

        // The grid can refresh cards before their holders have finished entering the scene tree.
        Callable.From(() =>
        {
            if (!GodotObject.IsInstanceValid(__instance) || !__instance.IsInsideTree())
            {
                return;
            }
            foreach (var row in ____cardRows)
            {
                foreach (var holder in row)
                {
                    if (holder.CardNode is { } card && card.IsNodeReady())
                    {
                        HighlightCard(card, GetTitleLabel(card), GetDescriptionLabel(card));
                    }
                }
            }
        }).CallDeferred();
    }

    [HarmonyPostfix, HarmonyPatch(typeof(NCard), nameof(NCard.UpdateVisuals))]
    private static void HighlightCard(NCard __instance, MegaLabel ____titleLabel, MegaRichTextLabel ____descriptionLabel)
    {
        if (!__instance.IsNodeReady() || __instance.Visibility != ModelVisibility.Visible ||
            __instance.Model is not { } model || __instance.GetParent() is not NGridCardHolder holder ||
            GetDeckScreen(holder) is not { } deck)
        {
            if (____titleLabel is not null && Titles.TryGetValue(____titleLabel, out var existing))
            {
                existing.Clear();
            }
            if (____descriptionLabel is not null && Descriptions.TryGetValue(____descriptionLabel, out var previous))
            {
                if (____descriptionLabel.Text == previous.Highlighted)
                {
                    ____descriptionLabel.SetTextAutoSize(previous.Original);
                }
                Descriptions.Remove(____descriptionLabel);
            }
            return;
        }

        var (query, filters, keywords) = DeckSearch.GetAppliedHighlights(deck, model, GetBaseCard(holder));
        string language = LocManager.Instance.Language;
        bool japanese = language == "jpn";
        var name = ____titleLabel.Text;
        string? reading = japanese && (query.Length != 0 || keywords.Count != 0) ? DeckSearch.GetNameReading(model.Id.Entry) : null;
        var titleRanges = query.Length == 0 ? [] : SearchHighlightRanges.ForTitle(name, query, reading);
        var currentDescription = ____descriptionLabel.Text;
        var description = Descriptions.TryGetValue(____descriptionLabel, out var prior) && currentDescription == prior.Highlighted
            ? prior.Original : currentDescription;
        var bodyRanges = SearchHighlightRanges.ForDescription(description, query, japanese);
        foreach (string keyword in keywords)
        {
            titleRanges.AddRange(SearchHighlightRanges.ForTitle(name, keyword, reading));
            bodyRanges.AddRange(SearchHighlightRanges.ForDescription(description, keyword, japanese));
        }
        foreach (var filter in filters)
        {
            if (filter.Kind == DeckQuickFilters.Id.Upgraded)
            {
                titleRanges.Add(SearchHighlightRanges.ForUpgradeSuffix(name));
                continue;
            }
            if (filter.Kind == DeckQuickFilters.Id.Strike)
            {
                var strike = SearchHighlightRanges.ForTitle(name, DeckSearch.NormalizeKana(filter.Title), null);
                if (strike.Count != 0)
                {
                    titleRanges.AddRange(strike);
                    continue;
                }
            }
            if (language is "jpn" or "eng" && filter.Pattern is { } pattern)
            {
                var effects = SearchHighlightRanges.ForEffects(description, pattern);
                if (effects.Count != 0)
                {
                    bodyRanges.AddRange(effects);
                    continue;
                }
            }
            // Some matches come from card properties, tags, or an English fallback.
            titleRanges.Add(new SearchHighlightRange(0, name.Length));
        }
        if (titleRanges.Count != 0)
        {
            Titles.GetValue(____titleLabel, label => new TitleHighlight(label))
                .Show(name, SearchHighlightRanges.Merge(titleRanges));
        }
        else if (Titles.TryGetValue(____titleLabel, out var existing))
        {
            existing.Clear();
        }

        string highlighted = bodyRanges.Count == 0 ? description : ApplyBackgroundTags(description, SearchHighlightRanges.Merge(bodyRanges));
        if (highlighted != currentDescription)
        {
            ____descriptionLabel.SetTextAutoSize(highlighted);
        }
        if (bodyRanges.Count == 0)
        {
            Descriptions.Remove(____descriptionLabel);
        }
        else
        {
            Descriptions.AddOrUpdate(____descriptionLabel, new DescriptionHighlight(description, highlighted));
        }
    }

    private static NDeckViewScreen? GetDeckScreen(NGridCardHolder holder)
    {
        for (var parent = holder.GetParent(); parent is not null; parent = parent.GetParent())
        {
            if (parent is NCardGrid grid)
            {
                return grid.GetParent() as NDeckViewScreen;
            }
        }
        return null;
    }

    private static string ApplyBackgroundTags(string text, IReadOnlyList<SearchHighlightRange> ranges)
    {
        var result = new StringBuilder(text.Length);
        string open = $"[bgcolor=#{HighlightColor.ToHtml()}]";
        int offset = 0;
        foreach (var range in ranges)
        {
            result.Append(text, offset, range.Start - offset);
            result.Append(open);
            result.Append(text, range.Start, range.End - range.Start);
            result.Append("[/bgcolor]");
            offset = range.End;
        }
        result.Append(text, offset, text.Length - offset);
        return result.ToString();
    }

    private sealed record DescriptionHighlight(string Original, string Highlighted);

    private sealed class TitleHighlight
    {
        private readonly Label _label;
        private readonly Node2D _backdrop = new() { ShowBehindParent = true, Visible = false };
        private string _text = "";
        private IReadOnlyList<SearchHighlightRange> _ranges = Array.Empty<SearchHighlightRange>();

        public TitleHighlight(Label label)
        {
            _label = label;
            label.Resized += _backdrop.QueueRedraw;
            _backdrop.Draw += Draw;
        }

        public void Show(string text, IReadOnlyList<SearchHighlightRange> ranges)
        {
            if (_backdrop.GetParent() is null)
            {
                _label.AddChild(_backdrop);
            }
            _text = text;
            _ranges = ranges;
            _backdrop.Show();
            _backdrop.QueueRedraw();
        }

        public void Clear() => _backdrop.Hide();

        private void Draw()
        {
            if (_label.Text != _text)
            {
                return;
            }

            DrawTextRanges(_label, _ranges, bounds => _backdrop.DrawRect(bounds.Grow(1), HighlightColor));
        }
    }

    internal static void DrawTextRanges(Label label, IReadOnlyList<SearchHighlightRange> ranges, Action<Rect2> draw,
        int visibleCharacters = int.MaxValue)
    {
        // Godot indexes Unicode code points. The search ranges use .NET UTF-16 offsets.
        int offset = 0;
        int codePoint = 0;
        int match = 0;
        Rect2 run = default;
        foreach (var rune in label.Text.EnumerateRunes())
        {
            while (match < ranges.Count && offset >= ranges[match].End)
            {
                Flush();
                match++;
            }
            if (match >= ranges.Count || codePoint >= visibleCharacters)
            {
                break;
            }
            if (offset >= ranges[match].Start)
            {
                var bounds = label.GetCharacterBounds(codePoint);
                if (bounds.HasArea())
                {
                    if (run.HasArea() && (!Mathf.IsEqualApprox(run.Position.Y, bounds.Position.Y) ||
                        bounds.Position.X > run.End.X + 2 || run.Position.X > bounds.End.X + 2))
                    {
                        Flush();
                    }
                    run = run.HasArea() ? run.Merge(bounds) : bounds;
                }
            }
            offset += rune.Utf16SequenceLength;
            codePoint++;
        }
        Flush();

        void Flush()
        {
            if (run.HasArea())
            {
                draw(run);
                run = default;
            }
        }
    }
}
