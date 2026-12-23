ChibiForge Three.js (HD-2D) 整合包 (chibi-three.zip)
=====================================================

檔案清單：
- chibi-three.mjs   Three.js HD-2D 立牌骨骼整合類別 (ChibiThreeBillboard)
- chibi-player.mjs  Chibi 零依賴骨骼與網格核心執行期 (ChibiCanvasRuntime)
- chibi.json        角色骨骼、多骨權重網格、約束與動畫資料
- character.png     合併圖集貼圖（含多頁與 .atlas / DragonBones 備份）
- demo.html         Three.js r170 HD-2D 3D 光照與陰影互動展示頁

快速接入範例（Three.js r150+）：
-----------------------------------------------------
import * as THREE from "three";
import { ChibiThreeBillboard } from "./three/chibi-three.mjs";

const actor = await ChibiThreeBillboard.load(THREE, "./three/chibi.json", {
  worldHeight: 2.8,          // 角色在 3D 世界的高度單位
  billboard: "cylindrical",  // HD-2D 柱面朝向鏡頭（"spherical" | "none"）
  lit: true,                 // 啟用 MeshStandardMaterial 接收 3D 光照
  castShadow: true,          // 投射立體陰影
});
scene.add(actor.group);

// 遊戲主迴圈內：
actor.update(deltaSeconds, camera);

常用 API：
- actor.play("walk", { loop: true, mix: 0.2 })
- actor.setSkin("winter")
- actor.setFlipX(true)
- actor.setSpeed(1.2)
- actor.trigger("attack")
- actor.dispose()

本地預覽：
於解壓目錄執行 `python3 -m http.server 8080`，瀏覽器開啟 http://localhost:8080/three/demo.html。
