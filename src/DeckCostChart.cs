using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace DeckUtil;

internal static class DeckCostChart
{
    private const int LabelSize = 20;
    private const float BarHeight = 72;
    private static readonly Color TextColor = new("FFF6E2");
    private static readonly Color AccentColor = new("E8B763");
    private static readonly Color AxisColor = new("647682");

    internal static Control Create(IReadOnlyList<CardModel> cards, Font font)
    {
        var buckets = GroupCosts(cards.Select(card => card.Keywords.Contains(CardKeyword.Unplayable)
            ? DeckSortGroups.UnplayableCostKey
            : DeckSortGroups.GetCostKey(card)));
        var columns = new HBoxContainer
        {
            Name = "DeckUtilCostChart",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            LayoutDirection = Control.LayoutDirectionEnum.Ltr,
        };
        columns.AddThemeConstantOverride("separation", 4);

        float countHeight = Mathf.Ceil(font.GetHeight(LabelSize));
        float baseline = BarHeight + countHeight + 3;
        columns.Draw += () => columns.DrawLine(new Vector2(0, baseline), new Vector2(columns.Size.X, baseline), AxisColor);
        columns.Resized += columns.QueueRedraw;

        var barStyle = new StyleBoxFlat
        {
            BgColor = AccentColor,
            CornerRadiusTopLeft = 3,
            CornerRadiusTopRight = 3,
        };
        int maxCount = buckets.Max(bucket => bucket.Count);
        foreach (var (cost, count) in buckets)
        {
            string name = cost switch
            {
                DeckSortGroups.XCostKey => "X",
                DeckSortGroups.UnplayableCostKey => "—",
                _ => cost.ToString(CultureInfo.InvariantCulture),
            };
            string countText = count.ToString(CultureInfo.InvariantCulture);
            float countWidth = font.GetStringSize(countText, fontSize: LabelSize).X;
            float labelWidth = font.GetStringSize(name, fontSize: LabelSize).X;
            var column = new VBoxContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            column.AddThemeConstantOverride("separation", 3);
            columns.AddChild(column);
            var plot = new Control
            {
                CustomMinimumSize = new Vector2(Mathf.Ceil(countWidth) + 4, baseline),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            column.AddChild(plot);
            var costLabel = new Label
            {
                Text = name,
                HorizontalAlignment = HorizontalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                CustomMinimumSize = new Vector2(
                    Mathf.Min(110, Mathf.Ceil(labelWidth) + 4), 0),
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            };
            costLabel.AddThemeFontOverride("font", font);
            costLabel.AddThemeFontSizeOverride("font_size", LabelSize);
            costLabel.AddThemeColorOverride("font_color", TextColor);
            costLabel.AddThemeColorOverride("font_outline_color", DeckCompositionTooltip.TextOutlineColor);
            costLabel.AddThemeConstantOverride("outline_size", DeckCompositionTooltip.TextOutlineSize);
            column.AddChild(costLabel);

            float height = maxCount == 0 ? 0 : BarHeight * count / maxCount;
            float ascent = font.GetAscent(LabelSize);
            plot.Resized += plot.QueueRedraw;
            plot.Draw += () =>
            {
                float width = Mathf.Min(26, plot.Size.X * 0.68f);
                float top = baseline - height;
                if (count > 0)
                {
                    plot.DrawStyleBox(barStyle, new Rect2((plot.Size.X - width) * 0.5f, top, width, height));
                }
                var position = new Vector2((plot.Size.X - countWidth) * 0.5f, top - countHeight - 3 + ascent);
                plot.DrawStringOutline(font, position, countText, fontSize: LabelSize,
                    size: DeckCompositionTooltip.TextOutlineSize, modulate: DeckCompositionTooltip.TextOutlineColor);
                plot.DrawString(font, position, countText, fontSize: LabelSize, modulate: TextColor);
            };
        }
        return columns;
    }

    internal static (int Cost, int Count)[] GroupCosts(IEnumerable<int> costs)
    {
        var counts = Enumerable.Range(0, 4).ToDictionary(cost => cost, _ => 0);
        foreach (int cost in costs)
        {
            counts[cost] = counts.GetValueOrDefault(cost) + 1;
        }
        return counts.OrderBy(pair => pair.Key == DeckSortGroups.XCostKey).ThenBy(pair => pair.Key)
            .Select(pair => (pair.Key, pair.Value)).ToArray();
    }
}
