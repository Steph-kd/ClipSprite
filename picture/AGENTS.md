# ClipSprite 图片转矢量 / 透明 PNG 工作流

本文件是 `picture` 工作区的 Agent 操作说明。后续 Agent 处理任何
图片转 SVG 或透明 PNG 任务前，先读本文件，再读 `presets/README.md`。

默认路线是“输入图片直接生成透明 PNG”。不要把棋盘格预览当作中间步骤，也不要
让后续 Agent 先把图片转成棋盘格再反抠。

## 触发词（复制给 Agent）

请按 `picture/AGENTS.md` 的“直出透明 PNG”流程处理 `<输入图片路径>`，输出到 `<输出路径>`；不要生成或处理棋盘格图。

## 硬性边界

1. 唯一允许写入的根目录是 `picture`。不得在 C 盘、桌面、用户
   临时目录或其他任何位置创建、修改、移动、删除文件。
2. 所有临时文件放在 `.work`，由
   `scripts/vectorize.py` 自动创建和清理。不要使用系统 `%TEMP%`。
3. 输入图片应放在工作区内的作业文件夹中；确实需要读取工作区外的图片时，只读
   原文件，并显式加 `--allow-external-input`，不要把临时副本写到工作区外。
4. 不擅自安装 Python 包、不改系统环境变量、不写注册表、不修改 `tools/vtracer.exe`。
   请使用已配置好依赖的 Python 环境（默认从 `PATH` 中的 `python` 调用）。
5. 交付前检查工作区外没有被本次操作改动的文件；如果误写，先如实报告路径和内容，
   不要自行删除工作区外的文件。

## 目录约定

```text
./
├─ AGENTS.md                     ← 本说明，自动约束后续 Agent
├─ README.md                     ← 人用快速入口
├─ scripts\
│  ├─ vectorize.py               ← 主流程：抠图、矢量化、渲染、验收、报告
│  └─ run-vectorize.ps1          ← PowerShell 包装器
├─ presets\
│  ├─ sticker.json               ← 白边贴纸/表情包，默认
│  ├─ cutout.json                ← 一般白底彩色插画
│  ├─ flat.json                  ← 扁平图标/Logo/简单卡通
│  ├─ photo.json                 ← 保留背景的细追踪
│  └─ README.md                  ← 参数说明
├─ tools\
│  ├─ vtracer.exe                ← VTracer 1.0.0-alpha.4
│  └─ VTracer-LICENSE.txt        ← MIT 许可证
├─ .work\                        ← 运行时创建/清理的临时目录，不在交付物中
└─ <作业名>\
   ├─ source.jpg                 ← 原图（只读）
   ├─ <作业名>.svg               ← 成品矢量图
   ├─ <作业名>.png               ← 透明底 PNG
   ├─ <作业名>_checker.png       ← 可选排查预览；默认不生成
   └─ <作业名>_report.json       ← 参数、指标、验收结果
```

## 直出透明 PNG（默认一条命令）

在 `picture` 下执行：

```powershell
.\scripts\run-vectorize.ps1 `
  -InputPath ".\example\source.jpg" `
  -OutputDir ".\example" `
  -Name "example" `
  -Preset sticker `
  -Overwrite
```

等价的 Python 调用：

```powershell
python -B .\scripts\vectorize.py `
  --input ".\example\source.jpg" `
  --output-dir ".\example" `
  --name "example" `
  --preset sticker `
  --overwrite
```

脚本会拒绝工作区外的输出目录，并把所有中间文件放进本次 `.work` 子目录。运行
结束后临时目录自动删除；调试时才加 `--keep-work`。

默认只生成 `<作业名>.svg`、`<作业名>.png` 和 `<作业名>_report.json`。不会生成
`_checker.png`；只有确实需要排查白边/灰影时才加 `--checker-preview`。

## Agent 标准流程

1. **确认输入。** 检查图片格式、尺寸、是否有真实 alpha；记录原图路径和 SHA-256
   由报告自动完成。
2. **选预设。** 白边贴纸用 `sticker`；一般白底彩色插画用 `cutout`；扁平图标用
   `flat`；保留照片背景用 `photo`。
3. **运行脚本。** 使用上一节命令。默认直接输出透明 PNG（`<作业名>.png`）、SVG
   和报告；不要为了“看一眼”额外生成棋盘格。
4. **先读报告。** 要求 `status == "ok"`，且 `checks` 全部为 `true`。重点看：
   - `svg_parse`、`no_white_full_canvas_rect`、`has_vector_paths`；
   - `transparent_alpha`、`transparent_corners`；
   - `approx_mae_rgb`，白色背景透明后仍应接近原图。
5. **直接看透明 PNG。** 在查看器里检查透明底，不要生成棋盘格。若确实需要看白边，
   临时在白底/深色底上合成，放在 `.work` 并在验收后删除；只有用户明确要求时才
   加 `--checker-preview`。检查：
   - 四角和主体外圈没有白色矩形、白边、浅灰投影；
   - 黑色描边没有发虚、断线或多余双线；
   - 贴纸内部的奶白毛发、眼睛高光仍然存在；
   - 彩条和星星边缘没有缺口，小星星没有被 `filter_speckle` 吃掉。
6. **必要时放大。** 在 200% 缩放下看脚、耳朵、尾巴和手爪外侧。看到白/灰镶边
   就回到“边缘问题”一节调参，不要用擦除工具手改最终 SVG。
7. **交付。** 向用户报告原图、SVG、透明 PNG 和报告的路径；说明背景模式和是否
   有警告。只有实际生成了 `_checker.png` 才把它作为可选预览一并报告；不要把它
   说成必需成品。
8. **清理。** 确认 `.work` 内没有遗留运行目录；如需保留调试，明确告知用户。

## 参考案例：贴纸白边插画

原图是 1280×1280 JPG，内容是小狗彩色贴纸，外面有一圈白色模切边和很浅的投影。

第一次按“接近白色”的连通区域去背景，保留了贴纸白边和灰色投影，脚、尾巴、
耳朵外侧出现一圈浅色镶边。根因不是 VTracer，而是输入 alpha 遮罩不干净。

最终方案：

- 不把所有白色都删掉；只保留三类像素：高彩度色块、深色描边、暖米色主体。
- 灰色/白色中性像素直接排除，因此贴纸白边和浅灰投影不会进入矢量。
- 对主体做 3×3 闭运算和孔洞填充，保留被黑线包围的白毛、眼白和高光。
- 丢弃面积小于 120 像素、低彩度且偏亮的孤立碎片，清掉贴纸投影的残余。
- 再把遮罩向内收缩 1 像素，去掉描边外侧 1–2 像素宽的 JPEG 彩色镶边。
- 再用 64 色、spline、stacked 模式追踪。

本案例实测：

- 主体遮罩覆盖率约 `0.324819`；
- 四角 alpha 均为 `0`；
- 64 色追踪后 RGB `MAE 4.1677`、`RMSE 11.1158`，SVG 共 3574 条路径；
- 在透明 PNG 的白底/深色底检查中，脚、耳朵外侧不再有白边、浅灰投影或贴边
  青色细线。

这不是“所有白色像素都透明”的规则，而是“外部背景透明，内部白色属于主体”。
如果用户明确要求连狗身白毛也透明，必须单独新建一个变体，不得覆盖本成品。

针对已经把棋盘格烘进像素的预览图的一次性修复脚本（`checker_to_alpha.py`）不属于标准流程。后续 Agent 不要主动生成棋盘格，也不要把“先去棋盘格、再反抠棋盘格”当作默认路线。

## 效率约定

- 默认不生成 `_checker.png`：少一次缩放、合成和 PNG 写盘。
- 主流程只跑一次 VTracer 和一次 Qt 渲染；不要为了比较效果反复跑多个预设。
- 先用默认 `sticker` 出图并读 `_report.json`；只有报告或透明 PNG 明确显示边缘、
  颜色问题时，才一次只改一个参数重跑。
- 需要额外排查时才加 `--checker-preview`；用完即删，不纳入交付物。

## 边缘问题排查

优先按以下顺序处理，不要先改 VTracer 的曲线参数：

| 现象 | 原因 | 处理 |
|---|---|---|
| 主体外一圈白/灰边 | 遮罩把贴纸边或投影留下了 | 确认用 `sticker`，检查 `background.mode == "object"` |
| 仍有 1 像素浅边 | 抗锯齿白边混入 | `sticker` 已默认 `edge_erode_px: 1`；仍不够时再加到 2，并复查细描边 |
| 白毛、眼白变成洞 | 把所有白色都删了 | 保持 `fill_holes: true`，不要用 `connected` 代替 `object` |
| 彩条/小星星丢失 | `filter_speckle` 或 `min_component_px` 太大 | 降到 1–4，或调小 `min_component_px` |
| 粉彩色块缺失 | `colored_chroma` 太高 | 从 26 降到 20–22，观察是否把灰影带回来 |
| 灰影重新出现 | `colored_chroma` 太低或 `dark_max` 太高 | 恢复 `sticker` 默认值，逐步只改一个参数 |
| SVG 节点太多 | 用了照片级预设 | 改 `flat`，或提高 `simplify`、降低 `max_colors` |

每次只改一个参数，重跑后看 `_report.json` 和透明 PNG。确实需要棋盘格时才加
`--checker-preview`，不要手工编辑最终 SVG 来掩盖遮罩问题；下次复用会重现。

## 可调参数

常用覆盖参数：

```powershell
--background object|connected|none
--mask-chroma 26
--mask-dark 170
--mask-close 3
--edge-erode 1
--scale 1.0
```

字段含义见 `presets/README.md`。修改预设时保留原 `sticker.json` 作为基线，最好
新建 `sticker-<用途>.json`，不要直接改默认值。

## 验收标准

以下条件全部满足才可称为“完成”：

- `svg_parse == true`；
- `no_white_full_canvas_rect == true`；
- `has_vector_paths == true`，且路径数大于 0；
- `transparent_alpha == true`，且四角 alpha 都为 0；
- `approx_mae_rgb <= 10`；
- 透明 PNG 放在白底/深色底上没有白边、灰影、断线、缺色；
- `report.warnings` 为空。

如果只满足数值条件但视觉上仍有明显镶边，以视觉检查为准，继续修遮罩。
`_checker.png` 只是可选排查图，不作为验收必需文件。

## 失败处理

- **输出已存在**：确认不是用户文件后加 `--overwrite`；脚本不会静默覆盖。
- **输入在工作区外**：先把原图复制到作业目录；或只读加
  `--allow-external-input`，但输出仍必须写回工作区。
- **用户给的是棋盘格预览图**：优先向其索取原始透明 PNG/SVG 或未合成原图；不要
  主动生成棋盘格，也不要把预览图当作默认输入再二次抠图。
- **找不到 VTracer**：确认 `tools\vtracer.exe` 存在；不要从网络重新下载到 C 盘。
- **PyQt5 缺失**：切换到包含 PyQt5 依赖的 Python 环境（如 Conda/venv），或提示用户确认后再安装。
- **脚本异常退出**：`.work` 可能仍有本次目录；确认路径在工作区内后清理，并把
  错误原文和复现命令报告给用户。

## 安全复核

交付前至少做一次：

```powershell
Get-ChildItem -LiteralPath "picture" -Force
Get-ChildItem -LiteralPath ".work" -Force -ErrorAction SilentlyContinue
```

除 `source.jpg`、成品、预览、报告、脚本、预设和工具外，不应出现无来源的文件。
不得把原图或临时文件写到 C 盘。
