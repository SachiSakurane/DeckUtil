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

        // The card grid already points to the original button for upward controller navigation.
        selector.FocusNeighborBottom = direction.FocusNeighborBottom;
        selector.FocusNeighborRight = direction.GetPath();
        direction.FocusNeighborLeft = selector.GetPath();
        direction.FocusNeighborRight = direction.GetPath();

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
