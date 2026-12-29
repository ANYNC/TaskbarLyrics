function escapeText(text) {
  return text.replaceAll("&", "&amp;").replaceAll("<", "&lt;").replaceAll(">", "&gt;");
}

function escapeAttr(text) {
  return escapeText(text).replaceAll('"', "&quot;");
}

// A seven-column waveform that stays with the name when the list is reordered.
function dotAvatarSvg(name) {
  let seed = 0;
  for (const char of name) seed = (seed * 31 + char.codePointAt(0)) | 0;
  let dots = "";
  for (let x = -3; x <= 3; x++) {
    seed = Math.imul(seed, 1664525) + 1013904223;
    const height = Math.min(seed >>> 30, 4 - Math.abs(x));
    for (let y = -height; y <= height; y++) {
      dots += `<circle cx="${x * 4}" cy="${y * 4}" r="1.55"/>`;
    }
  }
  return `<svg viewBox="-14 -14 28 28">${dots}</svg>`;
}

const LOCAL_AVATAR_PATTERN = /^avatars\/[A-Za-z0-9._-]+(?:\/[A-Za-z0-9._-]+)*$/;
const GITHUB_USER_PATTERN = /^[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?$/;
const GITHUB_RESERVED = new Set([
  "about", "apps", "collections", "explore", "features", "issues", "join",
  "login", "marketplace", "notifications", "orgs", "pricing", "pulls",
  "search", "settings", "sponsors", "topics", "trending"
]);
const LINK_ICON = `<svg class="link-icon" viewBox="0 0 24 24" aria-hidden="true"><path d="M22 12A10 10 0 1 1 12 2"/><path d="M22 2 12 12"/><path d="M16 2h6v6"/></svg>`;
const SPARKLES_ICON = `<svg class="group-icon" viewBox="0 0 24 24" aria-hidden="true"><path d="M9.937 15.5A2 2 0 0 0 8.5 14.063l-6.135-1.582a.5.5 0 0 1 0-.962L8.5 9.936A2 2 0 0 0 9.937 8.5l1.582-6.135a.5.5 0 0 1 .963 0L14.063 8.5A2 2 0 0 0 15.5 9.937l6.135 1.581a.5.5 0 0 1 0 .964L15.5 14.063a2 2 0 0 0-1.437 1.437l-1.582 6.135a.5.5 0 0 1-.963 0z"/><path d="M20 3v4"/><path d="M22 5h-4"/><path d="M4 17v2"/><path d="M5 18H3"/></svg>`;
const USER_PEN_ICON = `<svg class="group-icon" viewBox="0 0 24 24" aria-hidden="true"><path d="M2 21a8 8 0 0 1 10.821-7.487"/><path d="M21.378 16.626a1 1 0 0 0-3.004-3.004l-4.01 4.012a2 2 0 0 0-.506.854l-.837 2.87a.5.5 0 0 0 .62.62l2.87-.837a2 2 0 0 0 .854-.506z"/><circle cx="10" cy="8" r="5"/></svg>`;

function parseSafeUrl(value, { allowMailto = false } = {}) {
  if (typeof value !== "string") return null;
  const trimmed = value.trim();
  if (!trimmed) return null;
  try {
    const parsed = new URL(trimmed);
    if (parsed.protocol === "https:") return parsed.href;
    if (allowMailto && parsed.protocol === "mailto:" && parsed.pathname.includes("@")) {
      return parsed.href;
    }
  } catch {
    return null;
  }
  return null;
}

export function extractGitHubUsername(url) {
  if (typeof url !== "string") return null;
  try {
    const parsed = new URL(url.trim());
    if (parsed.protocol !== "https:") return null;
    if (parsed.hostname !== "github.com" && parsed.hostname !== "www.github.com") return null;
    if (parsed.search || parsed.hash) return null;
    const segments = parsed.pathname.split("/").filter(Boolean);
    if (segments.length !== 1) return null;
    const username = segments[0];
    if (!GITHUB_USER_PATTERN.test(username) || GITHUB_RESERVED.has(username.toLowerCase())) {
      return null;
    }
    return username;
  } catch {
    return null;
  }
}

export function resolveAvatarSource(avatar, githubUser = null) {
  if (avatar === undefined) {
    if (githubUser) {
      return { kind: "remote", src: `https://github.com/${githubUser}.png?size=96` };
    }
    return { kind: "generated" };
  }
  if (avatar === false) return { kind: "none" };
  if (typeof avatar !== "string") return null;

  const trimmed = avatar.trim();
  if (!trimmed) return null;

  if (LOCAL_AVATAR_PATTERN.test(trimmed) && !trimmed.split("/").some(seg => seg === "." || seg === "..")) {
    return { kind: "local", path: trimmed, src: `./${trimmed}` };
  }

  const remote = parseSafeUrl(trimmed);
  return remote ? { kind: "remote", src: remote } : null;
}

function renderAvatar(name, resolved) {
  if (resolved.kind === "none") return "";
  const fallback = dotAvatarSvg(name);
  if (resolved.kind === "generated") {
    return `<span class="avatar" aria-hidden="true">${fallback}</span>`;
  }
  return `<span class="avatar has-image" aria-hidden="true">${fallback}<img src="${escapeAttr(resolved.src)}" alt="" loading="lazy" decoding="async" referrerpolicy="no-referrer"></span>`;
}

function validateEntry(entry, label) {
  const { name, month, message = "", avatar, url } = entry ?? {};
  const resolvedUrl = url === undefined ? null : parseSafeUrl(url);
  const githubUser = resolvedUrl ? extractGitHubUsername(resolvedUrl) : null;
  const resolvedName = name === undefined ? githubUser : (typeof name === "string" ? name.trim() : "");
  const resolvedAvatar = resolveAvatarSource(avatar, githubUser);
  if (!entry || typeof entry !== "object" || Array.isArray(entry) ||
      !resolvedName || typeof message !== "string" ||
      !resolvedAvatar ||
      (url !== undefined && !resolvedUrl) ||
      (month !== undefined && (typeof month !== "string" || !/^\d{4}-(0[1-9]|1[0-2])$/.test(month))) ||
      Object.keys(entry).some(key => !["name", "month", "message", "avatar", "url"].includes(key))) {
    throw new Error(`${label}无效，请检查 name、month (YYYY-MM)、message、avatar 和 url。`);
  }
  return {
    name: resolvedName,
    month,
    message: message.trim(),
    avatar: resolvedAvatar,
    url: resolvedUrl
  };
}

export function normalizeSponsorData(raw) {
  if (Array.isArray(raw)) {
    return { sponsors: raw, early: [], contact: "" };
  }
  if (!raw || typeof raw !== "object") {
    throw new Error("sponsors.json 应为数组或包含 sponsors / early 的对象。");
  }
  const allowedKeys = ["sponsors", "early", "contact", "_example", "$comment"];
  if (Object.keys(raw).some(key => !allowedKeys.includes(key))) {
    throw new Error("sponsors.json 顶层仅支持 sponsors、early、contact 及注释字段（_example / $comment）。");
  }
  const { sponsors = [], early = [], contact = "" } = raw;
  if (!Array.isArray(sponsors) || !Array.isArray(early)) {
    throw new Error("sponsors.json 中的 sponsors 和 early 均应为数组。");
  }
  if (typeof contact !== "string") {
    throw new Error("sponsors.json 中的 contact 应为字符串（https:// 或 mailto: 链接，或留空）。");
  }
  const contactHref = contact.trim() ? parseSafeUrl(contact, { allowMailto: true }) : "";
  if (contact.trim() && !contactHref) {
    throw new Error("sponsors.json 中的 contact 仅支持 https:// 或 mailto: 链接。");
  }
  return { sponsors, early, contact: contactHref };
}

function renderNameNode(item) {
  const safeName = escapeText(item.name);
  if (!item.url) return `<strong>${safeName}</strong>`;
  return `<a class="sponsor-link" href="${escapeAttr(item.url)}" target="_blank" rel="noopener noreferrer"><strong>${safeName}</strong>${LINK_ICON}</a>`;
}

function renderItems(items, orderOffset = 0) {
  return items.map((item, index) => `<li style="--order: ${Math.min(index + orderOffset, 12)}">
      ${renderAvatar(item.name, item.avatar)}
      <div class="details">
        <div class="name">
          ${renderNameNode(item)}
          ${item.month ? `<time datetime="${item.month}">${item.month.replace("-", ".")}</time>` : ""}
        </div>
        ${item.message ? `<p>${escapeText(item.message)}</p>` : ""}
      </div>
    </li>`).join("");
}

function renderGroupHead(title, count, icon) {
  const countLabel = String(count).padStart(2, "0");
  return `<div class="group-head">
        ${icon}
        <h2>${escapeText(title)}</h2>
        <span class="group-rule" aria-hidden="true"></span>
        <span class="group-count" aria-label="共 ${count} 位">${countLabel}</span>
      </div>`;
}

function renderContactHint(contact) {
  if (!contact) {
    return `<p class="group-note">赞赏时未备注 ID，仅存有收款脱敏记录；如果其中有你，欢迎联系我补全赞赏信息（个人 ID 或 GitHub 账号）。</p>`;
  }
  if (contact.startsWith("mailto:")) {
    const email = contact.slice("mailto:".length);
    return `<p class="group-note">赞赏时未备注 ID，仅存有收款脱敏记录；如果其中有你，欢迎邮件至 <a class="contact-link contact-email" href="${escapeAttr(contact)}" title="点击复制邮箱" data-email="${escapeAttr(email)}">${escapeText(email)}</a> 补全赞赏信息（个人 ID 或 GitHub 账号）。</p>`;
  }
  return `<p class="group-note">赞赏时未备注 ID，仅存有收款脱敏记录；如果其中有你，欢迎<a class="contact-link" href="${escapeAttr(contact)}" target="_blank" rel="noopener noreferrer">联系我</a>补全赞赏信息（个人 ID 或 GitHub 账号）。</p>`;
}

export function renderSponsors(raw) {
  const data = normalizeSponsorData(raw);
  const sponsors = data.sponsors.map((entry, index) =>
    validateEntry(entry, `sponsors.json 第 ${index + 1} 项`));
  const early = data.early.map((entry, index) =>
    validateEntry(entry, `sponsors.json early 第 ${index + 1} 项`));

  if (!sponsors.length && !early.length) return "";

  const parts = [];
  const showMainHeader = sponsors.length > 0 && early.length > 0;
  if (sponsors.length) {
    const head = showMainHeader ? renderGroupHead("公开鸣谢", sponsors.length, SPARKLES_ICON) : "";
    parts.push(`<div class="sponsor-group">${head}<ol class="sponsor-list" aria-label="公开署名的朋友">${renderItems(sponsors)}</ol></div>`);
  }
  if (early.length) {
    parts.push(`<div class="sponsor-group early-group">
      ${renderGroupHead("未署名赞赏", early.length, USER_PEN_ICON)}
      ${renderContactHint(data.contact)}
      <ol class="early-grid" aria-label="未署名赞赏">${renderItems(early, Math.min(sponsors.length, 6))}</ol>
    </div>`);
  }

  return `<div class="sponsor-groups">${parts.join("")}</div>`;
}
