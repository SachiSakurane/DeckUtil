using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;

namespace DeckUtil;

[HarmonyPatch(typeof(NDeckViewScreen))]
internal static class DeckSort
{
    // The stock tab texture has six transparent rows below its 50 painted rows.
    private const float TabVisibleFraction = 50f / 56f;
    private const int HeaderHeightIncrease = 16;

    private static readonly (string Label, SortingOrders Ascending, SortingOrders Descending)[] SortItems =
    {
        ("SORT_OBTAINED", SortingOrders.Ascending, SortingOrders.Descending),
        ("SORT_TYPE", SortingOrders.TypeAscending, SortingOrders.TypeDescending),
        ("SORT_COST", SortingOrders.CostAscending, SortingOrders.CostDescending),
        ("SORT_ALPHABET", SortingOrders.AlphabetAscending, SortingOrders.AlphabetDescending),
    };

    private static readonly ConditionalWeakTable<NDeckViewScreen, SortControls> Controls = new();
    private sealed record SortControls(NCardViewSortButton Direction, Action Apply);

    internal static readonly Action<NDeckViewScreen> DisplayCards =
        AccessTools.Method(typeof(NDeckViewScreen), "DisplayCards").CreateDelegate<Action<NDeckViewScreen>>();

    [HarmonyPrefix, HarmonyPatch(nameof(NDeckViewScreen._Ready))]
    private static void PinHeader(NDeckViewScreen __instance, Player ____player, List<SortingOrders> ____sortingPriority)
    {
        DeckViewPersistence.Attach(__instance, ____player, ____sortingPriority);
        var background = __instance.GetNode<Control>("%SortingBg");
        var header = background.GetParent<Control>();
        var scrollContainer = header.GetParent<Control>();
        var grid = scrollContainer.GetParent<Control>();
        float left = scrollContainer.OffsetLeft + header.OffsetLeft;
        float right = scrollContainer.OffsetRight + header.OffsetRight;
        int scrollIndex = scrollContainer.GetIndex();

        // The grid can center or scroll its cards independently of the header.
        header.Reparent(grid, false);
        header.OffsetLeft = left;
        header.OffsetRight = right;
        header.OffsetBottom += HeaderHeightIncrease / TabVisibleFraction;
        header.MouseFilter = Control.MouseFilterEnum.Ignore;
        background.MouseFilter = Control.MouseFilterEnum.Ignore;
        float visibleBottom = Mathf.Lerp(header.OffsetTop, header.OffsetBottom, TabVisibleFraction);
        var row = header.GetNode<HBoxContainer>("HBoxContainer");
        float centerShift = (visibleBottom - header.OffsetBottom) * 0.5f;
        row.OffsetTop += centerShift;
        row.OffsetBottom += centerShift;
        ClipCardsBelowHeader(grid, scrollContainer, scrollIndex, visibleBottom);
        AddHeaderShadow(header, visibleBottom - header.OffsetTop);
    }

    private static void ClipCardsBelowHeader(Control grid, Control scrollContainer, int scrollIndex, float clipTop)
    {
        var clip = new Control
        {
            Name = "DeckUtilCardClip",
            ClipContents = true,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        grid.AddChild(clip);
        grid.MoveChild(clip, scrollIndex);
        clip.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        clip.OffsetTop = clipTop;

        // Keep the game's scroll coordinates and full-width anchors relative to the original grid origin.
        var content = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        clip.AddChild(content);
        content.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        content.OffsetTop = -clipTop;
        scrollContainer.Reparent(content, false);
    }

    private static void AddHeaderShadow(Control header, float top)
    {
        const float shadowHeight = 7;
        var texture = new GradientTexture2D
        {
            Gradient = new Gradient
            {
                Offsets = new[] { 0f, 0.5f, 1f },
                Colors = new[] { new Color(0, 0, 0, 0.16f), new Color(0, 0, 0, 0.04f), new Color(0, 0, 0, 0) },
            },
            FillTo = Vector2.Down,
            Width = 2,
            Height = 16,
        };
        var shadow = new TextureRect
        {
            Name = "DeckUtilHeaderShadow",
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        header.AddChild(shadow);
        header.MoveChild(shadow, 0);
        shadow.AnchorRight = 1;
        shadow.OffsetTop = top;
        shadow.OffsetBottom = top + shadowHeight;
    }

    [HarmonyPostfix, HarmonyPatch(nameof(NDeckViewScreen._Ready))]
    private static void AfterReady(NDeckViewScreen __instance, NCardViewSortButton ____obtainedSorter,
        NCardViewSortButton ____typeSorter, NCardViewSortButton ____costSorter,
        NCardViewSortButton ____alphabetSorter, List<SortingOrders> ____sortingPriority, Player ____player,
        List<CardModel> ____cards, CardPile ____pile, NCardGrid ____grid)
    {
        var direction = ____obtainedSorter;
        var label = direction.GetNode<Label>("%Label");
        var iconRow = direction.GetNode<HBoxContainer>("HBoxContainer");
        var row = direction.GetParent<HBoxContainer>();

        var selector = new OptionButton
        {
            Name = "DeckUtilSortItem",
            CustomMinimumSize = new Vector2(220, 42),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            FitToLongestItem = true,
        };
        var font = label.GetThemeFont("font");
        var fontSize = label.GetThemeFontSize("font_size");
        selector.AddThemeFontOverride("font", font);
        selector.AddThemeFontSizeOverride("font_size", fontSize);
        selector.AddThemeColorOverride("font_color", label.GetThemeColor("font_color"));
        selector.GetPopup().AddThemeFontOverride("font", font);
        selector.GetPopup().AddThemeFontSizeOverride("font_size", fontSize);
        foreach (var item in SortItems)
        {
            selector.AddItem(new LocString("gameplay_ui", item.Label).GetRawText());
        }

        var currentSort = ____sortingPriority[0];
        var selected = Array.FindIndex(SortItems, item => item.Ascending == currentSort || item.Descending == currentSort);
        selector.Select(Math.Max(0, selected));
        direction.IsDescending = SortItems[selector.Selected].Descending == currentSort;

        ____typeSorter.Hide();
        ____costSorter.Hide();
        ____alphabetSorter.Hide();
        label.Hide();
        iconRow.CustomMinimumSize = Vector2.Zero;
        iconRow.SetOffsetsPreset(Control.LayoutPreset.FullRect);
        iconRow.Alignment = BoxContainer.AlignmentMode.Center;
        direction.CustomMinimumSize = new Vector2(52, 42);
        direction.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        var buttonImage = direction.GetNode<Control>("%ButtonImage");
        buttonImage.PivotOffset = new Vector2(20, 21);
        float imageShift = direction.CustomMinimumSize.Y * (1 - TabVisibleFraction) * 0.5f;
        buttonImage.OffsetTop += imageShift;
        buttonImage.OffsetBottom += imageShift;

        const float headerPadding = 12;
        row.OffsetLeft = headerPadding;
        row.OffsetRight = -headerPadding;
        row.Alignment = BoxContainer.AlignmentMode.Begin;
        row.AddThemeConstantOverride("separation", 8);
        row.AddChild(selector);
        row.MoveChild(selector, direction.GetIndex() + 1);
        var (filters, search) = DeckSearch.Attach(__instance, row, font, fontSize, ____player,
            () => DisplayCards(__instance));
        search.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        var settings = DeckSettings.Attach(__instance, row.GetParent<Control>(), font, fontSize,
            () => DeckListView.Open(__instance, ____pile, ____grid, ____sortingPriority, font));
        const float settingsSize = 42;
        const float settingsGap = 8;
        settings.AnchorLeft = settings.AnchorRight = 1;
        settings.AnchorTop = settings.AnchorBottom = TabVisibleFraction * 0.5f;
        settings.OffsetLeft = settingsGap;
        settings.OffsetRight = settingsGap + settingsSize;
        settings.OffsetTop = -settingsSize * 0.5f;
        settings.OffsetBottom = settingsSize * 0.5f;
        search.FocusNeighborRight = settings.GetPath();
        settings.FocusNeighborLeft = search.GetPath();
        settings.FocusNeighborBottom = direction.FocusNeighborBottom;
        // The game's _Ready already drew the cards before the filter controls were attached.
        DeckSearch.InitializeCounts(__instance, ____cards, ____pile.Type, ____grid.IsShowingUpgrades);
        DeckListView.AttachScreen(__instance, ____pile, ____grid, ____sortingPriority, font);

        // The card grid already points to the original button for upward controller navigation.
        selector.FocusNeighborBottom = direction.FocusNeighborBottom;
        direction.FocusNeighborRight = selector.GetPath();
        selector.FocusNeighborLeft = direction.GetPath();
        foreach (var entry in filters)
        {
            entry.Button.FocusNeighborBottom = direction.FocusNeighborBottom;
            entry.Button.VisibilityChanged += LinkVisibleFilters;
        }
        LinkVisibleFilters();

        void ApplyCurrentSort() => ApplySort(__instance, ____sortingPriority, selector.Selected, direction.IsDescending);

        Controls.Add(__instance, new SortControls(direction, ApplyCurrentSort));
        selector.ItemSelected += _ => ApplyCurrentSort();

        void LinkVisibleFilters()
        {
            if (!row.IsVisibleInTree())
            {
                return;
            }

            Control previous = selector;
            foreach (var entry in filters)
            {
                var filter = entry.Button;
                if (!filter.Visible)
                {
                    continue;
                }
                previous.FocusNeighborRight = filter.GetPath();
                filter.FocusNeighborLeft = previous.GetPath();
                previous = filter;
            }
            previous.FocusNeighborRight = search.GetPath();
            search.FocusNeighborLeft = previous.GetPath();
        }
    }

    [HarmonyPatch(typeof(NCardGrid), nameof(NCardGrid.YOffset), MethodType.Setter)]
    private static class DeckGridTopInset
    {
        [HarmonyPrefix]
        private static void IncludeHeaderHeight(NCardGrid __instance, ref int __0)
        {
            if (__instance.GetParent() is NDeckViewScreen)
            {
                __0 += HeaderHeightIncrease;
            }
        }
    }

    [HarmonyPrefix, HarmonyPatch("OnObtainedSort")]
    private static bool OnDirectionChanged(NDeckViewScreen __instance)
    {
        if (!Controls.TryGetValue(__instance, out var controls))
        {
            return true;
        }

        controls.Apply();
        return false;
    }

    [HarmonyPatch(typeof(NGame), nameof(NGame._Input))]
    private static class MiddleClickSortShortcut
    {
        [HarmonyPrefix]
        private static bool HandleMiddleClick(NGame __instance, InputEvent __0)
        {
            if (__0 is not InputEventMouseButton { ButtonIndex: MouseButton.Middle } mouse ||
                __instance.Transition.InTransition || NDevConsole.IsConsoleVisible ||
                ActiveScreenContext.Instance.GetCurrentScreen() is not NDeckViewScreen screen ||
                !screen.IsVisibleInTree() || DeckSearch.IsCardKeywordMenuOpen(screen) ||
                !Controls.TryGetValue(screen, out var controls))
            {
                return true;
            }

            __instance.GetViewport().SetInputAsHandled();
            if (mouse.Pressed)
            {
                controls.Direction.IsDescending = !controls.Direction.IsDescending;
                controls.Apply();
            }
            return false;
        }
    }

    private static void ApplySort(NDeckViewScreen screen, List<SortingOrders> priority, int index, bool descending)
    {
        var item = SortItems[index];
        priority.Remove(item.Ascending);
        priority.Remove(item.Descending);
        priority.Insert(0, descending ? item.Descending : item.Ascending);
        DeckViewPersistence.SaveSort(screen, priority);
        DisplayCards(screen);
    }
}
