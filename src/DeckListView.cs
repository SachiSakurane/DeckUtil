using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace DeckUtil;

[HarmonyPatch]
internal sealed class DeckListView
{
    private const float RowHeight = 64;
    private const float RowGap = 4;
    private const int WindowWidth = 696;
    private static readonly SortingOrders[] DefaultSort = [SortingOrders.Ascending];
    private static readonly AccessTools.FieldRef<NRun, RunState> GetRunState =
        AccessTools.FieldRefAccess<NRun, RunState>("_state");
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
    private readonly VBoxContainer _contents = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Visible = false };
    private readonly List<CardRow> _rows = [];
    private readonly HashSet<CardModel> _observedCards = new(ReferenceEqualityComparer.Instance);
    private readonly NGame _game;
    private readonly ScrollContainer _scroll;
    private readonly Font _costFont;
    private readonly Texture2D _starIcon;
    private readonly Label _empty;
    private NRun? _run;
    private CardPile? _pile;
    private NDeckViewScreen? _screen;
    private NCardGrid? _grid;
    private NCardGrid? _sortGrid;
    private IReadOnlyList<SortingOrders> _priority = DefaultSort;
    private Rect2I? _savedWindowBounds;
    private bool _refreshQueued;

    private DeckListView(NGame game)
    {
        _game = game;
        _costFont = GD.Load<Font>("res://themes/kreon_bold_shared.tres");
        _starIcon = GD.Load<Texture2D>("res://images/ui/combat/energy_star.png");
        var background = new ColorRect { Color = new Color("171622") };
        _window.AddChild(background);
        background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
        };
        background.AddChild(_scroll);
        _scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _scroll.OffsetLeft = 12;
        _scroll.OffsetRight = -12;
        _scroll.OffsetTop = 8;
        _scroll.OffsetBottom = -8;
        _contents.AddThemeConstantOverride("separation", (int)RowGap);
        _scroll.AddChild(_contents);
        _empty = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _empty.AddThemeFontSizeOverride("font_size", 20);
        _contents.AddChild(_empty);

        RestoreWindowBounds();
        game.GetTree().Root.AddChild(_window);
        _window.CloseRequested += OnWindowClosed;
        _window.TreeExiting += SaveWindowBounds;
        _game.TreeExiting += Close;
    }

    private void RestoreWindowBounds()
    {
        _savedWindowBounds = DeckSettings.LoadListWindowBounds();
        if (_savedWindowBounds is not { } bounds)
        {
            return;
        }

        _window.Size = new Vector2I(WindowWidth, bounds.Size.Y);
        var titleCenter = bounds.Position + new Vector2I(WindowWidth / 2, 0);
        for (int screen = 0; screen < DisplayServer.GetScreenCount(); screen++)
        {
            if (DisplayServer.ScreenGetUsableRect(screen).HasPoint(titleCenter))
            {
                _window.Position = bounds.Position;
                return;
            }
        }

        var usableArea = DisplayServer.ScreenGetUsableRect(DisplayServer.GetPrimaryScreen());
        var remaining = usableArea.Size - _window.Size;
        _window.Position = usableArea.Position + new Vector2I(Math.Max(0, remaining.X / 2), Math.Max(0, remaining.Y / 2));
    }

    private void SaveWindowBounds()
    {
        if (!_window.Visible || _window.IsEmbedded())
        {
            return;
        }

        var bounds = new Rect2I(_window.Position, _window.Size);
        if (bounds != _savedWindowBounds && bounds.HasArea())
        {
            DeckSettings.SaveListWindowBounds(bounds);
            _savedWindowBounds = bounds;
        }
    }

    internal static void Open(NDeckViewScreen screen, CardPile pile, NCardGrid grid,
        List<SortingOrders> priority)
    {
        if (NGame.Instance is not { } game || ShowWindow(game, activate: true) is not { } view)
        {
            return;
        }

        view.BindRun(game.CurrentRunNode);
        view.BindScreen(screen, pile, grid, priority);
    }

    private static DeckListView? ShowWindow(NGame game, bool activate)
    {
        var current = _active ??= new DeckListView(game);
        if (current._window.Visible)
        {
            return current;
        }

        current._window.Show();
        if (current._window.IsEmbedded())
        {
            GD.PushError("[DeckUtil] Could not open the deck list as a native window.");
            current.Close();
            return null;
        }
        if (activate)
        {
            current._window.GrabFocus();
        }
        else
        {
            game.GetWindow().GrabFocus();
        }
        return current;
    }

    internal static void AttachScreen(NDeckViewScreen screen, CardPile pile, NCardGrid grid,
        List<SortingOrders> priority)
    {
        if (_active is { } view)
        {
            view.BindRun(view._game.CurrentRunNode);
            view.BindScreen(screen, pile, grid, priority);
        }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(NSceneContainer), nameof(NSceneContainer.SetCurrentScene))]
    private static void OnGameSceneChanged(NSceneContainer __instance)
    {
        if (NGame.Instance is not { } game || game.RootSceneContainer != __instance || !DeckSettings.ShowListWindow)
        {
            return;
        }
        // The game can switch scenes while their parent is still adding or removing children.
        Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(game) && game.IsInsideTree() && DeckSettings.ShowListWindow &&
                ShowWindow(game, activate: false) is { } view)
            {
                view.BindRun(game.CurrentRunNode);
            }
        }).CallDeferred();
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

    private void BindRun(NRun? run)
    {
        if (_run == run)
        {
            return;
        }
        _run = run;
        OnScreenClosed();
        var player = run is null ? null : LocalContext.GetMe(GetRunState(run));
        var restored = player is null ? DefaultSort : DeckViewPersistence.GetSortPriority(player);
        _priority = restored.Count > 0 ? restored : DefaultSort;
        BindPile(player?.Deck);
    }

    private void BindPile(CardPile? pile)
    {
        if (_pile == pile)
        {
            return;
        }
        if (_pile is not null)
        {
            _pile.ContentsChanged -= QueueRefresh;
        }
        foreach (var card in _observedCards)
        {
            WatchCard(card, false);
        }
        _observedCards.Clear();
        _contents.Hide();
        _scroll.ScrollVertical = 0;
        _pile = pile;
        if (pile is not null)
        {
            pile.ContentsChanged += QueueRefresh;
            QueueRefresh();
        }
    }

    private void BindScreen(NDeckViewScreen screen, CardPile pile, NCardGrid grid, List<SortingOrders> priority)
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
        BindPile(pile);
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
        if (_pile is not { } pile)
        {
            return;
        }
        var deck = pile.Cards;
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
        var comparers = DeckSortGroups.GetComparers(_grid ?? (_sortGrid ??= new NCardGrid()));
        var cards = GroupCards(DeckSortGroups.SortList(filtered ?? deck, _priority, comparers));
        bool previewUpgrades = _grid?.IsShowingUpgrades == true;
        string language = LocManager.Instance.Language;
        var titleFont = FontManager.GetSubstituteFont(language, FontType.Bold) ?? _costFont;
        _empty.Text = language == "jpn" ? "表示するカードがありません" : "No cards to display";
        _empty.AddThemeFontOverride("font", titleFont);
        _empty.Visible = cards.Length == 0;
        while (_rows.Count < cards.Length)
        {
            var row = new CardRow(_costFont, _starIcon);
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
                row.Update(card, count, previewUpgrades, titleFont);
            }
        }
        _contents.Show();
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
        SaveWindowBounds();
        _active = null;
        OnScreenClosed();
        _game.TreeExiting -= Close;
        BindPile(null);
        _sortGrid?.Free();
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

        public CardRow(Font costFont, Texture2D starIcon)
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

        public void Update(CardModel card, int count, bool previewUpgrades, Font titleFont)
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
            _title.AddThemeFontOverride("font", titleFont);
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
