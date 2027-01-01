# ProfileSync for SPT and FIKA

![ProfileSync for SPT & FIKA — One character for solo and co-op play.](assets/ProfileSync-Overview.jpg)

**[Download ProfileSync 0.7.7 — Universal ZIP for Host and Client](https://github.com/BlueeB/ProfileSync/releases/download/v0.7.7/ProfileSync-0.7.7-Universal.zip)**

**One character for solo and co-op play.**

Play with friends on a FIKA host, continue solo in SPT and bring your progress back to co-op.

**No external sync server, extra app or manual file transfers required.**

## Features

- Compare saves before your character loads
- Save locally after raids, in menus and on exit
- Detect conflicts and back up saves automatically
- Sync multiple clients independently
- Switch between hosting and joining
- Receive in-game notifications

## Requirements

SPT 5.0.1 · FIKA 3.0.0 · Windows x64 · Trusted LAN or VPN

## Installation

Back up your profiles and close the game and server. Extract the universal ZIP into your SPT root folder. The host and all clients use the same package.

**Network requirements**

ProfileSync uses your existing FIKA network connection. No additional router configuration is required when using a VPN such as Radmin VPN.

If synchronization fails, ensure that TCP port 22093 is allowed through the host's firewall for trusted LAN or VPN connections.

**Privacy**

ProfileSync exchanges pairing details, character names, IDs, levels and progress directly between the client and the selected host. Imports and syncs can transfer complete character saves, including inventory, quests and data stored by other mods. Paired clients can access all eligible host saves.

ProfileSync uses no external sync service and sends no analytics or telemetry. To stop automatic syncing for a character, turn off **AutoSync** in **F12** on the client.

## One-time setup

Start the host’s SPT server. Joining players should stop their own server. In the SPT Launcher, connect to the host and hover over the **puzzle piece below SIC**. Select your role under **Mod Pages** to open setup in your browser.

**Host** — Open **ProfileSync Host**, sign in as admin and select your LAN or VPN address. Click **Generate pairing code** and share the six-digit code privately with one client.

**Client** — Open **ProfileSync Client**, enter the code and choose a local save or an existing host character. Select **Copy game link**, launch your character and click **Connect from clipboard**.

After pairing, you can close both tabs. With **AutoSync** on, routine updates need no approval. For new characters, manual imports or conflicts where the client’s save would replace the host’s, the host has 90 seconds to approve in **ProfileSync Host**.

**Playing solo or hosting?** SPT saves your own character locally. ProfileSync’s F12 settings apply only when joining another host.

## Important

- Pair only with trusted players.
- Never expose SPT or ProfileSync to the public internet.

## Development

Created with ChatGPT based on my requirements and personally tested by me. Feedback and bug reports are welcome.

ProfileSync is an independent community mod and is not affiliated with or endorsed by SPT or Project Fika.

## Screenshots

| Launcher · Mod Pages | Host · Generate pairing code |
| --- | --- |
| [![Hover over the puzzle piece below SIC to find both setup pages](assets/screenshots/launcher-mod-pages.jpg)](assets/screenshots/launcher-mod-pages.jpg) | [![Host setup with the Generate pairing code button and a local test address](assets/screenshots/host-pairing.png)](assets/screenshots/host-pairing.png) |
| **1. Pair with the host** | **2. Choose where to start** |
| [![Enter the host’s six-digit pairing code](assets/screenshots/pairing.png)](assets/screenshots/pairing.png) | [![Continue with a character on the host or import a local profile](assets/screenshots/profile-choice.png)](assets/screenshots/profile-choice.png) |
| **3. Link the game and set AutoSync** | **Host dashboard after sync** |
| [![Select AutoSync and copy the game link](assets/screenshots/game-link.png)](assets/screenshots/game-link.png) | [![Host dashboard showing the last transfer, paired devices and backup options](assets/screenshots/host-dashboard.png)](assets/screenshots/host-dashboard.png) |

### F12 settings (client only)

**Delete backups older than [days]** defaults to **0**. This keeps all existing backups. Set a number of days to enable automatic cleanup.

<img src="assets/screenshots/f12-settings.png" width="45%" alt="ProfileSync F12 settings for AutoSync, saving, backup retention and sync status. Profile ID hidden.">
