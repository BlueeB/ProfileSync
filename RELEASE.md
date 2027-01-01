**One download for both roles.** Install the same ZIP on each PC. Switch between hosting and joining through the SPT Launcher without changing DLLs. Both components use the same GUID (`org.profilesync.spt`).

## Install ProfileSync 0.7.7

Close the game and server. Back up your SPT_Runtime/user directory. Extract `ProfileSync-0.7.7-Universal.zip` into your SPT root folder on each PC. Merge both folders. Replace the matching DLLs when updating. Keep existing profiles, keys and settings.

- Server component — SPT_Runtime/user/mods/ProfileSync/ProfileSync.Server.dll
- Game component — BepInEx/plugins/ProfileSync/ProfileSync.Client.dll

A server-only installation uses just the server component. A dedicated FIKA headless worker needs neither component. Allow the game plugin in the FIKA mod policy. No external sync service, extra executable or launcher replacement is required.

## First connection

Connect to the host in the SPT Launcher. Hover over the **puzzle piece below SIC** and select a page under **Mod Pages**. Both pages open in your browser.

- **ProfileSync Host** — Sign in as admin, select your LAN or VPN address and click **Generate pairing code**. Share a separate code privately with each client.
- **ProfileSync Client** — Enter the code, choose whether to import a save and click **Copy game link**. Launch the character and select **Connect from clipboard**.

You can close both tabs after pairing. New characters, manual imports and conflict resolutions that replace the host save require host approval in **ProfileSync Host** within 90 seconds. Routine updates with a shared sync history can proceed automatically when the host copy is unchanged.

[View setup screenshots](https://github.com/BlueeB/ProfileSync#screenshots)

## Switching roles

- **Host or play solo** — Start your own server and select its local IPv4 address in the launcher. SPT saves your own character locally. Use the host admin page to pair incoming clients.
- **Join another host** — Finish saving, close the game and stop your own server. Choose the remote host in the launcher. Complete client setup once for that connection. The **F12** settings for ProfileSync are available only when joining another host.
- **Switch back** — Verify the last sync in F12 before closing the game. Start your server again and select it in the launcher. No DLL changes are necessary.

Each installation remembers one remote host and can accept multiple client pairings when hosting. Pair separately the first time you reverse direction. Both roles use the same local characters. If the saves differ without a shared baseline, review both versions before choosing.

**F12 (client only)** — **Delete backups older than [days]** defaults to **0**. This keeps all existing backups. Set a number of days to enable automatic cleanup.

Back up all saves first. Pair only with trusted players. Paired clients can access all eligible saves. Use a private LAN or VPN. Never expose the server to the public internet.

Created with ChatGPT at the maintainer’s direction. Tested with SPT 5.0.1 and FIKA 3.0.0.
