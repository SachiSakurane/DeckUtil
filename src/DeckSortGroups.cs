using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;

namespace DeckUtil;

[HarmonyPatch(typeof(NCardGrid))]
internal static class DeckSortGroups
{
    private const int XCostKey = -2;
    private const int UnplayableCostKey = -1;

    private static readonly Color HeadingColor = new(0.95f, 0.85f, 0.65f);
    private static readonly Color RuleColor = new(0.9f, 0.78f, 0.53f, 0.65f);
    private static readonly ConditionalWeakTable<NCardGrid, GroupView> Views = new();

    private static readonly Func<NCardGrid, int> GetColumns =
        AccessTools.PropertyGetter(typeof(NCardGrid), "Columns").CreateDelegate<Func<NCardGrid, int>>();
    private static readonly Func<NCardGrid, float> GetCardPadding =
        AccessTools.PropertyGetter(typeof(NCardGrid), "CardPadding").CreateDelegate<Func<NCardGrid, float>>();
    private static readonly Func<NCardGrid, Dictionary<SortingOrders, Func<CardModel, CardModel, int>>> GetComparers =
        AccessTools.PropertyGetter(typeof(NCardGrid), "SortingAlgorithms")
            .CreateDelegate<Func<NCardGrid, Dictionary<SortingOrders, Func<CardModel, CardModel, int>>>>();
    private static readonly Action<NCardGrid, List<NGridCardHolder>, int> AssignCardsToRow =
        AccessTools.Method(typeof(NCardGrid), "AssignCardsToRow")
            .CreateDelegate<Action<NCardGrid, List<NGridCardHolder>, int>>();

    [HarmonyPrefix, HarmonyPatch(nameof(NCardGrid.SetCards))]
    private static void BeforeSetCards(NCardGrid __instance, List<SortingOrders> __2, Control ____scrollContainer,
        out Action? __state)
    {
        __state = null;
        if (__instance.GetParent() is not NDeckViewScreen screen)
        {
            return;
        }

        var order = __2[0];
        var kind = order switch
        {
            SortingOrders.TypeAscending or SortingOrders.TypeDescending => GroupKind.Type,
            SortingOrders.CostAscending or SortingOrders.CostDescending => GroupKind.Cost,
            _ => GroupKind.None,
        };
        if (kind == GroupKind.Cost)
        {
            // Use the same key for ordering and grouping so X-cost cards form their own section.
            var comparers = GetComparers(__instance);
            var ascending = comparers[SortingOrders.CostAscending];
            var descending = comparers[SortingOrders.CostDescending];
            __state = () =>
            {
                comparers[SortingOrders.CostAscending] = ascending;
                comparers[SortingOrders.CostDescending] = descending;
            };
            comparers[SortingOrders.CostAscending] = CompareCosts;
            comparers[SortingOrders.CostDescending] = (a, b) => CompareCosts(b, a);
        }

        if (kind == GroupKind.None && !Views.TryGetValue(__instance, out _))
        {
            return;
        }

        var view = Views.GetValue(__instance, _ => new GroupView(screen, ____scrollContainer));
        view.Begin(kind);
    }

    [HarmonyFinalizer, HarmonyPatch(nameof(NCardGrid.SetCards))]
    private static void RestoreCostComparers(Action? __state) => __state?.Invoke();

    [HarmonyPostfix, HarmonyPatch("GetContainedCardsSize")]
    private static void WithGroupHeight(NCardGrid __instance, Vector2 ____cardSize, ref Vector2 __result)
    {
        if (!Views.TryGetValue(__instance, out var view) || view.Kind == GroupKind.None)
        {
            return;
        }

        var cards = __instance.SortedCards;
        int columns = GetColumns(__instance);
        if (columns < 1 || cards.Count == 0)
        {
            view.ClearLayout();
            return;
        }

        float padding = GetCardPadding(__instance);
        var layout = view.Layout;
        if (layout is null || layout.Columns != columns || layout.CardSize != ____cardSize ||
            layout.Padding != padding || layout.CardCount != cards.Count)
        {
            var keys = cards.Select(card => view.Kind == GroupKind.Type ? (int)card.Type : GetCostKey(card)).ToArray();
            layout = new DeckGroupLayout(keys, columns, ____cardSize, padding);
            view.Layout = layout;
        }
        __result.Y = layout.Height;
    }

    [HarmonyPrefix, HarmonyPatch("UpdateGridPositions")]
    private static void CapturePositionStart(int __0, out int __state)
    {
        // The base method advances its argument for each holder, so the postfix needs the entry value.
        __state = __0;
    }

    [HarmonyPostfix, HarmonyPatch("UpdateGridPositions")]
    private static void PositionGroupCards(NCardGrid __instance, int __state, List<List<NGridCardHolder>> ____cardRows)
    {
        if (!Views.TryGetValue(__instance, out var view) || view.Layout is not { } layout || ____cardRows.Count == 0)
        {
            return;
        }

        // The base grid just positioned its first holder in the regular layout. Derive the origin from it.
        var step = layout.CardSize + new Vector2(layout.Padding, layout.Padding);
        var baseCell = new Vector2(__state % layout.Columns * step.X, __state / layout.Columns * step.Y);
        view.Origin = ____cardRows[0][0].Position - layout.CardSize * 0.5f - baseCell;
        view.Positioned = true;
        PlaceCards(view, layout, ____cardRows, __state);
        view.ShowHeadings(layout);
    }

    [HarmonyPrefix, HarmonyPatch("AllocateCardHolders")]
    private static bool AllocateGroupedCards(NCardGrid __instance, Control ____scrollContainer,
        List<List<NGridCardHolder>> ____cardRows, ref int ____slidingWindowCardIndex)
    {
        if (!Views.TryGetValue(__instance, out var view) || view.Kind == GroupKind.None)
        {
            return true;
        }
        if (!view.Positioned || view.Layout is not { } layout || ____cardRows.Count == 0)
        {
            return false;
        }

        // Keep the game's holder pool, but locate its window using the expanded visual rows.
        int columns = layout.Columns;
        float top = -____scrollContainer.Position.Y - view.Origin.Y;
        int newStart = layout.WindowStart(top, ____cardRows.Count);
        int shift = (newStart - ____slidingWindowCardIndex) / columns;
        if (shift == 0)
        {
            return false;
        }

        int begin = 0;
        int end = ____cardRows.Count;
        if (Math.Abs(shift) < end)
        {
            // Rebind only the rows entering the window so visible holders keep their focus and state.
            if (shift > 0)
            {
                var moved = ____cardRows.GetRange(0, shift);
                ____cardRows.RemoveRange(0, shift);
                ____cardRows.AddRange(moved);
                begin = end - shift;
            }
            else
            {
                var moved = ____cardRows.GetRange(end + shift, -shift);
                ____cardRows.RemoveRange(end + shift, -shift);
                ____cardRows.InsertRange(0, moved);
                end = -shift;
            }
        }

        ____slidingWindowCardIndex = newStart;
        for (int row = begin; row < end; row++)
        {
            AssignCardsToRow(__instance, ____cardRows[row], newStart + row * columns);
        }
        PlaceCards(view, layout, ____cardRows, newStart);
        LinkCardNavigation(view, layout, ____cardRows, newStart);
        return false;
    }

    [HarmonyPostfix, HarmonyPatch("UpdateGridNavigation")]
    private static void UpdateGroupNavigation(NCardGrid __instance, List<List<NGridCardHolder>> ____cardRows,
        int ____slidingWindowCardIndex)
    {
        if (Views.TryGetValue(__instance, out var view) && view.Positioned && view.Layout is { } layout)
        {
            LinkCardNavigation(view, layout, ____cardRows, ____slidingWindowCardIndex);
        }
    }

    [HarmonyPostfix, HarmonyPatch(nameof(NCardGrid.GetTopRowOfCardNodes))]
    private static void GetTopGroupRow(NCardGrid __instance, int ____slidingWindowCardIndex,
        ref IEnumerable<NGridCardHolder>? __result)
    {
        if (__result is not null && Views.TryGetValue(__instance, out var view) && view.Positioned &&
            view.Layout is { } layout && ____slidingWindowCardIndex < layout.CardCount)
        {
            var row = layout.Rows[layout.RowIndexOf(____slidingWindowCardIndex)];
            __result = __result.Take(row.FirstCard + row.Count - ____slidingWindowCardIndex);
        }
    }

    private static void PlaceCards(GroupView view, DeckGroupLayout layout, List<List<NGridCardHolder>> holders, int first)
    {
        for (int row = 0; row < holders.Count; row++)
        {
            for (int column = 0; column < holders[row].Count; column++)
            {
                int index = first + row * layout.Columns + column;
                if (index < layout.CardCount)
                {
                    holders[row][column].Position = view.Origin + layout.CardCenter(index);
                }
            }
        }
    }

    private static void LinkCardNavigation(GroupView view, DeckGroupLayout layout,
        List<List<NGridCardHolder>> holders, int first)
    {
        var sortButton = view.Screen.GetNode<Control>("%ObtainedSorter").GetPath();
        NodePath Link(int index, NodePath fallback)
        {
            int slot = index - first;
            if (slot < 0 || index >= layout.CardCount)
            {
                return fallback;
            }

            int row = slot / layout.Columns;
            int column = slot % layout.Columns;
            return row < holders.Count && column < holders[row].Count ? holders[row][column].GetPath() : fallback;
        }

        for (int row = 0; row < holders.Count; row++)
        {
            for (int column = 0; column < holders[row].Count; column++)
            {
                int index = first + row * layout.Columns + column;
                if (index >= layout.CardCount)
                {
                    return;
                }
                var holder = holders[row][column];
                var self = holder.GetPath();
                int visualRowIndex = layout.RowIndexOf(index);
                var visualRow = layout.Rows[visualRowIndex];
                int visualColumn = index - visualRow.FirstCard;
                holder.FocusNeighborLeft = visualColumn == 0 ? self : Link(index - 1, self);
                holder.FocusNeighborRight = visualColumn + 1 == visualRow.Count ? self : Link(index + 1, self);
                holder.FocusNeighborTop = visualRowIndex == 0 ? sortButton : LinkInRow(visualRowIndex - 1);
                holder.FocusNeighborBottom = visualRowIndex + 1 == layout.Rows.Count ? self : LinkInRow(visualRowIndex + 1);

                NodePath LinkInRow(int target)
                {
                    var other = layout.Rows[target];
                    return Link(other.FirstCard + Math.Min(visualColumn, other.Count - 1), self);
                }
            }
        }
    }

    private static int GetCostKey(CardModel card)
    {
        var energy = card.EnergyCost;
        if (energy.CostsX)
        {
            return XCostKey;
        }

        var cost = energy.GetWithModifiers(CostModifiers.All);
        return cost == UnplayableCostKey ? UnplayableCostKey : Math.Max(0, cost);
    }
    private static int CompareCosts(CardModel first, CardModel second)
    {
        int firstKey = GetCostKey(first);
        int secondKey = GetCostKey(second);
        int compareXCost = (firstKey == XCostKey).CompareTo(secondKey == XCostKey);
        return compareXCost != 0 ? compareXCost : firstKey.CompareTo(secondKey);
    }

    private enum GroupKind { None, Type, Cost }

    private sealed class GroupView
    {
        private readonly Node2D _headings = new() { Name = "DeckUtilGroupHeadings", Visible = false };
        private DeckGroupLayout? _shownLayout;

        public GroupView(NDeckViewScreen screen, Control scrollContainer)
        {
            Screen = screen;
            scrollContainer.AddChild(_headings);
            scrollContainer.MoveChild(_headings, 0);
        }

        public NDeckViewScreen Screen { get; }
        public GroupKind Kind { get; private set; }
        public DeckGroupLayout? Layout { get; set; }
        public Vector2 Origin { get; set; }
        public bool Positioned { get; set; }

        public void Begin(GroupKind kind)
        {
            Kind = kind;
            ClearLayout();
        }

        public void ClearLayout()
        {
            Layout = null;
            Positioned = false;
            _headings.Hide();
        }

        public void ShowHeadings(DeckGroupLayout layout)
        {
            _headings.Position = Origin;
            if (_shownLayout != layout)
            {
                _shownLayout = layout;
                foreach (var child in _headings.GetChildren())
                {
                    _headings.RemoveChild(child);
                    child.QueueFree();
                }

                var font = Screen.GetNode<Control>("%ObtainedSorter").GetNode<Label>("%Label").GetThemeFont("font");
                string cost = Kind == GroupKind.Cost ? new LocString("gameplay_ui", "SORT_COST").GetRawText() : "";
                float width = layout.Columns * layout.CardSize.X + (layout.Columns - 1) * layout.Padding;
                foreach (var section in layout.Sections)
                {
                    string name = Kind == GroupKind.Type
                        ? ((CardType)section.Key).ToLocString().GetFormattedText()
                        : section.Key switch
                        {
                            XCostKey => $"{cost} X",
                            UnplayableCostKey => new LocString("card_keywords", "UNPLAYABLE.title").GetRawText(),
                            _ => $"{cost} {section.Key.ToString(CultureInfo.CurrentCulture)}",
                        };
                    var label = new Label
                    {
                        Text = $"{name}({section.Count})",
                        Position = new Vector2(0, section.Top),
                        MouseFilter = Control.MouseFilterEnum.Ignore,
                    };
                    label.AddThemeFontOverride("font", font);
                    label.AddThemeFontSizeOverride("font_size", 26);
                    label.AddThemeColorOverride("font_color", HeadingColor);
                    _headings.AddChild(label);
                    _headings.AddChild(new ColorRect
                    {
                        Color = RuleColor,
                        Position = new Vector2(0, section.Top + 36),
                        Size = new Vector2(width, 2),
                        MouseFilter = Control.MouseFilterEnum.Ignore,
                    });
                }
            }
            _headings.Show();
        }
    }
}
