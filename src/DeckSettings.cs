using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.Screens;

namespace DeckUtil;

internal static class DeckSettings
{
    private const string IconPath = "res://images/atlases/ui_atlas.sprites/top_bar/top_bar_settings.tres";
    private const string Path = "user://deckutil-settings.cfg";
    private const string Section = "deck_view";
    private const string SortSeparatorsKey = "show_sort_separators";
    private const string RightClickClearsFiltersKey = "right_click_clears_filters";
    private const string ToolboxPositionKey = "property_filter_toolbox_position";
    private const string SummaryShortcutKey = "deck_summary_key";
    private const string SummaryToggleKey = "deck_summary_toggle";
    private const string ListWindowKey = "show_list_window";
    private const string ListWindowBoundsKey = "list_window_bounds";
    private const int SortSeparatorsIndex = 0;
    private const int RightClickClearsFiltersIndex = 1;
    private const int SummaryShortcutIndex = 2;
    private const int SummaryToggleIndex = 3;
    private const int ListViewIndex = 4;

    private static bool? _showSortSeparators;
    private static bool? _rightClickClearsFilters;
    private static Key? _summaryShortcut;
    private static bool? _summaryToggle;
    private static bool? _showListWindow;

    internal static bool ShowSortSeparators => _showSortSeparators ??= LoadBool(SortSeparatorsKey);
    internal static bool RightClickClearsFilters => _rightClickClearsFilters ??= LoadBool(RightClickClearsFiltersKey);
    internal static Key SummaryShortcut => _summaryShortcut ??= LoadSummaryShortcut();
    internal static bool SummaryToggle => _summaryToggle ??= LoadBool(SummaryToggleKey, fallback: false);
    internal static bool ShowListWindow => _showListWindow ??= LoadBool(ListWindowKey, fallback: false);

    internal static void SetShowListWindow(bool enabled)
    {
        _showListWindow = enabled;
        SaveValue(ListWindowKey, enabled);
    }

    internal static Rect2I? LoadListWindowBounds()
    {
        var value = LoadValue(ListWindowBoundsKey, default);
        var bounds = value.VariantType == Variant.Type.Rect2I ? value.AsRect2I() : default;
        return bounds.HasArea() ? bounds : null;
    }

    internal static void SaveListWindowBounds(Rect2I bounds) => SaveValue(ListWindowBoundsKey, bounds);

    internal static Vector2 LoadToolboxPosition(Vector2 fallback)
    {
        var value = LoadValue(ToolboxPositionKey, fallback);
        var position = value.VariantType == Variant.Type.Vector2 ? value.AsVector2() : fallback;
        return position.IsFinite() ? position : fallback;
    }

    internal static void SaveToolboxPosition(Vector2 position) => SaveValue(ToolboxPositionKey, position);

    internal static MenuButton Attach(NDeckViewScreen screen, Control header, Font font, int fontSize, System.Action openList)
    {
        bool japanese = LocManager.Instance.Language == "jpn";
        string settingsLabel = japanese ? "DeckUtilの設定" : "DeckUtil settings";
        var button = new MenuButton
        {
            Name = "DeckUtilSettings",
            Icon = GD.Load<Texture2D>(IconPath),
            ExpandIcon = true,
            IconAlignment = HorizontalAlignment.Center,
            TooltipText = settingsLabel,
            AccessibilityName = settingsLabel,
            Flat = false,
            FocusMode = Control.FocusModeEnum.All,
        };
        button.AddThemeConstantOverride("icon_max_width", 28);
        header.AddChild(button);

        var menu = button.GetPopup();
        menu.AddThemeFontOverride("font", font);
        menu.AddThemeFontSizeOverride("font_size", fontSize);
        menu.AddCheckItem(japanese ? "セパレーターを表示" : "Show separators");
        menu.AddCheckItem(japanese ? "欄外の右クリックでフィルター解除" : "Right-click outside to clear filters");
        string shortcutLabel = japanese ? "デッキサマリーのキーを変更" : "Deck summary key";
        menu.AddItem(ShortcutMenuText());
        menu.AddCheckItem(japanese ? "デッキサマリーの表示をトグルにする" : "Toggle deck summary visibility");
        menu.AddCheckItem(japanese ? "リストを別ウィンドウに表示" : "Show deck list in a separate window");
        var keyDialog = CreateSummaryKeyDialog(button, font, fontSize, japanese, shortcutLabel, key =>
        {
            _summaryShortcut = key;
            SaveValue(SummaryShortcutKey, (long)key);
            menu.SetItemText(SummaryShortcutIndex, ShortcutMenuText());
            DeckCompositionShortcut.Close();
        });
        menu.HideOnCheckableItemSelection = false;
        menu.AboutToPopup += () =>
        {
            menu.SetItemChecked(SortSeparatorsIndex, ShowSortSeparators);
            menu.SetItemChecked(RightClickClearsFiltersIndex, RightClickClearsFilters);
            menu.SetItemText(SummaryShortcutIndex, ShortcutMenuText());
            menu.SetItemChecked(SummaryToggleIndex, SummaryToggle);
            menu.SetItemChecked(ListViewIndex, ShowListWindow);
        };
        menu.IndexPressed += index =>
        {
            if (index == SortSeparatorsIndex)
            {
                bool enabled = !ShowSortSeparators;
                _showSortSeparators = enabled;
                menu.SetItemChecked(SortSeparatorsIndex, enabled);
                SaveValue(SortSeparatorsKey, enabled);
                DeckSort.DisplayCards(screen);
            }
            else if (index == RightClickClearsFiltersIndex)
            {
                bool enabled = !RightClickClearsFilters;
                _rightClickClearsFilters = enabled;
                menu.SetItemChecked(RightClickClearsFiltersIndex, enabled);
                SaveValue(RightClickClearsFiltersKey, enabled);
            }
            else if (index == SummaryShortcutIndex)
            {
                menu.Hide();
                keyDialog.PopupCentered();
            }
            else if (index == SummaryToggleIndex)
            {
                bool enabled = !SummaryToggle;
                _summaryToggle = enabled;
                menu.SetItemChecked(SummaryToggleIndex, enabled);
                SaveValue(SummaryToggleKey, enabled);
                DeckCompositionShortcut.Close();
            }
            else if (index == ListViewIndex)
            {
                bool enabled = !ShowListWindow;
                SetShowListWindow(enabled);
                menu.SetItemChecked(ListViewIndex, enabled);
                if (enabled)
                {
                    menu.Hide();
                    openList();
                }
                else
                {
                    DeckListView.Hide();
                }
            }
        };
        button.VisibilityChanged += () =>
        {
            if (!button.IsVisibleInTree())
            {
                menu.Hide();
                keyDialog.Hide();
            }
        };
        return button;

        string ShortcutMenuText() => $"{shortcutLabel} ({OS.GetKeycodeString(SummaryShortcut)})";
    }

    private static AcceptDialog CreateSummaryKeyDialog(MenuButton owner, Font font, int fontSize, bool japanese,
        string title, System.Action<Key> save)
    {
        var dialog = new AcceptDialog
        {
            Title = title,
            DialogText = japanese ? "割り当てるキーを押してください。Esc でキャンセル。" : "Press a key to assign it. Press Esc to cancel.",
            DialogCloseOnEscape = false,
            Exclusive = true,
        };
        owner.AddChild(dialog);
        dialog.GetLabel().AddThemeFontOverride("font", font);
        dialog.GetLabel().AddThemeFontSizeOverride("font_size", fontSize);
        var cancel = dialog.GetOkButton();
        cancel.Text = japanese ? "キャンセル" : "Cancel";
        cancel.AddThemeFontOverride("font", font);
        cancel.AddThemeFontSizeOverride("font_size", fontSize);

        Key pending = Key.None;
        dialog.AboutToPopup += () => pending = Key.None;
        cancel.GuiInput += input =>
        {
            if (input is not InputEventKey key)
            {
                return;
            }

            cancel.AcceptEvent();
            if (key.Pressed && !key.Echo && (key.Keycode == Key.Escape ||
                (IsSummaryKey(key.Keycode) && !key.AltPressed && !key.CtrlPressed && !key.MetaPressed && !key.ShiftPressed)))
            {
                pending = key.Keycode;
            }
            else if (!key.Pressed && pending != Key.None && key.Keycode == pending)
            {
                if (pending != Key.Escape)
                {
                    save(pending);
                }
                dialog.Hide();
            }
        };
        return dialog;
    }

    private static bool IsSummaryKey(Key key) => key is not (Key.None or Key.Escape or Key.Shift or Key.Ctrl or Key.Alt or Key.Meta or Key.Unknown)
        && !string.IsNullOrEmpty(OS.GetKeycodeString(key));

    private static Key LoadSummaryShortcut()
    {
        var value = LoadValue(SummaryShortcutKey, (long)Key.Tab);
        Key key = value.VariantType == Variant.Type.Int ? (Key)value.AsInt64() : Key.None;
        return IsSummaryKey(key) ? key : Key.Tab;
    }

    private static bool LoadBool(string key, bool fallback = true)
    {
        var value = LoadValue(key, fallback);
        return value.VariantType == Variant.Type.Bool ? value.AsBool() : fallback;
    }

    private static Variant LoadValue(string key, Variant fallback)
    {
        using var config = new ConfigFile();
        var error = config.Load(Path);
        if (error == Error.Ok)
        {
            return config.GetValue(Section, key, fallback);
        }
        if (error != Error.FileNotFound)
        {
            GD.PushWarning($"[DeckUtil] Could not load settings: {error}");
        }
        return fallback;
    }

    private static void SaveValue(string key, Variant value)
    {
        using var config = new ConfigFile();
        var error = config.Load(Path);
        if (error is Error.Ok or Error.FileNotFound)
        {
            config.SetValue(Section, key, value);
            error = config.Save(Path);
        }
        if (error != Error.Ok)
        {
            GD.PushWarning($"[DeckUtil] Could not save settings: {error}");
        }
    }
}
