# 预设说明

`vectorize.py --preset <名字>` 会读取本目录下的同名 JSON。所有可调字段如下。

## 背景判断

| 字段 | 含义 |
|---|---|
| `mode` | `object`：按彩度/暗色/暖米色保留主体；`connected`：删除与图像边缘连通的近白像素；`none`：保留原始背景。 |
| `colored_chroma` | RGB 最大通道减最小通道达到该值时，视为彩色主体。 |
| `dark_max` | RGB 最大通道不超过该值时，视为深色描边。 |
| `cream_chroma` | 暖米色主体（如奶白色毛发）的最小彩度。 |
| `cream_min` | 暖米色的最暗通道下限。 |
| `close_kernel` | 3 表示 3×3 闭运算，用来连接断开的描边。 |
| `fill_holes` | 填充闭合轮廓内部的孔洞，以保留白色毛发和高光。 |
| `min_component_px` | 丢弃小于该像素面积的孤立色块；彩色星星不要把值设得太大。 |
| `min_pale_component_px` | 丢弃小于该面积、且颜色低彩度偏亮的孤立碎片；`sticker` 设为 120，用于清掉贴纸投影残片。 |
| `pale_chroma_max` | 上述“浅色碎片”的彩度上限，`sticker` 为 20。 |
| `pale_min_light` | 上述“浅色碎片”的亮度下限，`sticker` 为 190。 |
| `edge_erode_px` | 遮罩向内收缩像素数；`sticker` 默认 1，用来去掉描边外侧的 JPEG 彩色镶边。 |

## 追踪参数

`trace` 下字段直接映射到 VTracer 命令行参数。`render` 只在显式加
`--checker-preview` 时控制可选预览图；默认流程不生成预览图。

## 选择建议

- 白边贴纸、表情包：`sticker`
- 粉彩/低饱和白底插画：`cutout`
- Logo、图标、扁平色块：`flat`
- 要保留照片背景：`photo`
