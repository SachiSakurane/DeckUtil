using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Nodes.TopBar;

namespace DeckUtil;

[HarmonyPatch(typeof(NGame), nameof(NGame._Input))]
internal static class DeckCompositionShortcut
{
    private static readonly Func<NHotkeyManager, string, Action?>? GetReleasedBinding =
        AccessTools.Method(typeof(NHotkeyManager), "GetFiringReleasedBinding", [typeof(string)])
            ?.CreateDelegate<Func<NHotkeyManager, string, Action?>>();
    private static readonly FieldInfo? LegacyReleasedBindings = GetReleasedBinding is null
        ? AccessTools.Field(typeof(NHotkeyManager), "_hotkeyReleasedBindings") : null;
    private static (NTopBarDeckButton Deck, Control Anchor, NHoverTipSet Tooltip, Window Window)? _shown;
    private static (Key Keycode, bool CloseOnRelease)? _captured;

    internal static bool IsShowingFor(Control owner) =>
        _shown is { } shown && shown.Deck == owner &&
        GodotObject.IsInstanceValid(shown.Tooltip) && !shown.Tooltip.IsQueuedForDeletion();

    [HarmonyPrefix]
    [HarmonyPriority(Priority.High)]
    private static bool HandleShortcut(NGame __instance, InputEvent __0)
    {
        if (__0 is not InputEventKey key)
        {
            return true;
        }

        if (!key.Pressed || key.Echo)
        {
            if (_captured is not { } captured || captured.Keycode != key.Keycode)
            {
                return true;
            }
            if (!key.Pressed)
            {
                _captured = null;
                if (captured.CloseOnRelease)
                {
                    Close();
                }
            }
            __instance.GetViewport().SetInputAsHandled();
            return false;
        }

        if (key.Keycode != DeckSettings.SummaryShortcut ||
            key.AltPressed || key.CtrlPressed || key.MetaPressed || key.ShiftPressed ||
            __instance.Transition.InTransition || NDevConsole.IsConsoleVisible ||
            NRun.Instance?.GlobalUi?.TopBar?.Deck is not { } deck || !deck.IsInsideTree())
        {
            return true;
        }

        var viewport = __instance.GetViewport();
        var focus = viewport.GuiGetFocusOwner();
        bool viewingDeck = ActiveScreenContext.Instance.GetCurrentScreen() is NDeckViewScreen;
        if ((!viewingDeck && !CanUseShortcut(deck)) ||
            ((!viewingDeck || key.Keycode != Key.Tab) && focus is (LineEdit or TextEdit)) ||
            (focus is OptionButton option && option.GetPopup().Visible) ||
            (focus is MenuButton menu && menu.GetPopup().Visible))
        {
            return true;
        }

        bool toggle = DeckSettings.SummaryToggle;
        bool shouldOpen = !toggle || !IsShowingFor(deck);
        _captured = (key.Keycode, !toggle);
        Close();
        if (shouldOpen)
        {
            Open(deck);
        }
        viewport.SetInputAsHandled();
        return false;
    }

    private static bool CanUseShortcut(NTopBarDeckButton deck)
    {
        if (!deck.IsEnabled || !deck.IsVisibleInTree() || NHotkeyManager.Instance is not { } hotkeys)
        {
            return false;
        }
        if (GetReleasedBinding is not null)
        {
            return GetReleasedBinding(hotkeys, MegaInput.viewDeckAndTabLeft)?.Target == deck;
        }

        // The earlier game dispatches the last registered action for a matching hotkey.
        using var actionName = new StringName(MegaInput.viewDeckAndTabLeft);
        return LegacyReleasedBindings?.GetValue(hotkeys) is Dictionary<StringName, List<Action>> bindings &&
            bindings.TryGetValue(actionName, out var actions) && actions.Count > 0 && actions[^1].Target == deck;
    }

    private static void Open(NTopBarDeckButton deck)
    {
        // A separate owner keeps mouse exit on the icon from dismissing the keyboard tooltip.
        var anchor = new Control { Name = "DeckUtilKeyboardTooltip", MouseFilter = Control.MouseFilterEnum.Ignore };
        deck.AddChild(anchor);
        NHoverTipSet.Remove(deck);
        var tooltip = DeckCompositionTooltip.ShowForKeyboard(deck, anchor);
        if (tooltip is null)
        {
            anchor.QueueFree();
            return;
        }

        var window = deck.GetWindow();
        _shown = (deck, anchor, tooltip, window);
        ActiveScreenContext.Instance.Updated += Close;
        window.FocusExited += OnWindowFocusExited;
    }

    private static void OnWindowFocusExited()
    {
        _captured = null;
        Close();
    }

    internal static void Close()
    {
        if (_shown is not { } shown)
        {
            return;
        }

        _shown = null;
        ActiveScreenContext.Instance.Updated -= Close;
        if (GodotObject.IsInstanceValid(shown.Window))
        {
            shown.Window.FocusExited -= OnWindowFocusExited;
        }
        if (GodotObject.IsInstanceValid(shown.Anchor) && !shown.Anchor.IsQueuedForDeletion())
        {
            NHoverTipSet.Remove(shown.Anchor);
            shown.Anchor.QueueFree();
        }
    }
}
