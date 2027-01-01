# StreamWall - Handoff

Written 2027-01-01, when the project moved from `E:\code\StreamWall` to
`E:\code\apps\StreamWall`. What a new session needs that the other docs do not say.
Start with `CLAUDE.md` (Privacy first), then `Docs/workplan.md`.

## Where things stand

No feature is open and nothing is half done. v0.4.1 is the latest release and is what is
installed on this PC.

**The last CI run is red** (run 53189038241, commit `bbe26bc`, docs only). The secret
scan and the tests passed; the `release` job failed. Nothing was published or changed.
The fix is step 1 below.

Done since v0.3.0: browser tabs in a column down the side, the collapsible rail, the
always-visible VPN item, the updater fix (0.4.1), the single `ci.yml`, and the wall map
click fix.

Next, in order:

1. **Fix "Decide whether to release" in `.github/workflows/ci.yml`.** It hides the output
   of `gh release view` and takes any failure as "not released yet". On that run the
   lookup failed (the reason was hidden, so it is unknown), so the job built v0.4.1 again
   and stopped at `gh release create`: "a release with the same tag name already exists".
   - Carry on only when the error is "release not found". For any other error, print it
     and stop. Keep the 0.0.0 and private-repo rules.
   - Lint with actionlint. Rerunning the failed job may turn the run green, but does not
     fix this.
   - RingView has the same step, and other apps given the same workflow change may too.
     Ask the user before touching another repo.
2. **The wall map click fix is not released.** It is on `main` but came after 0.4.1. It
   ships with the next version bump (the user decides when to bump).
3. **Watch that release closely.** It is the first real run of two things:
   - creating a release from `ci.yml` (its publish and pack steps did run, and passed, in
     the red run above);
   - the updater fix, as the first update installed *from* 0.4.1. Use "Restart and
     install" with the VPN setting on, then check the version in the rail. If it fails,
     read `%LOCALAPPDATA%\velopack\velopack_StreamWall.log`.
4. **M4, the rest of wall polish:** presets, expand a cell, always-on-top walls, global
   hotkeys, the 12-cell measurement. Then M5 and M6 (`Docs/workplan.md`).

## Decisions not written down elsewhere

- The user wants a **mockup before a visible layout change**, then the change.
- Browser tabs keep the order speaker, title, X, and their column never collapses.
- On per-app VPN routing, in the user's words: "This seems like babysitting that I don't
  really want to do." Do not bring split tunneling back as the answer.
- A tab opened from a link may load in the background if it is silent until visited: "I
  just don't want to have to unmute a tab, but if it does it for me when I swap to it, it
  is fine."
- The open question in `Docs/workplan.md` about keeping Velopack releases is answered in
  practice: every version since 0.1.0 has shipped that way.

Written into the docs with this handoff: the sidebar icon, and that "Restart and install"
disconnects the VPN (`Docs/DESIGN.md`); why the wall map redraws only on a change
(`Docs/workplan.md`).

## Tried and failed

- **A split-tunnel rule for StreamWall or `msedgewebview2.exe`.** `expressvpnctl set
  split-app` needs admin and only offers bypass and remove; even elevated it added no
  "use VPN" rule. WebView2's path also changes with every update. The online docs were
  wrong for the installed version (14.3.1).
- **Velopack's `ApplyUpdatesAndRestart`.** It ends the process on the spot, which skips
  the save and leaves child processes behind.
- **Calling a failing test a timing hiccup.** The wall map failure was first put down to
  load. It was a real bug. Look for the cause the first time.
- **Tests with the `.exe` directly** (`StreamWall.App.Tests.exe --filter-method`) exit
  with code 3 and run nothing. Use `dotnet test --project ... --filter-method`.

## Known bugs and gaps

- The release check in `ci.yml` takes a failed lookup as "not released" (step 1 above).
- If StreamWall crashes or is killed, its `expressvpnctl monitor` can stay running. Since
  0.4.1 that no longer blocks updates; it is only a leftover process.
- The `dotnet` job in `ci.yml` skips its tests, and still passes, if `StreamWall.slnx` is
  missing. Releases depend on that job, so the check is worth removing. Left as it was on
  request.
- `UiHarness.Click` can aim before the window has drawn its first frame. No test fails
  from it today, but it is the first thing to suspect if a first click goes missing.
- Nobody has confirmed with an IP check that pages go through the VPN. The hold (no page
  exists until "Connected") is tested with a pretend VPN and the demo site.
- Traffic in the moment before ExpressVPN reports a drop is up to its Network Lock.

## Used outside this folder

`E:\code\scratch`: **none.** Nothing there belongs to StreamWall or is needed by it.

App data (not in the repo; never open the config or the browser profiles from tools):

| Path | What | Needed |
| ---- | ---- | ------ |
| `%LOCALAPPDATA%\StreamWall` | The installed app (Velopack) | Yes |
| `%APPDATA%\StreamWall\App` | The installed app's encrypted config and logs | Yes |
| `%APPDATA%\StreamWall\Dev` | The dev copy's config and logs | Yes, for dev runs |
| `%LOCALAPPDATA%\StreamWallData\WebView` | The signed-in browser profile | Yes |
| `%LOCALAPPDATA%\StreamWallData\DevWebView` | The dev copy's profile | Yes, for dev runs |
| `%LOCALAPPDATA%\StreamWallData\DemoWebView` | The demo's profile | No, recreated |
| `%LOCALAPPDATA%\StreamWallData\Spike` | By its name, left from the M1 spike, whose code is gone | Probably not; not opened |
| `%LOCALAPPDATA%\velopack\velopack_StreamWall.log` | The updater's log | Useful |

None of these depend on where the repo is.

Programs: the .NET 10 SDK, Git Bash, `gh`, `gitleaks` (WinGet), ImageMagick (only
`gen-icons.sh`), Docker with the `rhysd/actionlint` image (linting `ci.yml`), and
`C:\Program Files\ExpressVPN`. `vpk` is **not** installed; only `Scripts/pack.sh` needs it.

Other files:

- `C:\Users\matt\.claude\CLAUDE.md` and `C:\Users\matt\.claude\stack\` (the user's rules
  and stack choices).
- `C:\Users\matt\.claude\projects\E--code-StreamWall\`: this project's Claude memory and
  past sessions. **It is tied to the old folder path,** so a session in the new folder
  starts without it. It holds one memory, repeated here: when a design question has
  several good answers, build them as a setting with the recommended one as default and
  test every option; use standard icon buttons with tooltips rather than words or menus.
- RingView, Klakr and Updatr, as patterns to read only. Nothing here builds from them.

## What a fresh clone would not have

- **Settings:** `core.hooksPath` = `.githooks` (the gitleaks pre-commit scan). Run
  `git config core.hooksPath .githooks` once per clone. A copied folder keeps it.
- **Ignored files that matter:** none. Only `bin/` and `obj/` (about 5 GB), which a build
  recreates. `obj/` stores full paths, so build once after moving the folder.
- **Empty folder:** `TestResults/`, not needed.
- **Stashes:** none. **Local-only branches:** none. **Other worktrees:** none.
- **Unpushed commits:** none, apart from the commit that adds this update.
