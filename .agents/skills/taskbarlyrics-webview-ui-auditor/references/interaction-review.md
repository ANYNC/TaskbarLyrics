# Interaction and UX

Pick an actual goal such as binding a shortcut, changing a playback source or selecting a lyric candidate. Identify what the user can discover, what changes immediately, what is remembered and how they recover. Check the shortest path and a realistic interruption.

## Follow state through the controls

- For a switch or slider, distinguish local preview, commit and host confirmation. Check rapid input, a host refresh during editing and what happens when a dependency is disabled.
- For sheets, dialogs and popovers, inspect initial focus, keyboard order, dismissal and focus restoration. Check keyboard reachability after filtering, collapsing navigation or removing the trigger.
- For lists and drag sorting, inspect selection identity after reorder or refresh, drag handles and alternative input. Check empty results, errors, retries and repeated activation when relevant.
- For settings that clear or overwrite data, check the confirmation describes the actual scope and that cancellation preserves state.

## Evaluate what users can operate

Inspect accessible names, roles, state and live feedback in the rendered control. Main settings use local Radix wrappers, while fallback controls can implement behavior directly. Check the actual focus strategy before requesting ARIA changes. Avoid duplicate keyboard handlers or announcements.

Use narrow viewports, long localized text, contrast themes or reduced motion when the interaction depends on them. A desktop lyrics overlay has different focus and announcement requirements from a settings form. Follow the WebView standard for the surface being reviewed.

If the outcome depends on persistence or native actions, continue with [host integration](webview-integration.md). A successful click or an optimistic label alone cannot prove a saved value.
