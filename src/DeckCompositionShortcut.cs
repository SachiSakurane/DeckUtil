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

    private static bool CanUseShortcut(NTopBarDeckButton deck) =>
        deck.IsEnabled && deck.IsVisibleInTree() &&
        NHotkeyManager.Instance?.GetFiringReleasedBinding(MegaInput.viewDeckAndTabLeft)?.Target == deck;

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
