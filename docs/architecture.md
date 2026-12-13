# Architecture

How TaskbarFolders is put together, and why. For the reasoning behind individual decisions see the [ADRs](adr/README.md).

## System overview

Three executables and two libraries. Dependencies flow one way: Manager and Launcher both depend on Core and Shared; the Activator depends only on Shared; Core depends on Shared; Shared depends on nothing of ours.

```mermaid
graph TB
    subgraph Windows
        Taskbar[Taskbar tile]
        StartMenu[Start menu index]
    end

    subgraph Applications
        Manager[Manager<br/>WPF - group management]
        Activator[Activator<br/>native - receives each click]
        Launcher[Launcher host<br/>WPF - shows the popups]
    end

    subgraph Libraries
        Core[Core<br/>icons, interop, shortcuts]
        Shared[Shared<br/>models, persistence, logging]
    end

    subgraph "%APPDATA%/TaskbarFolders"
        Groups[groups/*.json]
        Icons[icons/*.ico + cache]
        Shortcuts[shortcuts/*.lnk]
        Settings[settings.json]
        Logs[logs/*.log]
    end

    Manager --> Core --> Shared
    Launcher --> Core
    Manager -->|writes| Groups
    Manager -->|generates| Icons
    Manager -->|generates| Shortcuts
    Manager -->|anchors| StartMenu
    Manager -->|SHUpdateImage after a change| Taskbar
    Launcher -->|reads| Groups
    Shortcuts --> Taskbar
    Activator --> Shared
    Taskbar -->|click| Activator
    Activator -->|message, or start| Launcher
```

## Components

| Project | Role | Constraint |
|---|---|---|
| `TaskbarFolders.Shared` | Models, JSON persistence with atomic writes, path provider, file logging | No Windows-only APIs — kept portable |
| `TaskbarFolders.Core` | Icon extraction and composition, Win32/COM interop, shortcut generation, shell change notification, window backdrop | `[SupportedOSPlatform("windows")]` |
| `TaskbarFolders.Manager` | WPF application for group CRUD, settings, pinning | DI graph in `ManagerServiceCollectionExtensions` |
| `TaskbarFolders.Activator` | Small native executable every tile starts; passes the click to the launcher | Native AOT. No WPF, no Core, no reflection-based JSON |
| `TaskbarFolders.Launcher` | Shows popups, normally as a resident host; also the pin runner | DI graph in `LauncherServiceCollectionExtensions`; `PopupPresenter` creates everything that belongs to one click |

The Launcher targets `net8.0-windows10.0.19041.0` rather than `net8.0-windows`; it needs the Windows 10 1903+ SDK projections to reach `Windows.UI.Shell.TaskbarManager`. Everything else targets `net8.0-windows`. This asymmetry is load-bearing — see [Locating the launcher](#locating-the-launcher).

## Grouping: one launcher, many identities

Every tile starts the same `Launcher\TaskbarFolders.Launcher.exe`, which is the activator in shipped builds. Groups are not separate binaries; they are separate *shell identities* pointing at that one binary.

Each group gets a `.lnk` in `%APPDATA%\TaskbarFolders\shortcuts\` that:

- targets the shared launcher executable,
- passes `--group-id "<id>"` as its arguments,
- takes its icon from the group's generated `.ico`,
- and carries `PKEY_AppUserModel_ID` = `TaskbarFolders.Group.<id>`, written through `IPropertyStore`.

Windows groups taskbar buttons by AppUserModelID, so distinct AUMIDs give each group its own tile even though every tile starts the same executable. The launcher recovers the group id from `--group-id`, falling back to `GetCurrentProcessExplicitAppUserModelID` and stripping the prefix when Windows starts it without arguments.

The rejected alternative — a copy of the launcher per group with the icon written into the PE via `UpdateResource` — is recorded in [ADR-002](adr/002-per-group-lnk-aumid.md). Unsigned, dynamically modified executables trip Defender heuristics.

### The Start menu anchor

A second copy of each shortcut is written to `%APPDATA%\Microsoft\Windows\Start Menu\Programs\TaskbarFolders\`, followed by `SHChangeNotify(SHCNE_CREATE, SHCNF_PATHW | SHCNF_FLUSH, …)`.

This is not decoration. `TaskbarManager.RequestPinCurrentAppAsync` trusts the calling AUMID and can report success while persisting nothing if the shell's AppsFolder index has not yet seen a matching shortcut. The anchor plus the change notification is what makes a programmatic pin stick. `GroupSyncService` also re-checks every group's anchor on Manager startup, so configurations written by older versions heal themselves.

## Data flow

### Creating and syncing a group

1. The Manager creates a `GroupConfig` with a GUID id and writes `groups/<id>.json`. Writes go to a `.tmp` file and are then moved over the target, so a crash mid-write cannot truncate a config.
2. Adding apps triggers a sync. Sync **returns early for an empty group** — no apps means no icon and no shortcut, and therefore nothing to pin.
3. Icons for the first four apps are extracted at 128 px through the icon cache. `.lnk` inputs are resolved to their targets first.
4. Those icons are composed into one image: one centred, two side by side, three in an iOS-style arrangement, four as a 2×2 grid.
5. The composite is written as a multi-resolution PNG-in-ICO container (16/32/48/256 px) to `icons/<id>.ico`, again atomically.
6. The `.lnk` is generated with the AUMID and icon reference described above, and the Start menu anchor is written and announced.
7. The rewritten icon is announced with `SHUpdateImageW` for its path. The taskbar keeps a pinned tile's picture for that path and reloads it only on this call; no other change notification makes it look at the file again.

If every icon extraction fails, sync stops before writing a shortcut rather than producing a group tile with no icon.

### Pinning

Two paths, both offered in the UI.

**One-click.** The Manager spawns the WPF launcher directly, not through the activator, as `TaskbarFolders.Launcher.exe --pin-mode --group-id <id>` and waits up to two minutes for it to exit. In pin mode the launcher stamps its own AUMID, shows a 1×1 transparent host window so the WinRT dialog has a foreground parent, waits briefly for the shell index to settle, and calls `RequestPinCurrentAppAsync`. Windows displays its own consent dialog — that step cannot be automated. The child's exit code carries the outcome back:

| Exit code | Meaning |
|---|---|
| 0 | Pinned |
| 1 | The user declined |
| 2 | Pinning unavailable — `TaskbarManager` absent, or blocked by edition or policy |
| 3 | Unexpected failure |
| 5 | Reported as pinned, but no pinned shortcut carrying the group's AUMID was found |

On codes 2 and 3 the Manager opens the shortcut folder so the user can pin manually.

On code 0 the Manager waits half a second and announces the host and activator executables with `SHUpdateImageW`, then syncs the group once more. A freshly pinned tile first takes its picture from the pinning launcher's executable, which has no icon, so without this it shows a blank page.

**Manual.** **Show shortcut…** opens Explorer with the group's `.lnk` selected, for a right-click → *Pin to taskbar*.

### Clicking a pinned group

The taskbar starts the **activator**, whose decisions live in `ActivationPlan`:

1. Find the group id in the arguments, or else in the AUMID Windows assigned.
2. If Setup is replacing files, do nothing. If this process is elevated, start a one-shot launcher and skip the host.
3. Find the host's window. If the host has only just started, wait briefly for it.
4. Pass on the foreground right with `AllowSetForegroundWindow`, then send the group id in a `WM_COPYDATA` message. Without that right the popup cannot become active, and then it cannot close on an outside click.
5. If the host does not accept the request, start the WPF launcher with `--resident`. It is created suspended, so it has the foreground right before it runs.

The **host** (`ResidentHost`) only queues the request, so the activator never waits for a popup. `PopupPresenter` then handles each request the same way, whether the process was already running or has just started:

1. Read the cursor position.
2. Load the settings and the group. If a newer click has arrived in the meantime, stop here.
3. Apply the theme, replacing the previous one, and close any popup that is still open.
4. Create, show and activate a new window, then load its icons. Cached icons are part of the first frame.

Without `--resident`, when the setting is off, while elevated, or when another host already runs, the WPF launcher shows its one popup and exits. A one-shot launcher also stamps the group's AUMID, unless it inherited one. A host serves every group, so it never takes on the AUMID of one of them. After sign-in, the host first shows and closes a popup off-screen, so the first real click does not have to wait for WPF to load.

An app starts on its own STA thread, because a UAC prompt or an unreachable network path can block that call for a long time. The popup stays open until the app has started, so that the new app can take the foreground. The host also rebuilds its environment variables when Windows reports a change, because the apps it starts inherit them.

The reasoning and the rules that must not be broken are in [ADR-004](adr/004-resident-launcher.md).

Names appear immediately; icons that are not cached yet stream in afterwards from the thread pool. Each `BitmapSource` is frozen inside the producer before the continuation crosses back to the UI thread — an unfrozen bitmap carries the wrong dispatcher affinity and the WPF binding throws.

The popup closes on focus loss, after a successful launch, or via a three-second fallback if Windows never granted it activation. A *failed* launch keeps it open and shows an inline error strip.

Popup width comes from the column count, but height is *measured*, not calculated: the strip docks to the bottom of a fill-last `DockPanel`, so at a height derived from tile rows alone it takes its space out of the fixed 96 px tiles and clips the last row. Sizing therefore measures `ChromeRoot` and clamps its `DesiredSize` between `MinHeight` and `MaxHeight`, which accounts for the strip without any code knowing it exists. Every time `LastError` appears or clears, the window is resized and placement recomputed so the popup still clears the taskbar.

The strip's `Visibility` is a plain `OneWay` binding and must stay one. Writing that property from code — to force the strip visible for a measure pass, say — replaces the binding with a local value and discards the expression permanently; `ClearValue` then removes only the local value, and `Visibility` falls back to its default, `Visible`. The strip survives as an empty red bar and clips the tiles again on the next click, because `LaunchApp` clears `LastError` before every attempt. Where the binding's timing matters, `BindingExpression.UpdateTarget()` pushes the current source value through without taking the property over.

### Launcher exit codes

Popup-mode startup uses its own codes, all written to `logs/launcher-*.log` before shutdown:

| Exit code | Meaning |
|---|---|
| 1 | No group id — neither `--group-id` nor a usable AUMID |
| 3 | Startup threw |
| 4 | Unhandled dispatcher exception after startup |
| 6 | Activator only: `--stop-host` could not stop the host in time |

The activator uses 1 and 3 for its own failures too, and returns the WPF launcher's exit code in pin mode. A failed request does not end the host: it logs the error and keeps running.

Every failure path goes through a dependency-free startup logger rather than `Trace`. This is a direct response to the v0.4.x regression in which every tile click exited with code 3 for weeks while the log stayed empty.

## Popup placement and the DPI contract

Everything crossing the Win32 boundary — taskbar and monitor rectangles, the cursor position, the anchor — is in **device pixels**. Placement converts to WPF device-independent pixels exactly once, using the effective DPI of the monitor under the cursor.

That only holds because the launcher is per-monitor V2 DPI aware, which its `app.manifest` declares. A system-aware process gets scaled values from most Win32 calls but the taskbar rectangle from `SHAppBarMessage` in physical pixels, and it keeps the scale it started with. The resident host outlives scaling changes, so it has to follow the current scale.

Do not pre-convert values before seeding the anchor, and do not feed DIP values into the Win32 parameters. A second conversion reintroduces the placement drift that made the popup land far from the tile at 125 % and 150 % scaling. See [ADR-003](adr/003-dpi-unit-contract.md).

Placement itself: find the taskbar edge and rectangle, find the monitor under the cursor, centre the popup on the click position along the taskbar axis, place it flush against the taskbar edge, then clamp it inside the work area.

## Storage layout

| Path under `%APPDATA%\TaskbarFolders\` | Contents |
|---|---|
| `groups\<id>.json` | Group configuration. The **file name is authoritative** for the id; a mismatched `id` field inside the JSON is ignored on load. |
| `icons\<id>.ico` | Generated composite icon. |
| `icons\cache\<sha256>.png` | Extracted source icons, keyed by source path, last-write time and size. Pruned after 30 days. |
| `shortcuts\<id>.lnk` | The pinnable shortcut. |
| `settings.json` | Global settings. |
| `logs\manager-<date>.log`, `logs\launcher-<date>.log` | One file per day per process kind, retained 14 days. |

Outside that root, one Start menu anchor per group lives in `%APPDATA%\Microsoft\Windows\Start Menu\Programs\TaskbarFolders\`.

Group ids are validated against `^[A-Za-z0-9._-]{1,96}$` before any path is built. Everything path-derived funnels through the path provider so the validation cannot be bypassed — it blocks traversal and keeps the AUMID inside its 128-character limit.

Both the log prune and the icon-cache prune are deferred to a background task after the first frame, so neither delays startup.

## Locating the launcher

The Manager has to find the launcher binary, and the two are not deployed in one folder. Three layouts are probed in order:

1. **Side by side** — `{baseDir}\TaskbarFolders.Launcher.exe`.
2. **Sibling folder** — `{baseDir}\..\Launcher\TaskbarFolders.Launcher.exe`. This is the shipped layout: both the installer and the portable ZIP place `Manager\` and `Launcher\` next to each other under the install root.
3. **Development tree** — climb to `TaskbarFolders.sln`, then probe each target-framework folder under `src\TaskbarFolders.Launcher\bin\<Configuration>\`.

Probe 3 enumerates the framework folders instead of deriving one, because the launcher's target framework differs from the Manager's. Probe 2 exists because v0.2.0 shipped without it and **Show shortcut…** was silently broken on every real install; a regression test pins that layout explicitly.

`TryResolve` returns the executable that shortcuts should target, which is the activator in shipped builds. `TryResolveHost` returns the WPF launcher in the `Host\` folder next to it, or nothing in a development tree. Only pinning and the background launcher setting use it.

When no probe matches, the resolver logs every path it tried at error level, and sync aborts before generating anything.

## Design decisions

| Decision | Rationale |
|---|---|
| WPF over WinUI 3 | Mature Win32 interop, reliable transparent windows, no MSIX requirement — [ADR-001](adr/001-wpf-over-winui.md) |
| One shared launcher with per-group AUMIDs | Avoids shipping unsigned, dynamically modified executables — [ADR-002](adr/002-per-group-lnk-aumid.md) |
| Device pixels at the Win32 boundary, one conversion | Prevents double conversion and placement drift at non-100 % scaling — [ADR-003](adr/003-dpi-unit-contract.md) |
| JSON files over a database | Human-readable, inspectable, no external dependency, trivially backed up |
| A small activator plus a resident launcher | Process creation slows down with executable size, and every new process has to load WPF again. A new process for every click took more than a second — [ADR-004](adr/004-resident-launcher.md) |
| Atomic write-then-move everywhere | A crash or power loss during a write cannot leave a truncated config, icon or shortcut behind |

## Icon pipeline

```mermaid
graph LR
    A[".exe / .lnk / .ico"] -->|SHGetFileInfo, IImageList| B[Source icon]
    B -->|cache by path + write time + size| C[icons/cache/&lt;hash&gt;.png]
    C -->|arrange 1, 2, 3 or 4 up| D[Composite 256 px]
    D -->|encode PNG-in-ICO| E["icons/&lt;id&gt;.ico<br/>16 / 32 / 48 / 256"]
    E -->|SetIconLocation| F["shortcuts/&lt;id&gt;.lnk"]
    E -->|SHUpdateImageW, same path| G[Pinned tile redraws]
```

The icon is referenced by the shortcut. It is never written into an executable.

Every `HICON` obtained from `SHGetFileInfo` or `IImageList.GetIcon` is released with `DestroyIcon` in a `finally`, and every COM runtime-callable wrapper through `Marshal.FinalReleaseComObject`. Wrappers are constructed *before* the `try` so a failure to create one cannot leave the `finally` handling a half-constructed object.
