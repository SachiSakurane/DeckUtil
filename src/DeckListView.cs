using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;
using MegaCrit.Sts2.Core.Saves;

namespace DeckUtil;

[HarmonyPatch]
internal sealed class DeckListView
{
    private const float RowHeight = 64;
    private const float RowGap = 4;
    private const int WindowWidth = 696;
    private static DeckListView? _active;

    private readonly Window _window = new()
    {
        Name = "DeckUtilDeckList",
        Title = "DeckUtil - Deck List",
        // Godot rejects changes to ForceNative on a visible Window, including a newly constructed one.
        Visible = false,
        ForceNative = true,
        Size = new Vector2I(WindowWidth, 700),
        MinSize = new Vector2I(WindowWidth, 240),
        // Godot clamps the upper height to the renderer's maximum viewport size.
        MaxSize = new Vector2I(WindowWidth, int.MaxValue),
        MaximizeDisabled = true,
    };
    private readonly VBoxContainer _contents = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly List<CardRow> _rows = [];
    private readonly HashSet<CardModel> _observedCards = new(ReferenceEqualityComparer.Instance);
    private readonly NRun _run;
    private readonly CardPile _pile;
    private readonly Font _font;
    private readonly Font _costFont;
    private readonly Texture2D _starIcon;
    private readonly Label _empty;
    private NDeckViewScreen? _screen;
    private NCardGrid? _grid;
    private IReadOnlyList<SortingOrders> _priority = [SortingOrders.Ascending];
    private IReadOnlyDictionary<SortingOrders, Func<CardModel, CardModel, int>> _comparers = null!;
    private bool _refreshQueued;

    private DeckListView(NRun run, CardPile pile, Font font)
    {
        _run = run;
        _pile = pile;
        _font = font;
        _costFont = GD.Load<Font>("res://themes/kreon_bold_shared.tres");
        _starIcon = GD.Load<Texture2D>("res://images/ui/combat/energy_star.png");
        var background = new ColorRect { Color = new Color("171622") };
        _window.AddChild(background);
        background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
        };
        background.AddChild(scroll);
        scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        scroll.OffsetLeft = 12;
        scroll.OffsetRight = -12;
        scroll.OffsetTop = 8;
        scroll.OffsetBottom = -8;
        _contents.AddThemeConstantOverride("separation", (int)RowGap);
        scroll.AddChild(_contents);
        _empty = new Label
        {
            Text = LocManager.Instance.Language == "jpn" ? "表示するカードがありません" : "No cards to display",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _empty.AddThemeFontOverride("font", font);
        _empty.AddThemeFontSizeOverride("font_size", 20);
        _contents.AddChild(_empty);

        run.GetTree().Root.AddChild(_window);
        _window.CloseRequested += OnWindowClosed;
        _run.TreeExiting += Close;
        _pile.ContentsChanged += QueueRefresh;
    }

    internal static void Open(NDeckViewScreen screen, CardPile pile, NCardGrid grid,
        List<SortingOrders> priority, Font font, bool activate = true)
    {
        if (NRun.Instance is not { } run)
        {
            return;
        }

        if (_active is { } view && view._pile != pile)
        {
            view.Close();
        }
        var current = _active ??= new DeckListView(run, pile, font);
        current.BindScreen(screen, grid, priority);
        current._window.Show();
        if (current._window.IsEmbedded())
        {
            GD.PushError("[DeckUtil] Could not open the deck list as a native window.");
            current.Close();
            return;
        }
        if (activate)
        {
            current._window.GrabFocus();
        }
        else
        {
            screen.GetWindow().GrabFocus();
        }
    }

    internal static void AttachScreen(NDeckViewScreen screen, CardPile pile, NCardGrid grid,
        List<SortingOrders> priority, Font font)
    {
        if (_active is { } view && view._pile == pile)
        {
            view.BindScreen(screen, grid, priority);
        }
        else if (DeckSettings.ShowListWindow)
        {
            Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(screen) && screen.IsVisibleInTree() && DeckSettings.ShowListWindow)
                {
                    Open(screen, pile, grid, priority, font, activate: false);
                }
            }).CallDeferred();
        }
    }

    internal static void Hide() => _active?.Close();

    internal static void RefreshScreen(NDeckViewScreen screen)
    {
        if (_active is { } view && view._screen == screen)
        {
            view.QueueRefresh();
        }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(NCardGrid), nameof(NCardGrid.IsShowingUpgrades), MethodType.Setter)]
    private static void RefreshUpgradePreview(NCardGrid __instance)
    {
        if (_active is { } view && view._grid == __instance)
        {
            view.QueueRefresh();
        }
    }

    private void BindScreen(NDeckViewScreen screen, NCardGrid grid, List<SortingOrders> priority)
    {
        if (_screen != screen)
        {
            if (_screen is not null)
            {
                _screen.TreeExiting -= OnScreenClosed;
            }
            _screen = screen;
            _screen.TreeExiting += OnScreenClosed;
        }
        _grid = grid;
        _priority = priority;
        _comparers = DeckSortGroups.GetComparers(grid);
        QueueRefresh();
    }

    private void OnScreenClosed()
    {
        if (_screen is not null)
        {
            _screen.TreeExiting -= OnScreenClosed;
            _screen = null;
        }
        _grid = null;
        QueueRefresh();
    }

    private void QueueRefresh()
    {
        if (_refreshQueued || _active != this)
        {
            return;
        }
        _refreshQueued = true;
        Callable.From(() =>
        {
            _refreshQueued = false;
            if (_active == this)
            {
                Refresh();
            }
        }).CallDeferred();
    }

    private void Refresh()
    {
        var deck = _pile.Cards;
        var deckCards = deck.ToHashSet<CardModel>(ReferenceEqualityComparer.Instance);
        _observedCards.RemoveWhere(card =>
        {
            if (deckCards.Contains(card))
            {
                return false;
            }
            WatchCard(card, false);
            return true;
        });
        foreach (var card in deckCards)
        {
            if (_observedCards.Add(card))
            {
                WatchCard(card, true);
            }
        }
        var filtered = _screen is null ? null : DeckSearch.GetFilteredCards(_screen);
        var cards = GroupCards(DeckSortGroups.SortList(filtered ?? deck, _priority, _comparers));
        bool previewUpgrades = _grid?.IsShowingUpgrades == true;
        _empty.Visible = cards.Length == 0;
        while (_rows.Count < cards.Length)
        {
            var row = new CardRow(_font, _costFont, _starIcon);
            _rows.Add(row);
            _contents.AddChild(row.Panel);
        }
        for (int index = 0; index < _rows.Count; index++)
        {
            var row = _rows[index];
            row.Panel.Visible = index < cards.Length;
            if (row.Panel.Visible)
            {
                var (card, count) = cards[index];
                row.Update(card, count, previewUpgrades);
            }
        }
    }

    private static (CardModel Card, int Count)[] GroupCards(IReadOnlyList<CardModel> cards) =>
        cards.GroupBy(card =>
        {
            var saved = card.ToSerializable();
            // Acquisition history affects sorting, but copies acquired on separate floors can share a row.
            saved.FloorAddedToDeck = null;
            return (JsonSerializer.Serialize(saved, JsonSerializationUtility.Options), DeckSortGroups.GetCostKey(card),
                card.HasStarCostX, card.HasStarCostX ? 0 : card.GetStarCostWithModifiers(), card.BaseReplayCount,
                card.Affliction?.Id, card.Affliction?.Amount);
        }).Select(group => (group.First(), group.Count())).ToArray();

    private void WatchCard(CardModel card, bool watch)
    {
        if (watch)
        {
            card.Upgraded += QueueRefresh;
            card.EnchantmentChanged += QueueRefresh;
            card.AfflictionChanged += QueueRefresh;
            card.EnergyCostChanged += QueueRefresh;
            card.StarCostChanged += QueueRefresh;
            card.ReplayCountChanged += QueueRefresh;
        }
        else
        {
            card.Upgraded -= QueueRefresh;
            card.EnchantmentChanged -= QueueRefresh;
            card.AfflictionChanged -= QueueRefresh;
            card.EnergyCostChanged -= QueueRefresh;
            card.StarCostChanged -= QueueRefresh;
            card.ReplayCountChanged -= QueueRefresh;
        }
    }

    private void OnWindowClosed()
    {
        if (_active == this)
        {
            DeckSettings.SetShowListWindow(false);
            Close();
        }
    }

    private void Close()
    {
        if (_active != this)
        {
            return;
        }
        _active = null;
        OnScreenClosed();
        _run.TreeExiting -= Close;
        _pile.ContentsChanged -= QueueRefresh;
        foreach (var card in _observedCards)
        {
            WatchCard(card, false);
        }
        _window.Hide();
        _window.QueueFree();
    }

    private sealed class CardRow
    {
        private const int CornerRadius = 5;
        private static readonly Color BaseRowColor = new("20232e");
        private static readonly Color TextColor = new("fff6e2");
        private static readonly Color TitleOutline = new("101015");
        private static readonly Color UpgradedColor = new("86e257");
        private static readonly Color StarOutline = new("1a5e6b");
        private static readonly Shader PortraitFade = new()
        {
            Code = """
                shader_type canvas_item;
                render_mode unshaded;

                uniform float fade_width;
                uniform vec2 portrait_size;
                uniform float corner_radius;
                varying vec2 portrait_position;

                void vertex() {
                    // Portraits can use atlas UVs, so measure the fade across the drawn rectangle.
                    portrait_position = VERTEX;
                }

                void fragment() {
                    // Follow the row's rounded corners where the image meets its right edge.
                    vec2 corner = vec2(portrait_position.x - portrait_size.x,
                        abs(portrait_position.y - portrait_size.y * 0.5) - portrait_size.y * 0.5);
                    float distance_to_corner = length(max(corner + vec2(corner_radius), vec2(0.0)));
                    float edge = 1.0 - smoothstep(corner_radius - 0.5, corner_radius + 0.5, distance_to_corner);
                    COLOR.a *= smoothstep(0.0, fade_width, portrait_position.x) * edge;
                }
                """,
        };
        private readonly StyleBoxFlat _style = new();
        private readonly ShaderMaterial _fade = new() { Shader = PortraitFade };
        private readonly TextureRect _typeIcon;
        private readonly TextureRect _energy;
        private readonly Label _energyText;
        private readonly TextureRect _star;
        private readonly Label _starText;
        private readonly TextureRect _enchantment;
        private readonly Label _title;
        private readonly TextureRect _portrait;
        private readonly Texture2D _starIcon;

        public Panel Panel { get; } = new() { CustomMinimumSize = new Vector2(0, RowHeight) };

        public CardRow(Font font, Font costFont, Texture2D starIcon)
        {
            _starIcon = starIcon;
            _style.SetCornerRadiusAll(CornerRadius);
            Panel.AddThemeStyleboxOverride("panel", _style);
            // Keep art behind the text and outside of the container's width calculation.
            _portrait = AddTexture(Panel, Vector2.Zero);
            _portrait.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
            _fade.SetShaderParameter("corner_radius", (float)CornerRadius);
            _portrait.Material = _fade;
            Panel.Resized += ResizePortrait;

            var contents = new HBoxContainer
            {
                MouseFilter = Control.MouseFilterEnum.Ignore,
                LayoutDirection = Control.LayoutDirectionEnum.Ltr,
            };
            contents.AddThemeConstantOverride("separation", 9);
            Panel.AddChild(contents);
            contents.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            contents.OffsetLeft = 12;
            contents.OffsetRight = -12;

            _typeIcon = AddTexture(contents, new Vector2(32, 32));
            (_energy, _energyText) = AddCost();
            (_star, _starText) = AddCost();
            _enchantment = AddTexture(contents, new Vector2(32, 32));
            _title = NewLabel(24);
            _title.AddThemeFontOverride("font", font);
            _title.AddThemeColorOverride("font_outline_color", TitleOutline);
            _title.AddThemeConstantOverride("outline_size", 5);
            _title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            contents.AddChild(_title);

            (TextureRect, Label) AddCost()
            {
                var icon = AddTexture(contents, new Vector2(38, 38));
                var label = NewLabel(23);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                label.AddThemeFontOverride("font", costFont);
                label.AddThemeColorOverride("font_color", TextColor);
                label.AddThemeConstantOverride("outline_size", 5);
                icon.AddChild(label);
                label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                return (icon, label);
            }
        }

        public void Update(CardModel card, int count, bool previewUpgrades)
        {
            if (previewUpgrades && card.IsUpgradable)
            {
                card = (CardModel)card.MutableClone();
                card.UpgradeInternal(false);
            }
            var (typePath, tint) = DeckCardPropertyIcons.GetTypeIconStyle(card.Type);
            _typeIcon.Texture = GD.Load<Texture2D>(typePath);
            _typeIcon.SelfModulate = tint;
            _style.BgColor = BaseRowColor.Lerp(card.Pool.DeckEntryCardColor, 0.32f);
            _title.Text = count > 1 ? $"{count}x{card.Title}" : card.Title;
            _title.AddThemeColorOverride("font_color", card.IsUpgraded ? UpgradedColor : TextColor);
            Panel.AccessibilityName = $"{card.Type.ToLocString().GetFormattedText()} {_title.Text}";

            int energy = DeckSortGroups.GetCostKey(card);
            bool unplayable = energy == DeckSortGroups.UnplayableCostKey;
            _energy.Texture = unplayable ? null : card.EnergyIcon;
            _energyText.Text = unplayable ? "—" : DeckSearch.CardFilterOption.GetCostText(energy);
            _energyText.AddThemeColorOverride("font_outline_color", card.Pool.EnergyOutlineColor);
            int stars = card.GetStarCostWithModifiers();
            _star.Visible = card.HasStarCostX || stars >= 0;
            _star.Texture = _starIcon;
            _starText.Text = card.HasStarCostX ? "X" : stars.ToString(CultureInfo.CurrentCulture);
            _starText.AddThemeColorOverride("font_outline_color", StarOutline);
            _enchantment.Texture = card.Enchantment?.Icon;
            _enchantment.Visible = _enchantment.Texture is not null;
            _portrait.Texture = card.Portrait;
        }

        private void ResizePortrait()
        {
            float width = Mathf.Min(228, Panel.Size.X * 0.36f);
            var size = new Vector2(width, RowHeight);
            _portrait.Position = new Vector2(Panel.Size.X - width, 0);
            _portrait.Size = size;
            _fade.SetShaderParameter("portrait_size", size);
            _fade.SetShaderParameter("fade_width", width * 0.4f);
        }

        private static Label NewLabel(int size)
        {
            var label = new Label
            {
                MouseFilter = Control.MouseFilterEnum.Ignore,
                VerticalAlignment = VerticalAlignment.Center,
            };
            label.AddThemeFontSizeOverride("font_size", size);
            return label;
        }

        private static TextureRect AddTexture(Control parent, Vector2 size)
        {
            var texture = new TextureRect
            {
                MouseFilter = Control.MouseFilterEnum.Ignore,
                CustomMinimumSize = size,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            };
            parent.AddChild(texture);
            return texture;
        }

    }
}
