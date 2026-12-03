using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using CardFilterKind = DeckUtil.DeckSearch.CardFilterKind;
using CardFilterOption = DeckUtil.DeckSearch.CardFilterOption;
using FilterMode = DeckUtil.DeckQuickFilters.FilterMode;

namespace DeckUtil;

[HarmonyPatch(typeof(NCardHolder), "OnMouseReleased")]
internal sealed class DeckCardKeywordMenu
{
    private static readonly AccessTools.FieldRef<NCard, MegaRichTextLabel> GetDescriptionLabel =
        AccessTools.FieldRefAccess<NCard, MegaRichTextLabel>("_descriptionLabel");
    private static readonly Regex GoldTerms = new(@"\[gold\]([^\r\n]+?)\[/gold\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Color KeywordColor = new("ffd27b");
    private static readonly Color ExcludedColor = new("ff7771");
    private const float ItemPadding = 8;

    private readonly NDeckViewScreen _screen;
    private readonly Font _font;
    private readonly int _fontSize;
    private readonly Action<CardFilterOption, FilterMode, bool> _applyFilter;
    private readonly Func<CardFilterOption, FilterMode> _getMode;
    private readonly Control _backdrop = new() { Visible = false };
    private readonly PanelContainer _menu = new() { Name = "DeckUtilCardKeywordMenu" };
    private readonly ScrollContainer _scroll = new() { FollowFocus = true };
    private readonly VBoxContainer _items = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };

    public DeckCardKeywordMenu(NDeckViewScreen screen, Font font, int fontSize,
        Action<CardFilterOption, FilterMode, bool> applyFilter, Func<CardFilterOption, FilterMode> getMode)
    {
        _screen = screen;
        _font = font;
        _fontSize = fontSize;
        _applyFilter = applyFilter;
        _getMode = getMode;
        var layer = new CanvasLayer { Layer = 100 };
        screen.AddChild(layer);
        layer.AddChild(_backdrop);
        _backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _backdrop.AddChild(_menu);
        _menu.AddThemeStyleboxOverride("panel", screen.GetThemeStylebox("panel", "PopupMenu"));
        _menu.AddChild(_scroll);
        _scroll.AddChild(_items);
        _items.AddThemeConstantOverride("separation", 0);
        _backdrop.GuiInput += input =>
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } mouse)
            {
                _backdrop.AcceptEvent();
                if (!mouse.Pressed)
                {
                    Hide();
                }
            }
        };
        screen.VisibilityChanged += () =>
        {
            if (!screen.IsVisibleInTree())
            {
                Hide();
            }
        };
    }

    public bool IsOpen => _backdrop.Visible;

    public void Hide() => _backdrop.Hide();

    [HarmonyPrefix]
    private static bool OpenOnRightClick(NCardHolder __instance, InputEvent __0, bool ____isHovered, bool ____isClickable,
        ref InputEventMouseButton? ____currentPressedAction)
    {
        if (__0 is not InputEventMouseButton { ButtonIndex: MouseButton.Right } ||
            ____currentPressedAction?.ButtonIndex != MouseButton.Right || !____isHovered || !____isClickable ||
            __instance is not NGridCardHolder { CardNode: { Visibility: ModelVisibility.Visible } card } holder ||
            ActiveScreenContext.Instance.GetCurrentScreen() is not NDeckViewScreen screen ||
            !screen.IsAncestorOf(holder) || !DeckSearch.ShowCardKeywords(screen, card, DeckSearch.GetBaseCard(holder)))
        {
            return true;
        }

        ____currentPressedAction = null;
        return false;
    }

    public bool Show(NCard card, CardModel? baseCard)
    {
        if (card.Model is not { } model)
        {
            return false;
        }
        bool japanese = LocManager.Instance.Language == "jpn";
        foreach (var child in _items.GetChildren())
        {
            _items.RemoveChild(child);
            child.QueueFree();
        }
        int cost = DeckSortGroups.GetCostKey(model);
        var options = new List<CardFilterOption>();
        if (cost != DeckSortGroups.UnplayableCostKey)
        {
            options.Add(CardFilterOption.ForCost(cost));
        }
        options.Add(CardFilterOption.ForType(model.Type));
        bool upgraded = (baseCard ?? model).IsUpgraded;
        string upgradeLabel = DeckText.Get(upgraded ? "search.upgraded" : "search.unupgraded");
        options.Add(new CardFilterOption(upgradeLabel, CardFilterKind.Upgrade, upgraded ? 1 : 0));
        options.AddRange(GetKeywords(model.Title, GetDescriptionLabel(card).Text, japanese).Select(term => new CardFilterOption(term)));
        var buttons = options.Select(AddItem).ToArray();
        for (int index = 0; index < buttons.Length; index++)
        {
            var previous = buttons[(index + buttons.Length - 1) % buttons.Length].GetPath();
            var next = buttons[(index + 1) % buttons.Length].GetPath();
            buttons[index].FocusNeighborTop = buttons[index].FocusPrevious = previous;
            buttons[index].FocusNeighborBottom = buttons[index].FocusNext = next;
        }

        var size = new Vector2(buttons.Max(button => button.CustomMinimumSize.X),
            buttons.Sum(button => button.CustomMinimumSize.Y)) + _menu.GetThemeStylebox("panel").GetMinimumSize();
        var viewport = _screen.GetViewport();
        var bounds = viewport.GetVisibleRect();
        var available = bounds.Size;
        if (size.Y > available.Y)
        {
            size.X += _scroll.GetVScrollBar().GetCombinedMinimumSize().X;
        }
        var menuSize = size.Ceil().Min(available);
        _menu.Position = GetMenuPosition(bounds, viewport.GetMousePosition(), menuSize);
        _backdrop.Show();
        _menu.Size = menuSize;
        var first = buttons[0];
        first.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        first.FocusExited += () => first.RemoveThemeStyleboxOverride("focus");
        first.GrabFocus();
        return true;
    }

    internal static Vector2 GetMenuPosition(Rect2 viewport, Vector2 pointer, Vector2 menuSize) =>
        (pointer - new Vector2(menuSize.X, 0)).Clamp(viewport.Position, viewport.End - menuSize);

    private Button AddItem(CardFilterOption option)
    {
        string term = option.DisplayTitle;
        string[] captionParts = DeckText.Get("search.keywordAction").Split("{0}");
        var button = new Button
        {
            AccessibilityName = string.Join(term, captionParts),
        };
        button.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        var hover = _screen.GetThemeStylebox("hover", "PopupMenu");
        button.AddThemeStyleboxOverride("hover", hover);
        button.AddThemeStyleboxOverride("pressed", hover);
        _items.AddChild(button);

        var caption = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        caption.AddThemeConstantOverride("separation", 0);
        button.AddChild(caption);
        caption.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        caption.OffsetLeft = ItemPadding;
        caption.OffsetRight = -ItemPadding;
        var mode = _getMode(option);
        var termColor = mode == FilterMode.Exclude ? ExcludedColor : KeywordColor;
        var textColor = _screen.GetThemeColor("font_color", "PopupMenu");
        for (int index = 0; index < captionParts.Length; index++)
        {
            if (index > 0)
            {
                AddLabel(term, termColor);
            }
            if (captionParts[index].Length > 0)
            {
                AddLabel(captionParts[index], textColor);
            }
        }
        if (mode == FilterMode.Include)
        {
            AddLabel("  ✓", KeywordColor);
        }
        else if (mode == FilterMode.Exclude)
        {
            AddLabel("  ×", ExcludedColor);
        }
        button.CustomMinimumSize = caption.GetCombinedMinimumSize() + new Vector2(ItemPadding * 2, ItemPadding);
        button.Pressed += () =>
        {
            Hide();
            _applyFilter(option, FilterMode.Include, Input.IsKeyPressed(Key.Shift));
        };
        bool rightPressed = false;
        button.GuiInput += input =>
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right } mouse)
            {
                button.AcceptEvent();
                if (!mouse.Pressed && rightPressed && new Rect2(Vector2.Zero, button.Size).HasPoint(mouse.Position))
                {
                    Hide();
                    _applyFilter(option, FilterMode.Exclude, mouse.ShiftPressed);
                }
                rightPressed = mouse.Pressed;
            }
        };
        return button;

        void AddLabel(string text, Color color)
        {
            var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
            label.AddThemeFontOverride("font", _font);
            label.AddThemeFontSizeOverride("font_size", _fontSize);
            label.AddThemeColorOverride("font_color", color);
            caption.AddChild(label);
        }
    }

    internal static string[] GetKeywords(string title, string description, bool japanese)
    {
        var terms = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string term)
        {
            if (term.Any(char.IsLetter) && seen.Add(DeckSearch.NormalizeKana(term)))
            {
                terms.Add(term);
            }
        }

        string plainDescription = DeckSearch.DescriptionMarkup.Replace(description, "");
        var known = DeckQuickFilters.GetSearchTitles(japanese)
            .Concat(japanese ? new[] { "集中力", "解放", "開放", "引く" } : new[] { "Focus", "Evoke" });
        var candidates = known.Select(term => (Term: term, Pattern: term switch
            {
                "毒" => "毒(?!素)",
                _ when japanese => Regex.Escape(term),
                _ => $@"\b{Regex.Escape(term)}\b",
            }))
            .ToArray();
        foreach (var (term, pattern) in candidates)
        {
            if (Regex.IsMatch(title, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                Add(term);
            }
        }
        foreach (Match match in GoldTerms.Matches(description))
        {
            Add(DeckSearch.DescriptionMarkup.Replace(match.Groups[1].Value, "").Trim());
        }
        foreach (var (term, pattern) in candidates)
        {
            if (Regex.IsMatch(plainDescription, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                Add(term);
            }
        }

        return terms.Count == 0 ? [title] : terms.ToArray();
    }
}
