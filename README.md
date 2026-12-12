# spec-watcher

A full-screen terminal dashboard that watches a repository's specs folder and shows every spec's
**name, status, and task progress** in one live, navigable table. Arrow-key/mouse navigation with a
per-spec detail view that shows the whole spec.

Built for the Agent OS / ue-specs spec convention: one date-prefixed folder per spec under
`docs/specs`, each with a `spec.md` (status in YAML frontmatter, title in a blockquote header),
`spec-lite.md` (one-paragraph summary), and usually a `tasks.md` (checkbox tree). Specs that still
carry a legacy `> Status:` line are read too.

List columns: **Name · Status · Progress · Folder**. Press **Enter** (or click a row) to open the
full spec + task checklist.

![spec-watcher list view](docs/screenshots/specwatcher-main-screen.png)

## Install

```sh
# Windows
winget install UsualExpat.SpecWatcher

# macOS (Apple Silicon and Intel)
brew install mgpeter/tap/spec-watcher
```

Both install a self-contained `spec-watcher` command (no .NET runtime required) published by Usual
Expat Limited. See [docs/publishing-winget.md](docs/publishing-winget.md) and
[docs/publishing-homebrew.md](docs/publishing-homebrew.md) for how releases are cut and how each
package is maintained.

## Requirements

Only to build from source:

- .NET 10 SDK

## Run

```sh
# watch ./docs/specs of the current directory
dotnet run --project SpecWatcher.CLI

# watch another repo
dotnet run --project SpecWatcher.CLI -- C:\repos\personal\car-tracker

# custom specs folder and 30s interval
dotnet run --project SpecWatcher.CLI -- C:\repos\personal\car-tracker -s docs/specs -i 30
```

Build a binary:

```sh
dotnet build -c Release
# → SpecWatcher.CLI/bin/Release/net10.0/spec-watcher(.exe)
```

## Options

| Argument / Option        | Default              | Description                                   |
| ------------------------ | -------------------- | --------------------------------------------- |
| `[REPO_PATH]` (position) | current directory    | Repository root to watch.                     |
| `-s, --specs-path`       | `docs/specs`         | Specs folder, relative to the repo or absolute. |
| `-i, --interval`         | `60`                 | Auto-rescan interval in seconds (min 1).      |
| `--drift-idle-days`      | `0`                  | Flag In-progress specs untouched this many days as idle (`0` = off). |
| `--no-flags`             | off                  | Hide the drift/idle attention layer.          |
| `--read-only`            | off                  | Turn off ticking tasks and editing the status in the detail view. |
| `-t, --theme`            | `harbour`            | Colour theme: `harbour`, `paper`, `phosphor` or `ember`. See [Themes](#themes). |
| `--once`                 | off                  | Scan once, emit the board to stdout, and exit. Never enters the TUI. |
| `-f, --format`           | `table`              | Output format: `table`, `json`, or `md`. `json`/`md` imply `--once`. |
| `--fail-on`              | none                 | Comma list of statuses (`planning`, `ready`, `in-progress`, `testing`, `done`, `on-hold`, `superseded`, `unknown`; `complete` is an alias for `done`); any matching spec fails the gate (exit `2`). |
| `--min-progress`         | none                 | `0`–`100`; any spec with tasks below N% complete fails the gate (exit `2`). |

## Headless & CI mode

`--once` (or any of `--format json|md`, `--fail-on`, `--min-progress`) runs a single scan, writes the
board to stdout in the chosen format, and exits — no TUI, no services, no persisted state. This is
also what happens automatically when output is piped or the terminal is non-interactive.

```sh
# machine-readable snapshot you can pipe into jq, a dashboard, or a badge generator
spec-watcher --once --format json

# GitHub-flavored Markdown table for a wiki / PR description / status email
spec-watcher --once --format md

# CI gate: fail the run (exit 2) if any spec is still planning or in progress
spec-watcher --fail-on planning,in-progress

# CI gate: fail if any spec with tasks is below 80% complete
spec-watcher --min-progress 80
```

**Exit codes:** `0` = scan succeeded and the gate passed (or none was set) · `1` = scan error
(missing specs dir / IO) · `2` = gate failure (a `--fail-on` match or `--min-progress` shortfall).
When a gate trips, the offending specs are listed in the output (and in the JSON `gate.violations`
block), and the board is still emitted first.

The `--format json` output is a **stable, versioned schema** (camelCase field names, kebab-case
`status`): it is the single source of truth a README status badge or `spec-status.json` integration
consumes. Within a `schemaVersion` it only changes additively. Schema 2 (spec-watcher 2.0) uses the
seven status values (`planning`, `ready`, `in-progress`, `testing`, `done`, `on-hold`, `superseded`,
plus `unknown`) where schema 1 had `complete`, and `summary` counts each of them. For a spec with a
frontmatter status, `statusRaw` holds its `status_note`. See [CHANGELOG.md](CHANGELOG.md).

## Keys & mouse

**List view**

| Input                    | Action                          |
| ------------------------ | ------------------------------- |
| `↑` / `↓`                | Move selection                  |
| `PgUp` / `PgDn` / `Home` / `End` | Jump                    |
| `Enter`                  | Open the selected spec          |
| **Left-click** a row     | Open that spec                  |
| **Scroll wheel**         | Move through the list           |
| `R`                      | Rescan immediately              |
| `T`                      | Next theme                      |
| `Q` / `Esc`              | Quit                            |

**Detail view**

| Input                    | Action                          |
| ------------------------ | ------------------------------- |
| `↑` / `↓` / `PgUp` / `PgDn` / **wheel** | Scroll the spec  |
| `Tab` / `Shift+Tab`      | Focus the status, then each task |
| `Space`                  | Tick or untick the focused task, or open the status picker |
| **Drag** over text       | Select & auto-copy to clipboard |
| `Esc` / `Backspace` / `←`| Back to the list                |
| `T`                      | Next theme                      |
| `Q`                      | Quit                            |

Mouse (wheel + click + drag) works on Windows (Windows Terminal / conhost) and in macOS and Linux
terminals that support xterm mouse reporting (Ghostty, iTerm2, Terminal.app, kitty, WezTerm, tmux).
A **left-drag** selects text and copies it to the clipboard automatically on release (a plain click
still opens the row), which is most useful in the detail view. The highlight clears on the next key
press or scroll. On macOS the copy goes through `pbcopy`; elsewhere it uses the terminal's OSC 52
clipboard sequence (in tmux, enable `set-clipboard on`). Because the app owns the mouse, use your
terminal's bypass modifier (usually **Shift**-drag) for a native selection. When input is redirected
the app runs keyboard-only.

## How it reads a spec

- **Name** — the `> Spec:` line in `spec.md` (falls back to the de-slugged folder name).
- **Status** - the `status:` key in `spec.md`'s YAML frontmatter, as written by ue-specs'
  `spec-status.sh`, with `status_note` shown alongside it:

  ```markdown
  ---
  status: in-progress
  status_note: "QA pass on the docking HUD still to run"
  status_updated: 2026-12-11
  ---
  ```

  | Value         | Shown as        | Meaning                                                    |
  | ------------- | --------------- | ---------------------------------------------------------- |
  | `planning`    | ◐ Planning      | Being drafted, or awaiting the owner's review              |
  | `ready`       | ◇ Ready         | Approved, with tasks written                               |
  | `in-progress` | ● In progress   | At least one task started                                  |
  | `testing`     | ◑ Testing       | Every task ticked; QA, verification or the commit to come  |
  | `done`        | ✔ Done          | Implemented, verified and committed                        |
  | `on-hold`     | ◌ On hold       | Paused on purpose by the owner                             |
  | `superseded`  | ✕ Superseded    | Replaced by another spec, or dropped                       |

  Any other frontmatter value shows as `?` with the value, so it stands out. A spec without a
  frontmatter status falls back to its legacy `> Status:` line, read with the same table as
  `spec-status.sh migrate` (`Ready for implementation (...)` reads as Ready, `Implemented` as Done,
  and so on); a legacy spec with no recognisable status and every box ticked reads as Done.
- **Progress** — completed vs total `- [ ]` / `- [x]` checkboxes in `tasks.md` (shows `—` when absent).
- **Folder** — the raw folder slug, e.g. `2026-07-19-starter-check-selection`.
- **Detail view** — renders the full `spec.md` (Overview, User Stories, Scope, …) plus the `tasks.md`
  checklist, loaded fresh from disk when opened.
- **Drift** - a `⚠` flag when the status and the ticks disagree: Testing or Done with a box
  unticked, Planning or Ready with a box ticked, or In progress with every box ticked. On hold and
  Superseded specs are never flagged.

### Editing the status

In the detail view, `Tab` to the status and press `Space` to open the picker. For a spec with a
frontmatter status it offers the seven values and writes the frontmatter the way
`spec-status.sh set --force` does: `status` and `status_updated` are set, `status_note` is
cleared, and the lifecycle dates move with the status (`approved` on Ready, `started` on the first
In progress, `completed` on Done, `held_from` on On hold). Other keys, their order, line endings
and the rest of the file are left as they were. spec-watcher does not enforce the transition rules:
the person at the keyboard is the spec's owner. A legacy spec keeps the old picker, which rewrites
its `> Status:` line.

![spec-watcher detail view](docs/screenshots/specwatcher-spec-details.png)

## Behavior notes

- The watch timer runs off the UI thread, so scanning never blocks input or redraws.
- Full-screen uses the terminal's alternate screen buffer and restores it on exit.
- On Windows, the console input mode is switched to deliver mouse events (QuickEdit is temporarily
  disabled) and restored on exit.
- On macOS and Linux, the tty is put into raw mode with `stty` and mouse reporting is switched on;
  both are restored on exit, including after Ctrl+C.
- When output is piped or the terminal is non-interactive, it takes the headless path (a single
  static table by default) and exits — see [Headless & CI mode](#headless--ci-mode).

## Themes

The dashboard comes in four colour themes, all built on the [Usual Expat](https://usualexpat.com)
palette:

| Theme      | Look                                                  |
| ---------- | ----------------------------------------------------- |
| `harbour`  | Dark slate with brand blue. The default.              |
| `paper`    | Light, navy text on off-white.                        |
| `phosphor` | Green-screen terminal with amber highlights.          |
| `ember`    | Brand navy with an orange accent.                     |

Press `T` in the dashboard to switch to the next theme. The choice is saved to
`~/.config/spec-watcher/config.json` (`$XDG_CONFIG_HOME` is honoured; on Windows it is
`%APPDATA%\spec-watcher\config.json`) and used next time. `--theme` overrides the saved choice for
one run. A theme paints its own background, so it looks the same whatever your terminal's colours
are; terminals without 24-bit colour get the nearest colours they can show.

## Project layout

```
SpecWatcher.slnx            # solution
SpecWatcher.CLI/            # the SpecWatcher.Console project
  SpecWatcher.Console.csproj
  Program.cs               # CommandApp entry point
  WatchSettings.cs         # CLI args/options + validation
  WatchCommand.cs          # Full-screen TUI: list + detail, nav, mouse, timer scan loop
  Theme.cs                 # The four colour themes and the background painter
  UserConfig.cs            # Saved preferences (the theme) in ~/.config/spec-watcher
  SpecScanner.cs           # Enumerate + parse spec folders (off-thread)
  SpecParser.cs            # Pure parsing of spec.md / spec-lite.md / tasks.md
  Models.cs                # SpecRow, SpecStatus, ScanResult, SpecDetail (immutable)
  Input/                   # IInputSource: Windows ReadConsoleInput, Unix raw tty + ANSI/SGR mouse parser, ReadKey fallback
docs/product/              # Mission, tech stack, roadmap, decisions
```
