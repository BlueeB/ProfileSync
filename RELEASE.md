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

SHA-256 for the combined ZIP

    0dc6d8b9c5a75ec843d58271068f26ffebf953cb6b341cdcaca8a59e0f7dfd3d
