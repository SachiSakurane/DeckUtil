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
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;

namespace DeckUtil;

[HarmonyPatch(typeof(NCardGrid))]
internal static class DeckSortGroups
{
    internal const int XCostKey = -2;
    internal const int UnplayableCostKey = -1;
    internal const string ClearFiltersButtonName = "DeckUtilClearFilters";
    private const int UnknownAcquisition = int.MinValue;
    private const int StarterGroup = 0;
    private const float GridTopPadding = 80;

    private static readonly Color HeadingColor = new(0.95f, 0.85f, 0.65f);
    private static readonly Color RuleColor = new(0.9f, 0.78f, 0.53f, 0.65f);
    private static readonly ConditionalWeakTable<NCardGrid, GroupView> Views = new();

    private static readonly Func<NCardGrid, int> GetColumns =
        AccessTools.PropertyGetter(typeof(NCardGrid), "Columns").CreateDelegate<Func<NCardGrid, int>>();
    private static readonly Func<NCardGrid, float> GetCardPadding =
        AccessTools.PropertyGetter(typeof(NCardGrid), "CardPadding").CreateDelegate<Func<NCardGrid, float>>();
    private static readonly Func<NCardGrid, float> GetScrollLimitTop =
        AccessTools.PropertyGetter(typeof(NCardGrid), "ScrollLimitTop").CreateDelegate<Func<NCardGrid, float>>();
    private static readonly Func<NCardGrid, float> GetScrollLimitBottom =
        AccessTools.PropertyGetter(typeof(NCardGrid), "ScrollLimitBottom").CreateDelegate<Func<NCardGrid, float>>();
    internal static readonly Func<NCardGrid, Dictionary<SortingOrders, Func<CardModel, CardModel, int>>> GetComparers =
        AccessTools.PropertyGetter(typeof(NCardGrid), "SortingAlgorithms")
            .CreateDelegate<Func<NCardGrid, Dictionary<SortingOrders, Func<CardModel, CardModel, int>>>>();
    private static readonly Action<NCardGrid, List<NGridCardHolder>, int> AssignCardsToRow =
        AccessTools.Method(typeof(NCardGrid), "AssignCardsToRow")
            .CreateDelegate<Action<NCardGrid, List<NGridCardHolder>, int>>();

    [HarmonyPrefix, HarmonyPatch(nameof(NCardGrid.SetCards))]
    private static void BeforeSetCards(NCardGrid __instance, ref IReadOnlyList<CardModel> __0, List<SortingOrders> __2,
        Control ____scrollContainer, out Action? __state)
    {
        __state = null;
        if (__instance.GetParent() is not NDeckViewScreen screen)
        {
            return;
        }
        DeckListView.RefreshScreen(screen);
        if (__0.Count == 0)
        {
            if (Views.TryGetValue(__instance, out var previousView))
            {
                previousView.Begin(GroupKind.None, DeckSearch.SearchHeading.Empty, [], []);
            }
            return;
        }

        var order = __2[0];
        var kind = order switch
        {
            SortingOrders.Ascending or SortingOrders.Descending => GroupKind.Act,
            SortingOrders.TypeAscending or SortingOrders.TypeDescending => GroupKind.Type,
            SortingOrders.CostAscending or SortingOrders.CostDescending => GroupKind.Cost,
            _ => GroupKind.None,
        };
        if (kind == GroupKind.Act)
        {
            // Transformations can move cards to a later Act. The grid reverses this order for descending sort.
            __0 = __0.OrderBy(GetAcquisitionFloor).ToArray();
        }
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

        var resultsHeading = DeckSearch.GetAppliedHeading(screen);
        if (resultsHeading.Text.Length != 0 || !DeckSettings.ShowSortSeparators)
        {
            if (resultsHeading.Text.Length == 0 && kind == GroupKind.Act)
            {
                __0 = OrderAcquisitionCards(__0, GetAcquisitionActs(__0));
            }
            kind = GroupKind.None;
        }
        if (kind == GroupKind.None && resultsHeading.Text.Length == 0 && !Views.TryGetValue(__instance, out _))
        {
            return;
        }

        var view = Views.GetValue(__instance, _ => new GroupView(screen, __instance, ____scrollContainer));
        var acts = kind == GroupKind.Act ? __0.FirstOrDefault()?.RunState?.Acts ?? [] : [];
        var groups = kind == GroupKind.None ? [] : PrepareGroups(__instance, view, kind, order, ref __0);
        view.Begin(kind, resultsHeading, groups, acts);
    }

    private static DeckGroupLayout.Group[] PrepareGroups(NCardGrid grid, GroupView view, GroupKind kind,
        SortingOrders order, ref IReadOnlyList<CardModel> cards)
    {
        var keys = kind switch
        {
            GroupKind.Act => GetAcquisitionActs(cards),
            GroupKind.Type => cards.Select(card => (int)card.Type).ToArray(),
            _ => cards.Select(GetCostKey).ToArray(),
        };
        var groups = cards.Select((card, index) => (Card: card, Key: keys[index])).GroupBy(item => item.Key);
        var ordered = kind == GroupKind.Act
            ? order == SortingOrders.Descending ? groups.OrderByDescending(group => group.Key) : groups.OrderBy(group => group.Key)
            : groups.OrderBy(group => group.First().Card, Comparer<CardModel>.Create(
                GetComparers(grid)[order].Invoke));
        var sections = ordered.Select(group => new DeckGroupLayout.Group(group.Key, group.Count(),
            view.IsCollapsed(kind, group.Key))).ToArray();
        if (kind == GroupKind.Act)
        {
            // Keep cards with missing history in the same section, even when their raw floors differ.
            cards = OrderAcquisitionCards(cards, keys, view);
        }
        else if (sections.Any(section => section.Collapsed))
        {
            cards = cards.Where((_, index) => !view.IsCollapsed(kind, keys[index])).ToArray();
        }
        return sections;
    }

    private static CardModel[] OrderAcquisitionCards(IReadOnlyList<CardModel> cards, int[] keys, GroupView? view = null) =>
        cards.Select((card, index) => (Card: card, Key: keys[index]))
            .Where(item => view is null || !view.IsCollapsed(GroupKind.Act, item.Key))
            .OrderBy(item => item.Key).Select(item => item.Card).ToArray();

    internal static IReadOnlyList<CardModel> SortList(IReadOnlyList<CardModel> cards, IReadOnlyList<SortingOrders> priority,
        IReadOnlyDictionary<SortingOrders, Func<CardModel, CardModel, int>> comparers)
    {
        var order = priority[0];
        if (order is SortingOrders.Ascending or SortingOrders.Descending)
        {
            var byFloor = cards.OrderBy(GetAcquisitionFloor).ToArray();
            var byAct = OrderAcquisitionCards(byFloor, GetAcquisitionActs(byFloor));
            if (order == SortingOrders.Descending)
            {
                Array.Reverse(byAct);
            }
            return byAct;
        }

        var positions = new Dictionary<CardModel, int>(ReferenceEqualityComparer.Instance);
        for (int index = 0; index < cards.Count; index++)
        {
            positions.TryAdd(cards[index], index);
        }
        return cards.OrderBy(card => card, Comparer<CardModel>.Create((first, second) =>
        {
            foreach (var item in priority)
            {
                int result = item switch
                {
                    SortingOrders.Ascending => positions[first].CompareTo(positions[second]),
                    SortingOrders.Descending => positions[second].CompareTo(positions[first]),
                    SortingOrders.CostAscending when order == item => CompareCosts(first, second),
                    SortingOrders.CostDescending when order == item => CompareCosts(second, first),
                    _ => comparers[item](first, second),
                };
                if (result != 0)
                {
                    return result;
                }
            }
            return first.Id.CompareTo(second.Id);
        })).ToArray();
    }

    [HarmonyFinalizer, HarmonyPatch(nameof(NCardGrid.SetCards))]
    private static void RestoreCostComparers(Action? __state) => __state?.Invoke();

    [HarmonyPostfix, HarmonyPatch("GetContainedCardsSize")]
    private static void WithGroupHeight(NCardGrid __instance, Vector2 ____cardSize, ref Vector2 __result)
    {
        if (!Views.TryGetValue(__instance, out var view) || !view.NeedsLayout)
        {
            return;
        }

        var cards = __instance.SortedCards;
        int columns = GetColumns(__instance);
        if (columns < 1)
        {
            view.ClearLayout();
            return;
        }

        float padding = GetCardPadding(__instance);
        var layout = view.Layout;
        if (layout is null || layout.Columns != columns || layout.CardSize != ____cardSize ||
            layout.Padding != padding || layout.CardCount != cards.Count)
        {
            layout = new DeckGroupLayout(cards.Count, columns, ____cardSize, padding, view.ResultsHeading.Text.Length != 0,
                view.Groups);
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
    private static void PositionGroupCards(NCardGrid __instance, int __state, List<List<NGridCardHolder>> ____cardRows,
        Control ____scrollContainer)
    {
        if (!Views.TryGetValue(__instance, out var view) || view.Layout is not { } layout)
        {
            return;
        }

        if (____cardRows.Count == 0)
        {
            // With no card holders, align the heading to the space a full row would occupy.
            view.Origin = new Vector2((____scrollContainer.Size.X - layout.Width) * 0.5f,
                __instance.YOffset + GridTopPadding);
            view.ShowHeadings(layout);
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
        if (!Views.TryGetValue(__instance, out var view) || !view.NeedsLayout)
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

    internal static int GetCostKey(CardModel card)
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

    private static int GetAcquisitionFloor(CardModel card) => card.FloorAddedToDeck ?? UnknownAcquisition;

    private static int[] GetAcquisitionActs(IReadOnlyList<CardModel> cards)
    {
        if (cards.Count == 0)
        {
            return Array.Empty<int>();
        }

        // The game's total floor is the sum of map visits, stored in one list per Act.
        var history = cards[0].RunState?.MapPointHistory ?? [];
        var actEndFloors = new int[history.Count];
        int floor = 0;
        for (int index = 0; index < history.Count; index++)
        {
            floor += history[index].Count;
            actEndFloors[index] = floor;
        }

        var owner = cards[0].Owner;
        var starters = owner?.Character.StartingDeck.GroupBy(card => card.Id)
            .ToDictionary(group => group.Key, group => group.Count()) ?? [];
        var openingCurse = cards.FirstOrDefault(card => card is AscendersBane && card.FloorAddedToDeck is 0 or 1);
        if (openingCurse is not null)
        {
            starters.TryAdd(openingCurse.Id, 1);
        }

        // Starter copies and Neow rewards can both have floor 1. Account for starters removed or transformed there.
        var openingHistory = history.FirstOrDefault()?.FirstOrDefault()?.PlayerStats
            .FirstOrDefault(player => player.PlayerId == owner?.NetId);
        if (openingHistory is not null)
        {
            foreach (var removed in openingHistory.CardsRemoved.Concat(
                openingHistory.CardsTransformed.Select(change => change.OriginalCard)))
            {
                if (removed.FloorAddedToDeck is 0 or 1 && removed.Id is { } id && starters.TryGetValue(id, out int copies))
                {
                    starters[id] = Math.Max(0, copies - 1);
                }
            }
        }

        return cards.Select(card => GetAcquisitionGroup(card.Id, card.FloorAddedToDeck, starters, actEndFloors)).ToArray();
    }

    private static int GetAcquisitionGroup(ModelId id, int? floor, Dictionary<ModelId, int> starters,
        IReadOnlyList<int> actEndFloors)
    {
        if (floor is 0 or 1 && starters.TryGetValue(id, out int copies) && copies > 0)
        {
            starters[id] = copies - 1;
            return StarterGroup;
        }
        return GetAcquisitionAct(floor, actEndFloors);
    }

    private static int GetAcquisitionAct(int? floor, IReadOnlyList<int> actEndFloors)
    {
        if (floor is null or < 0)
        {
            return UnknownAcquisition;
        }
        if (floor <= 1)
        {
            return 1;
        }
        for (int index = 0; index < actEndFloors.Count; index++)
        {
            if (floor <= actEndFloors[index])
            {
                return index + 1;
            }
        }
        return UnknownAcquisition;
    }

    internal enum GroupKind { None = 0, Act = 1, Type = 2, Cost = 3 }

    private sealed class GroupView
    {
        private const float ToggleWidth = 40;
        private const float HeadingTextHeight = 36;
        private const float HeadingRuleHeight = 2;
        private readonly Node2D _headings = new() { Name = "DeckUtilGroupHeadings", Visible = false };
        private readonly HashSet<DeckViewPersistence.ClosedSection> _collapsed;
        private readonly NCardGrid _grid;
        private readonly Control _scrollContainer;
        private IReadOnlyList<ActModel> _acts = [];
        private DeckGroupLayout? _shownLayout;
        private float? _scrollAfterToggle;
        private int? _focusAfterToggle;

        public GroupView(NDeckViewScreen screen, NCardGrid grid, Control scrollContainer)
        {
            Screen = screen;
            _grid = grid;
            _scrollContainer = scrollContainer;
            _collapsed = DeckViewPersistence.ForScreen(screen).ClosedSections;
            scrollContainer.AddChild(_headings);
            scrollContainer.MoveChild(_headings, 0);
        }

        public NDeckViewScreen Screen { get; }
        public GroupKind Kind { get; private set; }
        public DeckSearch.SearchHeading ResultsHeading { get; private set; } = DeckSearch.SearchHeading.Empty;
        public IReadOnlyList<DeckGroupLayout.Group> Groups { get; private set; } = [];
        public bool NeedsLayout => Groups.Count != 0 || ResultsHeading.Text.Length != 0;
        public DeckGroupLayout? Layout { get; set; }
        public Vector2 Origin { get; set; }
        public bool Positioned { get; set; }

        public bool IsCollapsed(GroupKind kind, int key) => _collapsed.Contains(new DeckViewPersistence.ClosedSection(kind, key));

        public void Begin(GroupKind kind, DeckSearch.SearchHeading resultsHeading, IReadOnlyList<DeckGroupLayout.Group> groups,
            IReadOnlyList<ActModel> acts)
        {
            if (Kind != kind)
            {
                _scrollAfterToggle = null;
                _focusAfterToggle = null;
            }
            Kind = kind;
            ResultsHeading = resultsHeading;
            Groups = groups;
            _acts = acts;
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
                bool japanese = LocManager.Instance.Language == "jpn";
                if (ResultsHeading.Text.Length != 0)
                {
                    float top = DeckGroupLayout.SpaceAboveHeader;
                    bool canClear = DeckSearch.HasActiveFilters(Screen);
                    AddHeading(ResultsHeading.Text, layout.CardCount, top, layout.Width, font,
                        canClear ? ToggleWidth + 8 : 0, ResultsHeading.Exclusions);
                    if (canClear)
                    {
                        string clearLabel = japanese ? "フィルター解除" : "Clear filters";
                        var clear = AddHeadingButton(ClearFiltersButtonName, "×", clearLabel, top, layout.Width, font);
                        clear.TooltipText = $"{clearLabel} (Esc)";
                        clear.Pressed += () => DeckSearch.ClearFilters(Screen);
                    }
                }
                foreach (var section in layout.Sections)
                {
                    var group = section.Group;
                    string number = group.Key.ToString(CultureInfo.CurrentCulture);
                    string name = Kind switch
                    {
                        GroupKind.Act when group.Key == UnknownAcquisition => japanese ? "取得Act不明" : "Unknown Act",
                        GroupKind.Act when group.Key == StarterGroup => japanese ? "スターター" : "Starter deck",
                        GroupKind.Act when group.Key <= _acts.Count => _acts[group.Key - 1].Title.GetRawText(),
                        GroupKind.Act => $"Act {number}",
                        GroupKind.Type => ((CardType)group.Key).ToLocString().GetFormattedText(),
                        _ => group.Key switch
                        {
                            XCostKey => $"{cost} X",
                            UnplayableCostKey => new LocString("card_keywords", "UNPLAYABLE.title").GetRawText(),
                            _ => $"{cost} {number}",
                        },
                    };
                    AddHeading(name, group.Count, section.Top, layout.Width, font, ToggleWidth + 8);
                    AddToggle(group, name, section.Top, layout.Width, font, japanese);
                }
            }
            _headings.Show();
            if (_scrollAfterToggle is { } offset)
            {
                _scrollAfterToggle = null;
                Callable.From(() =>
                {
                    if (GodotObject.IsInstanceValid(_grid) && _grid.IsInsideTree())
                    {
                        float top = GetScrollLimitTop(_grid);
                        float bottom = Mathf.Min(top, GetScrollLimitBottom(_grid));
                        _grid.SetScrollPosition(Mathf.Clamp(offset, bottom, top));
                    }
                }).CallDeferred();
            }
        }

        private void AddToggle(DeckGroupLayout.Group group, string name, float top, float width, Font font, bool japanese)
        {
            string label = japanese
                ? $"{name}を{(group.Collapsed ? "開く" : "閉じる")}" : $"{(group.Collapsed ? "Expand" : "Collapse")} {name}";
            var toggle = AddHeadingButton($"DeckUtilSectionToggle{group.Key}", group.Collapsed ? "+" : "−", label,
                top, width, font);
            toggle.Pressed += () =>
            {
                var key = new DeckViewPersistence.ClosedSection(Kind, group.Key);
                if (!_collapsed.Add(key))
                {
                    _collapsed.Remove(key);
                }
                DeckViewPersistence.Save(Screen);
                _scrollAfterToggle = _scrollContainer.Position.Y;
                _focusAfterToggle = toggle.HasFocus() ? group.Key : null;
                DeckSort.DisplayCards(Screen);
            };
            if (_focusAfterToggle == group.Key)
            {
                _focusAfterToggle = null;
                Callable.From(() =>
                {
                    if (GodotObject.IsInstanceValid(toggle) && toggle.IsVisibleInTree())
                    {
                        toggle.GrabFocus();
                    }
                }).CallDeferred();
            }
        }

        private Button AddHeadingButton(string name, string text, string label, float top, float width, Font font)
        {
            const int fontSize = 24;
            var button = new Button
            {
                Name = name,
                Text = text,
                AccessibilityName = label,
                Position = new Vector2(0, top),
                Size = new Vector2(width, HeadingTextHeight + HeadingRuleHeight),
                Alignment = HorizontalAlignment.Right,
                LayoutDirection = Control.LayoutDirectionEnum.Ltr,
            };
            button.AddThemeFontOverride("font", font);
            button.AddThemeFontSizeOverride("font_size", fontSize);
            button.AddThemeColorOverride("font_focus_color", button.GetThemeColor("font_color"));
            var transparent = new StyleBoxEmpty
            {
                ContentMarginRight = Mathf.Max(0, (ToggleWidth - font.GetStringSize(text, fontSize: fontSize).X) / 2),
            };
            foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" })
            {
                button.AddThemeStyleboxOverride(state, transparent);
            }
            _headings.AddChild(button);
            return button;
        }

        private void AddHeading(string name, int count, float top, float width, Font font, float buttonSpace = 0,
            IReadOnlyList<SearchHighlightRange>? exclusions = null)
        {
            const int fontSize = 26;
            string suffix = $"({count})";
            string text = name + suffix;
            float textWidth = Mathf.Max(0, width - buttonSpace);
            if (font.GetStringSize(text, fontSize: fontSize).X <= textWidth)
            {
                AddLabel(text, 0, textWidth, exclusions);
            }
            else
            {
                // Keep the count readable even when the search terms fill the row.
                float suffixWidth = Mathf.Ceil(font.GetStringSize(suffix, fontSize: fontSize).X);
                float titleWidth = Mathf.Max(0, textWidth - suffixWidth);
                AddLabel(name, 0, titleWidth, exclusions);
                AddLabel(suffix, titleWidth, suffixWidth, null);
            }
            _headings.AddChild(new ColorRect
            {
                Color = RuleColor,
                Position = new Vector2(0, top + HeadingTextHeight),
                Size = new Vector2(width, HeadingRuleHeight),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            });

            void AddLabel(string text, float x, float labelWidth, IReadOnlyList<SearchHighlightRange>? strikes)
            {
                var label = new Label
                {
                    Text = text,
                    Position = new Vector2(x, top),
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                    ClipContents = true,
                };
                label.AddThemeFontOverride("font", font);
                label.AddThemeFontSizeOverride("font_size", fontSize);
                label.AddThemeColorOverride("font_color", HeadingColor);
                label.Size = new Vector2(labelWidth, HeadingTextHeight);
                _headings.AddChild(label);
                if (strikes is { Count: > 0 })
                {
                    // Character bounds include glyphs replaced by the ellipsis.
                    using var shaped = new TextLine
                    {
                        Width = labelWidth,
                        TextOverrunBehavior = label.TextOverrunBehavior,
                    };
                    shaped.AddString(text, font, fontSize);
                    _ = shaped.GetSize();
                    int trim = (int)TextServerManager.GetPrimaryInterface().ShapedTextGetTrimPos(shaped.GetRid());
                    var lines = new Node2D();
                    label.AddChild(lines);
                    lines.Draw += () => DeckSearchHighlights.DrawTextRanges(label, strikes, bounds =>
                    {
                        float y = bounds.GetCenter().Y;
                        lines.DrawLine(new Vector2(bounds.Position.X, y), new Vector2(bounds.End.X, y), HeadingColor, 2, true);
                    }, trim < 0 ? int.MaxValue : trim);
                }
            }
        }
    }
}
