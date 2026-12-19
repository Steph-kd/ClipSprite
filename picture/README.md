# ClipSprite 图片转矢量 / 透明 PNG 工作区

这个目录是一套可复用的“位图直接转透明底 SVG/PNG”工作流。Agent 的操作规范、
边界和案例复盘在 [AGENTS.md](AGENTS.md)，预设参数说明在
[presets/README.md](presets/README.md)。

默认路线是“输入图 → 透明 PNG”，不会先生成棋盘格再反抠。

## 触发词（复制给 Agent）

请按 `picture/AGENTS.md` 的“直出透明 PNG”流程处理 `<输入图片路径>`，输出到 `<输出路径>`；不要生成或处理棋盘格图。

## 快速使用

```powershell
cd picture
.\scripts\run-vectorize.ps1 `
  -InputPath ".\example\source.jpg" `
  -OutputDir ".\example" `
  -Name "example" `
  -Preset sticker `
  -Overwrite
```

输出：

- `<名字>.svg`：透明底矢量图；
- `<名字>.png`：SVG 渲染出的透明 PNG；
- `<名字>_report.json`：参数、指标、检查项和警告。

默认不生成 `<名字>_checker.png`。确实需要排查白边/灰影时，才加
`-CheckerPreview`（Python 侧为 `--checker-preview`）；它只是可选预览，不是交付物。

## 预设

- `sticker`：白边贴纸、表情包；清除外部白边和浅灰投影，保留内部白毛。
- `cutout`：一般白底彩色插画。
- `flat`：Logo、图标、扁平卡通，文件更小。
- `photo`：保留原背景的照片式追踪。

## 约束

所有脚本输出必须位于 `picture`。临时文件只会写入本目录的
`.work`，运行结束自动清理；不会写入 C 盘临时目录。不要把棋盘格预览当作输入，
再让 Agent 二次抠棋盘格；输入应优先使用原始图片或真实透明 PNG/SVG。

## 工具与许可

矢量化引擎为 [VTracer](https://github.com/visioncortex/vtracer)
`1.0.0-alpha.4`，随工作流放在 `tools/vtracer.exe`。其 MIT 许可证见
`tools/VTracer-LICENSE.txt`。
