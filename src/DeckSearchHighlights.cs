using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Screens;

namespace DeckUtil;

[HarmonyPatch(typeof(NCard), nameof(NCard.UpdateVisuals))]
internal static class DeckSearchHighlights
{
    private static readonly Color HighlightColor = new("ffbf5a59");
    private static readonly ConditionalWeakTable<Label, TitleHighlight> Titles = new();

    [HarmonyPostfix]
    private static void HighlightCard(NCard __instance, MegaLabel ____titleLabel, MegaRichTextLabel ____descriptionLabel)
    {
        if (__instance.Visibility != ModelVisibility.Visible || __instance.Model is not { } model ||
            GetDeckScreen(__instance) is not { } deck ||
            DeckSearch.GetAppliedQuery(deck) is not { Length: > 0 } query)
        {
            if (Titles.TryGetValue(____titleLabel, out var existing))
            {
                existing.Clear();
            }
            return;
        }

        bool japanese = LocManager.Instance.Language == "jpn";
        var name = ____titleLabel.Text;
        string? reading = japanese ? DeckSearch.GetNameReading(model.Id.Entry) : null;
        var titleRanges = SearchHighlightRanges.ForTitle(name, query, reading);
        if (titleRanges.Count != 0)
        {
            Titles.GetValue(____titleLabel, label => new TitleHighlight(label)).Show(name, titleRanges);
        }
        else if (Titles.TryGetValue(____titleLabel, out var existing))
        {
            existing.Clear();
        }

        var description = ____descriptionLabel.Text;
        var bodyRanges = SearchHighlightRanges.ForDescription(description, query, japanese);
        if (bodyRanges.Count != 0)
        {
            ____descriptionLabel.SetTextAutoSize(ApplyBackgroundTags(description, bodyRanges));
        }
    }

    private static NDeckViewScreen? GetDeckScreen(NCard card)
    {
        if (card.GetParent() is not NGridCardHolder holder)
        {
            return null;
        }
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

    private sealed class TitleHighlight
    {
        private readonly Label _label;
        private readonly Node2D _backdrop = new() { ShowBehindParent = true, Visible = false };
        private string _text = "";
        private IReadOnlyList<SearchHighlightRange> _ranges = Array.Empty<SearchHighlightRange>();

        public TitleHighlight(Label label)
        {
            _label = label;
            label.AddChild(_backdrop);
            label.Resized += _backdrop.QueueRedraw;
            _backdrop.Draw += Draw;
        }

        public void Show(string text, IReadOnlyList<SearchHighlightRange> ranges)
        {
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

            // Godot indexes Unicode code points. The search ranges use .NET UTF-16 offsets.
            int offset = 0;
            int codePoint = 0;
            int match = 0;
            Rect2 run = default;
            foreach (var rune in _text.EnumerateRunes())
            {
                if (match < _ranges.Count && offset >= _ranges[match].End)
                {
                    Flush();
                    match++;
                }
                if (match >= _ranges.Count)
                {
                    break;
                }
                if (offset >= _ranges[match].Start)
                {
                    var bounds = _label.GetCharacterBounds(codePoint);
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
                    _backdrop.DrawRect(run.Grow(1), HighlightColor);
                    run = default;
                }
            }
        }
    }
}
