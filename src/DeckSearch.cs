using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using FilterMode = DeckUtil.DeckQuickFilters.FilterMode;
using FilterSelection = DeckUtil.DeckQuickFilters.Selection;

namespace DeckUtil;

[HarmonyPatch(typeof(NCardGrid), nameof(NCardGrid.SetCards))]
internal static class DeckSearch
{
    private static readonly ConditionalWeakTable<NDeckViewScreen, SearchSession> Sessions = new();
    internal static readonly AccessTools.FieldRef<NGridCardHolder, CardModel?> GetBaseCard =
        AccessTools.FieldRefAccess<NGridCardHolder, CardModel?>("_baseCard");
    private static readonly Lazy<Dictionary<string, string>> JapaneseReadings =
        new(() => LoadReadings("DeckUtil.JapaneseCardReadings.json"));
    internal static readonly Lazy<(Dictionary<string, string> Readings, Regex Terms)> JapaneseTextReadings = new(() =>
    {
        var readings = LoadReadings("DeckUtil.JapaneseCardTextReadings.json");
        var alternatives = readings.Keys.OrderByDescending(term => term.Length).Select(Regex.Escape);
        return (readings, new Regex(string.Join("|", alternatives), RegexOptions.CultureInvariant));
    });
    internal static readonly Regex DescriptionMarkup = new(
        @"\[img(?:=[^\]]*)?\].*?\[/img\]|\[/?[a-z][^\]\r\n]*\]",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);

    public static (DeckQuickFilters.Entry[] Filters, LineEdit Search) Attach(NDeckViewScreen screen,
        HBoxContainer row, Font font, int fontSize, Player player, Action refreshCards)
    {
        bool japanese = LocManager.Instance.Language == "jpn";
        string energyIconPath = player.Character.CardPool.EnergyIconPath;
        const float scrollbarHalfHeight = 2;
        var strip = new ScrollContainer
        {
            Name = "DeckUtilKeywordStrip",
            FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            CustomMinimumSize = new Vector2(0, DeckQuickFilters.ButtonSize + scrollbarHalfHeight * 2),
        };
        row.AddChild(strip);
        var keywordRow = new HBoxContainer { Name = "Keywords" };
        keywordRow.AddThemeConstantOverride("separation", 4);
        strip.AddChild(keywordRow);
        var scrollbar = strip.GetHScrollBar();
        scrollbar.AddThemeStyleboxOverride("scroll", new StyleBoxEmpty());
        var thumb = new StyleBoxFlat
        {
            BgColor = new Color(1, 1, 1, 0.4f),
            ContentMarginTop = scrollbarHalfHeight,
            ContentMarginBottom = scrollbarHalfHeight,
        };
        foreach (string style in new[] { "grabber", "grabber_highlight", "grabber_pressed" })
        {
            scrollbar.AddThemeStyleboxOverride(style, thumb);
        }
        strip.GuiInput += input =>
        {
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel &&
                scrollbar.Visible)
            {
                int previous = strip.ScrollHorizontal;
                strip.ScrollHorizontal += wheel.ButtonIndex == MouseButton.WheelUp ? -100 : 100;
                if (strip.ScrollHorizontal != previous)
                {
                    strip.AcceptEvent();
                }
            }
        };
        var tooltip = new QuickFilterTooltip(screen, scrollbar);
        var filters = DeckQuickFilters.Attach(keywordRow, font, japanese, energyIconPath, tooltip, (entry, mode, extend) =>
        {
            if (Sessions.TryGetValue(screen, out var current))
            {
                ToggleFilter(current, entry, mode, extend);
            }
        });

        var search = new NMegaLineEdit
        {
            Name = "DeckUtilSearch",
            PlaceholderText = new LocString("card_library", "SEARCH_PLACEHOLDER").GetRawText(),
            ClearButtonEnabled = true,
            CustomMinimumSize = new Vector2(240, 42),
        };
        search.AddThemeFontOverride("font", font);
        search.AddThemeFontSizeOverride("font_size", fontSize);
        row.AddChild(search);

        var noResults = new Label
        {
            Name = "DeckUtilNoMatchingCards",
            Text = new LocString("card_library", "NO_RESULTS").GetRawText(),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        noResults.AddThemeFontOverride("font", font);
        noResults.AddThemeFontSizeOverride("font_size", fontSize);
        screen.AddChild(noResults);
        noResults.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var delay = new Timer { OneShot = true, WaitTime = 0.15 };
        search.AddChild(delay);
        delay.Timeout += refreshCards;
        var cardMenu = new DeckCardKeywordMenu(screen, font, fontSize,
            (option, mode, extend) => ApplyCardFilter(screen, option, mode, extend),
            option => GetCardFilterMode(screen, option.Key));
        var propertyIcons = new DeckCardPropertyIcons(screen, font, energyIconPath,
            (option, mode, extend) => ApplyCardFilter(screen, option, mode, extend),
            key => GetCardFilterMode(screen, key));
        var bottomLabel = screen.GetNode<RichTextLabel>("%BottomLabel");
        var session = new SearchSession(search, strip, delay, noResults, bottomLabel, filters, player, refreshCards, cardMenu,
            propertyIcons);
        Sessions.Add(screen, session);
        bool clearHintPressed = false;
        bottomLabel.GuiInput += input =>
        {
            if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse)
            {
                return;
            }

            bottomLabel.AcceptEvent();
            bool releasedOnHint = clearHintPressed && !mouse.Pressed &&
                new Rect2(Vector2.Zero, bottomLabel.Size).HasPoint(mouse.Position);
            clearHintPressed = mouse.Pressed;
            if (releasedOnHint)
            {
                ClearFilters(session, clearSearch: true);
            }
        };
        search.TextChanged += text =>
        {
            string query = Normalize(text);
            if (query != session.Query)
            {
                session.Query = query;
                delay.Start();
            }
        };
        search.TextSubmitted += _ =>
        {
            if (!delay.IsStopped())
            {
                refreshCards();
            }
        };
        screen.GetNode<NTickbox>("%Upgrades").Toggled += _ => refreshCards();
        return (filters, search);
    }

    internal static bool HasActiveFilters(NDeckViewScreen screen) =>
        Sessions.TryGetValue(screen, out var session) && session.Selections.Any(filter => filter.Mode != FilterMode.None);

    internal static bool ShowCardKeywords(NDeckViewScreen screen, NCard card, CardModel? baseCard)
        => Sessions.TryGetValue(screen, out var session) && session.CardMenu.Show(card, baseCard);

    internal static bool IsCardKeywordMenuOpen(NDeckViewScreen screen) =>
        Sessions.TryGetValue(screen, out var session) && session.CardMenu.IsOpen;

    private static FilterMode GetCardFilterMode(NDeckViewScreen screen, CardFilterKey key) =>
        Sessions.TryGetValue(screen, out var session) && session.CardFilters.TryGetValue(key, out var filter)
            ? filter.Mode : FilterMode.None;

    private static void ApplyCardFilter(NDeckViewScreen screen, CardFilterOption option, FilterMode mode, bool extendSelection)
    {
        if (Sessions.TryGetValue(screen, out var session))
        {
            var key = option.Key;
            if (!session.CardFilters.TryGetValue(key, out var filter))
            {
                filter = new CardMenuFilter(option.DisplayTitle, key);
                session.CardFilters.Add(key, filter);
            }
            ToggleFilter(session, filter, mode, extendSelection);
        }
    }

    internal static void ToggleMode(IEnumerable<FilterSelection> selections, FilterSelection selected, FilterMode mode,
        bool extendSelection)
    {
        var others = selections.Where(filter => filter != selected && filter.Mode == mode).ToArray();
        bool deselect = selected.Mode == mode && (extendSelection || others.Length == 0);
        if (!extendSelection)
        {
            foreach (var filter in others)
            {
                filter.SetMode(FilterMode.None);
            }
        }
        selected.SetMode(deselect ? FilterMode.None : mode);
    }

    private static void ToggleFilter(SearchSession session, FilterSelection selected, FilterMode mode, bool extendSelection)
    {
        ToggleMode(session.Selections, selected, mode, extendSelection);
        foreach (var (key, filter) in session.CardFilters)
        {
            if (filter.Mode == FilterMode.None)
            {
                session.CardFilters.Remove(key);
            }
        }
        session.RefreshCards();
    }

    internal static bool ClearFilters(NDeckViewScreen screen) =>
        Sessions.TryGetValue(screen, out var session) && ClearFilters(session);

    private static bool ClearFilters(SearchSession session, bool clearSearch = false)
    {
        bool changed = session.CardFilters.Count != 0;
        session.CardFilters.Clear();
        if (clearSearch && (session.Search.Text.Length != 0 || session.AppliedQuery.Length != 0))
        {
            session.Query = "";
            session.Search.Text = "";
            changed = true;
        }
        foreach (var filter in session.Filters)
        {
            if (filter.Mode != FilterMode.None)
            {
                filter.SetMode(FilterMode.None);
                changed = true;
            }
        }
        if (changed)
        {
            session.RefreshCards();
        }
        return changed;
    }

    [HarmonyPrefix]
    [HarmonyPriority(Priority.High)]
    private static void FilterBeforeDisplay(NCardGrid __instance, ref IReadOnlyList<CardModel> __0, PileType __1)
    {
        if (__instance.GetParent() is not NDeckViewScreen screen || !Sessions.TryGetValue(screen, out var session))
        {
            return;
        }

        __0 = UpdateCards(session, __0, __1, __instance.IsShowingUpgrades);
    }

    internal static void InitializeCounts(NDeckViewScreen screen, IReadOnlyList<CardModel> cards, PileType pile,
        bool showUpgrades)
    {
        if (Sessions.TryGetValue(screen, out var session))
        {
            UpdateCards(session, cards, pile, showUpgrades);
        }
    }

    private static IReadOnlyList<CardModel> UpdateCards(SearchSession session, IReadOnlyList<CardModel> cards,
        PileType pile, bool showUpgrades)
    {
        session.Delay.Stop();
        string query = session.Query;
        session.AppliedQuery = query;
        string language = LocManager.Instance.Language;
        bool japanese = language == "jpn";
        bool useEnglishEffects = language is not ("jpn" or "eng");
        var filters = session.Filters;
        bool strikeAvailable = DeckQuickFilters.IsStrikeAvailable(session.Player.Relics, cards);
        bool etherealAvailable = DeckQuickFilters.IsEtherealAvailable(session.Player.Character, cards);
        bool exhaustAvailable = DeckQuickFilters.IsExhaustAvailable(session.Player.Relics, cards);
        var available = filters.Select(filter => filter.CanSelect(strikeAvailable, etherealAvailable, exhaustAvailable)).ToArray();
        var modes = filters.Select((filter, index) => available[index] ? filter.Mode : FilterMode.None).ToArray();
        var deckCounts = new int[filters.Length];
        var resultCounts = new int[filters.Length];
        var candidates = new List<FilterCandidate>(cards.Count);
        session.AppliedFilters.Clear();
        session.PropertyIcons.ResetCounts();
        bool hasKeywords = session.CardFilters.Keys.Any(key => key.Kind == CardFilterKind.Keyword);
        foreach (var card in cards)
        {
            bool matchesName = query.Length == 0 || MatchesName(card.Title, card.Id.Entry, query, japanese);
            var (preview, upgraded) = PreparePreview(card, showUpgrades);
            string? description = !matchesName || !useEnglishEffects || hasKeywords ? RenderDescription(preview, pile, upgraded) : null;
            bool matchesSearch = matchesName || MatchesDescription(description!, query, japanese);
            int cost = DeckSortGroups.GetCostKey(preview);
            session.PropertyIcons.CountDeckCard(cost, preview.Type);

            string effects = DeckQuickFilters.GetEffectText(useEnglishEffects
                ? RenderDescriptionInEnglish(preview, pile, upgraded)
                : description!);
            bool hasCalculatedHits = preview.DynamicVars.ContainsKey("CalculatedHits");
            List<int>? matchingEffects = null;
            List<string>? includedKeywords = null;
            int matchedIncludes = 0;
            bool matchesExcluded = false;
            for (int index = 0; index < filters.Length; index++)
            {
                if (filters[index].Matches(card, effects, hasCalculatedHits))
                {
                    deckCounts[index]++;
                    if (matchesSearch)
                    {
                        (matchingEffects ??= []).Add(index);
                        if (modes[index] == FilterMode.Include)
                        {
                            matchedIncludes++;
                        }
                    }
                    matchesExcluded |= modes[index] == FilterMode.Exclude;
                }
            }
            if (matchesSearch && !matchesExcluded)
            {
                foreach (var filter in session.CardFilters.Values)
                {
                    if (filter.Mode == FilterMode.None || !filter.Matches(card, preview, description, japanese))
                    {
                        continue;
                    }
                    if (filter.Mode == FilterMode.Exclude)
                    {
                        matchesExcluded = true;
                        break;
                    }
                    matchedIncludes++;
                    if (filter.Key.Kind == CardFilterKind.Keyword)
                    {
                        (includedKeywords ??= []).Add(filter.Key.Query);
                    }
                }
            }
            if (matchesSearch && !matchesExcluded)
            {
                candidates.Add(new FilterCandidate(card, cost, preview.Type, matchedIncludes, matchingEffects, includedKeywords));
            }
        }

        for (int index = 0; index < filters.Length; index++)
        {
            available[index] &= deckCounts[index] > 0;
            if (!available[index] && filters[index].Mode != FilterMode.None)
            {
                filters[index].SetMode(FilterMode.None);
            }
        }
        string searchText = query.Length == 0 ? "" : session.Search.Text.Trim();
        string[] included = session.Selections.Where(filter => filter.Mode == FilterMode.Include).Select(filter => filter.Title).ToArray();
        string[] excluded = session.Selections.Where(filter => filter.Mode == FilterMode.Exclude).Select(filter => filter.Title).ToArray();
        session.AppliedHeading = SearchHeading.Create(searchText, included, excluded);
        bool filtering = session.AppliedHeading.Text.Length != 0;
        var results = new List<CardModel>(candidates.Count);
        foreach (var (card, cost, type, matchedIncludes, matchingEffects, keywords) in candidates)
        {
            if (matchedIncludes != included.Length)
            {
                continue;
            }
            results.Add(card);
            session.PropertyIcons.CountResultCard(cost, type);
            List<DeckQuickFilters.Entry>? icons = null;
            if (matchingEffects is not null)
            {
                foreach (int index in matchingEffects)
                {
                    resultCounts[index]++;
                    if (modes[index] == FilterMode.Include)
                    {
                        (icons ??= []).Add(filters[index]);
                    }
                }
            }
            if (icons is not null || keywords is not null)
            {
                session.AppliedFilters[card] = (icons, keywords);
            }
        }
        for (int index = 0; index < filters.Length; index++)
        {
            filters[index].UpdateDisplay(available[index], resultCounts[index], results.Count, filtering);
        }
        session.PropertyIcons.UpdateDisplay(results.Count, filtering);
        session.NoResults.Visible = filtering && results.Count == 0;
        session.BottomLabel.BbcodeEnabled = filtering || session.DefaultBottomBbcode;
        session.BottomLabel.MouseFilter = filtering ? Control.MouseFilterEnum.Stop : session.DefaultBottomMouseFilter;
        string clearHint = japanese ? "ESCか、ここをクリックしてフィルターを解除。" : "Press ESC or click here to clear filters";
        session.BottomLabel.Text = filtering
            ? $"[u]{clearHint}[/u]"
            : session.DefaultBottomText;
        session.FilteredCards = filtering ? results : null;
        return session.FilteredCards ?? cards;
    }

    internal static (string Query, IReadOnlyList<DeckQuickFilters.Entry> Filters, IReadOnlyList<string> Keywords) GetAppliedHighlights(
        NDeckViewScreen screen, CardModel card, CardModel? baseCard)
    {
        if (!Sessions.TryGetValue(screen, out var session))
        {
            return ("", [], []);
        }
        if (!session.AppliedFilters.TryGetValue(card, out var matches) && baseCard is not null)
        {
            session.AppliedFilters.TryGetValue(baseCard, out matches);
        }
        return (session.AppliedQuery, matches.Icons is null ? [] : matches.Icons,
            matches.Keywords is null ? [] : matches.Keywords);
    }

    internal static SearchHeading GetAppliedHeading(NDeckViewScreen screen) =>
        Sessions.TryGetValue(screen, out var session) ? session.AppliedHeading : SearchHeading.Empty;

    internal static IReadOnlyList<CardModel>? GetFilteredCards(NDeckViewScreen screen) =>
        Sessions.TryGetValue(screen, out var session) ? session.FilteredCards : null;

    internal static string? GetNameReading(string cardId) => JapaneseReadings.Value.GetValueOrDefault(cardId);

    private static Dictionary<string, string> LoadReadings(string resourceName)
    {
        using var stream = typeof(DeckSearch).Assembly.GetManifestResourceStream(resourceName)!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }

    private static bool MatchesName(string title, string cardId, string query, bool japanese)
    {
        return Normalize(title).Contains(query, StringComparison.OrdinalIgnoreCase) ||
            (japanese && GetNameReading(cardId)?.Contains(query, StringComparison.OrdinalIgnoreCase) == true);
    }

    private static (CardModel Preview, bool Upgraded) PreparePreview(CardModel card, bool showUpgrades)
    {
        // The grid upgrades a mutable copy and refreshes its preview variables before drawing the card.
        var preview = (CardModel)card.MutableClone();
        bool previewUpgrade = showUpgrades && preview.IsUpgradable;
        if (previewUpgrade)
        {
            preview.UpgradeInternal(false);
        }

        var mode = previewUpgrade ? CardPreviewMode.Upgrade : CardPreviewMode.Normal;
        var vars = preview.DynamicVars;
        vars.ClearPreview();
        preview.UpdateDynamicVarPreview(mode, null, vars);
        if (preview.Enchantment is { } enchantment)
        {
            var enchantmentVars = enchantment.DynamicVars;
            enchantmentVars.ClearPreview();
            preview.UpdateDynamicVarPreview(mode, null, enchantmentVars);
        }
        return (preview, previewUpgrade);
    }

    private static string RenderDescription(CardModel preview, PileType pile, bool upgraded) =>
        upgraded ? preview.GetDescriptionForUpgradePreview() : preview.GetDescriptionForPile(pile, null);

    internal static bool HasDeckBlockEffect(CardModel card, string language)
    {
        var (preview, upgraded) = PreparePreview(card, showUpgrades: false);
        string description = language is "jpn" or "eng"
            ? RenderDescription(preview, PileType.Deck, upgraded)
            : RenderDescriptionInEnglish(preview, PileType.Deck, upgraded);
        return DeckQuickFilters.MatchesBlockEffect(DeckQuickFilters.GetEffectText(description), language == "jpn");
    }

    private static string RenderDescriptionInEnglish(CardModel preview, PileType pile, bool upgraded)
    {
        var localization = LocManager.Instance;
        localization.StartOverridingLanguageAsEnglish();
        try
        {
            return RenderDescription(preview, pile, upgraded);
        }
        finally
        {
            localization.StopOverridingLanguageAsEnglish();
        }
    }

    private static bool MatchesDescription(string description, string query, bool japanese)
    {
        string plainText = Normalize(DescriptionMarkup.Replace(description, ""));
        if (plainText.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (!japanese)
        {
            return false;
        }

        var (readings, terms) = JapaneseTextReadings.Value;
        string reading = terms.Replace(plainText, match => readings[match.Value]);
        return reading.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string text) => NormalizeKana(text).Trim();

    internal static string NormalizeKana(string text)
    {
        var kana = text.Normalize(NormalizationForm.FormKC).ToCharArray();
        for (int index = 0; index < kana.Length; index++)
        {
            if (kana[index] is (>= 'ァ' and <= 'ヶ') or 'ヽ' or 'ヾ')
            {
                kana[index] = (char)(kana[index] - 0x60);
            }
        }
        return new string(kana);
    }

    [HarmonyPatch(typeof(NGame), nameof(NGame._Input))]
    private static class SearchShortcut
    {
        private static bool _capturedEscape;
        private static bool _capturedRightClick;

        [HarmonyPrefix]
        private static bool HandleOutsideRightClick(NGame __instance, InputEvent __0)
        {
            if (__0 is not InputEventMouseButton { ButtonIndex: MouseButton.Right } mouse)
            {
                return true;
            }

            var viewport = __instance.GetViewport();
            if (!mouse.Pressed)
            {
                bool captured = _capturedRightClick;
                _capturedRightClick = false;
                if (captured)
                {
                    viewport.SetInputAsHandled();
                }
                return !captured;
            }

            _capturedRightClick = false;
            if (ActiveScreenContext.Instance.GetCurrentScreen() is not NDeckViewScreen screen ||
                !Sessions.TryGetValue(screen, out var session) || !session.Search.IsVisibleInTree() ||
                session.CardMenu.IsOpen ||
                !DeckSettings.RightClickClearsFilters ||
                IsCardOrFilterUi(viewport.GuiGetHoveredControl(), session) || !ClearFilters(session))
            {
                return true;
            }

            _capturedRightClick = true;
            viewport.SetInputAsHandled();
            return false;
        }

        private static bool IsCardOrFilterUi(Control? hovered, SearchSession session)
        {
            for (Node? target = hovered; target is not null; target = target.GetParent())
            {
                if (target is NCard or NCardHolder || target == session.FilterStrip || target == session.Search ||
                    session.PropertyIcons.Contains(target) ||
                    (target is Button && target.Name == DeckSortGroups.ClearFiltersButtonName))
                {
                    return true;
                }
            }
            return false;
        }

        [HarmonyPrefix]
        private static bool HandleSearchShortcut(NGame __instance, InputEvent __0)
        {
            if (__0 is not InputEventKey { Keycode: Key.Enter or Key.KpEnter or Key.Backspace or Key.Escape } key)
            {
                return true;
            }

            bool escape = key.Keycode == Key.Escape;
            if (escape && (!key.Pressed || key.Echo))
            {
                // A release from the same press can trigger the game's Back action.
                bool captured = _capturedEscape;
                _capturedEscape = captured && key.Pressed;
                if (captured)
                {
                    __instance.GetViewport().SetInputAsHandled();
                }
                return !captured;
            }
            if (escape)
            {
                _capturedEscape = false;
            }

            if (!key.Pressed || key.Echo ||
                key.AltPressed || key.CtrlPressed || key.MetaPressed || key.ShiftPressed ||
                ActiveScreenContext.Instance.GetCurrentScreen() is not NDeckViewScreen screen ||
                !Sessions.TryGetValue(screen, out var session) || !session.Search.IsVisibleInTree())
            {
                return true;
            }

            var viewport = session.Search.GetViewport();
            if (session.CardMenu.IsOpen)
            {
                if (!escape)
                {
                    return true;
                }
                session.CardMenu.Hide();
                _capturedEscape = true;
                viewport.SetInputAsHandled();
                return false;
            }
            var focus = viewport.GuiGetFocusOwner();
            bool reset = escape || key.Keycode == Key.Backspace;
            if ((!escape && focus is (LineEdit or TextEdit)) || (focus is OptionButton option && option.GetPopup().Visible) ||
                (focus is MenuButton menu && (!reset || menu.GetPopup().Visible)))
            {
                return true;
            }

            if (reset)
            {
                if (!ClearFilters(session, clearSearch: escape))
                {
                    return true;
                }
                _capturedEscape |= escape;
            }
            else
            {
                session.Search.GrabFocus();
                session.Search.Edit();
            }
            viewport.SetInputAsHandled();
            return false;
        }
    }

    private readonly record struct FilterCandidate(CardModel Card, int Cost, CardType Type, int MatchedIncludes,
        List<int>? MatchingEffects, List<string>? Keywords);

    private sealed record SearchSession(LineEdit Search, ScrollContainer FilterStrip, Timer Delay, Label NoResults, RichTextLabel BottomLabel,
        DeckQuickFilters.Entry[] Filters, Player Player, Action RefreshCards, DeckCardKeywordMenu CardMenu,
        DeckCardPropertyIcons PropertyIcons)
    {
        public string DefaultBottomText { get; } = BottomLabel.Text;
        public bool DefaultBottomBbcode { get; } = BottomLabel.BbcodeEnabled;
        public Control.MouseFilterEnum DefaultBottomMouseFilter { get; } = BottomLabel.MouseFilter;
        public string Query { get; set; } = "";
        public string AppliedQuery { get; set; } = "";
        public SearchHeading AppliedHeading { get; set; } = SearchHeading.Empty;
        public IReadOnlyList<CardModel>? FilteredCards { get; set; }
        public Dictionary<CardFilterKey, CardMenuFilter> CardFilters { get; } = [];
        public IEnumerable<FilterSelection> Selections => Filters.Cast<FilterSelection>().Concat(CardFilters.Values);
        public Dictionary<CardModel, (List<DeckQuickFilters.Entry>? Icons, List<string>? Keywords)> AppliedFilters { get; } =
            new(ReferenceEqualityComparer.Instance);
    }

    internal enum CardFilterKind { Keyword, Cost, Type, Upgrade }

    internal readonly record struct CardFilterKey(CardFilterKind Kind, int Value, string Query);

    internal readonly record struct CardFilterOption(string Title, CardFilterKind Kind = CardFilterKind.Keyword, int Value = 0)
    {
        public string DisplayTitle => Kind == CardFilterKind.Keyword && Title == "引く" ? "ドロー" : Title;
        public CardFilterKey Key => new(Kind, Value, Kind == CardFilterKind.Keyword ? Normalize(Title).ToUpperInvariant() : "");

        public static CardFilterOption ForCost(int cost)
        {
            string label = new LocString("gameplay_ui", "SORT_COST").GetRawText();
            return new($"{label} {GetCostText(cost)}", CardFilterKind.Cost, cost);
        }

        public static string GetCostText(int cost) =>
            cost == DeckSortGroups.XCostKey ? "X" : cost.ToString(CultureInfo.CurrentCulture);

        public static CardFilterOption ForType(CardType type) =>
            new(type.ToLocString().GetFormattedText(), CardFilterKind.Type, (int)type);
    }

    private sealed class CardMenuFilter(string title, CardFilterKey key) : FilterSelection
    {
        public string Title { get; } = title;
        public CardFilterKey Key { get; } = key;
        public FilterMode Mode { get; private set; }
        public void SetMode(FilterMode mode) => Mode = mode;

        public bool Matches(CardModel card, CardModel preview, string? description, bool japanese) => Key.Kind switch
        {
            CardFilterKind.Cost => DeckSortGroups.GetCostKey(preview) == Key.Value,
            CardFilterKind.Type => (int)preview.Type == Key.Value,
            CardFilterKind.Upgrade => card.IsUpgraded == (Key.Value == 1),
            _ => MatchesName(card.Title, card.Id.Entry, Key.Query, japanese) ||
                MatchesDescription(description!, Key.Query, japanese),
        };
    }

    internal sealed record SearchHeading(string Text, IReadOnlyList<SearchHighlightRange> Exclusions)
    {
        public static SearchHeading Empty { get; } = new("", []);

        public static SearchHeading Create(string query, string[] included, string[] excluded)
        {
            bool andSearch = included.Length + excluded.Length > 1;
            var text = new StringBuilder(query);
            if (included.Length != 0)
            {
                if (text.Length != 0)
                {
                    text.Append(andSearch ? " & " : " + ");
                }
                text.AppendJoin(" & ", included);
            }
            var exclusions = new List<SearchHighlightRange>(excluded.Length);
            foreach (string term in excluded)
            {
                if (text.Length != 0)
                {
                    text.Append(andSearch ? " & " : " | ");
                }
                int start = text.Length;
                text.Append(term);
                exclusions.Add(new SearchHighlightRange(start, text.Length));
            }
            return new SearchHeading(text.ToString(), exclusions);
        }
    }
}
