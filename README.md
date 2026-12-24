<p align="center"><img src="docs/hero.png" alt="Cuewheel — 用户侧的 AI 操作轮" width="100%"></p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg" alt="License: MIT"></a>
  <img src="https://img.shields.io/badge/platform-Windows-0078d6.svg" alt="Platform: Windows">
  <img src="https://img.shields.io/badge/language-C%23%20%2F%20WPF-512bd4.svg" alt="Language: C# / WPF">
  <img src="https://img.shields.io/badge/release-v1.0-brightgreen.svg" alt="Release: v1.0">
</p>

<p align="center"><b>把智能体、提示词与发现放在指尖。</b><br>
Cuewheel 是 Windows 上的 AI 操作轮盘：长按右 Ctrl 呼出轮盘，一指启动或聚焦你的 AI 智能体；随手取用提示词；在发现页浏览 MCP / Skill 目录。</p>

<p align="center"><a href="README.en.md">English</a></p>

## ✨ Highlights

| | 卖点 | 说明 |
| --- | --- | --- |
| ◉ | **全局轮盘，一键呼出** | 任意窗口长按**右 Ctrl** 呼出轮盘，滑动指向扇区、松开即启动——不用切窗口、不用找图标，触发键可改绑 |
| 🤖 | **多智能体统一入口** | 自动发现本机 **Claude Code / Codex / Pi** 等 AI CLI，一个轮盘启动新会话或聚焦已运行窗口 |
| ↩️ | **会话恢复** | 轮盘直达历史会话：Claude 会话选择器、`codex resume --all`、`pi --resume`，接着上次聊 |
| ✎ | **提示词库 + 广场** | **Ctrl + Alt + Space** 呼出面板，本地库与广场（prompts.chat 等公开库）一起搜，Enter 一键插入任意输入框，插入后可自动恢复原剪贴板 |
| ◎ | **发现页榜单** | 内置 **152 条** MCP / Skill / AI 工具目录（MCP 64 · Skill 61 · 工具 27），按分类与热度（Star / 近 7 日增长）浏览，直达仓库 |
| 📦 | **单文件 exe，免安装** | 约 1.5 MB 单文件，双击即用；免安装、免运行时依赖（.NET Framework 4.x 系统自带） |

## 演示

> 以下为照真实界面样式复刻的 Web 演示（demo recreation，源码在 [`docs/demo/index.html`](docs/demo/index.html)），非真实录屏；演示数据为虚构，界面以实际版本为准。

**轮盘呼出**：长按右 Ctrl → 指向智能体 → 松开启动

<p align="center"><img src="docs/screenshots/demo-wheel.gif" alt="轮盘呼出演示（Web 复刻）" width="100%"></p>

**提示词搜索**：Ctrl + Alt + Space 呼出 → 搜索 → 一键插入任意输入框

<p align="center"><img src="docs/screenshots/demo-prompt.gif" alt="提示词搜索演示（Web 复刻）" width="100%"></p>

**发现页**：MCP / Skill / 工具目录，按分类与热度浏览

<p align="center"><img src="docs/screenshots/demo-discover.png" alt="发现页演示（Web 复刻）" width="100%"></p>

## 核心功能

### ◉ 智能体轮盘
- 自动发现本机已安装的 AI CLI 智能体（如 Claude Code、Codex、Pi 等）。
- 长按**右 Ctrl** 呼出径向轮盘，指向扇区松开即可**启动**新会话，或**聚焦**到已运行的窗口。
- 触发键可在设置中改绑（支持备用触发键）。

### ✎ 提示词库 + 广场
- 内置提示词面板，默认快捷键 **Ctrl + Alt + Space**（可在设置中修改）。
- 接入公开提示词库作为「广场」数据源：[prompts.chat](https://github.com/f/prompts.chat)、[ChatGPT-Shortcut](https://github.com/rockbenben/ChatGPT-Shortcut)、[awesome-prompts](https://github.com/ai-boost/awesome-prompts)、[awesome-ai-research-writing](https://github.com/Leey21/awesome-ai-research-writing)，搜索、收藏、一键复制到任意输入框。
- 支持自建提示词与编辑。

### ◎ 发现页
- 内置 **152 条** MCP / Skill / AI 工具目录（`assets/discovery.json`：MCP 64 · Skill 61 · 工具 27），按分类、热度（Star 与近 7 日增长）浏览，直达仓库主页。
- 目录可通过 `tools/update-discovery.ps1` 从 GitHub 刷新（可选设置 `GITHUB_TOKEN` 提高限额）。

### 其他
- 单文件 exe（约 1.5 MB），免安装、免运行时依赖（.NET Framework 4.x 系统自带）。
- 配置保存在 `%AppData%\CopilotRadial\`（沿用旧名以便老用户无痛升级；界面品牌为 Cuewheel）。

## 安装

### 方式一：下载 Release（推荐）
到本仓库的 **Releases** 页面下载 `Cuewheel.exe`，双击运行即可，无需安装。

> **关于 Windows 安全提示**：Cuewheel 目前**没有代码签名证书**，首次运行时 Windows Defender / SmartScreen 可能弹出「Windows 已保护你的电脑」或误报。确认下载来源为本仓库 Releases 后，点击「更多信息 → 仍要运行」即可。介意的话可用下面的方式自行编译，源码完全公开。

### 方式二：自行编译
需要 Windows + .NET Framework 4.x（系统自带 `csc.exe`，无需 Visual Studio）：

```powershell
git clone https://github.com/mavisoh/cuewheel.git
cd cuewheel
powershell -ExecutionPolicy Bypass -File .\build.ps1
# 产物：dist\CopilotRadial.exe（单文件，可改名为 Cuewheel.exe 使用）
```

## 使用说明

| 操作 | 默认方式 |
| --- | --- |
| 呼出智能体轮盘 | 长按右 Ctrl，指向扇区后松开 |
| 打开提示词面板 | Ctrl + Alt + Space |
| 浏览提示词广场 / 发现页 | 从轮盘或托盘菜单进入 |
| 修改快捷键、智能体列表 | 托盘图标 → 设置 |

首次启动会自动扫描本机智能体；未发现的 CLI 可在设置中手动添加。

## 截图

> 下图为 Web 演示复刻（demo recreation）的定格图，非真实截图；真实截图将在后续 Release 中补充。

<p align="center"><img src="docs/screenshots/demo-wheel.png" alt="智能体轮盘（Web 演示复刻）" width="90%"></p>
<p align="center"><i>图 1：智能体轮盘，悬停 Claude（Web 演示复刻）</i></p>

<p align="center"><img src="docs/screenshots/demo-prompt.png" alt="提示词搜索面板（Web 演示复刻）" width="90%"></p>
<p align="center"><i>图 2：提示词搜索面板（Web 演示复刻）</i></p>

<p align="center"><img src="docs/screenshots/demo-discover.png" alt="发现页（Web 演示复刻）" width="90%"></p>
<p align="center"><i>图 3：发现页（Web 演示复刻）</i></p>

## 仓库结构

```
src/      C# WPF 源码（单工程、无第三方依赖）
assets/   图标、CLI 品牌图标、discovery.json 目录数据
tools/    图标生成与目录刷新脚本
docs/     README 宣传图、Web 演示复刻（demo/）与演示截图（screenshots/）
build.ps1 一键编译（调用系统 csc.exe）
```

## 第三方致谢

提示词广场与发现页的数据来自以下公开项目，感谢维护者们：

- [prompts.chat](https://github.com/f/prompts.chat)（f/prompts.chat）
- [ChatGPT-Shortcut](https://github.com/rockbenben/ChatGPT-Shortcut)（rockbenben）
- [awesome-prompts](https://github.com/ai-boost/awesome-prompts)（ai-boost）
- [awesome-ai-research-writing](https://github.com/Leey21/awesome-ai-research-writing)（Leey21）
- 发现页目录条目来自 GitHub 公开仓库元数据，条目版权归各仓库作者。

界面中出现的 Claude、Codex、Pi 等名称与品牌图标，其商标与版权归各自所有者所有；本项目与 Anthropic、OpenAI 等公司无隶属或背书关系，仅用于标识用户本机已安装的工具。

## License

[MIT](LICENSE) © 2026 Cuewheel Contributors
