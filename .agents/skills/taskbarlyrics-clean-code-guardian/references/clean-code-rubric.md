# Six review dimensions

Use only the questions that affect this change. A useful finding names a trigger, an observable consequence and the code responsible.

## 1. Behavior

Follow a representative success and the failure most likely to change the outcome. Can an earlier track, an invalid setting or a repeated command overwrite newer state? Distinguish intentional behavior changes from regressions.

## 2. Architecture

Locate the decision owner. Keep platform-neutral policy in Core, Windows mechanisms in App and cross-domain construction in AppCompositionRoot. Compare the proposed abstraction with a local fix. Would it eliminate a real dependency or duplicated rule, or merely group similar syntax?

## 3. Data integrity

Check old data, interrupted saves and corrupt input. Trace how player, track and source identities survive retries and migration. A fuzzy match must not become a durable cache hit that suppresses a later correct lookup. See [repository contracts](repository-contracts.md).

## 4. Runtime reliability

Trace cancellation, completion after disposal, exception observation and overlapping requests. Check who releases hooks, subscriptions, timers and audio resources. For lyrics windows, verify the owning dispatcher and the units at each native coordinate boundary.

## 5. Performance

Identify the frequency and scale of the hot path. Look for repeated scans, synchronous UI work, unbounded queues and per-frame allocations. Separate measured impact from plausible cost. For long-running behavior compare equivalent workloads over time, including after switching tracks or reopening windows.

## 6. Verification

Choose a test that fails for the original problem and observes a user-visible result or stable contract. Check the correct frontend and host suites. Record which Windows, DPI, real-player or failure conditions remain untested when they matter.
