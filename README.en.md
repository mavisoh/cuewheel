<p align="center"><img src="docs/hero.png" alt="Cuewheel — the user-side AI action wheel" width="100%"></p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg" alt="License: MIT"></a>
  <img src="https://img.shields.io/badge/platform-Windows-0078d6.svg" alt="Platform: Windows">
  <img src="https://img.shields.io/badge/language-C%23%20%2F%20WPF-512bd4.svg" alt="Language: C# / WPF">
  <img src="https://img.shields.io/badge/release-v1.0-brightgreen.svg" alt="Release: v1.0">
</p>

<p align="center"><b>Agents, prompts and discovery — at your fingertips.</b><br>
Cuewheel is an AI action wheel for Windows: hold Right Ctrl to summon a radial menu and launch or focus your AI agents with one gesture, grab prompts on the fly, and browse an MCP / Skill catalog.</p>

<p align="center"><a href="README.md">简体中文</a></p>

## ✨ Highlights

| | Highlight | What it means |
| --- | --- | --- |
| ◉ | **Global wheel, one gesture** | Hold **Right Ctrl** in any window to summon the wheel, slide to a sector, release to launch — no window hunting, no icon clicking; trigger keys are rebindable |
| 🤖 | **One entry for every agent** | Auto-discovers installed AI CLIs — **Claude Code / Codex / Pi** and more — launch a new session or focus the running window from a single wheel |
| ↩️ | **Session resume** | Jump straight back into past sessions: a Claude session picker, `codex resume --all`, and `pi --resume` |
| ✎ | **Prompt library + plaza** | **Ctrl + Alt + Space** opens the palette; search your local library and the plaza (prompts.chat and other public collections) together, press Enter to insert into any input box, with optional clipboard restore afterwards |
| ◎ | **Discover rankings** | Bundled catalog of **152** MCP / Skill / AI-tool entries (64 MCP · 61 Skill · 27 tools), browsable by category and momentum (stars / 7-day growth), linking straight to each repo |
| 📦 | **Single-file exe, no install** | ~1.5 MB single file, double-click and go; no installer, no extra runtime (.NET Framework 4.x ships with Windows) |

## Demo

> Web demo recreations of the real UI (source: [`docs/demo/index.html`](docs/demo/index.html)), not screen recordings; demo data is fictional and the actual UI may differ slightly.

**Agent wheel**: hold Right Ctrl → point at an agent → release to launch

<p align="center"><img src="docs/screenshots/demo-wheel.gif" alt="Agent wheel demo (web recreation)" width="100%"></p>

**Prompt search**: Ctrl + Alt + Space → search → insert into any input box

<p align="center"><img src="docs/screenshots/demo-prompt.gif" alt="Prompt search demo (web recreation)" width="100%"></p>

**Discovery**: browse the MCP / Skill / tool catalog by category and popularity

<p align="center"><img src="docs/screenshots/demo-discover.png" alt="Discovery demo (web recreation)" width="100%"></p>

## Features

### ◉ Agent wheel
- Auto-discovers AI CLI agents installed on your machine (Claude Code, Codex, Pi, …).
- Hold **Right Ctrl** to summon the radial wheel; point at a sector and release to **launch** a new session or **focus** the running window.
- Trigger keys are rebindable in Settings (including an alternate trigger).

### ✎ Prompt library + plaza
- Built-in prompt palette, default shortcut **Ctrl + Alt + Space** (rebindable).
- The plaza aggregates public prompt collections: [prompts.chat](https://github.com/f/prompts.chat), [ChatGPT-Shortcut](https://github.com/rockbenben/ChatGPT-Shortcut), [awesome-prompts](https://github.com/ai-boost/awesome-prompts), [awesome-ai-research-writing](https://github.com/Leey21/awesome-ai-research-writing) — search, favorite, and copy into any input box.
- Create and edit your own prompts.

### ◎ Discover
- Bundled catalog of **152** MCP / Skill / AI-tool entries (`assets/discovery.json`: 64 MCP · 61 Skill · 27 tools), browsable by category and momentum (stars and 7-day growth), linking straight to each repo.
- Refresh the catalog from GitHub with `tools/update-discovery.ps1` (optionally set `GITHUB_TOKEN` for higher rate limits).

### More
- Single-file exe (~1.5 MB), no installer, no extra runtime (.NET Framework 4.x ships with Windows).
- Settings live in `%AppData%\CopilotRadial\` (legacy folder name kept so existing installs upgrade in place; the UI brand is Cuewheel).

## Install

### Option 1: Download a Release (recommended)
Grab `Cuewheel.exe` from this repo's **Releases** page and run it — no installation needed.

> **About Windows security prompts**: Cuewheel is currently **not code-signed**, so Windows Defender / SmartScreen may show "Windows protected your PC" or a false-positive warning on first run. If you downloaded it from this repo's Releases, click "More info → Run anyway". If you prefer, build it yourself below — the source is fully open.

### Option 2: Build it yourself
Requires Windows with .NET Framework 4.x (the in-box `csc.exe`; no Visual Studio needed):

```powershell
git clone https://github.com/mavisoh/cuewheel.git
cd cuewheel
powershell -ExecutionPolicy Bypass -File .\build.ps1
# Output: dist\CopilotRadial.exe (single file; rename to Cuewheel.exe if you like)
```

## Usage

| Action | Default |
| --- | --- |
| Summon the agent wheel | Hold Right Ctrl, point at a sector, release |
| Open the prompt palette | Ctrl + Alt + Space |
| Browse the plaza / Discover | From the wheel or the tray menu |
| Change hotkeys / agent list | Tray icon → Settings |

On first launch Cuewheel scans for installed agents; anything it misses can be added manually in Settings.

## Screenshots

> The images below are stills from the web demo recreation, not real screenshots. Real screenshots will be added in a later release.

<p align="center"><img src="docs/screenshots/demo-wheel.png" alt="Agent wheel (web demo recreation)" width="90%"></p>
<p align="center"><i>Fig. 1: Agent wheel, hovering Claude (web demo recreation)</i></p>

<p align="center"><img src="docs/screenshots/demo-prompt.png" alt="Prompt search palette (web demo recreation)" width="90%"></p>
<p align="center"><i>Fig. 2: Prompt search palette (web demo recreation)</i></p>

<p align="center"><img src="docs/screenshots/demo-discover.png" alt="Discover page (web demo recreation)" width="90%"></p>
<p align="center"><i>Fig. 3: Discover page (web demo recreation)</i></p>

## Repository layout

```
src/      C# WPF source (single project, no third-party dependencies)
assets/   Icons, CLI brand icons, discovery.json catalog data
tools/    Icon generation and catalog refresh scripts
docs/     README artwork, web demo recreation (demo/) and demo stills (screenshots/)
build.ps1 One-command build (uses the in-box csc.exe)
```

## Acknowledgements

Prompt plaza and Discover data come from these public projects — thanks to their maintainers:

- [prompts.chat](https://github.com/f/prompts.chat) (f/prompts.chat)
- [ChatGPT-Shortcut](https://github.com/rockbenben/ChatGPT-Shortcut) (rockbenben)
- [awesome-prompts](https://github.com/ai-boost/awesome-prompts) (ai-boost)
- [awesome-ai-research-writing](https://github.com/Leey21/awesome-ai-research-writing) (Leey21)
- Discover entries are public GitHub repository metadata; each entry belongs to its respective authors.

Names and brand icons for Claude, Codex, Pi, etc. are trademarks of their respective owners. This project is not affiliated with or endorsed by Anthropic, OpenAI, or any other vendor; they appear only to identify tools already installed on the user's machine.

## License

[MIT](LICENSE) © 2026 Cuewheel Contributors
