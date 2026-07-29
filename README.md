# Secretary

A Windows tray app that captures a thought into your [Obsidian](https://obsidian.md) vault
without breaking flow. Press a hotkey, a modal opens on the monitor you were already looking at,
you type — and the line lands timestamped in today's daily note.

Built to remove the friction that stops you writing things down: alt-tabbing to Obsidian, finding
today's note, remembering where you were.

```
Ctrl+Alt+N  →  Add a note  →  Daily note  →  Manually typed  →  type  →  Ctrl+Enter
```

That whole path is keyboard-only: `1` `1` `3`, type, `Ctrl+Enter`. Esc cancels at any step.

## What it does

- **Global hotkey** (default `Ctrl+Alt+N`, rebindable) opens a screen-centred modal.
- **Three sources for a detail** — the current screen, the clipboard, or typed by hand.
- **Two destinations** — today's daily note, or an independent note that leaves a
  `[[wiki-link]]` behind in the daily note so the day's record stays complete.
- **Sub-folders** — type `Meetings/Standup` as the note name and the folders are created for you.
- Lives in the tray, starts at login, and stays out of the way.

## Requirements

- Windows 10/11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) to build

## Getting started

```
dotnet build Secretary.sln
dotnet run --project src/Secretary.App
```

On first run the Settings window opens and asks for your vault. Two things to set:

| Setting | Notes |
|---|---|
| **Obsidian vault root** | The folder containing `.obsidian`. Turns green once found. |
| **Daily notes folder** | Must match Obsidian's own daily-notes setting (`daily` by default). |

The preview line under it shows exactly which file today's entry will go to — check it matches
what Obsidian opens.

### Health check

```
Secretary.App.exe --selftest
```

Runs headless, creates no window, and exits 0 if the hotkey chord is available, monitors resolve,
and screen capture works. It reports the capture size against the 2576 px limit that vision
models downscale to, which is the number that decides whether small on-screen text stays
readable. Useful for telling "the app is broken" apart from "the environment changed".

If the app fails to start, it writes `%APPDATA%\Secretary\crash.log` and shows the exception
rather than vanishing silently — a `WinExe` has no console, so an unhandled startup exception
would otherwise produce no feedback at all.

## Captures never leave your machine

Screen captures are taken on demand, shown in the modal for reference, and discarded. Nothing is
transmitted anywhere: there is no HTTP client, no network dependency, and no API key in this
codebase. `SendCapturesToApi` ships `false` and is the single switch that would ever change that.

Capture is also strictly on demand. There is no timer, no polling, and no background capture —
partly because that would be a privacy problem, and partly because continuous screen capture is
behaviourally indistinguishable from spyware and gets blocked by endpoint AV.

If you work on a machine that displays customer data, note that sending screenshots to any
third-party model is a data-processing question, not just a technical one. That's why
transmission is a deliberate, separate, off-by-default step.

## Design notes

Three decisions that aren't obvious from the code:

**Capture happens before the modal exists.** The foreground window is sampled and the screen
grabbed inside the hotkey handler. The moment the modal is shown it becomes the foreground
window, so doing either afterwards would resolve to — and photograph — the modal itself.

**Dates are formatted with `InvariantCulture`, always.** Obsidian's daily-note format uses
English month and day names (`2026/07-July/2026-07-29-Wednesday.md`). On a machine with a
non-English locale, `CurrentCulture` produces `07-juli/...-onsdag.md` and every note silently
lands in a parallel tree Obsidian never reads. There are tests pinning this under four locales.

**Writes assume other processes own the file too.** The vault is usually cloud-synced and
Obsidian normally has today's note open. Every write is a single read-modify-write that closes
its handle immediately, serialised per-path in-process and retried with backoff on a transient
external lock. The file's existing CRLF/LF convention is preserved so the app never introduces
mixed line endings into a note you edit by hand.

## Project layout

| Project | Contains |
|---|---|
| `src/Secretary.Core` | Note writing, path resolution, settings, hotkey parsing, screen geometry. No UI, no platform calls. |
| `src/Secretary.App` | Avalonia UI, tray icon, Win32 interop, self-test. |
| `tests/Secretary.Core.Tests` | Unit tests for everything in Core. |

Core is deliberately free of both UI and platform dependencies, which is what makes the
interesting logic — locale-safe paths, concurrent writes, traversal-safe note names, which
monitor a window is on — testable without a display.

### A note on the Avalonia version

Pinned to **Avalonia 11.3.x on .NET 8**, and `global.json` pins the SDK to match. Avalonia 12's
XAML source generator requires Roslyn 4.14, which ships with the .NET 9/10 SDKs; under SDK 8
`InitializeComponent` is never generated and every code-behind fails to compile. Moving to
Avalonia 12 means moving the whole solution to a newer SDK.

Relatedly: **do not hand-write `InitializeComponent`.** Avalonia generates
`InitializeComponent(bool loadXaml = true, bool attachDevTools = true)`, and the generated method
is what assigns the `x:Name` fields. A hand-written parameterless overload compiles cleanly, wins
overload resolution at the call site, loads the XAML — and leaves every named control `null`,
with no build warning.

## Not implemented yet

- **AI extraction.** The original design has a vision model read the capture and offer one-click
  chips ("ticket 1234", "CS0246 in WidgetController.cs") alongside the text box. The capture path is
  built and proven locally; the model call is not, and needs an API key.
- **Clipboard history.** Reads the current clipboard only. Windows clipboard history (`Win+V`) is
  off by default and, once on, retains your last 25 copies — an opt-in worth making consciously.
- **macOS.** The UI is Avalonia and portable; the tray icon, global hotkey and screen capture are
  Win32 and would each need a platform shim.

## Licence

Not yet chosen.
