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
- Adjust settings with F12 and get in-game notifications

## Requirements

SPT 5.0.1 · FIKA 3.0.0 · Windows x64 · Trusted LAN or VPN

## Installation

Back up your profiles and close the game and server. Extract the universal ZIP into your SPT root folder. The host and all clients use the same package.

## One-time setup

**Host**

1. Start your SPT server and open **ProfileSync Host** in the SPT Launcher.
2. Generate a six-digit pairing code and share it privately with the client.

**Client**

1. Stop your local SPT server, select the host in the launcher and open **ProfileSync Client**.
2. Enter the code. Import a local character or continue with one already on the host.
3. Copy the game link, launch your character and select **Connect from clipboard**.

With **AutoSync** enabled, future sessions sync automatically. You can close both browser tabs after pairing.

## Important

- Pair only with trusted players. Paired clients can access all eligible host saves.
- Never expose SPT or ProfileSync to the public internet.

## Development

Created with ChatGPT based on my requirements and personally tested by me. Feedback and bug reports are welcome.

ProfileSync is an independent community mod and is not affiliated with or endorsed by SPT or Project Fika.

## Screenshots

| 1. Pair with the host | 2. Choose where to start |
| --- | --- |
| [![Enter the host’s six-digit pairing code](assets/screenshots/pairing.png)](assets/screenshots/pairing.png) | [![Continue with a character on the host or import a local profile](assets/screenshots/profile-choice.png)](assets/screenshots/profile-choice.png) |
| **3. Link the game and set AutoSync** | **Host dashboard after sync** |
| [![Select AutoSync and copy the game link](assets/screenshots/game-link.png)](assets/screenshots/game-link.png) | [![Host dashboard showing the last transfer, paired devices and backup options](assets/screenshots/host-dashboard.png)](assets/screenshots/host-dashboard.png) |

### In-game settings (F12)

<img src="assets/screenshots/f12-settings.png" width="631" alt="ProfileSync F12 settings for AutoSync, saving, backup retention and sync status. Profile ID hidden.">
