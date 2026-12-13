# ADR-004: A small activator and a resident launcher

## Status

Accepted. Extends [ADR-002](002-per-group-lnk-aumid.md). Every tile still has its own shortcut and AppUserModelID and starts the same executable. What changes is what that executable does.

## Context

Opening a group took 1264 ms from process start to the first visible pixel, the median on the reference machine. The launcher's own timing log pointed at WPF, but the largest part came before any of its code ran.

| Phase | Time |
|---|---|
| `CreateProcess` | about 740 ms |
| .NET and WPF start, window creation | about 420 ms |
| First paint | about 100 ms |
| Open animation, after first paint | about 160 ms |

`CreateProcess` slows down with the **size of the executable file**, by about 3.2 ms per MB. Appending unused bytes to a 150 KB executable reproduced it: 5 ms as it was, 193 ms with 60 MB added and 791 ms with 240 MB added. The launcher was a 248 MB single file. The first start after a pause took 2.6 s to the first pixel, including about 1.4 s of CPU time in the Microsoft Defender process. What causes the delay on later starts has not been established. The launcher's log cannot show all of this, because Windows sets a process's start time only after part of the work is done.

Publishing the launcher as a folder, rendering in software and removing the animation brought the first pixel down to about 410 ms. The remainder is mostly runtime and WPF start-up, which every new process has to repeat.

## Decision

Split the launcher in two:

- **The activator** is a Native AOT executable of about 1.2 MB, shipped as `Launcher\TaskbarFolders.Launcher.exe`, the path every existing pin already targets. It passes the click to the host in a `WM_COPYDATA` message, or starts the host if none is running.
- **The host** is the WPF launcher in `Launcher\Host\`. With `--resident` it keeps running after its popup closes and opens later groups in the process that is already loaded.

Measured from starting the activator directly, the popup responds after 35 ms and is fully drawn after 69 ms (medians of 8 runs). The host uses about 50 MB of private memory when idle. Real taskbar clicks add the time Explorer needs to start the shortcut.

These rules are binding:

- **Keep the activator small.** It must not reference WPF, `TaskbarFolders.Core` or reflection-based JSON. `scripts/publish.ps1` fails above 5 MB.
- **Never host while elevated, and never pass an elevated click to a normal host.** Otherwise apps would start with the wrong rights. "Elevated" means having more rights than Explorer. Checking only whether UAC raised the process would miss the built-in Administrator account.
- **Create everything that belongs to one click per click:** group, settings, theme, cursor position, view model and window. Sharing any of it across clicks shows stale data.
- **Only queue work while handling a window message.** The activator waits until the handler returns.
- **Never block the host's UI thread.** Anything that blocks it blocks every tile. Apps start on their own thread, because a UAC prompt can wait for a long time. For apps that are not on a built-in drive, even checking the icon cache happens in the background, because the cache key needs the app file's timestamp.
- **Keep every tile working without the host.** If it is disabled, missing, stopping or unresponsive, the click starts a new process.
- **Only the activator passes `--resident`.** A development run stays one-shot and never locks build output.

## Alternatives considered

**Folder publish only.** This became the fallback. It is about three times as fast as before, but still too slow to feel immediate.

**A composite ReadyToRun image.** It saved about 40 ms on a cold start and added about 26 MB on disk. Not worth it when a warm click takes 69 ms.

**Keep one hidden window and reuse it.** This was the fastest prototype, at 25 ms. Config edits, theme changes and display changes would all have needed their own handling to keep the window current. Creating a window per click costs about 45 ms more and cannot show old state.

**Rewrite the popup without WPF.** This would avoid a background process, but means reimplementing the popup's layout, icons, theming and accessibility. Its speed was not measured.

**Exclude the app from antivirus scanning.** Rejected. The app should not weaken a user's security settings to look faster, and it is not certain that scanning causes the delay on every start.

**A named pipe instead of a window message.** It would also work, but needs a server loop and connection handling. The activator has to find the host's process anyway to pass on the foreground right, and the window already provides its ID.

## Consequences

- **Memory.** A process stays in memory. During a series of clicks it grew to about 115 MB of private memory and stayed there through 200 clicks, with stable handle and GDI object counts. .NET sizes its allocation budget by the CPU's cache, which is very large on the reference machine. Five seconds after a popup closes, the host releases unused memory. That brought it from 116 MB back to 51 MB, and the next click rendered in 8 ms. Setting `System.GC.Gen0Size` in the runtime configuration has no effect. The matching environment variable works, but the apps the host starts would inherit it. Users can turn this off in Settings (`KeepLauncherRunning`, on by default). Tiles then start a new process per click.
- **Sign-in.** The Manager adds a per-user Run entry, and the installer removes it on uninstall. If Setup or the uninstaller runs under a different administrator account, the entry of the original user stays behind and has to be removed in Settings or by hand.
- **Environment variables.** Apps inherit the host's environment, so it rebuilds it whenever Windows reports a change. Otherwise they would keep the `PATH` from sign-in.
- **Updates.** A running host locks its files. Setup stops the host in the current session, then renames the launcher folder and renames it back. Windows refuses that while a launcher is running from it, including another user's, so Setup can stop before it replaces anything. This was confirmed with the real host. It is not a general rule, because a running copy of `ping` did not block the rename. While files are being replaced or removed, a mutex keeps the activator from starting anything. Inno Setup's own `SetupMutex` is not used for this, because it exists as soon as the wizard opens, so a page left open would disable every tile.
- **Portable copies.** Nothing stops the host automatically before a portable folder is updated, moved or deleted. Users have to do that themselves.
- **Separate copies.** The host's names include a hash of its path, so installed and portable copies never answer each other's clicks.
- **Two near-simultaneous cold clicks** can still start two processes, as before. The second one shows its popup and exits afterwards. A start lock in the activator would prevent that. But if the background launcher is turned off, the activator cannot tell when the new process is ready, so a second click could be held up until the lock times out.
- **DPI.** Until after v0.5.0, `SetProcessDpiAwarenessContext` ran too late in the WPF launcher to have any effect, so the process was system-DPI-aware, not per-monitor-aware as [ADR-003](003-dpi-unit-contract.md) requires. A host that outlived a scaling change kept the old scale and opened the popup far from the taskbar, and blurry. The launcher now declares per-monitor V2 awareness in its manifest; verified with one host across 150 % → 100 % → 150 %, with the popup touching the taskbar each time. The host still reads the cursor position itself instead of receiving it from the activator, so all coordinates come from one process.
- **Native AOT** needs the Visual C++ build tools for publishing, but not for building or testing. The activator pins its own runtime patch version, so security updates have to be applied there too.
