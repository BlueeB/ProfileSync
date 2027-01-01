**One download for both roles.** Install the same ZIP on each PC. Switch between hosting and joining through the SPT Launcher without changing DLLs. Both components use the same GUID (`org.profilesync.spt`).

## Install ProfileSync 0.7.7

Close the game and server. Back up your SPT_Runtime/user directory. Extract ProfileSync-0.7.7-Universal.zip directly into the SPT root beside EscapeFromTarkov.exe on each full installation. Merge both folders. Replace the matching DLLs when updating. Keep existing profiles, keys and settings.

- Server component — SPT_Runtime/user/mods/ProfileSync/ProfileSync.Server.dll
- Game component — BepInEx/plugins/ProfileSync/ProfileSync.Client.dll

A server-only installation uses just the server component. A dedicated FIKA headless worker needs neither component. Allow the game plugin in the FIKA mod policy. No external sync service, extra executable or launcher replacement is required.

## Switching roles

- **Host or play solo** — Start your own server. Choose its local IPv4 address in the launcher. ProfileSync skips client sync for local addresses, including your own VPN adapter address. Use the host admin page to pair incoming clients.
- **Join another host** — Finish saving, close the game and stop your own server. Choose the remote host in the launcher. Complete client setup once for that connection.
- **Switch back** — Verify the last sync in F12 before closing the game. Start your server again and select it in the launcher. No DLL changes are necessary.

Each installation remembers one remote host and can accept multiple client pairings when hosting. Pair separately the first time you reverse direction. Both roles use the same local characters. If the saves differ without a shared baseline, review both versions before choosing.

Back up all saves first. Pair only with trusted players. Paired clients can access all eligible saves. Use a private LAN or VPN. Never expose the server to the public internet.

Created with ChatGPT at the maintainer’s direction. Tested with SPT 5.0.1 and FIKA 3.0.0.
