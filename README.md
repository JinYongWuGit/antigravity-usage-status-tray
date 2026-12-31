# Antigravity Usage Tray

A small Windows tray utility that keeps your **Antigravity** quota in view: how much of your
weekly (or 5-hour) limit is used, when it resets, and which models your plan includes.

Built with WPF and Windows Forms for **.NET 10** and **.NET Framework 4.8**. Not affiliated with
or endorsed by Google.

<p align="center">
  <img src="screenshots/tray-icons.png" alt="Tray icon on a dark and a light taskbar" /><br />
  <sub>The tray icon on a dark and a light taskbar: whole percent, with a decimal, at the limit, and paused.</sub>
</p>

## Why

Antigravity shares one limit across a group of models, and it is easy to burn through it in a
long agent session without noticing. Checking means opening Antigravity's settings and finding
the quota panel. This puts the same number on the taskbar, always visible.

- **No sign-in, no API key.** It reads the quota from the Antigravity that is already running on
  your machine, the same way Antigravity's own quota panel does.
- **Works with enterprise accounts.** It shows whatever limits your account actually has, grouped
  the way Antigravity groups them, and marks models your plan does not include.
- **Instant.** The last reading is cached, so the icon shows a real number the moment it starts.

## What you get

### Tray icon

The icon is the number itself: the percentage of your tightest limit that is used (or left, if
you prefer). Hover for a one-line summary such as
`Antigravity: 76% used · Gemini Models weekly limit · resets in 6d 21h`. An amber pause badge
appears while Antigravity is not running and the number is the last known one.

### Card

Left-click the icon for a compact one-liner; expand it for every limit and model.

<p align="center">
  <img src="screenshots/card-compact.png" alt="Compact card" width="330" />
</p>
<p align="center">
  <img src="screenshots/card-expanded.png" alt="Expanded card" width="390" />
</p>

- One block per model group, one bar per limit. The bar turns amber at 70% used and red at 90%.
- The exact reset time in your time zone, with a countdown.
- The model list shows the quota left per model, or why a model is unavailable
  (for example *Pay-as-you-go* or *Paid plan*).
- Drag the card anywhere; **Refresh** reads the quota again immediately.

### Menu

Right-click the icon:

| Item | What it does |
| :--- | :--- |
| **Show or hide card** | Same as a left click. |
| **Refresh now** | Reads the quota immediately. |
| **Refresh interval** | 1 minute (default), 5 minutes, or a custom number of minutes. |
| **Tray number** | Percent used (default) or percent left. |
| **Show decimal digit** | `56.9` instead of `57`. |
| **Tray icon color** | Auto (follows the taskbar theme), white, or black. |
| **Card opacity** | 100% to 50%, or a custom value. |
| **Start with Windows** | On by default. |

## How it reads your usage

Every Antigravity window starts a local helper process, the *hub* (`agy.exe`), and writes a small
descriptor file for it:

```
%USERPROFILE%\.gemini\antigravity\daemon\hub_<port>.json
```

The descriptor holds the hub's process id, its loopback port and a per-launch token. The tray
reads that file and asks the hub two questions over `127.0.0.1`:

| Hub method | Used for |
| :--- | :--- |
| `RetrieveUserQuotaSummary` | The grouped limits (weekly, 5-hour) with remaining share and reset time. |
| `GetUserStatus` | Your plan name and the model list. |

Both are answered from the hub's own cache in a few milliseconds, so polling every minute costs
nothing. If a hub does not offer the grouped summary, the per-model quota from `GetUserStatus`
is shown instead.

Because the numbers come from the hub, **Antigravity has to be running** for them to update.
While it is closed the tray shows the last reading with a pause badge, and it picks up again
within two seconds of Antigravity starting.

> This local interface is not a documented API. It was verified against Antigravity IDE with
> hub version 2.43 (`agy` 1.6.7); a future Antigravity update could change it.

## Getting started

### Requirements

- Windows 10 or 11.
- Antigravity, installed and signed in.
- To build: the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) or later.
- To run the .NET 10 build: the .NET 10 Desktop Runtime. The .NET Framework 4.8 build needs
  nothing extra; the framework ships with Windows.

### Build and run

```powershell
dotnet build -c Release
```

This produces both builds. Run either one:

| Build | Output |
| :--- | :--- |
| .NET 10 | `src\AntigravityUsageTray\bin\Release\net10.0-windows\AntigravityUsageTray.exe` |
| .NET Framework 4.8 | `src\AntigravityUsageTray\bin\Release\net48\AntigravityUsageTray.exe` |

The icon appears in the notification area. Only one copy runs at a time; starting it again
does nothing.

### Test

```powershell
dotnet test -c Release
```

## Project layout

```
src/AntigravityUsageTray/
  Antigravity/
    HubDiscovery.cs       finds running hubs from their descriptor files
    AntigravityClient.cs  calls the hub over loopback
    UsageParser.cs        hub JSON -> UsageSnapshot
    UsageSnapshot.cs      the data model: groups, limits, models
  App.xaml.cs             timers and wiring
  UsageViewModel.cs       everything the icon and card display
  UsageFormat.cs          percent, duration and time formatting
  MainWindow.xaml         the card
  TrayIconService.cs      tray icon and menu
  TrayIconRenderer.cs     draws the number as an icon
  UserSettings.cs, UsageCache.cs, AutoStartService.cs
tests/AntigravityUsageTray.Tests/
```

## Files it touches

| Item | Location | Access |
| :--- | :--- | :--- |
| Hub descriptors | `%USERPROFILE%\.gemini\antigravity*\daemon\*.json` | Read only |
| Settings | `%LOCALAPPDATA%\AntigravityUsageTray\settings.json` | Read and write |
| Last reading | `%LOCALAPPDATA%\AntigravityUsageTray\cache.json` | Read and write |
| Start with Windows | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` → `AntigravityUsageTray` | Written when the option is on |
| Keep icon on taskbar | `HKCU\Control Panel\NotifyIconSettings` (this app's own entry) | Sets `IsPromoted` |

## Privacy

- The only network traffic is to `127.0.0.1`, to the hub Antigravity itself started. Nothing is
  sent to Google or to anyone else, and the system proxy is bypassed.
- The hub token is read from the descriptor, held in memory, and sent only to that hub. It is
  never logged or written to disk.
- The cache holds your plan name, limits and model names. It does not hold your email, name or
  any conversation content.
