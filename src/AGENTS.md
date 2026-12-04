# DeckUtil source guidance

Keep a single DeckUtil DLL compatible with both the Steam default branch (`v0.111.1`) and `public-beta` (`v0.114.0`). The Fool's effect filters appear only when the game exposes the relevant effects.

## Sorting, groups, and deck summary

- The in-run deck screen has a sort dropdown. The adjacent arrow button and middle-click switch between ascending and descending order.
- Acquisition order groups the starter deck and cards acquired in each Act. Card type and cost sorts group by their respective values. Each group header shows a count. Click its minus or plus control to collapse or expand the group.
- **Show separators** hides or shows group headers. Hiding the headers reveals collapsed cards. This setting persists across runs.
- Sort order and collapsed groups are saved per run. They are restored when the deck screen reopens or a saved run resumes.
- By default, hold Tab to show the deck summary with cost distribution and card types. In the gear menu, **Deck summary key** changes the key, and **Toggle deck summary visibility** makes each key press show or hide the summary. Both settings persist across game restarts.

## Filters

- The quick filter row sits to the right of the sort controls and scrolls horizontally. Hide effect icons with no matching cards in the deck. A left-click includes the effect and gives its icon a gold outline. A right-click excludes it and marks the icon with a cross.
- By default, clicking another condition replaces the active condition of the same kind (include or exclude). Shift-click adds or removes conditions without replacing the others. All active conditions are combined with AND.
- Each icon shows how many cards would match if its condition were added to the current results. An active icon shows the current result count.
- The cost and card type toolbox can be dragged by its empty space. Save its position on release and restore it after a game restart. The top row shows costs 0–3 plus 4 and X when present in the deck. The bottom row shows card types. Cost labels use class-specific energy icons and follow the upgrade preview. The toolbox and card context menu share selection state.
- While search or filters are active, the results header shows the conditions and matching card count. Separate multiple conditions with `&`. Keep the current sort order and hide acquisition Act, card type, and cost headers.
- Clicking the result header's clear control or pressing Backspace outside the search field clears the filters. Esc clears both the search text and the filters. Right-clicking outside cards and filter controls also clears filters when **Right-click outside to clear filters** is enabled. It defaults to on and persists across runs.

### Effect matching

- Cost changes include effects that change a card's own cost or another card's cost, such as Rocket Punch, and effects that let a card be played for free.
- Enchanted and Upgraded match cards that actually have an enchantment or upgrade.
- The Status filter matches cards that create statuses such as Dazed or Burn, or react to statuses being created or drawn.
- Cho–Wa–Ki and Melody share a filter. Sadness and Joy share another.
- Ethereal appears when the Necrobinder deck contains an Ethereal card other than Ascender's Bane.
- Exhaust is eligible when the deck contains an Ironclad card or the player has Joss Paper.
- The Strike filter icon uses Strike Dummy. It appears when the deck has a Strike and the player has a Strike Dummy relic (including Fake Strike Dummy), or when the deck has both a Strike and Perfected Strike. It matches cards the game treats as Strikes.

## Search and card context menu

- The search box in the right side of the header matches substrings in card names and currently displayed card text, with highlights. Press Enter on the deck screen to focus it. Japanese search also accepts kana readings, such as `ぼうとく` for `冒涜` and `どく` for `毒`. Card text values follow the upgrade preview.
- **Search options** appears beside the search box when the query matches a card or effect name. Card options filter by card ID. Effect options use the same matching rules as quick filters across languages. For the same deck and preview state, selecting the Japanese effect `毒` or `どく` returns the same cards as selecting English `Poison`. Without choosing an option, the query uses substring matching in the current language.
- Right-clicking a card opens options for its cost, type, upgrade state, and terms from its name or effect text. For example, Focus Strike can offer a Strike search and a Focus search. Left-click an option to include it, right-click to exclude it, or hold Shift while clicking to select multiple conditions. Left-click the card itself to open its details.

## Localization

DeckUtil covers all 16 game languages on the default branch and all 17 on `public-beta`, which adds Arabic. The other languages are Japanese, English, Korean, Simplified Chinese, Traditional Chinese, German, Spanish (Spain and Latin America), French, Indonesian, Italian, Polish, Brazilian Portuguese, Russian, Thai, and Turkish.

- To add a locale, copy `assets/localization/eng.json` and name it with the game's language code. Translate values, keeping the keys and placeholders such as `{0}`. Reorder placeholders as needed for the target language.
- Locale files are embedded in the DLL. Missing files and keys fall back to English.
- `search.alias.<effect-id>` optionally adds terms to effect suggestions. Japanese `search.alias.Poison` includes `どく`.
- `search.terms` lists card context menu terms separated by `|`. `search.highlight.<effect-id>` supplies a locale-specific regular expression for highlighting rendered card text when an effect filter is active. Poison, Draw, and Cost Change have localized patterns.

### Search checks after game updates

The earlier compatibility check rendered card text with the numeric values and icons needed for matching. On `v0.111.1` and `v0.114.0`, selecting the Poison, Draw, and Cost Change effect options returned the same card IDs across the supported languages of each branch. Include `DANSE_MACABRE` and `STRIKE_SILENT` as cards that should match none of those three effects.

| Japanese | English | Korean | Expected card IDs |
| --- | --- | --- | --- |
| 毒, どく | Poison | 중독, 독 | `BOUNCING_FLASK`, `DEADLY_POISON` |
| ドロー, 引く | draw cards | 카드 뽑기, 드로우 | `ROCKET_PUNCH`, `SCRAPE`, `SWEEPING_BEAM` |
| コスト変更 | Cost changes | 비용 변경 | `BORROWED_TIME`, `CHRYSALIS`, `ROCKET_PUNCH` |

After a game update, use the same deck and upgrade-preview state to compare the result counts and card IDs for each locale. Then compare those results with the previous game version. Check tags, keywords, and English card text for any cards whose results change.

### Regenerate Japanese readings

The Japanese readings for card names and effect text are embedded in the DLL. Run the generator from the repository root against a local game pack after the relevant text changes.

```sh
python3 -m pip install SudachiPy==0.7.0 SudachiDict-core==20261015
python3 build/generate_japanese_readings.py "/path/to/Slay the Spire 2.pck"
```

Fix incorrect readings with `READING_OVERRIDES` for card names or `TEXT_READING_OVERRIDES` for effect text in the generator.
