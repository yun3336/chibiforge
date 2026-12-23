# ChibiForge (Chibi) v1.0 — Next-Gen 2D/2.5D Skeletal Animation Studio, Headless CI & AI MCP Engine

> **繁體中文說明在下方 ｜ [English](#english) · [繁體中文](#繁體中文)**

[![Version](https://img.shields.io/badge/release-v1.0.0-6366f1.svg)](https://github.com/yun3336/chibiforge/releases/latest)
[![Platforms](https://img.shields.io/badge/platform-macOS%20%7C%20Windows%20%7C%20Linux-0ea5e9.svg)](https://github.com/yun3336/chibiforge/releases/latest)
[![Engine Runtimes](https://img.shields.io/badge/engine%20runtimes-MIT%20License-10b981.svg)](#engine-runtimes-mit)
[![Output Ownership](https://img.shields.io/badge/your%20assets-100%25%20royalty--free-f59e0b.svg)](#licensing--ownership)

---

<a id="english"></a>

## English

**ChibiForge** is a native **Rust** 2D/2.5D skeletal animation studio built for indie game developers, 2D/HD-2D artists, VTubers, and AI-assisted game pipelines.  
**Buy once for Desktop ($29 limited early-bird, regular $79) — zero subscription lock-in, 100% ownership of your exported assets, and permanent MIT-licensed runtimes for 9 major game & web engines.**

<p align="center">
  <img src="showcase/polar-desktop-cover-16x9.png" alt="ChibiForge Native Desktop Studio" width="760" />
</p>

<p align="center">
  <img src="showcase/alchemist-idle.gif" alt="Alchemist Knight idle animation" width="220" />
  <img src="showcase/alchemist-wave.gif" alt="Alchemist Knight wave animation" width="220" />
  <img src="showcase/forge01-wave.gif" alt="FORGE-01 Mecha wave animation" width="220" />
</p>

### Real Desktop Studio Screenshots

<p align="center">
  <img src="showcase/itch-shot-ui-rigging-16x9.png" alt="ChibiForge Desktop — Bone Hierarchy and Rigging Setup" width="760" /><br />
  <em>Bone hierarchy tree, transform inspector &amp; rigging workspace</em>
</p>

<p align="center">
  <img src="showcase/itch-shot-ui-timeline-16x9.png" alt="ChibiForge Desktop — Animation Timeline and Bezier Curve Graph Editor" width="760" /><br />
  <em>Wave animation with interactive Bezier curve graph editor</em>
</p>

<p align="center">
  <img src="showcase/itch-shot-ui-export-16x9.png" alt="ChibiForge Desktop — 9-Engine Export Menu and Auto Safe Frame" width="760" /><br />
  <em>One-click export menu for 9 game/web engines, GIF/APNG/spritesheet &amp; auto safe frame</em>
</p>

### Live Interactive Showcase & Downloads

- **Free Web Studio (Try in browser, no install)**: [https://chibi.3toolsbox.com/assembler.html](https://chibi.3toolsbox.com/assembler.html)
- **Official Website & Download Portal**: [https://chibi.3toolsbox.com/desktop.html](https://chibi.3toolsbox.com/desktop.html)
- **Interactive Offline Inspection Report**: Download [`showcase/alchemist-knight-review.html`](showcase/alchemist-knight-review.html) and open locally in any browser to inspect live mesh skinning, bone hierarchy, VRAM budget, and multi-LOD savings.
- **Download Prebuilt Binaries** (each archive bundles the native `Chibi` desktop studio, `bin/chibi-cli` headless CI tool, `bin/chibi-mcp` AI Agent server, and built-in official example rigs `examples/alchemist-knight.chibi.zip` & `examples/forge01-mecha.chibi.zip`):

| Platform | Package | Launch | Includes |
| :--- | :--- | :--- | :--- |
| **macOS (Apple Silicon / arm64)** | `chibi-macos-arm64.zip` | Right-click `Chibi.command` → Open (first launch) | `Chibi` + `bin/chibi-cli` + `bin/chibi-mcp` + 2 Official Examples |
| **Windows (x64)** | `chibi-windows-x64.zip` | Double-click `Chibi.bat` or `Chibi.exe` (`More info → Run anyway` if prompted) | `Chibi.exe` + `bin/chibi-cli.exe` + `bin/chibi-mcp.exe` + 2 Official Examples |
| **Linux (x64)** | `chibi-linux-x64.zip` | `./Chibi.sh` (or `./Chibi`) | `Chibi` + `bin/chibi-cli` + `bin/chibi-mcp` + 2 Official Examples |
| **Integrity Checksums** | `SHA256SUMS.txt` | `sha256sum -c` / `shasum -a 256 -c` | SHA-256 verification for all archives |

> **Purchase & Activation**: Get your lifetime Indie Desktop license at the **$29 early-bird price (regular $79)** via **[Polar Official Checkout](https://buy.polar.sh/polar_cl_djfe0XN8sUf8XtwokAUBwMxG6FQT3sXLFEG9z09L7KF)** (or from [chibi.3toolsbox.com/desktop.html](https://chibi.3toolsbox.com/desktop.html)). Accounts registered with the checkout email activate automatically; new buyers receive an instant activation code by email. 14-day full refund guarantee.

---

### Why Creators Switch to ChibiForge

| Feature | **ChibiForge v1.0** | Spine 4.2 / 4.3 Pro | Live2D Cubism | Rive |
| :--- | :---: | :---: | :---: | :---: |
| **Pricing Model** | **One-time Indie Buyout** | $369+ / Enterprise $2,200+ | Monthly Subscription | Seat Subscription |
| **Spine 4.2 `.skel` Binary Lossless Import & Export** | **Included** | Yes | No | No |
| **Spine 4.3 `sliders` Constraints Round-Trip** | **Included** | Yes (4.3) | No | No |
| **DragonBones 5.0 / 5.5 Lossless Migration** | **One-Click** | 3rd-party converter | No | No |
| **Geodesic Auto-Skinning + 4 Pro Rig Templates** | **Included** | Distance-based only | Manual | Basic |
| **Live2D-Grade 2.5D Parallax Head Turn (3×3) + 6 Micro-Expressions** | **One-Click Rig** | Manual | Heavy manual mesh | Manual |
| **Procedural Physics Motion Library (6 Archetypes + Secondary Trail)** | **Built-in** | No | No | No |
| **Offline DSP Audio-to-LipSync Baker (6 Visemes + Accent Nods)** | **Built-in** | External plugin | External / Manual | No |
| **Auto 2D Normal Map (SDF + Sobel) & Real-Time Lighting Export** | **Built-in (4 Engines)** | External painting | No | No |
| **Visual Interactive State Machine 2.0 (Conditions + 1D Blend + Hitbox)** | **Built-in Graph** | Code in engine | SDK only | Yes |
| **Mobile Multi-LOD Auto Optimizer (LOD0/1/2 + Decorative Bone Pruning)** | **Built-in** | Manual | Manual | No |
| **Headless CI CLI (7 Subcommands + Budget Gate + PR Diff)** | **Bundled Binary** | Enterprise license | Limited | Limited |
| **Native AI Agent MCP Server (32 Standard Tools + Live Sync)** | **Bundled Binary** | No | No | No |
| **Engine Integration Runtimes (9 Platforms)** | **MIT Free Commercial** | Proprietary | Proprietary SDK | Proprietary |

---

<a id="engine-runtimes-mit"></a>

### 9 Game & Web Engine Export Packs (MIT Licensed Runtimes)

Every exported package comes with zero-dependency, MIT-licensed runtime code (safe for Steam, App Store, Google Play, Switch, PlayStation, Xbox, and Web):

1. **Unity** (`ChibiPlayer.cs`, auto atlas & normal importer `ChibiSpriteImport.cs`, `ChibiLit2D.shader` + Multiply/Add/TwoColor)
2. **Godot 4** (`chibi.tscn` + `chibi_runtime.gd`, automatic `CanvasTexture` normal packing for native `PointLight2D`)
3. **Three.js (HD-2D)** (`chibi-three.mjs` cylindrical/spherical billboard + `MeshStandardMaterial.normalMap` real-time 3D lighting)
4. **Phaser 3** (`chibi-phaser.mjs` dynamic `CanvasTexture` + `Light2D` normal pipeline)
5. **Spine 4.2.33 / 4.3.00** (`.json` + native binary `.skel` + `.atlas` + PNG, including 4.3 `sliders`)
6. **PixiJS** (`chibi-pixi.mjs` + ready-to-run `demo.html`)
7. **Cocos Creator** (`ChibiSpineActor.ts` + `.skel` / `.json`)
8. **Web Component & Frontend SDK** (`<chibi-player interactive>`, `chibi-player.d.ts`, `ChibiReact.jsx`, `ChibiVue.js`)
9. **Play / DragonBones Generic Pack** (`character_ske.json` + `character_tex.json` + rotated atlas)

---

- **AI Agent Native MCP & CI Automation (Included in Every Package)**
- **AI PSD-to-Rig Pipeline (`vtuber-live2d-studio` → `ChibiForge`)**: Pair ChibiForge with layered PSD generators (including `vtuber-live2d-studio`'s halo-free 3:4 aligned PSD export) to go from character concept straight to rigged Godot/Unity/Spine exports — see [`docs/vtuber-psd-to-chibiforge.md`](docs/vtuber-psd-to-chibiforge.md).

- **Headless CLI (`bin/chibi-cli`)**:
  ```bash
  ./bin/chibi-cli health hero.zip --autofix --out hero_fixed.zip --fail-on-error
  ./bin/chibi-cli lipsync hero.zip --audio voice.wav --anim talk_01 --out hero_talk.zip
  ./bin/chibi-cli export hero.zip --engine spine,unity,godot,three --normal-map --lod 0,1,2 --out dist/
  ./bin/chibi-cli review hero.zip --out review.html --max-vram-mb 16 --max-bones 64 --max-weights 4
  ./bin/chibi-cli diff hero_v1.zip hero_v2.zip --format markdown --out diff.md
  ```
- **AI Agent MCP Server (`bin/chibi-mcp` — 32 Standard Tools)**: Register `bin/chibi-mcp` in **Claude Desktop**, **Cursor**, or **Antigravity** to let AI agents import PSD/Spine/DragonBones, auto-skin, rig 2.5D head turns, bake lip-sync, generate normal maps, author State Machine 2.0 graphs, visually self-inspect via software rendering, and sync live to the open desktop window.

---

<a id="licensing--ownership"></a>

### Licensing & Creator Ownership

- **Your Art & Exported Assets**: **100% yours**, royalty-free, no revenue share, unrestricted commercial use.
- **9 Engine Runtimes**: **MIT License** — modify and ship freely in any commercial or free game.
- **ChibiForge Studio, CLI & MCP Binaries**: Proprietary commercial software (see bundled `LICENSE` EULA). Source code is kept private; this public repository distributes official verified prebuilt releases, issue tracking, and documentation only.

---
---

<a id="繁體中文"></a>

## 繁體中文

**ChibiForge（Chibi）v1.0** 是一款以 **Rust 原生開發**的次世代 2D／2.5D 骨骼動畫工作室，專為獨立遊戲開發者、HD-2D／手遊美術團隊、個人 VTuber 與 AI 自動化遊戲管線打造。  
**原生桌面版一次買斷、拒絕訂閱綁架；所有創作品與匯出資產 100% 歸您所有零抽成；9 大遊戲與網頁引擎執行期永久 MIT 免費商用。**

### 立即下載官方預編譯安裝包

請至右側 **[Releases](https://github.com/yun3336/chibiforge/releases/latest)** 或 [官方下載頁](https://chibi.3toolsbox.com/desktop.html) 下載對應作業系統之壓縮包（每份均內含原生桌面版 `Chibi`、`bin/chibi-cli` 無頭自動化工具、`bin/chibi-mcp` AI 代理伺服器與 2 套官方範例工程 `examples/alchemist-knight.chibi.zip`、`examples/forge01-mecha.chibi.zip`）：

- **macOS (Apple Silicon)**：`chibi-macos-arm64.zip` — 解壓後首次啟動請對 `Chibi.command` 按右鍵選「打開」
- **Windows (x64)**：`chibi-windows-x64.zip` — 解壓後雙擊 `Chibi.bat` 或 `Chibi.exe`（若遇 SmartScreen 提示請點「其他資訊 → 仍要執行」）
- **Linux (x64)**：`chibi-linux-x64.zip` — 解壓後執行 `./Chibi.sh` 啟動
- **完整性校驗**：所有發行包皆附 `SHA256SUMS.txt`
- **限時早鳥買斷 USD $29（原價 $79）**：[Polar 官方安全結帳](https://buy.polar.sh/polar_cl_djfe0XN8sUf8XtwokAUBwMxG6FQT3sXLFEG9z09L7KF) ｜ 免費免安裝體驗：[Web 工作台](https://chibi.3toolsbox.com/assembler.html)

### 核心六大殺手級能力

1. **業界最強雙向互通**：原生編譯／反編譯 **Spine 4.2 `.skel` 與 Spine 4.3 `sliders` 約束**，並支援 **DragonBones 5.x 一鍵無損遷移** 與 PSD 標籤（`[slot:]`/`[skin:]`/`[merge]`）磁碟熱重載。
2. **一鍵 Live2D 級 2.5D 角色＋程序化動作**：測地線自動蒙皮防止跨部位誤吸；一鍵綁定 3×3 九宮格立體視差頭轉與 6 組微表情；內建 6 大物理動作原型（呼吸/走/跑/跳/受擊/揮砍）與飄帶次級延遲。
3. **純離線 DSP 音訊自動對嘴烘焙**：無需外部 AI 模型，拖入語音檔即自動分析 6 態口型（`M`/`A`/`I`/`U`/`E`/`O`）＋ 重音節點頭韻律 ＋ 時間軸 `viseme` 事件。
4. **2D 法線貼圖自動生成與動態打光**：獨創 2-Pass SDF＋Sobel 與 90° 旋轉切線校正，一鍵產出 UV 100% 對齊之 `character_n.png`，同步支援 Unity、Godot 4（`PointLight2D`）、Three.js HD-2D 與 Phaser 3（`Light2D`）開箱受光。
5. **Rive 級視覺化互動狀態機 2.0 ＋ 手遊多級 LOD**：支援節點藍圖畫布、Typed 條件變數、1D Blend Tree 與 Hitbox 觸控；一鍵產出 `LOD0/1/2` 減面與裝飾骨安全回掛，顯著節省手遊 VRAM。
6. **單檔 Rust CLI（7 子命令）＋ 32 工具 AI MCP Server**：完整串接 GitHub Actions CI 預算閘道與 Claude／Cursor／Antigravity 自動綁骨管線，搭配桌面端 **MCP Live Sync** 秒級即時預覽。

### 問題回報與社群支援

- 發現 Bug 或功能許願？歡迎在本倉庫的 **[Issues](../../issues)** 回報（請附上作業系統版本與重現步驟）。
- 商業多席次、企業 CI/CD 管線授權或客製化整合，請透過官方網站聯繫我們。
