---
name: taskbarlyrics-clean-code-guardian
description: Review or implement complex TaskbarLyrics refactors and changes crossing persistence, cache identity, WebView protocols, native windows, threading or module boundaries. Use for architecture and regression risk, not routine styling or mechanical edits.
---

# TaskbarLyrics Clean Code Guardian

Follow [workspace instructions](../../../AGENTS.md) for repository paths, change discipline and verification. A review or diagnosis stays read-only. When implementation is requested, preserve behavior outside the requested change.

## Find the contract at risk

Trace the change from its owner to the consumers that would notice a regression. Identify what must survive a failed operation, cancellation, an older settings file or a window closing, as applicable. Read only the relevant sections of [repository contracts](references/repository-contracts.md).

- For persistent data, compare the read, migration, write and recovery paths using the same identity and defaults.
- For asynchronous or native work, follow ownership across dispatchers, callbacks and teardown. Check the late completion path.
- For WebView work, identify the loaded surface and its source before judging a change. Follow a message through both sides when the contract is affected.
- For a refactor, use the [six review dimensions](references/clean-code-rubric.md) selectively. Justify added complexity with a concrete failure, dependency or testing problem it removes. Keeping the existing implementation is a valid outcome.

## Verify the outcome

Select checks by the boundary touched using the workspace verification guidance. For settings, distinguish the React tests from the native-page bridge and host tests. Prefer a regression case showing the observable failure and recovery.

For reviews, lead with material findings, the affected path, evidence and the smallest compatible remedy. If no defect is established, say so and identify any consequential gap. For implementation, report the result, checks performed and remaining uncertainty. Avoid a checklist recital.
