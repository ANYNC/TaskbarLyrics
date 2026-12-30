# Engineering and host integration

Use the relevant [repository contracts](../../taskbarlyrics-clean-code-guardian/references/repository-contracts.md) for compatibility, threading and persistence. Paths below are repository-relative.

## Locate the running version

`TaskbarLyrics.App/SettingsWindow.xaml.cs` checks for `Web/SettingsApp/index.html` in the running application's base directory. If missing, it loads `Web/Settings/settings.html`. A checkout, a Vite preview and an installed application may differ. Inspect the loaded URL or output when source and behavior disagree.

The React source is in `settings-ui/src`. Look at `App.tsx`, the page, `components/ui`, `context/SettingsContext.tsx` and `lib/bridge.ts` as needed. Check effect cleanup, stale closures, rerenders, controlled inputs and portal focus where relevant. Build and inclusion are defined by `BuildSettingsUi` and `IncludeBuiltSettingsUi` in `TaskbarLyrics.App/TaskbarLyrics.App.csproj`. Never patch the generated bundle.

## Trace a settings operation

1. Identify the control, local state and actual outbound payload. Compare `update` with `previewUpdate` before inferring durable behavior.
2. Follow the V1 envelope through `TaskbarLyrics.App/SettingsWebMessageRouter.cs`, the owning handler and any actual store or Windows operation. Check malformed input, duplicate actions, cancellation or late responses when they could change the result.
3. Follow the response into `window.settingsApp.receive` and the rendered state. If the issue concerns reopening, verify what a fresh load reads. Use the fallback page's own bridge for that path.

For desktop lyrics, follow its own scripts, injection order and dispatcher. For positioning, identify the conversion between WPF units and physical pixels. For performance, isolate DOM, bridge and host work before proposing a fix.

## Verify requested changes

Use the workspace test guidance. `npm run test:settings` exercises React behavior and `npm run build:settings` checks the production frontend build. `npm run test:web` covers the separate root Web suite. Add relevant App tests for host behavior. jsdom cannot establish text rendering, Windows focus integration or physical DPI behavior. Report the environment used for those claims.
