Cocos Creator 3.8+ 骨骼動畫整合包（Chibi Cocos Creator Pack）
=============================================================

本套件內含標準 Spine 4.2 格式骨架與貼圖圖集（`character.json`、`character.skel`、`character.atlas`、`character.png`）以及專用控制組件 `ChibiSpineActor.ts`。

匯入與使用步驟：
1. 將整個 `ChibiCocos` 資料夾拖入 Cocos Creator 專案的 `assets/` 目錄下（可擇一保留效能更佳的二進位 `character.skel` 或可讀的 `character.json`）。
2. Cocos Creator 3.8+ 會自動將 `character.json` 與 `character.atlas` 識別為 `sp.SkeletonData` 骨骼資產。
3. 在場景建立一個空節點，掛載 `sp.Skeleton` 元件與 `ChibiSpineActor` 腳本：
   - 將 `character` 拖入 `Skeleton Data` 欄位；
   - 在屬性檢查器填入預設播放動作 `defaultAnimation`（如 `idle`）或預設皮膚 `defaultSkin`（如 `default`）。
4. 執行期在任何遊戲邏輯中呼叫 `actor.play("walk", true, 0.15)` 即可享受平滑跨動作混合與幀事件監聽！
