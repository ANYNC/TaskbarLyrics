import { access, copyFile, cp, mkdir, readFile, rm, writeFile } from "node:fs/promises";
import { normalizeSponsorData, renderSponsors, resolveAvatarSource } from "./sponsors/render.mjs";

const source = new URL("./sponsors/", import.meta.url);
const output = new URL("../tmp/sponsor-pages/", import.meta.url);
const page = new URL("sponsors/", output);
const template = await readFile(new URL("index.html", source), "utf8");
const raw = JSON.parse(await readFile(new URL("sponsors.json", source), "utf8"));
const data = normalizeSponsorData(raw);
const list = renderSponsors(raw);
const marker = "<!-- Public sponsor list -->";
if (!template.includes(marker)) throw new Error("鸣谢页缺少名单占位符。");

for (const [groupName, entries] of [["sponsors", data.sponsors], ["early", data.early]]) {
  for (const [index, entry] of entries.entries()) {
    const resolved = resolveAvatarSource(entry?.avatar);
    if (resolved?.kind === "local") {
      try {
        await access(new URL(resolved.path, source));
      } catch {
        throw new Error(`sponsors.json ${groupName} 第 ${index + 1} 项的本地头像不存在：site/sponsors/${resolved.path}`);
      }
    }
  }
}

await mkdir(page, { recursive: true });
for (const file of ["banner.svg", "style.css", "motion.js", "qr-wechat.png", "qr-alipay.png"]) {
  await copyFile(new URL(file, source), new URL(file, page));
}

const sourceAvatars = new URL("avatars/", source);
const outputAvatars = new URL("avatars/", page);
await rm(outputAvatars, { recursive: true, force: true });
try {
  await access(sourceAvatars);
  await cp(sourceAvatars, outputAvatars, { recursive: true });
} catch {
  // Optional local avatars directory is copied only when present.
}

await writeFile(new URL("index.html", page), template.replace(marker, () => list));
await writeFile(new URL("index.html", output), `<!doctype html>
<html lang="zh-CN">
<meta charset="utf-8">
<meta http-equiv="refresh" content="0; url=./sponsors/">
<title>TaskbarLyrics</title>
<a href="./sponsors/">前往赞赏鸣谢</a>
</html>`);
