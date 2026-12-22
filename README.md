<div align="center">

<img src="docs/images/logo.png" width="96" alt="ClipSprite Logo" />

# ClipSprite

**轻量、纯本地的 Windows 复制视觉反馈工具：以光晕与动画即时呈现每次复制，同时支持本地剪贴板管理。**

<p>
  <img alt="Platform" src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-4FA9EB?style=flat-square" />
  <img alt="Framework" src="https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?style=flat-square" />
  <img alt="Release" src="https://img.shields.io/badge/Release-1.0.1-19B394?style=flat-square" />
  <img alt="License" src="https://img.shields.io/badge/License-MIT-64748B?style=flat-square" />
</p>

<p>
  <b>简体中文</b> · <a href="README.en.md">English</a>
</p>

</div>

---

## 简介

ClipSprite 的视觉反馈灵感来源于 Kevin Gosse 的开源项目 [ClipPing](https://github.com/kevingosse/ClipPing)。在此基础上，结合个人日常使用需求，重新设计并实现了剪贴板历史管理、实时可预览的光晕与精灵动画、多套双模主题及便携式本地存储。

## 效果预览

### 实际复制反馈效果

在浏览器或任意应用中完成复制后，窗口边缘会亮起柔光光晕，动画同步从选区位置弹出提示：

<p align="center">
  <img src="docs/images/demo-live-feedback.png" alt="ClipSprite 实际复制反馈效果（整窗光晕与小熊猫精灵）" width="100%" />
</p>

### 设置界面

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/images/settings-halo.png" alt="高亮光晕设置页" /><br />
      <sub><b>高亮设置</b>：实时预览光晕范围、样式与自定义色板</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/images/settings-sprite.png" alt="精灵设置页" /><br />
      <sub><b>精灵设置</b>：支持内置表情、插画精灵与自定义上传</sub>
    </td>
  </tr>
</table>

### 主题风格

<p align="center">
  <img src="docs/images/themes-overview.png" alt="ClipSprite 4 套主题风格预览" width="100%" />
</p>

### 内置插画精灵

<p align="center">
  <img src="docs/images/sprites-showcase.png" alt="内置插画精灵：小熊猫与欢呼小狗" width="100%" />
</p>

> **素材来源**：
> - **小熊猫**：来自小红书博主「小布的画本」（作品《可爱小熊猫头像》），仅作非商业开源展示；如原作者有顾虑，请通过 Issue 联系处理。
> - **欢呼小狗**：暂未找到原始作者信息；如知晓来源或为原作者，请通过 Issue 联系补注署名或移除。

## 功能特性

- **光晕与精灵反馈**：支持「选中文字」或「整个窗口」范围的高亮光晕（柔光 / 内辉 / 实边，可调颜色、强度、扩散与粗细，内置屏幕取色器），以及在选区或鼠标位置弹出的动画精灵（可调方向、大小 `2–336 px`、间距、不透明度、动画预设与时长）。
- **内置与自定义精灵**：自带 14 个系统 Emoji 与 2 个插画精灵（**小熊猫**、**欢呼小狗**），支持上传 PNG、GIF、WebP 等自定义图片，悬停即可删除已上传项。
- **本地剪贴板历史**：支持文本、图片与文件列表，全部存储于本地 SQLite。可通过托盘或全局快捷键（默认 `Win+Alt+V`，支持自定义录制）唤起，支持搜索、钉住预览与快速回贴。
- **4 套主题 × 浅色 / 深色**：每套风格均可独立切换明暗模式并自定义主题色。

  | 主题风格 | 视觉特点 |
  | :--- | :--- |
  | 晴空云母 | 简洁通透的毛玻璃风格 |
  | 机能仪表 | 硬朗圆角与工业指示灯配色 |
  | 灵动波普 | 大圆角与轻快撞色 |
  | 赛博终端 | 直角线条，电光青 × 霓虹洋红双色 |

- **隐私保护开关**：在「捕获与隐私」中可自由开关（默认开启）。开启后，遇到密码管理器、银行客户端等带有系统隐私标记的内容时，将跳过历史记录与视觉反馈，不影响正常复制粘贴。
- **便携式单目录**：首次运行时选择存放目录，`ClipSprite.exe`、配置文件 `portable.json` 与数据目录 `data/` 统一收拢在同一目录内。卸载时退出程序并删除该文件夹即可（不写系统注册表，不会出现在 Windows「安装的应用」列表中）。
- **窗口自适应与稳定性**：设置窗口支持自由缩放（最小 `320×200`），布局随窗口大小自适应调整；提供「界面无响应时自动重启」开关，可在界面异常卡死时自动恢复。

## 快速开始

1. 前往 [Releases](../../releases) 下载 `ClipSprite-1.0.1-win-x64.exe`。
2. 双击运行，在向导中选择存放目录，按需勾选是否创建桌面快捷方式及安装后启动。
3. 启动后程序常驻系统托盘：
   - **左键点击托盘图标**或按 `Win+Alt+V`：打开剪贴板历史
   - **右键点击托盘图标**：打开设置或退出程序

**系统要求**：Windows 10 / 11（x64）。单文件自包含发布，无需另行安装 .NET 运行时。

## 可选工具：`picture/` 精灵图片处理

仓库中的 [`picture/`](picture/README.md) 目录提供基于 [VTracer](https://github.com/visioncortex/vtracer) 与 Python 的图片矢量化脚本，并附有面向 AI Agent 的操作说明 [`AGENTS.md`](picture/AGENTS.md)。可将图片放入该目录生成矢量图或透明背景 PNG 后导入 ClipSprite 使用。

## 从源码构建

环境要求：Windows 10 / 11 x64、[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)（版本见 `global.json`）。

```powershell
dotnet restore ClipSprite.sln -r win-x64
dotnet build ClipSprite.sln -c Release
dotnet test ClipSprite.sln -c Release
```

发布单文件 exe：

```powershell
dotnet publish src\ClipSprite.App\ClipSprite.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:Version=1.0.1 `
  -p:PublishSingleFile=true `
  -p:EnableCompressionInSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o dist\ClipSprite-1.0.1-single-exe
```

## 项目结构

```text
ClipSprite/
├── assets/brand/                  # 应用图标与字标素材
├── docs/images/                   # README 预览图
├── picture/                       # 可选：精灵图片矢量化工具
├── src/
│   ├── ClipSprite.App/            # 主程序、主题、托盘与反馈浮层
│   ├── ClipSprite.Capture/        # 剪贴板监听与捕获
│   ├── ClipSprite.Core/           # 基础模型、策略与守护逻辑
│   ├── ClipSprite.Platform.Windows/ # Win32 / UIA 选区与剪贴板接口
│   ├── ClipSprite.Shell/          # 设置存储、热键与协调层
│   ├── ClipSprite.Sprites/        # 精灵目录、内置资源、渲染与动效
│   ├── ClipSprite.Storage/        # 本地 SQLite 历史存储
│   └── ClipSprite.Supervisor/     # 守护进程工程
└── tests/                         # 单元测试
```

## 数据与隐私

- 程序纯本地运行，不包含联网请求、遥测或云端同步。
- 所有配置、历史记录与上传的精灵文件均保存于所选目录下的 `data/` 子文件夹中。

## 致谢

- 灵感来源：[kevingosse/ClipPing](https://github.com/kevingosse/ClipPing)
- 感谢 **DeepSeek**、**Claude Code**、**Gemini** 在设计与开发过程中的协助
- 感谢小红书博主「小布的画本」的小熊猫插画作品
- 第三方开源组件清单见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)

## 许可证

本项目代码基于 [MIT License](LICENSE) 开源（内置插画素材版权归原作者所有）。
