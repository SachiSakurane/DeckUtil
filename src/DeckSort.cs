using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;

namespace DeckUtil;

[HarmonyPatch(typeof(NDeckViewScreen))]
internal static class DeckSort
{
    private static readonly (string Label, SortingOrders Ascending, SortingOrders Descending)[] SortItems =
    {
        ("SORT_OBTAINED", SortingOrders.Ascending, SortingOrders.Descending),
        ("SORT_TYPE", SortingOrders.TypeAscending, SortingOrders.TypeDescending),
        ("SORT_COST", SortingOrders.CostAscending, SortingOrders.CostDescending),
        ("SORT_ALPHABET", SortingOrders.AlphabetAscending, SortingOrders.AlphabetDescending),
    };

    private static readonly ConditionalWeakTable<NDeckViewScreen, OptionButton> Selectors = new();

    private static readonly Action<NDeckViewScreen> DisplayCards =
        AccessTools.Method(typeof(NDeckViewScreen), "DisplayCards").CreateDelegate<Action<NDeckViewScreen>>();

    [HarmonyPrefix, HarmonyPatch(nameof(NDeckViewScreen._Ready))]
    private static void PinHeader(NDeckViewScreen __instance)
    {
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
        header.MouseFilter = Control.MouseFilterEnum.Ignore;
        background.MouseFilter = Control.MouseFilterEnum.Ignore;
        // The stock tab texture has six transparent rows below its 50 painted rows.
        float visibleBottom = Mathf.Lerp(header.OffsetTop, header.OffsetBottom, 50f / 56f);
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
        NCardViewSortButton ____alphabetSorter, List<SortingOrders> ____sortingPriority)
    {
        var direction = ____obtainedSorter;
        var label = direction.GetNode<Label>("%Label");
        var iconRow = direction.GetNode<HBoxContainer>("HBoxContainer");
        var row = direction.GetParent<HBoxContainer>();

        var selector = new OptionButton
        {
            Name = "DeckUtilSortItem",
            CustomMinimumSize = new Vector2(220, 42),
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
        iconRow.SetOffsetsPreset(Control.LayoutPreset.FullRect);
        iconRow.Alignment = BoxContainer.AlignmentMode.Center;
        direction.CustomMinimumSize = new Vector2(52, 42);
        direction.GetNode<Control>("%ButtonImage").PivotOffset = new Vector2(20, 21);

        row.AddThemeConstantOverride("separation", 8);
        row.AddChild(selector);
        row.MoveChild(selector, direction.GetIndex());
        var search = DeckSearch.Attach(__instance, row, font, fontSize, () => DisplayCards(__instance));

        // The card grid already points to the original button for upward controller navigation.
        selector.FocusNeighborBottom = direction.FocusNeighborBottom;
        selector.FocusNeighborRight = direction.GetPath();
        direction.FocusNeighborLeft = selector.GetPath();
        direction.FocusNeighborRight = search.GetPath();
        search.FocusNeighborLeft = direction.GetPath();

        Selectors.Add(__instance, selector);
        selector.ItemSelected += index => ApplySort(__instance, ____sortingPriority, (int)index, direction.IsDescending);
    }

    [HarmonyPrefix, HarmonyPatch("OnObtainedSort")]
    private static bool OnDirectionChanged(NDeckViewScreen __instance, NCardViewSortButton ____obtainedSorter,
        List<SortingOrders> ____sortingPriority)
    {
        if (!Selectors.TryGetValue(__instance, out var selector))
        {
            return true;
        }

        ApplySort(__instance, ____sortingPriority, selector.Selected, ____obtainedSorter.IsDescending);
        return false;
    }

    private static void ApplySort(NDeckViewScreen screen, List<SortingOrders> priority, int index, bool descending)
    {
        var item = SortItems[index];
        priority.Remove(item.Ascending);
        priority.Remove(item.Descending);
        priority.Insert(0, descending ? item.Descending : item.Ascending);
        DisplayCards(screen);
    }
}
