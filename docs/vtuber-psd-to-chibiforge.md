# AI 立繪拆件到骨骼動畫一條龍管線：`vtuber-live2d-studio` → `ChibiForge`

這份指南說明如何把上游 **`vtuber-live2d-studio`** 產出的無白邊多圖層 Adobe PSD，直接無縫銜接至下游 **`ChibiForge`（`chibi-cli` / `chibi-mcp` / 原生桌面版）**，完成自動綁骨、2.5D 立體頭轉、離線對嘴、2D 法線打光與 9 大遊戲引擎匯出。

```text
角色簡介 / 外部立繪
   │
   ▼  vtuber-live2d-studio (BYOK: Gemini / OpenAI)
多圖層 PSD (8-bit RGBA, 零白邊 3:4 同畫布對齊)
  • 40_BackHair
  • 20_FaceBase
  • 30_OutfitBody
  • 10_FrontHair
   │
   ▼  ChibiForge (chibi-cli / chibi-mcp / 桌面版)
自動匯入 PSD → 骨架體檢修復 → 自動蒙皮 / 2.5D 頭轉 / 離線對嘴 / 2D 法線圖集
   │
   ▼
9 大引擎 MIT 執行期包（Godot 4 / Unity / Three.js HD-2D / Phaser 3 / Spine 4.2/4.3 .skel ...）
+ 單檔離線互動審查報告 review.html
```

---

## 一、圖層命名與相容對照表

`vtuber-live2d-studio` 產出的標準 `.psd` 採用 3:4 同畫布原位對齊與 4px Alpha Bleeding 去白邊，可直接被 ChibiForge PSD 匯入器讀取，也可加上選配 Spine 標籤強化自動綁骨：

| 上游圖層名稱 | 建議選配標籤（進階） | 在 ChibiForge 中的角色 |
| :--- | :--- | :--- |
| `40_BackHair` | `[slot:hair_back]` | 後髮層（位於身體後方，適合綁飄帶／次級物理鏈） |
| `30_OutfitBody` | `[slot:body]` | 身體與服裝主層（對應軀幹／胸／腰骨） |
| `20_FaceBase` | `[slot:head]` | 頭部與臉型基底（套用 `3×3` 2.5D 頭轉視差） |
| `10_FrontHair` | `[slot:hair_front]` | 前髮層（可套用微幅次級物理晃動） |
| 表情差分 PNG（選配） | `[skin:expr_smile]` 等 | 匯入後作為換裝／表情切換附件或微表情參考 |

> 提示：若您先在 Clip Studio Paint / Photoshop 補拆了眼睛、眉毛、嘴型與四肢圖層，ChibiForge 支援磁碟貼圖熱重載，修改後無需重新綁骨。

---

## 二、一鍵 CLI 橋接腳本

使用倉庫隨附的 `tools/vtuber_psd_to_chibi.sh`（macOS / Linux）：

```bash
./tools/vtuber_psd_to_chibi.sh path/to/character_live2d_starter.psd out/my_hero godot,unity,spine
```

腳本會自動依序執行 4 個無頭步驟：
1. `chibi-cli convert`：將多圖層 `.psd` 轉成 Chibi 工程包 `rig_raw.chibi.zip`
2. `chibi-cli health --autofix`：檢查異常層級／權重／缺圖並輸出 `rig_ready.chibi.zip`
3. `chibi-cli review`：產出可雙擊開啟的離線互動剖析報告 `review.html`
4. `chibi-cli export --normal-map`：批次輸出指定引擎包（含 UV 對齊 2D 法線貼圖 `*_n.png`）至 `exports/`

手動指定 `chibi-cli` 路徑時，可加上環境變數：

```bash
CHIBI_CLI=/path/to/Chibi/bin/chibi-cli ./tools/vtuber_psd_to_chibi.sh hero.psd out/hero
```

---

## 三、搭配 AI Agent（Claude Code / Cursor / Antigravity）全自動指令範本

同時啟用 `vtuber-live2d-studio` 與 `chibi-mcp`（32 Tools）後，可以直接對 AI 下這段提示詞：

```text
1. 使用 vtuber-live2d-studio 建立一位原創日系奇幻法師角色（含透明立繪、6 張表情與多圖層 PSD）。
2. 使用 chibi-mcp 的 psd_import（或先跑 chibi-cli convert）將產出的 *_live2d_starter.psd 匯入 ChibiForge。
3. 執行 rig_apply_template（humanoid_ik）、mesh_auto_weight、rig_auto_head_turn（建立 2.5D 頭轉與 6 組微表情）與 anim_generate_procedural（idle_breath / walk_cycle）。
4. 呼叫 tex_generate_normal_map 產生 2D 法線貼圖，並輸出 PNG 預覽讓我確認效果。
5. 確認無誤後，用 export_engine_pack 匯出 Godot 4 與 Spine 4.2（含 .skel 與 MIT 執行期）以及 review.html。
```

---

## 四、取得與授權說明

- **ChibiForge 公開 MIT 執行期、MCP 設定與純二進位 Releases**：https://github.com/yun3336/chibiforge
- **免費瀏覽器工作台**：https://chibi.3toolsbox.com/assembler.html
- **原生 Rust 桌面版早鳥買斷（USD $29，原價 $79）**：https://chibi.3toolsbox.com/desktop.html
- 產出之角色與動畫資產 **100% 歸創作者所有、零版稅**；9 大遊戲與網頁引擎執行期皆採 **MIT License**。
