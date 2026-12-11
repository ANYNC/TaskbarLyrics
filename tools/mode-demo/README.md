# 显示与外观演示

在 `tools/mode-demo` 运行 `npm ci` 安装渲染依赖，运行 `npm run studio` 查看
任务栏嵌入和独立悬浮窗两个合成。运行 `npm run render` 重新生成设置页的两段
MP4 与静态封面，产物位于 `TaskbarLyrics.App/Web/Settings/media`。

演示从 `docs/images/promo/taskbarlyrics-dual-mode-showcase.svg` 复用控件图标和面板图层，
背景采用抽象桌面窗口方案（原生 `960×600 @ 60fps`、PNG 无损帧编码），并实时驱动无边框毛玻璃模糊。
曲目使用 TL 占位图标和固定示例文案。Remotion 用帧驱动光标、面板展开收起、左下拖拽和右上缩放。
两段演示分别为 5 秒和 6 秒（首尾无缝循环）。媒体更新后同步刷新
`display-presentation.js`、`settings.html` 和 `ModeDemoPreview.tsx` 中的 URL 版本。
