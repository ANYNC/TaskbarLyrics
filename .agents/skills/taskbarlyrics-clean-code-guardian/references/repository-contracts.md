# TaskbarLyrics repository contracts

Consult the sections relevant to the boundary being changed. This is a reference, not a mandatory full-read checklist.

## Architecture and dependency direction

- `TaskbarLyrics.Core` owns platform-neutral lyric retrieval, matching, parsing, routing, caching, local media indexing, persistence, and domain policies.
- `TaskbarLyrics.App` owns WPF/WebView2 hosting, Windows SMTC, WinForms NotifyIcon, audio capture, native windows, startup, and composition.
- Core must not reference WPF, WebView2, WinForms, or Windows-window APIs.
- `AppCompositionRoot` is the cross-domain construction boundary. Windows receive services rather than constructing unrelated infrastructure.
- UI hosts route events and lifecycle. Move business decisions, persistence, coordination, and reusable transformations into focused collaborators.

## WebView contracts

- Main settings use React, TypeScript, Tailwind CSS and local Radix wrappers under `settings-ui/src`. Vite generates `TaskbarLyrics.App/Web/SettingsApp`. The host selects this bundle when present, otherwise it loads `TaskbarLyrics.App/Web/Settings/settings.html`.
- Keep fallback settings, lyrics, control panel and native Web tools on their existing HTML/CSS/JavaScript stack. Reuse the owning surface's components and tokens. For shared protocol changes check both settings clients.
- C# and JavaScript communicate through V1 envelopes: `{ version: 1, type, payload }`.
- Reject unknown versions, unknown message types, and invalid payloads safely.
- Keep message names and payload ownership centralized; do not reintroduce parallel switch tables across HTML, JavaScript, and C#.
- Preserve `window.settingsApp` and the lyric injection markers `{{STYLE_CSS}}` and `{{APP_JS}}`.
- Load lyric scripts in deterministic order. Update Vitest and .NET protocol tests when messages change.
- Distinguish a temporary preview, an applied setting and a persisted value. Verify the affected stage and what a later host refresh or reopen will show.

## Settings and persistence

- User settings live at `%APPDATA%\TaskbarLyrics\settings.json`.
- Preserve existing fields and defaults. Read-time migrations must be idempotent; saves write only the current canonical form.
- Use atomic writes for durable state. A read failure must fall back safely without destroying recoverable user data.
- Per-player and per-track offsets must keep their established identity and precedence semantics.
- Never use UI labels as durable status, action, or protocol identifiers.

## Lyrics, media, and caches

- Cache formats and keys are behavior contracts. Version them when parsing, identity, matching, or selection semantics change.
- Prefer stable player song IDs. Do not persist fuzzy metadata matches in a way that can suppress future remote searches.
- Validate cached documents before returning them and remove invalid entries through the cache-store abstraction.
- Local lyrics and cover lookup share `ILocalMediaIndex`; do not add a second directory scan.
- Providers implement boundary interfaces and remain cancellable where their dependencies allow it.
- Preserve provider routing, score thresholds, duration checks, and fallback order unless the task explicitly changes retrieval behavior and adds regression coverage.

## Threading and lifetime

- `LyricsWindowHost` owns a separate STA thread. Access its window only through its dispatcher API.
- Avoid blocking a dispatcher with synchronous waits on asynchronous work.
- Propagate `CancellationToken`; distinguish cancellation from failure.
- Observe background-task exceptions. Make serialization explicit when commands must not overlap.
- Dispose audio capture, native hooks, NotifyIcon, WebView resources, timers, semaphores, and cancellation sources.
- Unsubscribe static/system events and callbacks when their owner closes or is disposed.

## Native windows and DPI

- WPF layout uses device-independent units; Win32 hooks and window rectangles generally use physical pixels. Convert at one named boundary.
- Re-query monitor, work area, taskbar edge, and DPI when showing or repositioning transient windows.
- Native positioning and hit-testing changes require manual checks for resolution changes, scale changes, multiple monitors, negative coordinates, and tray overflow.
- Keep native interop isolated and expose intent through small value objects or adapters.

## Verification and packaging

- Follow the [workspace verification guidance](../../../../AGENTS.md). Main settings tests run via `npm run test:settings`. The targeted Settings tier checks Web assets, the fallback bridge and filtered App tests. It does not cover React behavior.
- For release changes, verify that the intended settings bundle reaches the output. An absent bundle can silently select the fallback.
- Test projects, Vitest, jsdom, and `node_modules` are development-only and must not enter release ZIPs.
- Build outputs, logs, `publish/`, `tmp/`, `bin/`, `obj/`, and `build_verify*/` are not source.
