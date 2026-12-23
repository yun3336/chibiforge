# Changelog — 更新日誌

本專案遵循語意化版本規範（Semantic Versioning）。

## [1.0.0] - 2026-12-07

**ChibiForge v1.0.0 正式發佈** — 雙端同構（Rust 原生桌面程式 + 零依賴 Web 工作台）次世代 2D／2.5D 骨骼動畫創作、自動化管線與 AI MCP 平台。

### 核心相容與資產遷移
- **Spine 4.2.33 `.skel` 原生二進位雙向無損編譯與反編譯**：支援全部 7 種附件、IK／Transform／Path／Physics 約束、完整貝茲曲線與 FFD 網格變形。
- **Spine 4.3.00 `sliders` 約束雙向互通**：匯出可選 `4.3` 版本將 Chibi 參數自動轉譯為標準 `sliders` 約束與控制動畫，反匯入亦自動無損還原回 Chibi 參數。
- **DragonBones 5.0 / 5.5 資產無損遷移匯入器**：支援 `.zip` 與 `*_ske.json`、旋轉與裁邊 `SubTexture` 像素還原、多骨權重網格、IK、FFD、事件與緩動。
- **PSD Spine 標籤匯入與磁碟熱重載**：完整支援 `[ignore]`、`[slot:]`、`[skin:]`、`[bone:]`、`[merge]`，磁碟貼圖改動即時熱刷新。

### 智慧綁骨、蒙皮與 2.5D 立體表現
- **測地線自動蒙皮權重（Geodesic Bone Heat）**：Voronoi 互斥種子＋多源 Dijkstra 沿網格拓樸擴散，徹底杜絕跨肢體誤吸，嚴守每頂點 `≤ 4` 骨正規化與靜止態零位移。
- **4 套工業級標準骨架範本庫**：`humanoid_ik`、`chibi_sd`、`quadruped`、`cape_chain`，完整保留既有圖層並支援單步復原。
- **Live2D 級 2.5D 立體視差頭轉與 6 組微表情一鍵自動綁定器**：5 層零位移深度子骨、遠近眼透視壓縮、`ParamAngleX/Y/Z` 三軸＋3×3 九宮格混合與游標追蹤，一鍵生成 `smile` / `angry` / `sad` / `surprised` / `wink_L` / `blush`。
- **2D 法線貼圖自動生成與即時動態光影**：雙端同構 2-Pass 歐氏距離場膨脹＋Sobel 凹凸微法線與 90° 旋轉切線校正，提供雙端 Blinn-Phong + Rim Light 即時試光舞台，並同步落地至 Unity（`ChibiLit2D.shader` + `ChibiSpriteImport.cs`）、Godot 4（`CanvasTexture`）、Three.js HD-2D（`normalMap`）與 Phaser 3（`Light2D`）。

### 動畫創作自動化與互動執行期
- **程序化物理動作庫生成器**：跨命名規範自動語意辨識骨架，一鍵生成 `idle_breath`、`walk_cycle`、`run_cycle`、`jump_arc`、`hit_recoil`、`attack_slash` 6 大原型，含飄帶相位延遲、無縫循環閉合與自動事件打點。
- **音訊自動對嘴烘焙引擎（Audio-to-LipSync）**：純 DSP 共振峰分析離線辨識 `M`/`A`/`I`/`U`/`E`/`O` 六態口型，三模式烘焙（參數／插槽／自動）＋語氣重音點頭韻律與 `viseme` 事件。
- **AnimBot 級動畫精修工具箱與同舞台參考骨架對戲疊層**：多幀區間偏移修型、餘弦無縫循環縫合器、十二原則曲線預設與同舞台雙角色對戲疊層。
- **Rive 級視覺化互動狀態機 2.0 與現代前端 SDK**：Typed `inputs`（`bool`/`number`/`trigger`）、複合條件轉場、1D Blend Tree、Hitbox 觸控熱區規則、雙端可拖曳節點藍圖畫布，以及零依賴 `<chibi-player interactive>`、`chibi-player.d.ts`、`ChibiReact.jsx`、`ChibiVue.js`。

### 商業發行、多級 LOD、CLI 與 AI MCP
- **9 大遊戲與 Web 引擎整合包（MIT 授權）**：Spine、Unity、Godot 4、Three.js HD-2D、Phaser 3、PixiJS、Cocos Creator、Web Component/TS/React/Vue、Play。
- **商業手遊多級 LOD 自動最佳化管線**：一鍵輸出 `LOD0 (1.0x)` / `LOD1 (0.5x)` / `LOD2 (0.25x)`（保輪廓減面＋UV 重投射無損權重轉移＋LOD2 裝飾物理骨安全回掛），並輸出 `lod_manifest.json`。
- **單檔離線互動審查與技術剖析報告（`review.html`）**：支援 `file://` 雙擊即開，內嵌播放器、Base64 圖集、VRAM／網格剖析、LOD 效能節省表與 10 項健康體檢徽章。
- **企業級無頭自動化 CLI（`chibi-cli` 7 大子命令）**：`health`、`export`（支援 `--normal-map`、`--lod`、`--spine-version`）、`review`（CI 預算閘道退碼 3）、`media`、`convert`、`diff`、`lipsync`。
- **純 Rust MCP Server（`chibi-mcp` 32 項標準 Tools）＋ 桌面端 MCP Live Sync**。

### 正式發佈前強化：工作區、在地化、安全與穩定性
- **商業級原生桌面工作區**：方案 A+C 主流時間軸、無限點陣畫布、高清 Auto-Bounds 匯出、五分頁喜好設定視窗、偏好持久化、最近專案、關閉防呆與旋轉操作環 Gizmo。
- **全專案 9 國語言在地化與多範例選單**：改採主流「開啟範例」多範例選單（內建「銀藍鍊金小騎士」與「FORGE-01 機甲人偶」），並從發行包排除開發範例。
- **跨端渲染對齊**：補齊 Rust 原生桌面端與 Web 編輯器／播放器之 Mesh 插槽旋轉角 `arot` 座標對齊與預設貼圖回退。
- **安全、效能與穩定性加固（P0/P1/P2）**：修復 Zip Bomb、XSS、金流、代理 IP 偽造與會話安全風險，優化效能與記憶體釋放，並達成 Rust 4-Crate Workspace Clippy 零警告與 GitHub Actions 全套件綠燈。
- **三平台閉源自動化發佈管線**：原生建置 macOS-arm64、Windows-x64、Linux-x64 獨立執行包，內建雙重原始碼防洩密閘道（Source Leak Guard）與 `SHA256SUMS.txt` 校驗。
