using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using CardFilterKey = DeckUtil.DeckSearch.CardFilterKey;
using CardFilterKind = DeckUtil.DeckSearch.CardFilterKind;
using CardFilterOption = DeckUtil.DeckSearch.CardFilterOption;
using FilterMode = DeckUtil.DeckQuickFilters.FilterMode;

namespace DeckUtil;

internal sealed class DeckCardPropertyIcons
{
    private const string IconFolder = "res://images/packed/card_library/";
    private readonly DeckPropertyFilterToolbox _toolbox;
    private readonly Font _font;
    private readonly string _energyIconPath;
    private readonly Action<CardFilterOption, FilterMode, bool> _toggleFilter;
    private readonly Func<CardFilterKey, FilterMode> _getMode;
    private readonly Dictionary<CardFilterKey, DeckQuickFilters.FilterButton> _buttons = [];
    private readonly Dictionary<CardFilterKey, (int Deck, int Search)> _counts = [];

    public DeckCardPropertyIcons(Control screen, Font font, string energyIconPath,
        Action<CardFilterOption, FilterMode, bool> toggleFilter, Func<CardFilterKey, FilterMode> getMode)
    {
        _toolbox = new DeckPropertyFilterToolbox(screen);
        _font = font;
        _energyIconPath = energyIconPath;
        _toggleFilter = toggleFilter;
        _getMode = getMode;
        foreach (int cost in new[] { 0, 1, 2, 3, 4, DeckSortGroups.XCostKey })
        {
            var key = new CardFilterKey(CardFilterKind.Cost, cost, "");
            _buttons.Add(key, CreateButton(key));
        }
    }

    public bool Contains(Node target) => _toolbox.Contains(target);

    public void ResetCounts() => _counts.Clear();

    public void CountCard(int cost, CardType type, bool matchesSearch)
    {
        if (cost is (>= 0 and <= 4) or DeckSortGroups.XCostKey)
        {
            Count(new CardFilterKey(CardFilterKind.Cost, cost, ""));
        }
        Count(new CardFilterKey(CardFilterKind.Type, (int)type, ""));

        void Count(CardFilterKey key)
        {
            var (deck, search) = _counts.GetValueOrDefault(key);
            _counts[key] = (deck + 1, search + (matchesSearch ? 1 : 0));
        }
    }

    public void UpdateDisplay(bool filtering)
    {
        bool addedType = false;
        foreach (var key in _counts.Keys.Where(key => key.Kind == CardFilterKind.Type))
        {
            if (!_buttons.ContainsKey(key))
            {
                _buttons.Add(key, CreateButton(key));
                addedType = true;
            }
        }
        if (addedType)
        {
            int index = 0;
            foreach (var key in _buttons.Keys.Where(key => key.Kind == CardFilterKind.Type).OrderBy(key => key.Value))
            {
                _toolbox.TypeRow.MoveChild(_buttons[key].Button, index++);
            }
        }
        foreach (var (key, button) in _buttons)
        {
            var (deck, search) = _counts.GetValueOrDefault(key);
            var mode = _getMode(key);
            if (button.Mode != mode || button.Button.ButtonPressed != (mode == FilterMode.Include))
            {
                button.SetMode(mode);
            }
            bool visible = key.Kind == CardFilterKind.Cost
                ? key.Value is >= 0 and <= 3 || deck > 0
                : deck > 0 || mode != FilterMode.None;
            button.UpdateDisplay(visible, search);
            button.UpdateIcon(filtering);
        }
    }

    private DeckQuickFilters.FilterButton CreateButton(CardFilterKey key)
    {
        bool cost = key.Kind == CardFilterKind.Cost;
        var option = cost ? CardFilterOption.ForCost(key.Value) : CardFilterOption.ForType((CardType)key.Value);
        string iconPath = cost ? _energyIconPath : (CardType)key.Value switch
        {
            CardType.Attack => IconFolder + "type_sort_attack.png",
            CardType.Skill => IconFolder + "type_sort_skill.png",
            CardType.Power => IconFolder + "type_sort_power.png",
            CardType.Status => "res://images/packed/intents/intent_status_card.png",
            _ => IconFolder + "type_sort_other.png",
        };
        string? glyph = cost ? CardFilterOption.GetCostText(key.Value) : null;
        Color? tint = cost ? null : (CardType)key.Value switch
        {
            CardType.Attack => new Color("ff8178"),
            CardType.Skill => new Color("71d8a3"),
            CardType.Power => new Color("f5c55b"),
            CardType.Status => new Color("92a6d5"),
            _ => new Color("b884ed"),
        };
        var row = cost ? _toolbox.CostRow : _toolbox.TypeRow;
        var button = DeckQuickFilters.AddButton(row, _font, null, $"DeckUtil{key.Kind}{key.Value}Filter",
            option.Title, GD.Load<Texture2D>(iconPath), visible: false, glyph: glyph, tint: tint);
        button.Bind((mode, extend) => _toggleFilter(option, mode, extend));
        return button;
    }
}
