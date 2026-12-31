---
name: taskbarlyrics-webview-ui-auditor
description: Evaluate TaskbarLyrics WebView2 screens, screenshots, visual design alternatives, interaction and accessibility, or UI-to-host behavior. Use for design feedback, UX audits and diagnosis of settings or lyrics flows. Apply fixes only when requested.
---

# TaskbarLyrics WebView UI Auditor

Follow [workspace instructions](../../../AGENTS.md). Keep design questions and audits read-only. For requested fixes, verify the resulting behavior and preserve unrelated work.

## Locate the surface

Use the user's screenshot, task and current source to bound the review. Paths below are relative to the Git repository.

- Main settings: start at `settings-ui/src/App.tsx`, then the relevant page, shared components and `index.css`. `TaskbarLyrics.App/Web/SettingsApp` is generated output.
- Fallback settings: `TaskbarLyrics.App/Web/Settings`. Check `SettingsWindow.xaml.cs` if the loaded version is uncertain. Include both for shared contracts or requested parity.
- Desktop lyrics and tools: follow the corresponding folder under `TaskbarLyrics.App/Web` such as `Lyrics`, `ControlPanel`, `SmtcMonitor` or `SpectrumTuning`. A settings preview and the live lyrics window can render differently.

For a broad review, state the surfaces covered. For a specific question, stay with the affected component and its context.

## Choose the evidence needed

Consult relevant sections of the [WebView standard](../../../TaskbarLyrics/docs/WebView界面视觉与交互规范.md). Combine these modes only when they affect the answer.

- [Visual design](references/visual-design.md) for screenshots, layout, typography, icons, visual polish and comparing alternatives.
- [Interaction and UX](references/interaction-review.md) for workflows, control states, keyboard use, accessibility and recovery.
- [Engineering and host integration](references/webview-integration.md) for React state, WebView2 rendering, performance, messages, saved settings and Windows behavior. Follow the cause across the host boundary when a symptom requires it, even if the user did not name that boundary.

## Communicate the judgment

For a design question, give an independent verdict and the decisive trade-off. Keeping the current design is valid. For a review, distinguish confirmed defects, conditional risks, optional improvements, preferences and strengths worth preserving. Do not force every category into the answer.

Prioritize confirmed defects by impact: P0 blocks use or threatens data or safety, P1 prevents an important task, P2 materially degrades a task, P3 is a localized defect. Do not grade taste or missing evidence as a bug.

For material findings, connect the trigger, observed effect, source location or screenshot region and smallest useful correction. Identify assumptions and unverified conditions. Distinguish project requirements from judgment when it changes the recommendation.
