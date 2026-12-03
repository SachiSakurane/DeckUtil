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
    private const int SortSeparatorsIndex = 0;
    private const int RightClickClearsFiltersIndex = 1;

    private static bool? _showSortSeparators;
    private static bool? _rightClickClearsFilters;

    internal static bool ShowSortSeparators => _showSortSeparators ??= LoadBool(SortSeparatorsKey);
    internal static bool RightClickClearsFilters => _rightClickClearsFilters ??= LoadBool(RightClickClearsFiltersKey);

    internal static MenuButton Attach(NDeckViewScreen screen, Control header, Font font, int fontSize)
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
        menu.AddCheckItem(japanese ? "ソートのセパレータを表示" : "Show sort separators");
        menu.AddCheckItem(japanese ? "欄外の右クリックでフィルター解除" : "Right-click outside to clear filters");
        menu.HideOnCheckableItemSelection = false;
        menu.AboutToPopup += () =>
        {
            menu.SetItemChecked(SortSeparatorsIndex, ShowSortSeparators);
            menu.SetItemChecked(RightClickClearsFiltersIndex, RightClickClearsFilters);
        };
        menu.IndexPressed += index =>
        {
            if (index == SortSeparatorsIndex)
            {
                bool enabled = !ShowSortSeparators;
                _showSortSeparators = enabled;
                menu.SetItemChecked(SortSeparatorsIndex, enabled);
                SaveBool(SortSeparatorsKey, enabled);
                DeckSort.DisplayCards(screen);
            }
            else if (index == RightClickClearsFiltersIndex)
            {
                bool enabled = !RightClickClearsFilters;
                _rightClickClearsFilters = enabled;
                menu.SetItemChecked(RightClickClearsFiltersIndex, enabled);
                SaveBool(RightClickClearsFiltersKey, enabled);
            }
        };
        button.VisibilityChanged += () =>
        {
            if (!button.IsVisibleInTree())
            {
                menu.Hide();
            }
        };
        return button;
    }

    private static bool LoadBool(string key)
    {
        using var config = new ConfigFile();
        var error = config.Load(Path);
        if (error == Error.Ok)
        {
            var value = config.GetValue(Section, key, true);
            return value.VariantType != Variant.Type.Bool || value.AsBool();
        }
        if (error != Error.FileNotFound)
        {
            GD.PushWarning($"[DeckUtil] Could not load settings: {error}");
        }
        return true;
    }

    private static void SaveBool(string key, bool value)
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
