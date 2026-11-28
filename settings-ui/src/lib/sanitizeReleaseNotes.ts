const ALLOWED_TAGS = new Set([
  "H1", "H2", "H3", "H4", "H5", "H6",
  "P", "BR", "HR", "UL", "OL", "LI",
  "STRONG", "B", "EM", "I", "DEL",
  "BLOCKQUOTE", "PRE", "CODE",
  "TABLE", "THEAD", "TBODY", "TR", "TH", "TD",
  "A", "IMG", "DIV", "SPAN", "KBD", "SAMP", "SUP", "SUB",
]);

const DROPPED_TAGS = new Set([
  "SCRIPT", "STYLE", "IFRAME", "OBJECT", "EMBED",
  "FORM", "INPUT", "BUTTON", "SVG", "MATH", "LINK", "META",
]);

const ALLOWED_CLASS_PATTERN =
  /^(?:highlight|heading-element|markdown-alert(?:-(?:note|tip|important|warning|caution|title))?|pl-[a-z0-9-]+|language-[a-z0-9-]+)$/;

export function sanitizeReleaseNotesFragment(
  html: string | null,
  fallbackText: string | null
): { fragment: DocumentFragment; hasContent: boolean } {
  const originalAttachments = new Map<string, string>();
  if (typeof fallbackText === "string") {
    for (const match of fallbackText.matchAll(
      /https:\/\/github\.com\/user-attachments\/assets\/([0-9a-f-]{36})/gi
    )) {
      originalAttachments.set(match[1].toLowerCase(), match[0]);
    }
  }

  const stableImageUrl = (raw: string | null): string | null => {
    if (!raw) return null;
    try {
      const url = new URL(raw);
      if (url.protocol !== "https:" || url.username || url.password) return null;
      if (url.hostname === "private-user-images.githubusercontent.com") {
        const id = url.pathname.match(
          /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/i
        )?.[0];
        if (id && originalAttachments.has(id.toLowerCase())) {
          return originalAttachments.get(id.toLowerCase()) ?? url.href;
        }
      }
      return url.href;
    } catch {
      return null;
    }
  };

  const template = document.createElement("template");
  template.innerHTML = typeof html === "string" ? html.slice(0, 1024 * 1024) : "";

  let nodeCount = 0;
  const copy = (source: Node, target: Node, depth: number) => {
    if (depth > 40) return;
    for (const node of Array.from(source.childNodes)) {
      if (++nodeCount > 10000) return;
      if (node.nodeType === Node.TEXT_NODE) {
        target.appendChild(document.createTextNode(node.textContent ?? ""));
        continue;
      }
      if (node.nodeType !== Node.ELEMENT_NODE) continue;
      const el = node as Element;
      if (DROPPED_TAGS.has(el.tagName)) continue;
      if (!ALLOWED_TAGS.has(el.tagName)) {
        copy(el, target, depth + 1);
        continue;
      }

      const safe = document.createElement(el.tagName.toLowerCase());
      const safeClasses = Array.from(el.classList).filter((name) =>
        ALLOWED_CLASS_PATTERN.test(name)
      );
      if (safeClasses.length) safe.className = safeClasses.join(" ");

      if (el.tagName === "IMG") {
        const sourceUrl =
          stableImageUrl(el.getAttribute("data-canonical-src")) ||
          stableImageUrl(el.getAttribute("src"));
        if (!sourceUrl) continue;
        safe.setAttribute("alt", el.getAttribute("alt") ?? "");
        safe.setAttribute("loading", "lazy");
        safe.setAttribute("decoding", "async");
        safe.setAttribute("referrerpolicy", "no-referrer");
        for (const dim of ["width", "height"]) {
          const parsed = Number(el.getAttribute(dim));
          if (Number.isInteger(parsed) && parsed > 0 && parsed <= 8192) {
            safe.setAttribute(dim, String(parsed));
          }
        }
        safe.setAttribute("src", sourceUrl);
      }

      if (el.tagName === "A") {
        const dest = stableImageUrl(el.getAttribute("href"));
        if (dest) {
          safe.setAttribute("href", dest);
          safe.setAttribute("data-release-url", dest);
        }
      }

      copy(el, safe, depth + 1);
      target.appendChild(safe);
    }
  };

  const fragment = document.createDocumentFragment();
  copy(template.content, fragment, 0);
  if (!fragment.childNodes.length && fallbackText) {
    fragment.appendChild(document.createTextNode(fallbackText));
  }

  const probe = document.createElement("div");
  probe.appendChild(fragment.cloneNode(true));
  const hasContent = Boolean(probe.textContent?.trim() || probe.querySelector("img"));
  return { fragment, hasContent };
}
