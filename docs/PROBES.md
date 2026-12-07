# Feasibility probes

Probes 1 and 2 are steps 1–2 of the implementation order: two questions that decide how
the notification watcher and the audio switcher are built. This file holds the setup and
the empty result tables; fill them in on a Windows 11 PC and commit the results.

Record the environment once per probe run:

| | |
|---|---|
| Windows edition, version, build (`winver`) | |
| Overtray commit | |
| Package identity (MSIX built with `build-msix.ps1 -Dev`) | |
| Notification listener access granted | |
| Tailscale version | |
| Phone model, Android version, Chrome version | |
| Audio devices in the test | |

Keep the raw material (listener log excerpt, `winver` screenshot, device list) next to
the tables or in `docs/images/`.

## Probe 1: notification sources and polling

Questions:

1. Do notifications from different sources (two apps and one Windows component) reach
   `UserNotificationListener` at all?
2. Polling `GetNotificationsAsync(NotificationKinds.Toast)` once per second, how many
   notifications are missed?

### Setup

1. Build and install the probe as an MSIX (`packaging/build-msix.ps1 -Dev`): the
   notification listener only works with package identity and the
   `userNotificationListener` capability.
2. On start: read `GetAccessStatus()`, call `RequestAccessAsync()` on the UI thread if
   needed, then record the IDs that are already in the notification center as a baseline.
3. Poll once per second and append one line per new ID to a window and a text file:
   UTC observation time, notification ID, `AppInfo.DisplayInfo.DisplayName`,
   `CreationTime`, and the toast text elements in their original order.
   Writing notification text to a file is fine for the probe; production code must not.
4. Keep the notification center (Win+N) empty before each run, and compare after each
   trigger.

### A. Sources

At least three sources: two apps and one Windows component, plus the probe's own toast
as a control.

| Source | How it was triggered | Visible in Win+N | Seen by the listener | DisplayName reported | Notes |
|---|---|---|---|---|---|
| App 1 (e.g. Teams or Slack) | | | | | |
| App 2 (e.g. Outlook or Mail) | | | | | |
| Windows component (e.g. Windows Security, Storage Sense, backup reminder) | | | | | |
| Probe's own test toast | | | | | |

### B. Missed notifications at 1 s polling

Run each scenario at least twice, with the notification center empty at the start, and
count against Win+N plus the sending app's own history.

| Run | Scenario | Sent | Seen by the listener | Missed | Notes |
|---|---|---|---|---|---|
| B1 | 20 notifications, 1 s apart, one app | | | | |
| B2 | 20 notifications, 100 ms apart (burst), one app | | | | |
| B3 | 10 notifications, 3 s apart, mixed apps | | | | |
| B4 | Same toast removed and re-added with identical text within 5 s | | | | |
| B5 | Toast that auto-dismisses after 5 s while left unread | | | | |
| B6 | Toast while the screen is locked | | | | |
| B7 | Toast while the PC is in modern standby, read after resume | | | | |

Also note, for a handful of rows, the delay between `CreationTime` and the observation
time, and whether the same ID with changed text shows up as an update:

| Observation | CreationTime | Observed at | Delay | Content changed? |
|---|---|---|---|---|
| | | | | |

### Result

- Sources that never reach the listener: 
- Misses at 1 s polling: 
- Decision (keep 1 s polling / poll faster / try the `NotificationChanged` event): 

## Probe 2: audio switching while audio plays

Question: does switching the default output device through `IPolicyConfig` move or break
audio that is already playing, and does the API report back the new default reliably?

### Setup

1. A console app that enumerates render devices with NAudio `MMDeviceEnumerator`, prints
   each `Id` and `FriendlyName`, marks the default, and calls
   `IPolicyConfig.SetDefaultEndpoint(id, role)` for console, multimedia and
   communications.
2. `IMMNotificationClient` registered, logging `OnDefaultDeviceChanged`,
   `OnDeviceAdded` and `OnDeviceRemoved`.
3. Test devices: speakers, wired or USB headphones, HDMI/DisplayPort output.
4. Playback: one long track in a player that follows the Windows default device, and one
   stream pinned to a specific device for comparison. Keep the track audible throughout.

### Scenarios

| Run | Scenario | Roles switched | Playing app (follows default / pinned) | Playback after the switch | New stream goes to | Read-back default matches | `OnDefaultDeviceChanged` fired | Notes |
|---|---|---|---|---|---|---|---|---|
| A1 | Switch speakers → headphones, audio playing | console, multimedia, communications | follows default | | | | | |
| A2 | Same as A1 | console only | follows default | | | | | |
| A3 | Same as A1 | console, multimedia, communications | pinned to speakers | | | | | |
| A4 | Switch while nothing is playing, then start playback | all three | n/a | | | | | |
| A5 | Switch to an HDMI device that is asleep or unplugged | all three | follows default | | | | | |
| A6 | Unplug the active headphones | n/a | follows default | | | | | |
| A7 | Connect Bluetooth headphones | all three | follows default | | | | | |
| A8 | Switch, sleep the PC, resume | all three | n/a | | | | | |

Also check whether the call needs administrator rights: run A1 once elevated and once
from a normal user terminal.

| Run | Elevated | Result | Notes |
|---|---|---|---|
| A1 | yes | | |
| A1 | no | | |

### Result

- Playback continuity: 
- Roles that must be set together: 
- Failures or Windows builds where `IPolicyConfig` did not work: 
- Decision (which roles to set, whether to re-apply after resume, what the audio card
  shows when the API fails): 
