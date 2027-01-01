# Two-PC acceptance test

Use only expendable installations and a new character. Stop on any unexpected overwrite or ID mismatch. Follow README.md first.

| Test | Expected result |
| --- | --- |
| Install the universal ZIP on A and B | Check that both components are present. Start A as host and verify local play skips the sync prompt on loopback and on its own VPN address. |
| Reverse roles | Verify sync, exit the game and stop A. Host on B and pair A once. Sync a change back. Switch again and verify the first pairing remains valid. |
| Run a dedicated headless worker | No client sync prompt appears. |
| Connect the launcher to a test host | ProfileSync Client · Initial Setup and ProfileSync Host · Initial Setup (Admin) appear as separate mod links. An unpaired client sees no saves and cannot open the admin page without signing in. |
| Upgrade with an empty legacy shares.json | No profile checkboxes appear on the host. A paired client sees all eligible host characters, with no private copies or headless accounts. |
| Create a code in the host panel | Pair once, then try it in another browser. The second request must fail. Check expiry and five incorrect attempts with separate invitations. |
| Launch before setup | Check the immediate setup prompt, Connect from clipboard and Do not sync. |
| Choose No after entering the code | Copy game link appears without a folder picker, character list or upload. Launch an existing character, then relaunch another character on the same host without pairing again. |
| Remove a paired device on the host | The old browser loses access. Leave pair.json in place. A failed startup offers recovery. Obtain a fresh code, choose No and connect from the clipboard. Verify the original save, settings and sync status. |
| Choose Yes and select the game folder, SPT_Runtime and user/profiles separately | The same valid characters appear for all three choices. Backups and nested folders must be excluded. A new selection clears the old one. |
| Check AutoSync | The first game link defaults to enabled. Uncheck it to opt out. Existing F12 settings persist. |
| Pick a new local character before launch | Decline once and check that the host list is unchanged. Retry and approve. Refresh the launcher. Verify the new ID, level and XP. |
| Create a separate co-op copy | Check the new name and ID on the host. Verify that the original file did not change. |
| Copy the game link and start the chosen profile | Connect from clipboard should be available immediately. No local browser connection or automatic link prompt should appear. Verify the pairing and first sync separately. |
| Copy a new game link | The old link should fail. The latest link works once with any eligible host character chosen in the launcher. |
| First comparison with no local copy | The selected host save appears locally. The host's other profiles stay untouched. |
| Enable AutoSync and relaunch with the host page closed | The comparison completes before game profile loading. Check Show sync status. |
| Change a stash slot on the host session, then return to the menu | After SPT persists the change, Saved locally appears. Verify the same slot on the client after leaving co-op. |
| Play a short raid, disconnect or extract, then stay in the menu | No upload in raid. After the host finishes saving, the local update is verified. Record the last sync time. |
| Play offline | Quit co-op first. Start the client's own server only for solo play and use the synced character. Move a different item and exit normally. Stop that server before reconnecting to the co-op host. |
| Return with a client-only change | An unchanged host save with a common baseline accepts progress at launch. Check Host updated and verify the item. |
| Force a conflict | After a verified baseline, make distinct changes separately on both PCs without syncing. Reconnect. The client must see a choice. Cancel and check both original versions under Conflicts. Do not proceed with the real character. |
| Select the client version on a disposable conflict | The host sees an approval request in the dashboard. Test Decline first. On retry, approve only if the preview matches the test. Verify the backup. |
| Connection failure | With the game closed, have the host remove the test device. Retry startup. Expect no verified save message or silent replacement. Pair again for the next test. |

For a real WAN check, repeat the first sync and a raid with the PCs on different internet connections using the same paired Radmin addresses. A same-LAN Radmin test cannot establish WAN reliability.

## Queue and reconnect checks for 0.6.3

1. Hold an import approval for profile A. A different client syncing profile B should complete without waiting. Two simultaneous approvals must appear as independent requests.
2. While A is held, request A again. Confirm the waiting status. After the first approval finishes, check that the next client compares the latest profile rather than importing a stale preview.
3. Cancel a waiting connection and ensure another queued client continues. Revoke a paired client while it is waiting and confirm that the next request cannot access the profile.
4. Interrupt a test connection while in the menu. Restore connectivity and confirm automatic retry. Decline an approval and ensure that the decision is not silently overridden.

## Saving checks for 0.6.1

1. Open Automatic Saving and Backups. Check the five-minute default, Save on exit enabled, major backups enabled and cleanup disabled.
2. With a verified baseline, move an item without gaining XP. Wait for SPT to persist it and for the menu interval. Check that the local file changes without another regular backup.
3. Return from a raid with no XP gain. Verify the immediate request and check for the raid save on both sides. A byte-identical result reuses an existing file.
4. Switch off Keep only major backups on just the client. A changed menu save should now be archived on the client only.
5. Test age limits only on disposable backups. Verify that conflict files, the latest valid backup and the active save are preserved.

## Building the source archive

Use the .NET 10 SDK with your own matching SPT and FIKA assemblies. From the extracted source directory run the following in PowerShell, replacing the example game folder.

```powershell
$game = 'D:\TestGame'
dotnet build ProfileSync.csproj -c Release "-p:Spt=$game\SPT_Runtime"
dotnet build client/ProfileSync.Client.csproj -c Release "-p:Spt5GameDir=$game"
dotnet run --project tests/Tests.csproj -c Release
node tests/Folders.mjs
```


