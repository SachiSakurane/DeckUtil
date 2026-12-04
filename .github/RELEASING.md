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

## Deploy to Steam Workshop

Publishing a stable GitHub Release with `DeckUtil.zip` runs the Steam Workshop workflow on GitHub-hosted Ubuntu. The workflow downloads that release's ZIP, verifies its SHA-256 and tagged manifest, then submits its contents to Workshop item `3850541499` with Valve SteamCMD. The Workshop item's visibility and listing metadata are managed in Steam.

Configure the GitHub Actions environment named `steam-workshop` once:

1. Sign in to a separate SteamCMD installation with the Steam account that owns the Workshop item. Complete any Steam Guard challenge there. Verify that a new SteamCMD invocation can log in with the account name alone.
2. Add `STEAM_USERNAME` with that account's login name and `STEAM_CONFIG_VDF` with the raw contents of the authenticated SteamCMD installation's `config/config.vdf` as environment secrets. For example, pass the file via stdin with `gh secret set STEAM_CONFIG_VDF --env steam-workshop < /path/to/steamcmd/config/config.vdf`.
3. On GitHub, run **Deploy DeckUtil to Steam Workshop** from `main` with a published tag and the upload option off to check the package. With the option on, it retries the Steam submission for that tag.

The GitHub Release remains published if Steam rejects the upload. If Steam Guard asks for a new authorization, refresh the SteamCMD session and replace the environment secret before retrying. Steam moderation can delay visibility after the workflow reports a successful submission.

[Valve's SteamCMD Workshop documentation](https://partner.steamgames.com/doc/features/workshop/implementation#SteamCmd) lists the accepted VDF fields. [The SteamCMD session setup example](https://github.com/m00nl1ght-dev/steam-workshop-deploy#configuration) describes reusing a previously authorized session in Actions.
