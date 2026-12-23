ChibiForge PixiJS v8 Runtime (chibi-pixi.mjs)
===============================================

本模組為零第三方商業授權依賴的 PixiJS v8 獨立角色執行期，直接讀取彙整後的 `chibi.json` 與圖集 PNG。

支援功能總覽
------------
1. 全骨骼層級、局部/繼承模式 (`inheritRot` / `inheritScale` / `transform` Modes) 與多骨權重蒙皮網格 + FFD 變形關鍵幀。
2. 依 `constraintOrder` (`csOrder`) 依序求解四大約束管線：
   - IK 約束（單骨指向、雙骨解析解含 `softness`/`bend`/`mix` 與 `ikClips` 動態權重）
   - Transform 變換約束（旋轉/位移/縮放混和與 `transformClips`）
   - Path 路徑約束（線性與三次貝茲曲線取樣、`length`/`percent` 間距、`tangent`/`chain`/`chainScale` 模式與 `pathClips`）
   - Physics 物理彈簧（定步長 `1/fps` 累積器、阻尼慣性、重力風力及全域覆寫、`resetPhysics()`）
3. 動態視覺功能：`setSkin(name)` 多皮膚切換、插槽 `vis`/`alpha`/`tint(color)`/`attach`/`blendMode`、
   `sequences` 序列幀自動播放（`loop`/`pingpong`/`once`/`hold`）、動態 `drawOrder` 圖層排序。
4. 跨動作平滑切換：`actor.play("walk", { loop: true, mixDuration: 0.2 })`（向下相容 `play("walk", true)`）。
5. 遊戲特效/槍口/判定點掛點查詢：`actor.pointNames()` 與 `actor.getPoint("muzzle")`。

快速使用方式（請通過本地靜態伺服器開啟 demo.html）：
  npx serve .

程式範例（瀏覽器 ES Module 或透過 createPixiActorClass 注入自訂 Pixi 類別）：
  import { Application, Assets } from "pixi.js";
  import { ChibiPixiActor, createPixiActorClass } from "./chibi-pixi.mjs";

  const data = await (await fetch("./chibi.json")).json();
  const tex = await Assets.load("./" + (data.atlas?.image || "character.png"));
  const actor = new ChibiPixiActor(data, { "character.png": tex });
  stage.addChild(actor);

  actor.setSkin("knight");
  actor.play("run", { loop: true, mixDuration: 0.2 });
  ticker.add((t) => {
    actor.update(t.deltaMS / 1000);
    const muzzle = actor.getPoint("muzzle");
  });
