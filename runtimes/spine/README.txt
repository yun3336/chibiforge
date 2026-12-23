通用標準 Spine 4.2 匯出包（Universal Spine 4.2 Export）
=====================================================

本壓縮包由編輯器直接從當前專案動態生成（支援任意自建骨架、AI 單張立繪切圖、7 頭身原比例角色與多套換裝皮膚），符合 Spine 4.2 JSON 與 LibGDX / Spine Atlas 公開交換格式規範。

內含檔案：
- character.json   標準 Spine 4.2 骨架、插槽、網格權重、約束（IK / 變換 / 路徑 / 物理）、事件與時間-數值空間貝茲動畫資料（可讀文字格式）
- character.skel   標準 Spine 4.2.33 原生二進位格式（與 character.json 語意 100% 等價，體積縮減約 50%–75%，載入速度大幅提升，建議商用發行使用）
- character.atlas  標準圖集描述檔（含多頁與裁切邊距資訊）
- character.png    打包後的貼圖圖集（若超過單張上限將自動附加 character_2.png 等）

支援載入之主流遊戲引擎（安裝對應引擎之 Spine 4.2 Runtime 即可直接匯入，擇一保留 character.skel 或 character.json 即可）：
1. Unreal Engine 5（spine-ue）：將 character.json、character.atlas、character.png 一併拖入 Content Browser。
2. GameMaker / Defold / Phaser 3：匯入精靈或 Spine 資產時選取 character.json 與 character.atlas。
3. Cocos Creator 3.8+：拖入 assets 目錄即可自動識別為 sp.SkeletonData（或直接使用「Cocos Creator 3.x 包」取得專用控制腳本）。
4. Godot / Unity / PixiJS：可使用官方 Spine 4.2 插件載入本包，或使用編輯器內建免第三方授權依賴的 Godot / Unity / PixiJS 專屬播放包。
