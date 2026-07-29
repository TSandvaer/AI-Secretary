# Secretary — project instructions

A Windows tray app (Avalonia 11.3 / .NET 8) that captures a detail into an Obsidian vault via a
global hotkey. See `README.md` for what it does and how to run it.

## Workflow — advise before you implement

Before a **non-trivial** implementation task, consult the `advisor` agent first: dispatch it via
the Agent tool with `subagent_type: "advisor"`. It is read-only (Read/Grep/Glob/WebFetch), runs on
Fable, and returns a `file:line`-anchored plan — approach, ordered steps, risks, verification.
Implement its plan rather than re-deriving one.

A PreToolUse hook (`.claude/hooks/advisor-reminder.sh`) nudges once per session on the first
substantive edit under `src/`. It is non-blocking and stays silent once the advisor has been
consulted. Skip the advisor for genuinely trivial edits — a typo, a comment, a one-line guard.

Advice is cheap relative to rework here, because the expensive failures in this codebase are not
logic errors. See "What the tests cannot see" below.

## Hard constraints

Violating any of these is a defect, not a style choice. Each one cost real debugging time.

**Avalonia is pinned to 11.3.x, and `global.json` pins the SDK to 8.0.423.** Avalonia 12's XAML
source generator requires Roslyn 4.14, which ships with the .NET 9/10 SDKs. Under SDK 8
`InitializeComponent` is never generated and every code-behind fails `CS0103`. Do not propose an
Avalonia upgrade as a fix for anything; it means moving the whole solution to a newer SDK.

**Never hand-write `InitializeComponent`.** Avalonia generates
`InitializeComponent(bool loadXaml = true, bool attachDevTools = true)`, and *that* generated
method is what assigns the `x:Name` fields. A hand-written parameterless overload compiles at zero
warnings, wins overload resolution at the call site, loads the XAML — and leaves every named
control `null`. The symptom is a `NullReferenceException` in a constructor, far from the cause.

**All date formatting uses `InvariantCulture`.** Obsidian's daily-note format uses English month
and day names (`daily/2026/07-July/2026-07-29-Wednesday.md`). The development machine runs `da-DK`,
where `CurrentCulture` yields `07-juli/...-onsdag.md` — every note silently lands in a parallel
tree Obsidian never reads. `DailyNotePathTests` pins this under four locales.

**`Secretary.Core` takes no UI and no platform dependencies.** That separation is the reason the
interesting logic — locale-safe paths, concurrent writes, traversal-safe note names, which monitor
a window is on — is testable without a display. Anything needing Avalonia or Win32 goes in
`Secretary.App`.

**Captures leave the machine only when `SendCapturesToApi` is true.** It is the single transmission
gate in the app and it ships `false`. Do not add a network call anywhere else, and do not construct
`ClaudeCodeDetailExtractor` without checking it.

**Nothing on the hotkey or tray path may throw.** Those handlers run on the dispatcher; an escaping
exception terminates the tray process, and the user just finds the app gone. Route through
`SafeShowModal` / `SafeShowSettings`, which log to `CrashLog` and keep the process alive.

**Capture is resolved before the modal exists.** The foreground window is sampled and the screen
grabbed inside the hotkey handler. Once the modal is shown it *is* the foreground window, so doing
either afterwards resolves to — and photographs — the modal.

**Writes assume other processes own the file.** The vault is cloud-synced and Obsidian normally has
today's note open. Every write is a single read-modify-write that closes its handle immediately,
serialised per-path in-process, retried with backoff on transient locks, and preserves the file's
existing CRLF/LF convention.

## What the tests cannot see

The Core suite is thorough and has caught almost nothing that actually broke. Every runtime defect
so far lived in the seam between Avalonia and our code:

| Defect | Why tests missed it |
|---|---|
| Shadowed `InitializeComponent` → all controls null | Compiles clean; only fails when a view is constructed |
| Modal constructor threw on an unconfigured vault | Core method throwing is *correct*; the caller was wrong |
| Exception in the hotkey handler killed the process | Dispatcher behaviour, invisible to a unit test |

So when planning UI or interop work: assume unit tests will not catch it, and state what will —
usually `--selftest`, the crash log, or a specific thing a human must click.

## Verification

| Command | Purpose |
|---|---|
| `dotnet build Secretary.sln -v minimal --nologo` | Must be **0 errors and 0 warnings** |
| `dotnet test Secretary.sln --nologo -v quiet` | The Core suite |
| `Secretary.App.exe --selftest` | Headless: hotkey availability, monitors, capture. Exits 0 on success |
| `Secretary.App.exe --selftest-extract` | End-to-end chip extraction with the raw CLI response |
| `%APPDATA%\Secretary\crash.log` | Where startup failures land — this is a `WinExe` with no console |

Prefer `--selftest` over launching the GUI when checking whether the environment still works: it
distinguishes "the app is broken" from "the machine changed".

## Conventions

- Comments explain *why*, especially where the code looks odd because of a constraint above.
  Do not narrate what the next line does.
- New behaviour in `Secretary.Core` ships with tests. UI and interop changes ship with a note on
  what the human needs to click.
- Do not commit or push unless asked.
