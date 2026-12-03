using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;

namespace DeckUtil;

internal static class DeckQuickFilters
{
    internal const int ButtonSize = 52;
    private const string EnergyMarker = "⚡";
    private static readonly Regex EnergyIcon = CreatePattern(
        @"\[img(?:=[^\]]*)?\][^\r\n\[]*_energy_icon\.png\[/img\]");
    private static readonly Regex StarIcon = CreatePattern(
        @"\[img(?:=[^\]]*)?\][^\r\n\[]*/star_icon\.png\[/img\]");
    private const string Amount = @"(?:[+\-−]?[0-9０-９]+|[XＸ])";
    private const string HitCount = @"(?:[2-9]|[1-9][0-9]+|X)";
    private const string EnglishHitCount = @"(?:twice|" + HitCount + @" times)";
    private const string NumberBefore = @"(?:" + Amount + @"[ \t]*)?";
    private const string NumberAfter = @"(?:[ \t]*" + Amount + @")?";
    private const string CostAmount = @"(?:" + Amount + @"[ \t]*⚡*|⚡+)";
    private const string OrbCount = @"(?:[XＸ][+＋][0-9０-９]+|" + Amount + ")";
    private const string JapaneseStatus = @"火傷|めまい|デブリ|感染|粘液|すす|毒素|虚無|負傷|誘い|決死の逃亡|衰微";
    private const string EnglishStatus = @"burn|dazed|debris|infection|slimed|soot|toxic|void|wound|beckon|frantic escape|wither|status cards?";

    private static readonly HashSet<CardTag> MelodyTags = Enum.GetValues<CardTag>()
        .Where(tag => tag.ToString() is "Cho" or "Wah" or "Ki").ToHashSet();
    private static readonly CardTag? ShootTag = Enum.TryParse<CardTag>("Shoot", out var shootTag) ? shootTag : null;

    // Stable IDs keep the catalog separate from the order and selection used by a deck.
    internal enum Id
    {
        AreaAttack, MultiHit, Block, Draw, Energy, Vulnerable, Weak, Strike, Enchanted, Exhaust, Strength,
        HpLoss, Discard, Shiv, Sly, Poison, Stars, Forge, Transform, Ethereal, Osty, Summon, Doom, Soul,
        Channel, Status, Melody, Shoot, SadnessJoy, Aim, Upgraded, CostChange,
    }

    internal enum FilterMode { None, Include, Exclude }

    private static readonly Id[] DefaultOrder =
    {
        Id.Upgraded, Id.Enchanted, Id.AreaAttack, Id.MultiHit, Id.Block, Id.Draw, Id.Energy, Id.CostChange, Id.Vulnerable, Id.Weak, Id.Strike,
        Id.Exhaust, Id.Strength, Id.HpLoss, Id.Discard, Id.Shiv, Id.Sly, Id.Poison, Id.Stars,
        Id.Forge, Id.Transform, Id.Ethereal, Id.Osty, Id.Summon, Id.Doom, Id.Soul, Id.Channel, Id.Status,
        Id.Melody, Id.Shoot, Id.SadnessJoy, Id.Aim,
    };

    private static readonly Definition BlockFilter = new(Id.Block, "images/ui/combat/block.png",
        Capture(NumberBefore + "ブロック") + @"(?:を(?:(?:[2-9]|[1-9][0-9]+)回)?(?:得(?:る(?!たび|度|時|とき)|て|、)|与え|付与)|を維持)",
        @"\b(?:gains?|gives?|grants?|provides?|keep)\b[^.!?;,]*?" +
            Capture(NumberBefore + @"\bBlock\b") + @"(?! on your turn,|, deal)");

    private static readonly Definition[] Catalog =
    {
        new(Id.Upgraded, "images/atlases/power_atlas.sprites/regen_power.tres", null, null),
        new(Id.Enchanted, "images/atlases/relic_atlas.sprites/mystic_lighter.tres", null, null),
        new(Id.AreaAttack, "images/atlases/power_atlas.sprites/adaptable_power.tres",
            @"(?:すべて|全て)の敵を攻撃|" + Capture(@"(?:すべて|全て)の敵に") + @"[^。！？]*?" +
                Capture(NumberBefore + "ダメージ") + @"を(?:\s*(?:[0-9]+|X)回)?(?:与|受)",
            Capture(NumberBefore + @"\bdamage\b") + @"[^.!?]*?" + Capture(@"\b(?:all enemies|every enemy)\b") +
                @"|\b(?:hits?|attacks?)\s+(?:all enemies|every enemy)\b"),
        new(Id.MultiHit, "images/atlases/power_atlas.sprites/sword_sage_power.tres",
            Capture(NumberBefore + @"ダメージを\s*" + HitCount + "回") + @"(?:与|攻撃)|" +
                Capture(HitCount + "回") + @"(?:ダメージを与|攻撃)|(?:同じ効果を|回数分、追加で)繰り返",
            Capture(NumberBefore + @"\bdamage\b") + @"[^.!?]*?" + Capture(@"\b" + EnglishHitCount + @"\b") +
                @"|\bhits?\s+" + EnglishHitCount + @"\b|\brepeat this (?:attack|effect) for each\b"),
        BlockFilter,
        new(Id.Draw, "images/atlases/power_atlas.sprites/draw_cards_next_turn_power.tres",
            @"(?:カードを(?:\s*[0-9X]+枚)?|[0-9X]+枚)\s*引(?:く(?!たび|度|とき|時|こと|枚数)|き(?!抜))",
            @"\bdraws?\s+(?:[0-9X]+\s+(?:additional\s+)?|a(?:n additional)?\s+|that many\s+|up to\s+[0-9X]+\s+)?cards?\b(?!\s+(?:you draw|fewer|less))"),
        new(Id.Energy, null,
            Capture(NumberBefore + @"(?:⚡+|エナジー)") + @"(?:\s*(?:と[^。！？、を]*?)?)を得(?:る(?!たび|とき|時)|て|、)",
            @"\bgains?\s+(?:(?:an )?additional\s+)?" + Capture(@"⚡+|energy\b")),
        new(Id.CostChange, "images/atlases/power_atlas.sprites/energy_next_turn_power.tres",
            @"コスト[がはを](?:、[^。！？\r\n、]{0,24}まで)?[ \t]*" + CostAmount +
                @"[ \t]*(?:(?:に|まで)?(?:減少(?:する)?|増加(?:する)?|減らす|増やす|減る|増える)|に(?:なる|する))"
            + @"|コスト[がは][ \t]*" + CostAmount + @"(?=[ \t]*(?:[。！？\r\n]|$))"
            + @"|コストを支払わず(?:に)?プレイ",
            @"\b(?:reduce|lower|increase|set)\b[^\r\n.!?;]{0,40}?\bcosts?(?:[ \t]+of\b[^\r\n.!?;]{1,48}?)?[ \t]+(?:by|to)[ \t]+" + CostAmount
            + @"|\bcosts?[ \t]+(?:an[ \t]+(?:additional|extra)[ \t]+" + CostAmount + "|" +
                CostAmount + @"[ \t]*(?:less|more)\b)"
            + @"|(?<!\bnot )(?<!\bthat )(?<!\bwhich )\bcosts?[ \t]+0[ \t]*⚡+(?![ \t]+or\b)"
            + @"|\b(?:free[ \t]+to[ \t]+play|(?:play|played)[ \t]+(?:(?:it|them)[ \t]+)?for[ \t]+free)\b"),
        new(Id.Vulnerable, null, "弱体" + NumberAfter, NumberBefore + @"\bVulnerable\b"),
        new(Id.Weak, null, "脱力" + NumberAfter, NumberBefore + @"\bWeak\b"),
        new(Id.Strike, null, null, null),
        new(Id.Exhaust, "images/packed/combat_ui/exhaust_pile.png",
            @"(?:" + Amount + @"枚[ \t]*)?廃棄", @"\bexhaust(?:s|ed|ing)?\b" + NumberAfter),
        new(Id.Strength, "images/atlases/power_atlas.sprites/strength_power.tres",
            "筋力" + NumberAfter, NumberBefore + @"\bstrength\b"),
        new(Id.HpLoss, "images/atlases/relic_atlas.sprites/blood_vial.tres",
            @"(?<!最大)HPを[^。！？、を]{0,24}失(?:う|い|っ)",
            @"\b(?:lose|loses|lost|losing)\b[^.!?,]{0,24}?" + Capture(NumberBefore + @"(?<!Max )\bHP\b")),
        new(Id.Discard, "images/packed/combat_ui/discard_pile.png",
            @"(?:" + Amount + @"枚[ \t]*)?捨て(?:る|た|て|られ)(?!札)",
            @"\bdiscard(?:s|ed|ing)?\b(?!\s+pile)" + NumberAfter),
        new(Id.Shiv, "images/atlases/power_atlas.sprites/infinite_blades_power.tres",
            @"ナイフ(?:を?[ \t]*" + Amount + @"枚)?", NumberBefore + @"\bshivs?\b"),
        new(Id.Sly, "images/atlases/power_atlas.sprites/rebound_power.tres", "スライ", @"\bsly\b"),
        new(Id.Poison, "images/atlases/power_atlas.sprites/poison_power.tres",
            @"毒(?!素)" + NumberAfter, NumberBefore + @"\bpoison(?:ed)?\b"),
        new(Id.Stars, "images/packed/sprite_fonts/star_icon.png",
            NumberBefore + "★+", NumberBefore + "★+"),
        new(Id.Forge, "images/atlases/power_atlas.sprites/seeking_edge_power.tres",
            "鍛造" + NumberAfter, @"\bforg(?:e|es|ed|ing)\b" + NumberAfter),
        new(Id.Transform, "images/atlases/relic_atlas.sprites/pandoras_box.tres",
            @"変化(?:させ|する|した)", @"\btransform(?:s|ed|ing)?\b"),
        new(Id.Ethereal, "images/atlases/power_atlas.sprites/hex_power.tres",
            "エセリアル", @"\bethereal\b"),
        new(Id.Osty, "images/atlases/relic_atlas.sprites/ostys_devotion.tres",
            "オスティ", @"\bosty\b"),
        new(Id.Summon, "images/atlases/power_atlas.sprites/summon_next_turn_power.tres",
            "召喚" + NumberAfter, @"\bsummon(?:s|ed|ing)?\b" + NumberAfter),
        new(Id.Doom, "images/atlases/power_atlas.sprites/doom_power.tres",
            "破滅" + NumberAfter, NumberBefore + @"\bdoom\b"),
        new(Id.Soul, "images/atlases/relic_atlas.sprites/lost_soul.tres",
            @"ソウル(?:を?[ \t]*" + Amount + @"枚)?", NumberBefore + @"\bsouls?\b"),
        new(Id.Channel, "images/orbs/lightning_orb.png",
            @"オーブ(?:スロット)?(?:を?[ \t]*" + OrbCount + @"(?:個|つ|種類|回)?)?"
            + @"|集中力" + NumberAfter
            + @"|(?:" + OrbCount + @"回[ \t]*)?(?:解放|開放)"
            + "|" + Capture(@"(?:ライトニング|フロスト|ダーク|プラズマ|グラス)(?:を?[ \t]*" + Amount + "個?)?")
            + @"[^。！？]{0,32}生成(?:する|し(?=[、。]))",
            @"\bchannels?\b" + NumberAfter + @"(?:[ \t]+(?:frost|lightning|dark|plasma|glass|orbs?)\b)?"
            + @"|\bevok(?:e[sd]?|ing)\b(?:[ \t]+(?:frost|lightning|dark|plasma|glass)\b)?"
            + "|" + NumberBefore + @"\b(?:focus|orbs?(?:[ \t]+slots?|[ \t]+(?:once|twice|" + OrbCount + @"[ \t]+times?))?)\b"),
        new(Id.Status, "images/packed/intents/intent_status_card.png",
            Capture("(?:" + JapaneseStatus + "|状態異常)") + @"(?=" + Capture("を?" + Amount + "枚") + ")?"
            + @"[^。！？、]{0,36}(?:加え|で満た|(?:作成|生成)(?:する(?!たび|時|とき)|し(?=[、。]|$)))"
            + @"|(?:を|から)[^。！？]{0,24}" + Capture("(?:" + JapaneseStatus + ")") + @"に\s*変化させ"
            + "|" + Capture(@"状態異常(?:カード)?") +
                @"を[^。！？、]{0,24}(?:(?:作成|生成|廃棄|プレイ)(?:する|した)|引(?:く|いた)|捨て(?:る|た))\s*(?:たび|時|とき|場合)",
            @"\b(?:(?:add|adds|shuffle|shuffles|fill|fills)\b[^.!?]{0,80}?|transforms?\b[^.!?]{0,80}\binto\s+(?:(?:a|an|one)\s+)?)"
            + Capture(NumberBefore + @"\b(?:" + EnglishStatus + @")\b")
            + @"|\b(?:whenever|when|each time|every time|the first time|if)\b[^.!?,]{0,48}\b(?:creates?|created|draws?|drew|plays?|played|exhausts?|exhausted|discards?|discarded)\b[^.!?,]{0,24}?"
            + Capture(NumberBefore + @"\b(?:status(?: cards?)?|statuses)\b")),
        new(Id.Melody, "images/atlases/relic_atlas.sprites/bone_flute.tres",
            @"旋律|「(?:チョ|ワー|キ)」", @"\bmelod(?:y|ies)\b|[“""'](?:cho|wah|ki)[”""']"),
        new(Id.Shoot, "images/packed/fool/arrow.png",
            @"矢を放(?:つ|ち|った)", @"\bshoot(?:s|ing)?\b"),
        new(Id.SadnessJoy, "images/atlases/power_atlas.sprites/haunt_power.tres",
            "悲しみ|喜び", @"\b(?:sadness|joy)\b"),
        new(Id.Aim, "images/packed/fool/bow.png",
            "弓力" + NumberAfter, NumberBefore + @"\baim\b"),
    };

    public static Entry[] Attach(HBoxContainer row, Font font, string energyIconPath,
        QuickFilterTooltip tooltip, Action<Entry, FilterMode, bool> toggleFilter)
    {
        var entries = new List<Entry>(DefaultOrder.Length);
        foreach (var id in DefaultOrder.Where(IsAvailableInGame))
        {
            var definition = Array.Find(Catalog, item => item.Id == id)!;
            string label = DeckText.Get($"filters.{definition.Id}");
            var (title, icon) = definition.Id switch
            {
                Id.Vulnerable => PowerDisplay(ModelDb.Power<VulnerablePower>()),
                Id.Weak => PowerDisplay(ModelDb.Power<WeakPower>()),
                Id.Energy => (label, GD.Load<Texture2D>(energyIconPath)),
                Id.Strike => (label, ModelDb.Relic<StrikeDummy>().Icon),
                _ => (label, GD.Load<Texture2D>("res://" + definition.IconPath)),
            };
            var control = AddButton(row, font, tooltip, $"DeckUtil{definition.Id}Filter", title, icon,
                visible: definition.Id is not (Id.Strike or Id.Ethereal or Id.Exhaust));
            var entry = new Entry(definition.Id, control, definition.English, definition.Japanese);
            control.Bind((mode, extend) => toggleFilter(entry, mode, extend));
            entries.Add(entry);
        }
        return entries.ToArray();
    }

    internal static FilterButton AddButton(HBoxContainer row, Font font, QuickFilterTooltip? tooltip, string name,
        string title, Texture2D icon, bool visible, string? glyph = null, Color? tint = null)
    {
        var textures = QuickFilterIcon.GetTextures(icon, tint);
        var button = new Button
        {
            Name = name,
            Icon = textures.Normal,
            AccessibilityName = title,
            Visible = visible,
            ToggleMode = true,
            ExpandIcon = true,
            IconAlignment = HorizontalAlignment.Center,
            CustomMinimumSize = new Vector2(ButtonSize, ButtonSize),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        button.AddThemeConstantOverride("icon_max_width", 42);
        var transparent = new StyleBoxEmpty();
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" })
        {
            button.AddThemeStyleboxOverride(state, transparent);
        }
        button.AddThemeColorOverride("icon_focus_color", new Color(1.15f, 1.15f, 1.15f));
        var count = new Label
        {
            Name = "CardCount",
            Text = "0",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        count.AddThemeFontOverride("font", font);
        count.AddThemeFontSizeOverride("font_size", 22);
        count.AddThemeColorOverride("font_color", Colors.White);
        count.AddThemeColorOverride("font_outline_color", new Color("050609"));
        count.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.33f));
        count.AddThemeConstantOverride("outline_size", 6);
        count.AddThemeConstantOverride("shadow_outline_size", 6);
        count.AddThemeConstantOverride("shadow_offset_x", 1);
        count.AddThemeConstantOverride("shadow_offset_y", 2);
        var exclusionMark = new Control
        {
            Name = "ExcludedMark",
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        exclusionMark.Draw += () =>
        {
            var center = exclusionMark.Size * 0.5f;
            var down = new Vector2(12, 12);
            var up = new Vector2(12, -12);
            var outline = new Color("401a1a");
            var color = new Color("ff7771");
            exclusionMark.DrawLine(center - down, center + down, outline, 6, true);
            exclusionMark.DrawLine(center - up, center + up, outline, 6, true);
            exclusionMark.DrawLine(center - down, center + down, color, 3, true);
            exclusionMark.DrawLine(center - up, center + up, color, 3, true);
        };
        exclusionMark.Resized += exclusionMark.QueueRedraw;
        row.AddChild(button);
        if (tooltip is null)
        {
            button.TooltipText = title;
        }
        else
        {
            tooltip.Bind(button, title);
        }
        if (glyph is not null)
        {
            var value = new Label
            {
                Text = glyph,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            value.AddThemeFontOverride("font", font);
            value.AddThemeFontSizeOverride("font_size", 24);
            value.AddThemeColorOverride("font_color", Colors.White);
            value.AddThemeColorOverride("font_outline_color", new Color(0.06f, 0.08f, 0.10f));
            value.AddThemeConstantOverride("outline_size", 5);
            button.AddChild(value);
            value.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }
        button.AddChild(exclusionMark);
        exclusionMark.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        button.AddChild(count);
        count.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        count.OffsetRight = -2;
        count.OffsetBottom = 2;
        return new FilterButton(button, count, exclusionMark, title, textures);
    }

    public static string GetEffectText(string description)
    {
        // Preserve resource glyphs before stripping the remaining formatting and images.
        return DeckSearch.DescriptionMarkup.Replace(description, match => GetEffectIcon(match.Value));
    }

    internal static IEnumerable<string> GetSearchTitles(string language) =>
        Catalog.Where(definition => IsAvailableInGame(definition.Id))
            .Select(definition => DeckText.Get($"filters.{definition.Id}", language));

    private static bool IsAvailableInGame(Id id) =>
        ShootTag.HasValue || id is not (Id.Melody or Id.Shoot or Id.SadnessJoy or Id.Aim);

    internal static string GetEffectIcon(string tag) =>
        !tag.StartsWith("[img", StringComparison.OrdinalIgnoreCase) ? "" :
        EnergyIcon.IsMatch(tag) ? EnergyMarker : StarIcon.IsMatch(tag) ? "★" : "";

    internal static bool MatchesBlockEffect(string effectText) => BlockFilter.English!.IsMatch(effectText);

    public static bool IsStrikeAvailable(IReadOnlyList<RelicModel> relics, IReadOnlyList<CardModel> cards) =>
        relics.Any(relic => relic is StrikeDummy or FakeStrikeDummy) || cards.Any(card => card is PerfectedStrike);

    public static bool IsEtherealAvailable(CharacterModel character, IReadOnlyList<CardModel> cards) =>
        character is Necrobinder && cards.Any(card => card is not AscendersBane && card.Keywords.Contains(CardKeyword.Ethereal));

    public static bool IsExhaustAvailable(IReadOnlyList<RelicModel> relics, IReadOnlyList<CardModel> cards) =>
        relics.Any(relic => relic is JossPaper) || cards.Any(card => card.Pool is IroncladCardPool);

    private static Regex CreatePattern(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Capture(string pattern) => "(?<highlight>" + pattern + ")";

    private static (string, Texture2D) PowerDisplay(PowerModel power) => (power.Title.GetRawText(), power.Icon);

    internal interface Selection
    {
        string Title { get; }
        FilterMode Mode { get; }
        void SetMode(FilterMode mode);
    }

    internal sealed class Entry(Id id, FilterButton control, Regex? englishPattern, Regex? japanesePattern)
        : Selection
    {
        private Dictionary<string, Regex>? _localizedHighlights;

        public Button Button => control.Button;
        public string Title => control.Title;
        public Id Kind { get; } = id;
        internal Regex? GetHighlightPattern(string language) => language switch
        {
            "eng" => englishPattern,
            "jpn" => japanesePattern,
            _ => GetLocalizedHighlight(language),
        };

        private Regex GetLocalizedHighlight(string language)
        {
            var patterns = _localizedHighlights ??= new();
            if (!patterns.TryGetValue(language, out var pattern))
            {
                string localized = DeckText.Find($"search.highlight.{Kind}", language) ??
                    DeckText.GetKeywordPattern(DeckText.Get($"filters.{Kind}", language), language);
                // The game uses English per card when its localized description is missing.
                pattern = CreatePattern(englishPattern is null ? localized : $"(?:{localized})|(?:{englishPattern})");
                patterns.Add(language, pattern);
            }
            return pattern;
        }
        public FilterMode Mode => control.Mode;

        public void SetMode(FilterMode mode) => control.SetMode(mode);

        public bool CanSelect(bool strikeAvailable, bool etherealAvailable, bool exhaustAvailable) => Kind switch
        {
            Id.Strike => strikeAvailable,
            Id.Ethereal => etherealAvailable,
            Id.Exhaust => exhaustAvailable,
            _ => true,
        };

        public bool Matches(CardModel card, string description, bool hasCalculatedHits) => Kind switch
        {
            Id.Strike => card.Tags.Contains(CardTag.Strike),
            Id.Enchanted => card.Enchantment is not null,
            Id.Upgraded => card.IsUpgraded,
            Id.MultiHit => hasCalculatedHits || englishPattern!.IsMatch(description),
            Id.Exhaust => card.Keywords.Contains(CardKeyword.Exhaust) || englishPattern!.IsMatch(description),
            Id.Sly => card.Keywords.Contains(CardKeyword.Sly) || englishPattern!.IsMatch(description),
            Id.Ethereal => card.Keywords.Contains(CardKeyword.Ethereal) || englishPattern!.IsMatch(description),
            Id.Shiv => card.Tags.Contains(CardTag.Shiv) || englishPattern!.IsMatch(description),
            Id.Stars => card.BaseStarCost > 0 || card.HasStarCostX || englishPattern!.IsMatch(description),
            Id.Osty => card.Tags.Contains(CardTag.OstyAttack) || englishPattern!.IsMatch(description),
            Id.Soul => card is Soul || englishPattern!.IsMatch(description),
            Id.Melody => card.Tags.Any(MelodyTags.Contains) || englishPattern!.IsMatch(description),
            Id.Shoot => (ShootTag is { } tag && card.Tags.Contains(tag)) || englishPattern!.IsMatch(description),
            Id.SadnessJoy => card.Id.Entry is "SADNESS" or "JOY" || englishPattern!.IsMatch(description),
            _ => englishPattern!.IsMatch(description),
        };

        public void UpdateDisplay(bool visible, int matchingResults, int totalResults, bool filtering) =>
            control.UpdateDisplay(visible, matchingResults, totalResults, filtering);
    }

    internal sealed class FilterButton(Button button, Label count, Control exclusionMark, string title, QuickFilterIcon.Textures textures)
    {
        public Button Button { get; } = button;
        public string Title { get; } = title;
        public FilterMode Mode { get; private set; }

        public void Bind(Action<FilterMode, bool> toggleFilter)
        {
            Button.Toggled += _ => toggleFilter(FilterMode.Include, Input.IsKeyPressed(Key.Shift));
            Button.GuiInput += input =>
            {
                if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right } mouse)
                {
                    Button.AcceptEvent();
                    if (mouse.Pressed)
                    {
                        toggleFilter(FilterMode.Exclude, mouse.ShiftPressed);
                    }
                }
            };
        }

        public void SetMode(FilterMode mode)
        {
            Mode = mode;
            Button.SetPressedNoSignal(mode == FilterMode.Include);
            exclusionMark.Visible = mode == FilterMode.Exclude;
        }

        public void UpdateDisplay(bool visible, int matchingResults, int totalResults, bool filtering)
        {
            Button.Visible = visible;
            Button.Icon = Mode switch
            {
                FilterMode.Include => textures.Included,
                FilterMode.Exclude => textures.Excluded,
                _ when filtering => textures.Grayscale,
                _ => textures.Normal,
            };
            int countToDisplay = Mode == FilterMode.None ? matchingResults : totalResults;
            count.Text = countToDisplay.ToString(CultureInfo.InvariantCulture);
            Button.AccessibilityName = DeckText.Format(
                Mode == FilterMode.Exclude ? "filters.excludedCount" : "filters.count", Title, count.Text);
        }
    }

    private sealed record Definition(Id Id, string? IconPath,
        string? JapanesePattern, string? EnglishPattern)
    {
        public Regex? Japanese { get; } = JapanesePattern is null ? null : CreatePattern(JapanesePattern);
        public Regex? English { get; } = EnglishPattern is null ? null : CreatePattern(EnglishPattern);
    }
}
