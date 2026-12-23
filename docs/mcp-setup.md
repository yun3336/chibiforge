# Chibi 2D 骨骼動畫 MCP Server（`chibi-mcp` 2.0）使用指南

`chibi-mcp` 是以純 Rust 建置的標準 **Model Context Protocol（MCP）** 伺服器，透過 `stdin/stdout` JSON-RPC 2.0 協定將 Chibi 的核心 2D 骨骼動畫引擎直接暴露給 AI 代理（如 **Claude Desktop**、**Cursor**、**Antigravity** 等），無需 Python、Node 或網路常駐埠即可完成「開檔或匯入 Spine `.skel`/PSD → 建骨與約束 → 插槽換裝 → K 幀・波浪・多幀偏移・無縫循環縫合・曲線預設・事件書籤 → 體檢自動修復 → 軟體渲染視覺自檢 → 匯出 Spine `.skel`／多引擎包」完整閉環。

---

## 一、編譯可執行檔

```bash
cargo build --manifest-path native/Cargo.toml --release -p chibi-mcp
```

編譯完成後的二進位檔位於：
`native/target/release/chibi-mcp`（Windows 為 `chibi-mcp.exe`）。

---

## 二、客戶端接入設定

### Claude Desktop / Cursor / Antigravity `mcpServers` 範例

```json
{
  "mcpServers": {
    "chibi-rig": {
      "command": "/絕對路徑/native/target/release/chibi-mcp",
      "args": []
    }
  }
}
```

---

## 三、內建 32 項標準 MCP Tools

| 分類 | Tool 名稱 | 說明 |
| :--- | :--- | :--- |
| **專案存取與匯入** | `project_open` | 開啟 `.zip` 專案包或 `state.json` |
| | `project_save` | 儲存目前專案回 `.zip` 檔案（搭配桌面端 Live Sync 可秒級即時預覽） |
| | `project_info` | 查詢骨架樹、插槽、皮膚、動畫片段、約束與網格摘要 |
| | `spine_import` | 無損反編譯並匯入標準 Spine 3.8/4.x `.zip`、二進位 `.skel`（含 `.skel.bytes`）或 `.json` |
| | `dragonbones_import` | 無損遷移並匯入 DragonBones 5.0/5.5 `.zip` 或 `*_ske.json`（含旋轉/裁邊圖集、網格、IK、FFD、事件） |
| | `psd_import` | 匯入支援 `[ignore]`、`[slot:]`、`[skin:]`、`[bone:]`、`[merge]` 標籤之 PSD |
| **骨架、蒙皮與約束** | `bone_upsert` | 新增／修改／刪除骨骼與 5 種 `TransformMode` |
| | `rig_apply_template` | 套用 4 套工業級標準骨架範本（`humanoid_ik`、`chibi_sd`、`quadruped`、`cape_chain`）含 IK 與物理鏈 |
| | `rig_auto_head_turn` | Live2D 級 2.5D 立體視差頭轉與 6 組臉部微表情一鍵自動綁定器（含 3×3 九宮格與游標追蹤） |
| | `mesh_auto_weight` | 測地線自動蒙皮權重（Geodesic Bone Heat），沿拓樸防跨部位誤吸，≤4 骨正規化且靜止零位移 |
| | `constraint_upsert` | 新增／修改／刪除 `ik`、`transform`、`path`、`physics`（Spine 4.2 彈簧物理）約束 |
| | `slot_edit` | 修改插槽顯隱、透明度、色調、混合模式、附件切換、寫入插槽關鍵幀或載入磁碟 PNG 換裝附件 |
| | `rig_health_scan` | 執行 10 項專業骨架／權重健康體檢 |
| | `rig_health_autofix` | 一鍵自動修復權重正規化、異常縮放與無效約束 |
| **動畫製作與精修** | `key_set` | 寫入或刪除指定動畫、影格與骨骼關鍵幀（含四參數貝茲曲線） |
| | `anim_generate_procedural` | 程序化物理動作庫生成器：自動適配任意骨架一鍵生成 6 大原型（呼吸／走路／跑步／跳躍／受擊／揮擊）與事件 |
| | `anim_bake_lipsync` | 音訊自動對嘴烘焙引擎：純 DSP 解析 WAV 自動切分 6 態口型（M/A/I/U/E/O），烘焙參數／插槽、重音點頭與 `viseme` 事件 |
| | `anim_chain_wave` | 沿骨鏈生成 100% 首尾無縫循環波浪（尾巴／頭髮／披風） |
| | `anim_offset_range` | 多幀同步偏移修型（對影格區間內目標骨與子骨鏈疊加相對增量，保留原曲線） |
| | `anim_make_seamless` | 一鍵無縫循環縫合器（以餘弦權重平順縫合末段幀並精準對接第 0 幀） |
| | `anim_apply_curve_preset` | 批量套用動畫十二原則曲線預設（`anticipation`、`overshoot`、`snap_out`、`smooth_bell`、`ease_in`、`linear`、`stepped`） |
| | `anim_retarget` | 匯入 `.chibi-anim.json` 或另一角色 `.zip` 進行四層智慧動作遷移 |
| | `anim_retime` | 對影格區間進行縮放（`scale`）、倒放（`reverse`）或均分（`distribute`） |
| | `event_set` | 新增／更新／刪除動畫影格事件（`int` / `float` / `string` / `bool`） |
| | `marker_set` | 新增／更新／刪除時間軸彩色書籤標記 |
| **互動狀態機與光影** | `sm_upsert_graph` | Rive 級互動狀態機 2.0 藍圖編排（Typed `inputs`、複合條件轉場、1D Blend Tree 與 Hitbox 觸控熱區規則） |
| | `tex_generate_normal_map` | 2D 法線貼圖自動生成器（2-Pass 歐氏距離場膨脹＋Sobel 凹凸微法線，輸出 UV 對齊 `character_n.png`） |
| **AI 視覺自檢** | `render_frame_png` | 軟體渲染單幀或多幀聯絡表（Contact Sheet），直接回傳 MCP `image/png` 內容塊 |
| **引擎與報告匯出** | `export_engine_pack` | 一鍵匯出 9 大平台（支援 `normal_map`、`lod_level` 與 `spine_version: "4.2"\|"4.3"` Sliders 互通） |
| | `export_lod_pack` | 商業手遊多級 LOD 自動最佳化管線：一鍵產出 `LOD0/1/2` 引擎包與 `lod_manifest.json` 節省報告 |
| | `export_review_report` | 一鍵匯出完全自包含單檔離線互動審查與技術剖析報告（`review.html`，含 LOD 效益表與 VRAM／體檢 JSON） |
| | `export_media` | 一鍵匯出精靈表 `.zip`、透明 APNG 或透明 GIF89a |

---

## 四、AI 對話 × 桌面編輯器秒級即時預覽（MCP Live Sync）

1. 在 Chibi 桌面編輯器開啟你的角色專案 `.zip`，並於 **檔案（File）選單** 勾選 **「自動同步外部專案 .zip 變更 (MCP Live Sync)」**。
2. 在 Claude Desktop / Cursor / Antigravity 裡直接對 AI 下達指令，讓 AI 使用 `project_open` 打開同一個 `.zip`，完成動作編修後呼叫 `project_save`。
3. 桌面編輯器會在 600ms 內自動驗證完整 `.zip` 並無縫熱重載舞台（保留你原本的縮放視角、播放動畫與時間軸影格），達成 **「邊聊天改動作 → 桌面即時播放看效果」** 的雙向創作閉環。

---

## 五、建議 AI 工作流範例

> 「請用 `spine_import` 反編譯並匯入 `boss.skel`（同目錄已有 `.atlas` 與 `.png`），先跑 `rig_health_scan` 和 `rig_health_autofix`，接著用 `constraint_upsert` 幫 `cape_tip` 掛上 Physics 物理約束、用 `anim_chain_wave` 產生待機飄動、用 `anim_apply_curve_preset(preset="overshoot")` 增強出招彈性並用 `anim_make_seamless` 縫合循環首尾，再用 `render_frame_png` 輸出 `[0, 8, 16, 24]` 聯絡表給我看效果，確認後 `project_save` 同步到我開著的桌面編輯器！」
