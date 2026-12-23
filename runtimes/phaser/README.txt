ChibiForge Phaser 3 整合包 (chibi-phaser.zip)
=================================================

檔案清單：
- chibi-phaser.mjs  Phaser 3 原生動態貼圖精靈整合類別 (ChibiPhaserSprite)
- chibi-player.mjs  Chibi 零依賴骨骼與網格核心執行期 (ChibiCanvasRuntime)
- chibi.json        角色骨骼、多骨權重網格、約束與動畫資料
- character.png     合併圖集貼圖（含多頁與 .atlas / DragonBones 備份）
- demo.html         Phaser 3.80 可直接執行的互動展示頁

快速接入範例（Phaser 3.60+）：
-------------------------------------------------
import { ChibiPhaserSprite } from "./phaser/chibi-phaser.mjs";

class GameScene extends Phaser.Scene {
  async create() {
    this.hero = await ChibiPhaserSprite.load(this, 400, 480, "./phaser/chibi.json", {
      width: 512,
      height: 640,
      scale: 0.75,
      anim: "idle",
      onEvent: (ev) => console.log("事件:", ev.name),
    });

    // this.hero.sprite 是標準 Phaser.GameObjects.Image，支援物理、深度排序與濾鏡
    this.hero.sprite.setDepth(10);
  }
}

常用 API：
- hero.play("walk", { loop: true, mix: 0.18 })
- hero.setSkin("winter")
- hero.setFlipX(true)
- hero.setSpeed(1.25)
- hero.trigger("attack")
- hero.destroy()

本地預覽：
於解壓目錄執行 `python3 -m http.server 8080`，瀏覽器開啟 http://localhost:8080/phaser/demo.html。
