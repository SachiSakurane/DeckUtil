# DeckUtil

DeckUtil adds search, filters, sorting, and an at-a-glance deck summary to the in-run deck screen in Slay the Spire 2.

- Search card names and effects, with highlighted matches and Japanese reading support.
- Combine filters for effects, card types, and costs, with live result counts.
- Sort and group cards, or hold Tab to see the deck's cost distribution and card types.

The same DeckUtil DLL supports the Steam default branch (`v0.111.1`) and `public-beta` (`v0.114.0`). The UI follows the game's language, including Arabic on `public-beta`.

## Install

For a manual install, put `DeckUtil.dll` and `DeckUtil.json` together in a `DeckUtil` subfolder under the game's mods directory.

| Platform | Mods directory relative to the Steam game folder |
| --- | --- |
| Windows and Linux (including Steam Deck) | `mods/` |
| macOS | `SlayTheSpire2.app/Contents/MacOS/mods/` |

Start the game and enable mod loading. Check that DeckUtil appears in the mod list and that the game log contains `[DeckUtil] Initialized.`

## Build and package

Install the .NET 9 SDK and the Steam version of Slay the Spire 2. The build uses game assemblies from the local installation and produces a DLL for Windows, macOS, and Linux.

```sh
dotnet build -c Release
```

The build looks for the standard Steam library. For a custom library, pass `"-p:Sts2GameDir=/path/to/Slay the Spire 2"`. Use `Sts2DataDir` to point directly to the directory containing `sts2.dll`.

With the game closed, run `dotnet build -c Release -t:InstallMod` to copy the mod into the local game installation. To override the destination, set `Sts2ModsDir` to the parent mods directory.

Run `dotnet build -c Release -t:PackMod` to create `bin/Release/net9.0/DeckUtil.zip` with the DLL, manifest, and license. Release builds disable debug symbols so the distributed DLL does not contain a build-machine PDB path.

See [src/AGENTS.md](src/AGENTS.md) for feature behavior, localization maintenance, and compatibility checks.

## License

[Boost Software License 1.0 (BSL-1.0)](LICENSE).
