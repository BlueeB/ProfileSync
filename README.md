# ProfileSync for SPT and FIKA

![ProfileSync compares client and host saves at launch, saves raid progress locally and backs up conflicting versions before you choose.](assets/ProfileSync-Overview.jpg)

ProfileSync keeps a local copy of your SPT character in sync with a FIKA co-op host. Choose your character in the official SPT Launcher. The game compares saves before loading and checks for host updates after raids and in menus.

> [!NOTE]
> **Development disclosure**
> ChatGPT (OpenAI) wrote the code and documentation for ProfileSync based on the project maintainer’s requirements. The maintainer tested version 0.7.6. This is an independent community project.

## Requirements

- SPT 5.0.1 and FIKA 3.0.0
- Windows x64
- A trusted private IPv4 network (LAN or VPN)

## Network compatibility

Radmin VPN has been tested and is optional. Players on the same trusted LAN can connect directly. Other IPv4 VPNs such as ZeroTier, Tailscale, Hamachi and WireGuard may also work. These alternatives and direct LAN play have not been individually tested.

Each client needs a distinct IPv4 address as seen by the host. Select the same host IPv4 address in ProfileSync and the SPT Launcher.

> [!WARNING]
> **Never expose SPT or ProfileSync directly to the public internet.** Do not forward these ports on your router. On the host, restrict inbound firewall rules for TCP 6969 (default SPT port) and TCP 22093 (ProfileSync) to the trusted players’ LAN or VPN addresses. [Windows Firewall configuration](https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/windows-firewall/configure)
>
> Back up your profiles before pairing. Every paired client can access all eligible host saves. Pair only with players you trust.

## Download and install

**[Download ProfileSync 0.7.6 — Host and Client ZIP](https://github.com/BlueeB/ProfileSync/releases/download/v0.7.6/ProfileSync-0.7.6-Host-and-Client.zip)**

Extract the ZIP into a temporary folder. Close the game and server and back up your profiles. Install only the contents of the folder for your role.

- **Host**, including a host who also plays — From `Host`, copy `SPT_Runtime` into the server root. Merge it with the existing folder.
- **Joining player** — From `Client`, copy `BepInEx` into the game folder beside `EscapeFromTarkov.exe`. Merge it with the existing folder. Keep your local SPT server closed during co-op.
- **Headless worker** — No ProfileSync package required.

The individual Host and Client ZIPs contain the same DLLs. Choose either the combined download or the relevant individual package.

Use version 0.7.6 on both sides. Pair once using the six-digit host code. Choose **No, continue on the host** to use an existing character or **Yes, import a local profile** to request an import. Copy the game link, launch your character and select **Connect from clipboard**.

Switching characters does not require another pairing. If the host removed your device, request a fresh code and copy a new game link. Check **F12 → ProfileSync → Show sync status** before switching to solo play.

[Download the latest release](../../releases/latest) · [Build and test](TESTING.md#building-the-source-archive) · [MIT license](LICENSE.txt)

## Install

1. Close the game and server. Keep an independent backup of the user directory. The server DLL belongs in SPT_Runtime/user/mods/ProfileSync/. When updating an existing installation, replace only the matching DLL. Do not replace an existing server with the complete backend.
2. On the joining PC, verify BepInEx/plugins/ProfileSync/ProfileSync.Client.dll. Make sure the host allows it in the FIKA mod policy. No extra executable, launcher replacement or browser extension is needed. The game must be able to write to SPT_Runtime/user/profiles.
3. Run the server with SIC authentication enabled. Keep the administrator account private. Apply the host firewall restrictions listed above. Verify the host address and the HTTPS certificate with the host before trusting this connection.
4. Both menu links come from the selected server. Reconnect in the launcher after a server update. If SIC has not been set up, the host must finish first login and change the initial password.

## Updating to 0.7.6

Update both the host and client. Existing device pairings can stay in place. Copy a fresh game link for an unfinished setup. Earlier game links use a different format.

## Upgrading from a version with per-character checkboxes

Both launcher links appear on all computers. Use **ProfileSync Client · Initial Setup** as a player. Only the host administrator can open **ProfileSync Host · Initial Setup (Admin)** to issue codes and approve imports.

Every paired client can now sync any eligible host character, including characters left unchecked in earlier versions. Old shares.json files are ignored. Review paired clients before upgrading. Only copies explicitly marked private by ProfileSync are private. A name such as “offline” does not hide a save. Unfinished, headless, invalid and in-raid saves are excluded. Each sync still processes just the selected character.

## When do I need a code?

Pair once for this game installation and host. **Browser paired** means the browser can access the host. Keep the tab open until the game connects and you see **Successfully paired**. This confirms the connection. Check **F12 → ProfileSync → Show sync status** in the game to verify the save and see the current AutoSync setting for your character.

For later sessions, select your character in the SPT Launcher and start the game. If you clear site data or switch browsers, you need a new code only to access the client page again. On the host, **Pair another client** reopens setup. Import requests remain visible when setup is collapsed.

## First connection

- Host · Open **ProfileSync Host** in the launcher or /profilesync on your server. Sign in as administrator. Choose the same LAN or VPN IPv4 address that players use in the launcher. Press **Generate pairing code** once per browser and send those six digits privately. Only the newest unused code works. It expires after five minutes, one success or five failed attempts. Leave this page open for import requests.
- Client · Connect to the host in the launcher, open **ProfileSync Client** or /profilesync/client and enter the six digits. Do not use the host administrator account. Pair only inside a trusted group. The browser remembers its access in site storage. The host can revoke a browser and its linked game using **Remove**. Clearing site data does not revoke the server record.
- Close your local SPT server. When asked whether to import an existing profile, choose **No, continue on the host** to go directly to the game link. This skips the browser upload. Normal in-game sync and conflict checks still apply.
- **Yes, import a local profile** · Use this option only to bring a save from this PC. Click **Select profile folder** and choose SPT_Runtime, the game root or user/profiles. Only completed profile saves directly in the profiles folder are listed. Firefox may ask to include every file in the chosen folder. Choose user/profiles for the smallest scope. The list is processed on this PC. Edge and Chrome can remember the profiles directory with your permission. Use Reconnect folder if prompted, Rescan folder after changes, or Forget folder to remove the saved reference. A browser without persistent folder access needs another selection for a new manual import. Select one completed character, optionally choose **Create a separate co-op copy** with a new name, then **Send selected save for review**. That sends the complete selected save or the new copy to the host for review. A copy receives new IDs in the browser. The original file stays on this PC. Use the same content mods on both sides.
- Click **Request import**. Keep the tab open. The host checks the browser label, name, level, XP and ID, then selects **Import** or **Decline**. Requests expire after 90 seconds. Approved imports become available to all paired clients. A conflict requires an explicit choice. **Use client** requires host approval. **Use host** selects the server version for play. The game rechecks the local file before any local replacement, so a conflict may need confirmation again. A browser never writes directly into the game directory.
- **Link this game once** · On the client PC, keep **Enable AutoSync** checked for automatic comparisons or uncheck it for manual selection. Click **Copy game link**. Keep the link private. It expires after ten minutes or one use. Copying a new link immediately invalidates the previous one.
- In the SPT Launcher, select your character on the same host and start the game. The link contains no profile ID. The host checks that the launcher character exists and is eligible when you connect. Refresh the launcher list if the character is missing. On the loading screen, choose **Connect from clipboard**. Leave the client tab open to see confirmation. If you copied something else, return to that tab and use **Copy new game link** first. No additional client port is needed.
- After pairing, switch characters on the same host in the launcher. No new code or game link is needed. Each character has its own AutoSync setting. With AutoSync off, choose **Sync this session**, **Enable AutoSync** or **Do not sync**. If the character already exists on the host, you can skip the browser for later automatic syncs. Use F12 (or the configured Configuration Manager key) for status and saving preferences. The host page is only needed for administration and incoming approvals.

## Check the active game folder

The browser selects a file for an initial import. The game always reads and writes its own installation. If another installation contains the same ID with different progress, verify both copies and choose carefully. The selection in the browser cannot redirect the game to another installation. Use a separate co-op copy if you want to keep those IDs separate.

## Recovery

One game installation pairs with one host. Use one client per LAN or VPN IPv4 address. If only browser storage was cleared, the game stays paired. For browser access, obtain a fresh browser code. If the host removed this device, reopen **ProfileSync Client · Initial Setup**. Get a fresh six-digit code from the host, choose **No, continue on the host** and copy a new game link. Start your existing character and use **Connect from clipboard**. A previous local pairing is accepted only for the same host address and certificate after the host verifies the new link. Leave pair.json in place. Keep the rest of the ProfileSync directory intact. Never share credentials, invitations, game links, private keys or real saves with public bug reports.

## What happens during play

- The host saves the live character. After a successful comparison the client checks the host every five minutes in menus by default. Returning from a raid triggers an immediate check, even with the menu timer disabled. An automatic retry can continue between periodic checks. Entering a raid stops a pending menu request. Changes still in host memory have to be saved by SPT first. A raid disconnect and a full game logout are different events.
- The client cannot push changes through the in-session checkpoint operation. **Saved locally** appears via FIKA after a new local copy has been written and verified. **Host updated** indicates the other direction. Unchanged checks do not produce save alerts. Use **Show sync status** to check the last result or **Check for a new host save** for a manual download check in menus.
- On a normal exit from the menu, the client can spend up to two seconds checking for the last available save. The game may close before it can show an alert. Crashes, late server writes and network loss can leave the local copy behind. Reconnect and verify before playing offline. An unconfirmed sync is never proof of a completed transfer.
- One changed side with a common verified baseline can update the other during startup. Both changed, different baselines, suspected rollbacks or lower level or XP require review. The client can keep the host version, propose the client version, or cancel. An incoming conflict replacement needs host approval within 90 seconds. No automatic merging. A manual choice can discard progress on one side. Missing previously paired files and identity mismatches are blocked.
- A comparison ignores only PMC health UpdateTime, hideout sptUpdateLastRunTimestamp and battle pass document nextResetTime clocks. Actual health, hideout values, inventory, XP and quests still count. Imports and backups retain original bytes.

## Automatic Saving and Backups

- **Save in menu interval [min]** defaults to 5. Choose 1–60 minutes or 0 to turn off periodic checks. The timer restarts after a raid. Manual checks, the raid return check and exit checks are independent.
- **Save on exit** defaults to on. It requests the last save available to the client before the game closes. This does not force the server to save.
- **Keep only major backups** defaults to on. During an active session, menu-only changes replace the local profile atomically without creating a separate backup. A confirmed raid end, a change in XP or a level change keeps a recovery point. Identical files share one backup. Turn this option off to archive each changed snapshot. Initial syncs, imports, restores and conflict protection retain safety copies. Previously created backups stay in place until their retention period expires.
- **Delete backups older than [days]** defaults to 0, which disables automatic deletion. Set 1–3650 days to expire older verified ProfileSync backups after a successful sync for that character. Client cleanup skips exit checks. At least the newest valid backup stays. Active profiles, conflict archives, unrelated files and SPT's own backups are excluded. The setting also applies to existing ProfileSync backups.
- The host keeps a copy of each confirmed, available raid result for eligible host characters while a game client is paired. If the client misses multiple raids, the next sync retrieves the latest state, not the whole host archive. Host backup settings are under **Backups and conflicts** in the browser. F12 affects only the client PC.

## Privacy and recovery

All paired clients can access full saves for every eligible host character. Anyone with access to a save may receive identifiers and other data stored by SPT or by mods. This is not per-user access control. Use separate private characters for independent play. A client pairs with one host. Different character IDs can synchronize concurrently. A separate FIFO queue holds requests for the same ID until the previous operation completes. The host checks pairing, private markers, activity and current files again before synchronization. A dashboard approval belongs to one client and character. Other characters continue while a decision is pending.

## Waiting and reconnecting

- A waiting client sees **Host busy. Waiting for synchronization…**. The first request to reach a free slot gets a fresh comparison. A queue is not an authorization to replace a save.
- At startup a connection failure opens a recovery prompt. A busy character gets up to four retries. Queued requests still wait for their turn. During an active session a temporary outage triggers retries after 1, 2, 4, 8 and then 15 seconds. A reconnection makes a new request and can lose its former place. Pairing errors, explicit refusals and conflicts require attention. Recheck both copies if the connection drops during confirmation.
- The pre-load screen offers **Cancel sync** during a wait, then **Retry** or **Continue without sync**. Cancellation stops waiting. It cannot undo a write already committed. Closing the game does not wait indefinitely. The exit check still has a two-second budget.
- For a simultaneous multiplayer test, use different character IDs. Sharing a save does not allow simultaneous gameplay on the same character.

Saves are in SPT_Runtime/user/profiles. ProfileSync keeps backups, conflicts, receipts and the private pairing key under SPT_Runtime/user/ProfileSync. Do not share that directory, private keys, logs, pairing codes or real saves with a public bug report. Backups accumulate unless retention is enabled. Preserve an independent copy before cleanup. On the host, use the restore section while the character is offline. On the client, keep the game and local server closed, copy the current save to a safe place, and restore only a verified backup from the matching profile ID directory to user/profiles/<profile-id>.json. Review on the next launch.

To disable this build, close the game and server and remove only the matching plugin DLLs. Keep profiles and backups. Removing the DLLs does not remove game saves.

