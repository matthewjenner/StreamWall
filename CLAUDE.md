# CLAUDE.md

Guidance for working in this repo. `Docs/` holds the design, the architecture,
and the work plan (living tracker + decisions log). This file is the quick
orientation - read it first, and read **Privacy** before touching anything.

## What this is

StreamWall - a Windows app that shows many signed-in web video streams at once
as an always-on video wall. One or more borderless windows ("walls") each hold
a grid of cells; each cell is an embedded WebView2 trimmed to a single
`<video>`. It replaces opening ~12 browser tabs on a site that needs a login
and starting Picture-in-Picture in each one.

It is **.NET 10 + Avalonia 12**, following Klakr's layout and the standards of
Updatr and RingView (the newest local apps), released with Velopack from this
**public** repo. `Docs/workplan.md` has the phases and decisions.

Status: **v0.4.1.** The control panel (a collapsible Darkroom side rail: Browser
with draggable tabs down its side, where it opens / Walls / Streams / Settings), 1-3 wall windows,
Send to wall with the picker, ExpressVPN auto-connect, and the demo site work. Next: M4 wall polish, M5 resilience (see `Docs/workplan.md`).

## Privacy (non-negotiable)

The site, its URLs, hosts, account names and credentials are **sensitive**.
They must never appear in the repo, git history, logs, diagnostics, error
text, or any AI transcript. The repo is public, so this also means "never
published".

- **Never ask for, guess, print or echo real URLs, domains or credentials.**
  Code, tests, docs, samples and commit messages use placeholders under
  `example.invalid` (e.g. `https://stream.example.invalid/view/1`).
- **Nothing site-specific is hard-coded.** Every URL and selector
  is captured from the Browser tab or entered by the user in the app at runtime.
- **Never open, read or parse** the encrypted config (`%APPDATA%\StreamWall\App\config.dat`)
  or the WebView2 profiles (`%LOCALAPPDATA%\StreamWallData\`) from tools.
  The log files are safe to read: they are redacted and pseudonymized by design.
- **Sites appear only as pseudonyms** (`site-7f3a9c`) and streams as cell
  index + stream pseudonym (`cell 3 stream-1b2c4d`). User-given labels are
  never logged (users can type anything into a label).
- **Review the UI with `--demo` screenshots, never the real wall.** Never
  capture the real app's windows (they show the user's streams).
- Diagnostics go through typed `DiagLog` methods, which redact; no free-form
  log strings elsewhere. A URL-shaped string reaching a log is a bug.

## Commands

```bash
dotnet build StreamWall.slnx
dotnet test --solution StreamWall.slnx    # MTP runner (global.json); conventions, unit, headless UI
dotnet run --project Src/StreamWall.App   # the real app, your config
dotnet run --project Src/StreamWall.App -- --demo   # demo site, memory-only config/log, demo-only profile
dotnet run --project Src/StreamWall.App -- --demo --screenshot <folder>  # Send to wall, PNGs, quit
./Scripts/run.sh [Debug|Release] [app args]     # clean, build, run
./Scripts/bump-version.sh [Major|Minor|Patch]   # edits Directory.Build.props only
./Scripts/gen-icons.sh <art.png>                # regenerate Assets/icon.ico + icon.png (ImageMagick)
```

`./Scripts/pack.sh [folder]` builds the Velopack installer locally (needs `dotnet tool install -g vpk --version 1.2.161`). Headless UI tests cannot run WebView2,
so anything involving cells or the Browser is checked with `--demo --screenshot`
and by reading the PNGs (demo pages only, never the real app).

Enable the pre-commit scan once per clone: `git config core.hooksPath .githooks`
(runs gitleaks on staged changes: secrets, plus any URL whose host is not on the
`.gitleaks.toml` allowlist; CI scans the full history).

## Layout

```
Src/StreamWall.Core/       Pure logic. Now: Config (AppConfig, WallConfig, WallLayout, ConfigRules,
                           ConfigDocument, ConfigRepository + IConfigStore), Diagnostics (DiagLog,
                           LogRedactor, Pseudonymizer), Presentation (UrlMask, WallMap),
                           StreamLabels (page-title labels), BrowserConfig + BrowserRules (tabs,
                           zoom per site), UpdateService, VpnService. Later:
                           presets, CellWatchdog, CellDisplay.
                           net10.0, no packages, no P/Invoke (CorePurityConventionTests).
Src/StreamWall.Platform/   Windows services. Now: DpapiConfigStore (config.dat, atomic, sets an
                           unreadable file aside), FileDiagSink, AppPaths. Later: profile
                           hygiene. SingleInstance, VelopackUpdater and ExpressVpnClient are in.
Src/StreamWall.App/        Avalonia app -> StreamWall.exe: AppHost (composition root, real or
                           --demo), WallManager + WallWindow + CellView (1-3 walls), the control
                           panel (MainWindow rail + pages, BrowserView, PickerWindow incl. swap
                           mode, WallMapView), Icons (standard glyph buttons for the strip),
                           Darkroom (App.axaml's brushes for code-built views), Assets/Fonts,
                           Web/ (WebEnvironment, ControllerZoom, injected Scripts/, the DemoSite),
                           BrowserTabView (one per tab), OpenInBrowserDialog, Screenshots.
                           Later: tray. Program runs Velopack's hooks and the single-instance guard.
Tests/StreamWall.Core.Tests/     Conventions (ASCII, US English, Core purity, URL allowlist),
                                 redaction, pseudonyms, config rules/document/repository.
Tests/StreamWall.Platform.Tests/ Real DPAPI round-trip and quarantine, log file, paths (temp folders).
Tests/StreamWall.App.Tests/      Headless UI tests on the demo host (UiHarness; not Avalonia.Headless.XUnit).
Scripts/                   run, bump-version, pack, gen-icons.
Directory.Build.props      Version + shared Windows TFM.
Directory.Build.targets    Drops WebView2's WPF/WinForms references (MSB3277).
Directory.Packages.props   Central package versions (check nuget.org before adding/bumping).
```

## Conventions

- **ASCII and US English** everywhere authored, enforced by
  `AsciiConventionTests` / `UsEnglishConventionTests`. Build non-ASCII data
  (the masking dot, status dots) from char codes.
- **No real hosts in the tree**, enforced by gitleaks' `non-placeholder-url`
  rule (pre-commit and CI) and `UrlAllowlistConventionTests`, which reads the
  same rule and allowlist from `.gitleaks.toml` (one source of truth): any URL
  whose host is not on the allowlist (`example.invalid`, `*.example`, and
  named build/docs hosts) fails. `gitleaks dir` also scans ignored build output
  (`bin/`, `obj/`, the generated clip); the git scans that matter do not.
- **Redaction order matters.** `LogRedactor` replaces URLs, then registered
  terms, then token shapes (JWT, Bearer, cookie headers) before generic
  `key=value`; the reverse leaks `Authorization: Bearer <token>`. Add a test
  case for any new shape.
- **Update `Docs/` in the same change** as the code it describes.
- **Core is pure and clock-free.** State machines take an injected
  `TimeProvider`; tests drive them with `FakeTimeProvider`.
- **WebView2 is UI-thread bound.** Every web view call happens on the Avalonia
  UI thread and is awaited; no `.Result`, `.Wait()` or `Thread.Sleep` on any
  path the UI waits on.
- **MVVM:** CommunityToolkit.Mvvm (`[ObservableProperty]`, `[RelayCommand]`),
  compiled bindings, ViewModels never reference Views; visual rules live in
  Core (`CellDisplay`), view models stay thin.
- **Look: Darkroom.** Tokens and style classes live in `App.axaml` (card, well, title,
  quiet, icon, nav, tab, mapcell); code-built views use classes and `Darkroom.Brush(key)`,
  never their own colors. Avalonia type selectors match the exact type: style a subclass
  (`TabHeader : Border`) with `:is(Border).tab`.
- **Airspace:** native web views draw above Avalonia content, so nothing
  renders over a cell. Per-cell controls live in a strip beside the cell, and
  pointer input (drag-to-swap, double-click expand) happens on the strip.
- **Injected scripts are embedded resources**, plain JS, idempotent (safe to
  run twice), and never send URLs, titles or page text back to the host - only
  structural facts (counts, booleans, `currentTime`).

## Gotchas

- **One WebView2 environment for everything.** Every cell and the Browser tab
  must be created with identical environment options (user-data folder and
  browser arguments), or creation fails. That shared profile is what makes one
  sign-in authenticate every cell.
- **Dev and installed copies are separate.** Only the Velopack-installed copy
  uses `StreamWall\App` + `StreamWallData\WebView`. Every run from the repo -
  Debug or Release, `artifacts/publish` - is a dev copy (decided at startup by
  Velopack's `IsInstalled`, not by build configuration): `%APPDATA%\StreamWall\Dev`,
  `%LOCALAPPDATA%\StreamWallData\DevWebView`, its own single-instance names, and
  "(dev)" in the title. **Work only with dev data:** tail
  `%APPDATA%\StreamWall\Dev\logs\streamwall.log`, never the installed copy's log
  unless the user asks, and never its config or profile.
- **The WebView2 SDK's raw COM interfaces cannot be used from C#.** They are
  embedded interop types (`[TypeIdentifier]`), invisible to the compiler even
  though reflection lists them. Declare what you need yourself, with the GUID
  and method order read from the SDK's metadata (see `ControllerZoom`). COM
  events into self-declared handlers did not fire; poll instead.
- **Headless tests have no WebView2:** `UiHarness` sets `WebEnvironment.Enabled
  = false`, so views that would host a web view show nothing and everything
  around them still runs. Check web view behavior with `--demo --screenshot`,
  whose report also verifies zoom per site end to end.
- **ExpressVPN holds pages by removing web views.** Anything that creates one must
  check `WebEnvironment.Held` and follow `HeldChanged`, or it leaks. Never run
  `expressvpnctl connect`/`disconnect`/`set` from tools or tests: it changes the
  user's real VPN (`get` and `monitor` are safe).
- **The app icon** is `Src/StreamWall.App/Assets/icon.ico` (exe via `ApplicationIcon`, every
  window via `AppIcon`, the installer via `vpk --icon`). Regenerate from new artwork with
  `./Scripts/gen-icons.sh <png>`: it trims and centers edge to edge (no margin: the user wants
  it as large as its neighbors). `IconConventionTests` requires every size, including 256.
- **Updates only act in an installed copy** (Velopack `IsInstalled`); dev, demo
  and `artifacts/publish` runs show no update banner. A downloaded update
  installs on quit (or "Restart and install" in the banner, which is a normal quit
  that comes back). **Any process still using the install folder blocks the update**,
  even just as its working folder: start child processes with their own
  `WorkingDirectory` and end them on quit. Velopack's log is
  `%LOCALAPPDATA%\velopack\velopack_StreamWall.log`.
- **The installed copy locks nothing in the repo,** so rebuilding never needs it
  closed; only a running dev build (`bin/Debug`) blocks a rebuild.

## Release

Releases come from **this repo** with Velopack (`.github/workflows/ci.yml`,
mirroring RingView). Every push and PR runs the secret scan and the tests; on
`main`, once both pass, the `release` job reads `<VersionPrefix>` from
`Directory.Build.props` and, if `v<version>` is not yet a release here,
publishes win-x64 self-contained, runs `vpk pack`, and creates the release on
the commit that was tested.
A push without a bump is a no-op; 0.0.0 never releases.

Flow: `./Scripts/bump-version.sh [Major|Minor|Patch]` -> commit -> push. CI
never bumps or commits. Check the published release before assuming a version
is unshipped (`gh release view v<version>`): the release job is idempotent on the
version. Builds are unsigned (personal use), so SmartScreen may prompt.
