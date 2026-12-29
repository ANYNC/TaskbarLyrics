# 赞赏鸣谢页

日常只需编辑 [sponsors/sponsors.json](sponsors/sponsors.json)。也可以直接在 GitHub 网页上打开文件，点铅笔编辑。条目按文件顺序展示，建议把新记录放在最前面。

以下为格式示例，分为 `sponsors`（正常收集的公开名单）与 `early`（早期微信收款码带 `*` 脱敏名单，采用紧凑胶囊卡片展示，同样支持留言）两组；单条中 `name` 必填，`month`、`message`、`avatar`、`url` 均可省略。

```json
{
  "contact": "mailto:1873444247@qq.com",
  "sponsors": [
    { "name": "示例昵称", "month": "2026-12", "message": "喜欢任务栏歌词！", "avatar": "avatars/demo.webp", "url": "https://github.com/octocat" },
    { "name": "纯文字朋友", "avatar": false }
  ],
  "early": [
    { "name": "*明", "month": "2026-08", "message": "微信赞赏留言" },
    { "name": "*宇", "month": "2026-07" }
  ]
}
```

- `contact`：可选，支持 `mailto:...` 或 `https://...`。早期微信赞赏说明中的“联系我”会链接到该地址，留空则显示纯文本。
- `url`：可选，仅支持 `https://...`（如 GitHub 主页），填写后点击昵称可跳转并显示外链图标；
- `avatar` 省略时默认按昵称生成点阵头像；填 `"avatars/文件名"` 使用 `site/sponsors/avatars/` 下本地图片；填 `https://...` 使用外链并在加载失败时回退到点阵头像；填 `false` 隐藏头像占位。

仅提交对方同意公开的内容。仓库和提交历史均公开，请勿放入收款截图、微信号或订单信息。两组都为空时，页面会显示给匿名朋友的感谢信。

## 预览与发布

- 在仓库根目录执行 `node site/build.mjs`，用浏览器打开 `tmp/sponsor-pages/sponsors/index.html`。生成目录由 Git 忽略。
- 首次发布前在仓库 **Settings → Pages → Build and deployment → Source** 选择 **GitHub Actions**。
- 工作流随 `site/` 或工作流文件的变更进入 `main` 自动运行，也可在 **Actions → Sponsor Pages → Run workflow** 选择 `main` 手动运行。成功后访问 [鸣谢页](https://anync.github.io/TaskbarLyrics/sponsors/)。
- [banner.svg](sponsors/banner.svg) 是 README 的静态入口。专页文案在 [index.html](sponsors/index.html)，样式在 [style.css](sponsors/style.css)，交互动效在 [motion.js](sponsors/motion.js)。
- 点击爱心可触发涟漪。右上角可暂停动效、切换明暗主题。系统开启「减少动态效果」时默认暂停。
