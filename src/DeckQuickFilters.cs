using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;

namespace DeckUtil;

internal static class DeckQuickFilters
{
    internal const int ButtonSize = 48;
    private const string EnergyMarker = "⚡";
    private static readonly Color InactiveIconColor = new(0.65f, 0.65f, 0.65f);
    private static readonly Regex EnergyIcon = CreatePattern(
        @"\[img(?:=[^\]]*)?\][^\r\n\[]*_energy_icon\.png\[/img\]");
    private static readonly Regex StarIcon = CreatePattern(
        @"\[img(?:=[^\]]*)?\][^\r\n\[]*/star_icon\.png\[/img\]");
    private const string Amount = @"(?:[+\-−]?[0-9０-９]+|[XＸ])";
    private const string HitCount = @"(?:[2-9]|[1-9][0-9]+|X)";
    private const string EnglishHitCount = @"(?:twice|" + HitCount + @" times)";
    private const string NumberBefore = @"(?:" + Amount + @"[ \t]*)?";
    private const string NumberAfter = @"(?:[ \t]*" + Amount + @")?";
    private const string OrbCount = @"(?:[XＸ][+＋][0-9０-９]+|" + Amount + ")";
    private const string JapaneseStatus = @"火傷|めまい|デブリ|感染|粘液|すす|毒素|虚無|負傷|誘い|決死の逃亡|衰微";
    private const string EnglishStatus = @"burn|dazed|debris|infection|slimed|soot|toxic|void|wound|beckon|frantic escape|wither|status cards?";

    // Stable IDs keep the catalog separate from the order and selection used by a deck.
    internal enum Id
    {
        AreaAttack, MultiHit, Block, Draw, Energy, Vulnerable, Weak, Strike, Enchanted, Exhaust, Strength,
        HpLoss, Discard, Shiv, Sly, Poison, Stars, Forge, Transform, Ethereal, Osty, Summon, Doom, Soul,
        Channel, Status, Melody, Shoot, SadnessJoy, Aim, Upgraded,
    }

    internal enum FilterMode { None, Include, Exclude }

    private static readonly Id[] DefaultOrder =
    {
        Id.Upgraded, Id.Enchanted, Id.AreaAttack, Id.MultiHit, Id.Block, Id.Draw, Id.Energy, Id.Vulnerable, Id.Weak, Id.Strike,
        Id.Exhaust, Id.Strength, Id.HpLoss, Id.Discard, Id.Shiv, Id.Sly, Id.Poison, Id.Stars,
        Id.Forge, Id.Transform, Id.Ethereal, Id.Osty, Id.Summon, Id.Doom, Id.Soul, Id.Channel, Id.Status,
        Id.Melody, Id.Shoot, Id.SadnessJoy, Id.Aim,
    };

    private static readonly Definition BlockFilter = new(Id.Block, "ブロック", "Block", "images/ui/combat/block.png",
        Capture(NumberBefore + "ブロック") + @"(?:を(?:(?:[2-9]|[1-9][0-9]+)回)?(?:得(?:る(?!たび|度|時|とき)|て|、)|与え|付与)|を維持)",
        @"\b(?:gains?|gives?|grants?|provides?|keep)\b[^.!?;,]*?" +
            Capture(NumberBefore + @"\bBlock\b") + @"(?! on your turn,|, deal)");

    private static readonly Definition[] Catalog =
    {
        new(Id.Upgraded, "強化", "Upgraded", "images/atlases/power_atlas.sprites/regen_power.tres", null, null),
        new(Id.Enchanted, "エンチャント", "Enchanted", "images/atlases/relic_atlas.sprites/mystic_lighter.tres", null, null),
        new(Id.AreaAttack, "全体攻撃", "Area attack", "images/atlases/power_atlas.sprites/adaptable_power.tres",
            @"(?:すべて|全て)の敵を攻撃|" + Capture(@"(?:すべて|全て)の敵に") + @"[^。！？]*?" +
                Capture(NumberBefore + "ダメージ") + @"を(?:\s*(?:[0-9]+|X)回)?(?:与|受)",
            Capture(NumberBefore + @"\bdamage\b") + @"[^.!?]*?" + Capture(@"\b(?:all enemies|every enemy)\b") +
                @"|\b(?:hits?|attacks?)\s+(?:all enemies|every enemy)\b"),
        new(Id.MultiHit, "連続攻撃", "Multi-hit", "images/atlases/power_atlas.sprites/sword_sage_power.tres",
            Capture(NumberBefore + @"ダメージを\s*" + HitCount + "回") + @"(?:与|攻撃)|" +
                Capture(HitCount + "回") + @"(?:ダメージを与|攻撃)|(?:同じ効果を|回数分、追加で)繰り返",
            Capture(NumberBefore + @"\bdamage\b") + @"[^.!?]*?" + Capture(@"\b" + EnglishHitCount + @"\b") +
                @"|\bhits?\s+" + EnglishHitCount + @"\b|\brepeat this (?:attack|effect) for each\b"),
        BlockFilter,
        new(Id.Draw, "ドロー", "Draw", "images/atlases/power_atlas.sprites/draw_cards_next_turn_power.tres",
            @"(?:カードを(?:\s*[0-9X]+枚)?|[0-9X]+枚)\s*引(?:く(?!たび|度|とき|時|こと|枚数)|き(?!抜))",
            @"\bdraws?\s+(?:[0-9X]+\s+(?:additional\s+)?|a(?:n additional)?\s+|that many\s+|up to\s+[0-9X]+\s+)?cards?\b(?!\s+(?:you draw|fewer|less))"),
        new(Id.Energy, "エナジー", "Energy", null,
            Capture(NumberBefore + @"(?:⚡+|エナジー)") + @"(?:\s*(?:と[^。！？、を]*?)?)を得(?:る(?!たび|とき|時)|て|、)",
            @"\bgains?\s+(?:(?:an )?additional\s+)?" + Capture(@"⚡+|energy\b")),
        new(Id.Vulnerable, "弱体", "Vulnerable", null, "弱体" + NumberAfter, NumberBefore + @"\bVulnerable\b"),
        new(Id.Weak, "脱力", "Weak", null, "脱力" + NumberAfter, NumberBefore + @"\bWeak\b"),
        new(Id.Strike, "ストライク", "Strike", null, null, null),
        new(Id.Exhaust, "廃棄", "Exhaust", "images/packed/combat_ui/exhaust_pile.png",
            @"(?:" + Amount + @"枚[ \t]*)?廃棄", @"\bexhaust(?:s|ed|ing)?\b" + NumberAfter),
        new(Id.Strength, "筋力", "Strength", "images/atlases/power_atlas.sprites/strength_power.tres",
            "筋力" + NumberAfter, NumberBefore + @"\bstrength\b"),
        new(Id.HpLoss, "HPを失う", "Lose HP", "images/atlases/relic_atlas.sprites/blood_vial.tres",
            @"(?<!最大)HPを[^。！？、を]{0,24}失(?:う|い|っ)",
            @"\b(?:lose|loses|lost|losing)\b[^.!?,]{0,24}?" + Capture(NumberBefore + @"(?<!Max )\bHP\b")),
        new(Id.Discard, "捨てる", "Discard", "images/packed/combat_ui/discard_pile.png",
            @"(?:" + Amount + @"枚[ \t]*)?捨て(?:る|た|て|られ)(?!札)",
            @"\bdiscard(?:s|ed|ing)?\b(?!\s+pile)" + NumberAfter),
        new(Id.Shiv, "ナイフ", "Shiv", "images/atlases/power_atlas.sprites/infinite_blades_power.tres",
            @"ナイフ(?:を?[ \t]*" + Amount + @"枚)?", NumberBefore + @"\bshivs?\b"),
        new(Id.Sly, "スライ", "Sly", "images/atlases/power_atlas.sprites/rebound_power.tres", "スライ", @"\bsly\b"),
        new(Id.Poison, "毒", "Poison", "images/atlases/power_atlas.sprites/poison_power.tres",
            @"毒(?!素)" + NumberAfter, NumberBefore + @"\bpoison(?:ed)?\b"),
        new(Id.Stars, "スター", "Stars", "images/packed/sprite_fonts/star_icon.png",
            NumberBefore + "★+", NumberBefore + "★+"),
        new(Id.Forge, "鍛造", "Forge", "images/atlases/power_atlas.sprites/seeking_edge_power.tres",
            "鍛造" + NumberAfter, @"\bforg(?:e|es|ed|ing)\b" + NumberAfter),
        new(Id.Transform, "変化", "Transform", "images/atlases/relic_atlas.sprites/pandoras_box.tres",
            @"変化(?:させ|する|した)", @"\btransform(?:s|ed|ing)?\b"),
        new(Id.Ethereal, "エセリアル", "Ethereal", "images/atlases/power_atlas.sprites/hex_power.tres",
            "エセリアル", @"\bethereal\b"),
        new(Id.Osty, "オスティ", "Osty", "images/atlases/relic_atlas.sprites/ostys_devotion.tres",
            "オスティ", @"\bosty\b"),
        new(Id.Summon, "召喚", "Summon", "images/atlases/power_atlas.sprites/summon_next_turn_power.tres",
            "召喚" + NumberAfter, @"\bsummon(?:s|ed|ing)?\b" + NumberAfter),
        new(Id.Doom, "破滅", "Doom", "images/atlases/power_atlas.sprites/doom_power.tres",
            "破滅" + NumberAfter, NumberBefore + @"\bdoom\b"),
        new(Id.Soul, "ソウル", "Soul", "images/atlases/relic_atlas.sprites/lost_soul.tres",
            @"ソウル(?:を?[ \t]*" + Amount + @"枚)?", NumberBefore + @"\bsouls?\b"),
        new(Id.Channel, "オーブ", "Orb", "images/orbs/lightning_orb.png",
            @"オーブ(?:スロット)?(?:を?[ \t]*" + OrbCount + @"(?:個|つ|種類|回)?)?"
            + @"|集中力" + NumberAfter
            + @"|(?:" + OrbCount + @"回[ \t]*)?(?:解放|開放)"
            + "|" + Capture(@"(?:ライトニング|フロスト|ダーク|プラズマ|グラス)(?:を?[ \t]*" + Amount + "個?)?")
            + @"[^。！？]{0,32}生成(?:する|し(?=[、。]))",
            @"\bchannels?\b" + NumberAfter + @"(?:[ \t]+(?:frost|lightning|dark|plasma|glass|orbs?)\b)?"
            + @"|\bevok(?:e[sd]?|ing)\b(?:[ \t]+(?:frost|lightning|dark|plasma|glass)\b)?"
            + "|" + NumberBefore + @"\b(?:focus|orbs?(?:[ \t]+slots?|[ \t]+(?:once|twice|" + OrbCount + @"[ \t]+times?))?)\b"),
        new(Id.Status, "状態異常", "Status cards", "images/packed/intents/intent_status_card.png",
            Capture("(?:" + JapaneseStatus + "|状態異常)") + @"(?=" + Capture("を?" + Amount + "枚") + ")?"
            + @"[^。！？、]{0,36}(?:加え|で満た|(?:作成|生成)(?:する(?!たび|時|とき)|し(?=[、。]|$)))"
            + @"|(?:を|から)[^。！？]{0,24}" + Capture("(?:" + JapaneseStatus + ")") + @"に\s*変化させ"
            + "|" + Capture(@"状態異常(?:カード)?") +
                @"を[^。！？、]{0,24}(?:(?:作成|生成|廃棄|プレイ)(?:する|した)|引(?:く|いた)|捨て(?:る|た))\s*(?:たび|時|とき|場合)",
            @"\b(?:(?:add|adds|shuffle|shuffles|fill|fills)\b[^.!?]{0,80}?|transforms?\b[^.!?]{0,80}\binto\s+(?:(?:a|an|one)\s+)?)"
            + Capture(NumberBefore + @"\b(?:" + EnglishStatus + @")\b")
            + @"|\b(?:whenever|when|each time|every time|the first time|if)\b[^.!?,]{0,48}\b(?:creates?|created|draws?|drew|plays?|played|exhausts?|exhausted|discards?|discarded)\b[^.!?,]{0,24}?"
            + Capture(NumberBefore + @"\b(?:status(?: cards?)?|statuses)\b")),
        new(Id.Melody, "チョ・ワー・キ／旋律", "Cho, Wah, Ki & Melody", "images/atlases/relic_atlas.sprites/bone_flute.tres",
            @"旋律|「(?:チョ|ワー|キ)」", @"\bmelod(?:y|ies)\b|[“""'](?:cho|wah|ki)[”""']"),
        new(Id.Shoot, "矢を放つ", "Shoot", "images/packed/fool/arrow.png",
            @"矢を放(?:つ|ち|った)", @"\bshoot(?:s|ing)?\b"),
        new(Id.SadnessJoy, "悲しみ・喜び", "Sadness & Joy", "images/atlases/power_atlas.sprites/haunt_power.tres",
            "悲しみ|喜び", @"\b(?:sadness|joy)\b"),
        new(Id.Aim, "弓力", "Aim", "images/packed/fool/bow.png",
            "弓力" + NumberAfter, NumberBefore + @"\baim\b"),
    };

    public static Entry[] Attach(HBoxContainer row, Font font, bool japanese, string energyIconPath,
        QuickFilterTooltip tooltip, Action refreshCards)
    {
        var entries = new Entry[DefaultOrder.Length];
        for (int index = 0; index < DefaultOrder.Length; index++)
        {
            var definition = Array.Find(Catalog, item => item.Id == DefaultOrder[index])!;
            string label = japanese ? definition.JapaneseTitle : definition.EnglishTitle;
            var (title, icon) = definition.Id switch
            {
                Id.Vulnerable => PowerDisplay(ModelDb.Power<VulnerablePower>()),
                Id.Weak => PowerDisplay(ModelDb.Power<WeakPower>()),
                Id.Energy => (label, GD.Load<Texture2D>(energyIconPath)),
                Id.Strike => (label, ModelDb.Relic<StrikeDummy>().Icon),
                _ => (label, GD.Load<Texture2D>("res://" + definition.IconPath)),
            };
            var textures = QuickFilterIcon.GetTextures(icon);
            var button = new Button
            {
                Name = $"DeckUtil{definition.Id}Filter",
                Icon = textures.Normal,
                AccessibilityName = title,
                Visible = definition.Id is not (Id.Strike or Id.Ethereal or Id.Exhaust),
                ToggleMode = true,
                ExpandIcon = true,
                IconAlignment = HorizontalAlignment.Center,
                SelfModulate = InactiveIconColor,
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
            count.AddThemeFontSizeOverride("font_size", 18);
            count.AddThemeColorOverride("font_color", Colors.White);
            count.AddThemeColorOverride("font_outline_color", new Color(0.06f, 0.08f, 0.10f));
            count.AddThemeConstantOverride("outline_size", 5);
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
            tooltip.Bind(button, title);
            button.AddChild(exclusionMark);
            exclusionMark.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            button.AddChild(count);
            count.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            count.OffsetRight = -3;
            var entry = new Entry(definition.Id, button, count, exclusionMark, title, textures,
                japanese ? definition.Japanese : definition.English);
            button.Toggled += _ => ToggleMode(entry, FilterMode.Include, Input.IsKeyPressed(Key.Shift));
            button.GuiInput += input =>
            {
                if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right } mouse)
                {
                    button.AcceptEvent();
                    if (mouse.Pressed)
                    {
                        ToggleMode(entry, FilterMode.Exclude, mouse.ShiftPressed);
                    }
                }
            };
            entries[index] = entry;
        }
        return entries;

        void ToggleMode(Entry entry, FilterMode mode, bool extendSelection)
        {
            bool hasOther = entries.Any(other => other != entry && other.Mode == mode);
            bool deselect = entry.Mode == mode && (extendSelection || !hasOther);
            if (!extendSelection && hasOther)
            {
                foreach (var other in entries)
                {
                    if (other != entry && other.Mode == mode)
                    {
                        other.SetMode(FilterMode.None);
                    }
                }
            }
            entry.SetMode(deselect ? FilterMode.None : mode);
            refreshCards();
        }
    }

    public static string GetEffectText(string description)
    {
        // Preserve resource glyphs before stripping the remaining formatting and images.
        return DeckSearch.DescriptionMarkup.Replace(description, match => GetEffectIcon(match.Value));
    }

    internal static string GetEffectIcon(string tag) =>
        !tag.StartsWith("[img", StringComparison.OrdinalIgnoreCase) ? "" :
        EnergyIcon.IsMatch(tag) ? EnergyMarker : StarIcon.IsMatch(tag) ? "★" : "";

    internal static bool MatchesBlockEffect(string effectText, bool japanese) =>
        (japanese ? BlockFilter.Japanese : BlockFilter.English)!.IsMatch(effectText);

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

    internal sealed class Entry(Id id, Button button, Label count, Control exclusionMark, string title, QuickFilterIcon.Textures textures,
        Regex? pattern)
    {
        public Button Button { get; } = button;
        public string Title { get; } = title;
        public Id Kind { get; } = id;
        public Regex? Pattern { get; } = pattern;
        public FilterMode Mode { get; private set; }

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
            Id.MultiHit => hasCalculatedHits || Pattern!.IsMatch(description),
            Id.Exhaust => card.Keywords.Contains(CardKeyword.Exhaust) || Pattern!.IsMatch(description),
            Id.Sly => card.Keywords.Contains(CardKeyword.Sly) || Pattern!.IsMatch(description),
            Id.Ethereal => card.Keywords.Contains(CardKeyword.Ethereal) || Pattern!.IsMatch(description),
            Id.Shiv => card.Tags.Contains(CardTag.Shiv) || Pattern!.IsMatch(description),
            Id.Stars => card.BaseStarCost > 0 || card.HasStarCostX || Pattern!.IsMatch(description),
            Id.Osty => card.Tags.Contains(CardTag.OstyAttack) || Pattern!.IsMatch(description),
            Id.Soul => card is Soul || Pattern!.IsMatch(description),
            Id.Melody => card.Tags.Any(tag => tag is CardTag.Cho or CardTag.Wah or CardTag.Ki) || Pattern!.IsMatch(description),
            Id.Shoot => card.Tags.Contains(CardTag.Shoot) || Pattern!.IsMatch(description),
            Id.SadnessJoy => card is Sadness or Joy || Pattern!.IsMatch(description),
            _ => Pattern!.IsMatch(description),
        };

        public void SetMode(FilterMode mode)
        {
            Mode = mode;
            Button.SetPressedNoSignal(mode == FilterMode.Include);
            exclusionMark.Visible = mode == FilterMode.Exclude;
            Button.SelfModulate = mode == FilterMode.None ? InactiveIconColor : Colors.White;
            Button.Icon = mode switch
            {
                FilterMode.Include => textures.Included,
                FilterMode.Exclude => textures.Excluded,
                _ => textures.Normal,
            };
        }

        public void UpdateDisplay(bool available, int deckCount, int searchCount)
        {
            bool visible = deckCount > 0 && available;
            if (!visible && Mode != FilterMode.None)
            {
                SetMode(FilterMode.None);
            }
            Button.Visible = visible;
            count.Text = searchCount.ToString(CultureInfo.InvariantCulture);
            Button.AccessibilityName = Mode == FilterMode.Exclude
                ? $"{(LocManager.Instance.Language == "jpn" ? "除外" : "Exclude")} {Title} ({count.Text})"
                : $"{Title} ({count.Text})";
        }
    }

    private sealed record Definition(Id Id, string JapaneseTitle, string EnglishTitle, string? IconPath,
        string? JapanesePattern, string? EnglishPattern)
    {
        public Regex? Japanese { get; } = JapanesePattern is null ? null : CreatePattern(JapanesePattern);
        public Regex? English { get; } = EnglishPattern is null ? null : CreatePattern(EnglishPattern);
    }
}
