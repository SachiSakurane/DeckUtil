# Releasing DeckUtil

The **Publish DeckUtil release** workflow validates a draft release and publishes it when requested. Build the package locally with Slay the Spire 2 installed. This keeps the game assemblies out of the repository and the release ZIP.

1. Update the version in `DeckUtil.json` and commit the release source. Build from that commit with `dotnet build -c Release -t:PackMod`. The package is `bin/Release/net9.0/DeckUtil.zip`.
2. Push the matching tag and create a draft release with the ZIP attached. For version 0.1.0, run the following from the release commit.

   ```sh
   git tag v0.1.0
   git push origin v0.1.0
   gh release create v0.1.0 bin/Release/net9.0/DeckUtil.zip --verify-tag --draft --generate-notes
   ```

3. On GitHub, open **Actions → Publish DeckUtil release → Run workflow** and enter the tag. Leave the publish option off to check the draft without publishing it. Keep the draft and its asset unchanged while a run is in progress.
4. Run it with the publish option on when ready. The workflow checks that the tag and draft exist and that the ZIP contains only the mod DLL, the manifest, and the license. It also compares the manifest and license against the tagged source before publishing.

For a Steam Workshop release, extract the same ZIP into the official uploader workspace's `content/` directory and submit it using the [Mega Crit uploader](https://github.com/megacrit/sts2-mod-uploader).
