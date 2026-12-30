# Visual design

Start from the task the screen supports. For an opinion, state what works, what draws attention first and whether that matches the intended action. Treat the user's concern as a hypothesis. Use the same criteria for the current design and alternatives.

## Match the evidence to the question

- A screenshot supports judgments about relative emphasis, balance, crowding and alignment at the pictured size. A resized image cannot establish exact CSS pixels, loaded fonts or the cause of blur.
- Source reveals intent. Follow component defaults, inherited styles, conditional variants and class merging. Check whether the screenshot predates current edits.
- Rendered measurements establish the actual font, computed style, wrapping and clipping in a given environment. Inspect representative pixels at native scale for optical judgments. WebView zoom, Windows DPI and system text scaling are different variables.

## Evaluate the composition

Read the page at normal size before inspecting details. Compare related controls across the page, then inspect the local group.

- Does emphasis track importance? Consider size, weight, contrast, whitespace and text length together. Dense metadata can be appropriate. Do not automatically enlarge, embolden or brighten it.
- Check baselines, optical icon weight, padding, alignment of repeated values and how borders or surfaces group content. Judge craft in context of the compact Windows interface.
- For dynamic content, consider a long track or player name, mixed CJK and Latin text, a longer translation or an adjacent action that constrains width. Check the states affected by the proposed change.

Use existing project tokens as the baseline. For close alternatives isolate one meaningful variable when practical. Explain the benefit and the cost, including changes in density or scan time. A local preference does not establish a global design rule.

For requested implementation, verify representative affected views. Choose theme, size, zoom or actual Windows checks according to the risk and project standard. State which combinations were observed and which were simulated.
