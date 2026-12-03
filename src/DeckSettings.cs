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
    private const int SortSeparatorsIndex = 0;

    private static bool? _showSortSeparators;

    internal static bool ShowSortSeparators => _showSortSeparators ??= LoadSortSeparators();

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
        menu.HideOnCheckableItemSelection = false;
        menu.AboutToPopup += () => menu.SetItemChecked(SortSeparatorsIndex, ShowSortSeparators);
        menu.IndexPressed += index =>
        {
            if (index != SortSeparatorsIndex)
            {
                return;
            }

            bool show = !ShowSortSeparators;
            _showSortSeparators = show;
            menu.SetItemChecked(SortSeparatorsIndex, show);
            using var config = new ConfigFile();
            config.SetValue(Section, SortSeparatorsKey, show);
            var error = config.Save(Path);
            if (error != Error.Ok)
            {
                GD.PushWarning($"[DeckUtil] Could not save settings: {error}");
            }
            DeckSort.DisplayCards(screen);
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

    private static bool LoadSortSeparators()
    {
        using var config = new ConfigFile();
        var error = config.Load(Path);
        if (error == Error.Ok)
        {
            var value = config.GetValue(Section, SortSeparatorsKey, true);
            return value.VariantType != Variant.Type.Bool || value.AsBool();
        }
        if (error != Error.FileNotFound)
        {
            GD.PushWarning($"[DeckUtil] Could not load settings: {error}");
        }
        return true;
    }
}
