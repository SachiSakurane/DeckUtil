using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.TopBar;

namespace DeckUtil;

[HarmonyPatch(typeof(NTopBarDeckButton), "OnFocus")]
internal static class DeckCompositionTooltip
{
    internal const int TextOutlineSize = 2;
    internal static readonly Color TextOutlineColor = new("10141d");
    private const string BlockSkillColor = "328AC4";
    private const int BarHeight = 26;
    private const int TooltipFontIncrease = 6;
    private const int HeadingFontSize = 22;

    private static readonly FieldInfo? PileField = AccessTools.Field(typeof(NTopBarDeckButton), "_pile");

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> AddComposition(IEnumerable<CodeInstruction> instructions)
    {
        var createAndShow = AccessTools.Method(typeof(NHoverTipSet), nameof(NHoverTipSet.CreateAndShow),
            new[] { typeof(Control), typeof(IHoverTip), typeof(HoverTipAlignment) });
        var matcher = new CodeMatcher(instructions).MatchStartForward(new CodeMatch(OpCodes.Call, createAndShow));
        if (matcher.IsInvalid || PileField is null)
        {
            Log.Warn("[DeckUtil] Could not attach the deck composition tooltip.");
            return matcher.InstructionEnumeration();
        }

        // Decorate the game's tooltip before the deck icon positions it.
        matcher.SetAndAdvance(OpCodes.Ldarg_0, null)
            .Insert(new CodeInstruction(OpCodes.Ldfld, PileField),
                CodeInstruction.Call(typeof(DeckCompositionTooltip), nameof(ShowTooltip)));
        return matcher.InstructionEnumeration();
    }

    private static NHoverTipSet? ShowTooltip(Control owner, IHoverTip tip, HoverTipAlignment alignment, CardPile? pile)
    {
        if (DeckCompositionShortcut.IsShowingFor(owner))
        {
            return null;
        }

        var tooltip = NHoverTipSet.CreateAndShow(owner, tip, alignment);
        if (pile is not null && tooltip?.FindChild("Description", owned: false) is RichTextLabel description)
        {
            if (tooltip.FindChild("Title", owned: false) is Godot.Label title)
            {
                title.AddThemeFontSizeOverride("font_size", title.GetThemeFontSize("font_size") + TooltipFontIncrease);
                title.AddThemeColorOverride("font_outline_color", TextOutlineColor);
                title.AddThemeConstantOverride("outline_size", TextOutlineSize);
            }
            description.AddThemeFontSizeOverride("normal_font_size",
                description.GetThemeFontSize("normal_font_size") + TooltipFontIncrease);
            description.AddThemeColorOverride("font_outline_color", TextOutlineColor);
            description.AddThemeConstantOverride("outline_size", TextOutlineSize);
            SetComposition(description, pile.Cards);
        }

        return tooltip;
    }

    internal static NHoverTipSet? ShowForKeyboard(NTopBarDeckButton deck, Control anchor)
    {
        if (PileField?.GetValue(deck) is not CardPile pile)
        {
            return null;
        }

        var title = new LocString("static_hover_tips", "DECK.title");
        var hotkey = NInputManager.Instance?.GetCurrentHotkey(MegaInput.viewDeckAndTabLeft) ?? Key.None;
        title.Add("Hotkey", hotkey.ToString());
        var description = new LocString("static_hover_tips", "DECK.description");
        var tooltip = ShowTooltip(anchor, new HoverTip(title, description), HoverTipAlignment.None, pile);
        if (tooltip is not null)
        {
            tooltip.GlobalPosition = deck.GlobalPosition + new Vector2(deck.Size.X - tooltip.Size.X, deck.Size.Y + 20);
        }
        return tooltip;
    }

    private static void SetComposition(RichTextLabel description, IReadOnlyList<CardModel> cards)
    {
        string language = LocManager.Instance.Language;
        bool japanese = language == "jpn";
        var content = description.GetParent<VBoxContainer>();
        var font = description.GetThemeFont("normal_font");
        content.AddThemeConstantOverride("separation", 5);
        var costChart = CreateSection(japanese ? "コスト分布" : "Cost distribution", font);
        costChart.AddChild(DeckCostChart.Create(cards, font));
        content.AddChild(costChart);
        if (cards.Count == 0)
        {
            description.Text = japanese ? "デッキにカードがありません。" : "The deck is empty.";
            return;
        }

        var bar = new Panel
        {
            Name = "DeckUtilCompositionBar",
            CustomMinimumSize = new Vector2(0, BarHeight),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ClipChildren = CanvasItem.ClipChildrenMode.Only,
        };
        var mask = new StyleBoxFlat { BgColor = Colors.White };
        mask.SetCornerRadiusAll(BarHeight / 2);
        bar.AddThemeStyleboxOverride("panel", mask);
        var segments = new HBoxContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            LayoutDirection = Control.LayoutDirectionEnum.Ltr,
        };
        segments.AddThemeConstantOverride("separation", 0);
        bar.AddChild(segments);
        segments.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var counts = new List<(ColorRect First, ColorRect Last, string Text, Color Color)>();
        foreach (var group in cards.GroupBy(card => card.Type).OrderBy(group => group.Key))
        {
            int count = group.Count();
            string color = GetTypeColor(group.Key);
            int blockCount = group.Key == CardType.Skill
                ? group.Count(card => DeckSearch.HasDeckBlockEffect(card, language))
                : 0;
            var first = AddSegment(segments, blockCount > 0 ? BlockSkillColor : color,
                blockCount > 0 ? blockCount : count);
            var last = first;
            if (blockCount > 0)
            {
                if (blockCount < count)
                {
                    last = AddSegment(segments, color, count - blockCount);
                }
                AddBlockCount(bar, segments, first, font, blockCount.ToString(CultureInfo.InvariantCulture));
            }
            counts.Add((first, last, count.ToString(CultureInfo.InvariantCulture), Color.FromHtml(color)));
        }

        var chart = CreateSection(japanese ? "カードタイプ" : "Card types", font);
        chart.CustomMinimumSize = new Vector2(description.CustomMinimumSize.X, 0);
        chart.AddChild(CreateCountRow(font, segments, counts));
        chart.AddChild(bar);
        content.AddChild(chart);
        content.MoveChild(chart, description.GetIndex());
        description.Hide();
    }

    private static VBoxContainer CreateSection(string heading, Font font)
    {
        var section = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        section.AddThemeConstantOverride("separation", 2);
        var label = new Godot.Label { Text = heading, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontOverride("font", font);
        label.AddThemeFontSizeOverride("font_size", HeadingFontSize);
        label.AddThemeColorOverride("font_color", new Color("E8B763"));
        label.AddThemeColorOverride("font_outline_color", TextOutlineColor);
        label.AddThemeConstantOverride("outline_size", TextOutlineSize);
        section.AddChild(label);
        return section;
    }

    private static ColorRect AddSegment(HBoxContainer segments, string color, int count)
    {
        var segment = new ColorRect
        {
            Color = Color.FromHtml(color),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = count,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        segments.AddChild(segment);
        return segment;
    }

    private static void AddBlockCount(Panel bar, HBoxContainer segments, ColorRect segment, Font font, string text)
    {
        const int fontSize = 18;
        float width = font.GetStringSize(text, fontSize: fontSize).X;
        var overlay = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        bar.AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        overlay.Resized += overlay.QueueRedraw;
        segments.SortChildren += overlay.QueueRedraw;
        overlay.Draw += () =>
        {
            // Keep the text inside the rounded bar even when the block segment is very narrow.
            float centered = segment.Position.X + (segment.Size.X - width) * 0.5f;
            float x = Mathf.Clamp(centered, 4, Mathf.Max(4, overlay.Size.X - width - 4));
            float baseline = (overlay.Size.Y - font.GetHeight(fontSize)) * 0.5f + font.GetAscent(fontSize);
            var position = new Vector2(x, baseline);
            overlay.DrawStringOutline(font, position, text, fontSize: fontSize, size: TextOutlineSize,
                modulate: TextOutlineColor);
            overlay.DrawString(font, position, text, fontSize: fontSize, modulate: Colors.White);
        };
    }

    private static Control CreateCountRow(Font font, HBoxContainer segments,
        IReadOnlyList<(ColorRect First, ColorRect Last, string Text, Color Color)> counts)
    {
        const int fontSize = 22;
        const float gap = 4;
        var widths = counts.Select(item => Mathf.Ceil(font.GetStringSize(item.Text, fontSize: fontSize).X)).ToArray();
        float minimumWidth = widths.Sum() + gap * (counts.Count - 1);
        float baseline = font.GetAscent(fontSize);
        var row = new Control
        {
            Name = "DeckUtilCompositionCounts",
            CustomMinimumSize = new Vector2(minimumWidth, Mathf.Ceil(font.GetHeight(fontSize))),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        row.Resized += row.QueueRedraw;
        segments.SortChildren += row.QueueRedraw;
        row.Draw += () =>
        {
            float leftEdge = 0;
            float remainingWidth = minimumWidth;
            for (int index = 0; index < counts.Count; index++)
            {
                var (first, last, text, color) = counts[index];
                float width = widths[index];
                // Keep each count near its segment while reserving space for the counts to its right.
                float centered = (first.Position.X + last.Position.X + last.Size.X - width) * 0.5f;
                float x = Mathf.Clamp(centered, leftEdge, row.Size.X - remainingWidth);
                var position = new Vector2(x, baseline);
                row.DrawStringOutline(font, position, text, fontSize: fontSize, size: TextOutlineSize,
                    modulate: TextOutlineColor);
                row.DrawString(font, position, text, fontSize: fontSize, modulate: color);
                leftEdge = x + width + gap;
                remainingWidth -= width + gap;
            }
        };
        return row;
    }

    private static string GetTypeColor(CardType type) => type switch
    {
        CardType.Attack => "EA5F51",
        CardType.Skill => "3DA3E6",
        CardType.Power => "EDB53C",
        CardType.Status => "A1AEC9",
        CardType.Curse => "B86EE1",
        CardType.Quest => "A8A8A8",
        _ => "D8C79A",
    };
}
