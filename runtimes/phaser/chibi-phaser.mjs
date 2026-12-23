/**
 * ChibiForge Phaser 3 零編譯依賴執行期整合模組（chibi-phaser.mjs）
 *
 * 特色：
 * - 以同目錄之 `ChibiCanvasRuntime` 驅動完整多骨加權網格、FFD 變形、IK/Transform/Path/Physics 約束與換裝；
 * - 自動透過 `scene.textures.addCanvas()` 與 `texture.refresh()` 同步為原生 `Phaser.GameObjects.Image`，
 *   可直接套用 Phaser 物理剛體、深度排序（setDepth）、鏡頭追蹤與濾鏡；
 * - 支援 `autoUpdate: true`（預設自動掛接 `scene.events.on("update", ...)`），零樣板程式碼。
 */

import { ChibiCanvasRuntime } from "./chibi-player.mjs";

let _texSeq = 1;

function loadImage(url) {
  return new Promise((resolve, reject) => {
    const img = new Image();
    img.crossOrigin = "anonymous";
    img.onload = () => resolve(img);
    img.onerror = () => reject(new Error(`無法載入圖集貼圖: ${url}`));
    img.src = url;
  });
}

function makeOffscreenCanvas(w, h) {
  if (typeof document !== "undefined" && typeof document.createElement === "function") {
    const c = document.createElement("canvas");
    c.width = w;
    c.height = h;
    return c;
  }
  // Node 無頭環境 fallback 畫布
  return {
    width: w,
    height: h,
    getContext() {
      return {
        save() {}, restore() {}, clearRect() {}, fillRect() {}, setTransform() {},
        transform() {}, translate() {}, scale() {}, rotate() {},
        beginPath() {}, moveTo() {}, lineTo() {}, closePath() {}, clip() {},
        drawImage() {},
        globalAlpha: 1,
        globalCompositeOperation: "source-over",
        fillStyle: "#000",
      };
    },
  };
}

export class ChibiPhaserSprite {
  /**
   * @param {object} scene Phaser.Scene 實例（或測試 mock）
   * @param {number} x 場景 X 座標
   * @param {number} y 場景 Y 座標
   * @param {object} data chibi.json 內容物件
   * @param {Record<string, HTMLImageElement>} images 圖集頁對應表
   * @param {object} [opts]
   */
  constructor(scene, x, y, data, images, opts = {}) {
    this.scene = scene;
    this.width = Math.max(64, Math.round(opts.width || 512));
    this.height = Math.max(64, Math.round(opts.height || 640));
    this.textureKey = opts.textureKey || `chibi_tex_${_texSeq++}`;
    this.flipX = !!opts.flipX;
    this.playing = opts.autoplay !== false;
    this.destroyed = false;

    this.canvas = makeOffscreenCanvas(this.width, this.height);
    this.ctx = this.canvas.getContext("2d");
    this.hasNormalMap = !!(opts.normalImages && Object.keys(opts.normalImages).length > 0);
    this.normalCanvas = this.hasNormalMap ? makeOffscreenCanvas(this.width, this.height) : null;
    this.normalCtx = this.normalCanvas ? this.normalCanvas.getContext("2d") : null;
    this.normalRuntime = this.hasNormalMap ? new ChibiCanvasRuntime(data, opts.normalImages) : null;
    this.normalTextureKey = this.textureKey + "_n";
    this.normalCanvasTexture = null;

    this._eventListeners = [];
    this.runtime = new ChibiCanvasRuntime(data, images, {
      onEvent: (ev) => {
        for (const fn of this._eventListeners) {
          try { fn(ev); } catch (_) { /* 忽略外部回呼例外 */ }
        }
        if (typeof opts.onEvent === "function") opts.onEvent(ev);
      },
      onComplete: (anim) => {
        if (typeof opts.onComplete === "function") opts.onComplete(anim);
      },
    });
    if (opts.skin) this.runtime.setSkin(opts.skin);
    if (opts.anim) this.runtime.play(opts.anim, { loop: opts.loop !== false });
    if (Number.isFinite(opts.speed)) this.runtime.speed = opts.speed;

    // 註冊至 Phaser TextureManager 並建立原生 Image 顯示物件
    this.canvasTexture = null;
    this.sprite = null;
    if (scene?.textures?.addCanvas) {
      if (scene.textures.exists && scene.textures.exists(this.textureKey)) {
        scene.textures.remove(this.textureKey);
      }
      this.canvasTexture = scene.textures.addCanvas(this.textureKey, this.canvas);
      if (this.hasNormalMap && this.normalCanvas) {
        if (scene.textures.exists && scene.textures.exists(this.normalTextureKey)) {
          scene.textures.remove(this.normalTextureKey);
        }
        this.normalCanvasTexture = scene.textures.addCanvas(this.normalTextureKey, this.normalCanvas);
        if (typeof this.canvasTexture?.setDataSource === "function") {
          this.canvasTexture.setDataSource(this.normalCanvas);
        }
      }
    }
    if (scene?.add?.image) {
      this.sprite = scene.add.image(x, y, this.textureKey);
      if (this.hasNormalMap && opts.light2d !== false && typeof this.sprite.setPipeline === "function") {
        try { this.sprite.setPipeline("Light2D"); } catch (_) { /* 無 Light2D 管線時忽略 */ }
      }
      if (typeof this.sprite.setOrigin === "function") {
        this.sprite.setOrigin(opts.originX ?? 0.5, opts.originY ?? 0.88);
      }
      if (Number.isFinite(opts.scale) && typeof this.sprite.setScale === "function") {
        this.sprite.setScale(opts.scale);
      }
      if (this.flipX && typeof this.sprite.setFlipX === "function") {
        this.sprite.setFlipX(true);
      }
    }

    this.runtime.step(0);
    this._redraw();

    this._boundUpdate = (_time, deltaMs) => {
      if (!this.destroyed && this.playing) this.update(deltaMs);
    };
    this._boundShutdown = () => this.destroy();
    if (opts.autoUpdate !== false && scene?.events?.on) {
      scene.events.on("update", this._boundUpdate);
      scene.events.once("shutdown", this._boundShutdown);
      scene.events.once("destroy", this._boundShutdown);
    }
  }

  /**
   * 從 URL 非同步載入 `chibi.json` 與全部圖集頁並回傳 `ChibiPhaserSprite`。
   */
  static async load(scene, x, y, jsonUrl, opts = {}) {
    const res = await fetch(jsonUrl);
    if (!res.ok) throw new Error(`無法載入角色資料 ${jsonUrl} (HTTP ${res.status})`);
    const data = await res.json();
    const base = new URL(jsonUrl, typeof location !== "undefined" ? location.href : "http://localhost/");
    const images = {};
    const normalImages = {};
    const pageList = data.atlas?.pages?.map((p) => p.image) || [data.atlas?.image || "character.png"];
    for (const pg of pageList) {
      try {
        images[pg] = await loadImage(new URL(pg, base).href);
      } catch (_) { /* 單頁缺圖時容錯 */ }
      if (opts.loadNormalMap !== false) {
        const npg = pg.replace(/\.png$/i, "_n.png");
        try {
          normalImages[pg] = await loadImage(new URL(npg, base).href);
        } catch (_) { /* 未匯出法線貼圖時略過 */ }
      }
    }
    const mergedOpts = Object.keys(normalImages).length ? { ...opts, normalImages } : opts;
    return new ChibiPhaserSprite(scene, x, y, data, images, mergedOpts);
  }

  _redraw() {
    if (!this.ctx || !this.runtime) return;
    this.runtime.render(this.ctx, this.width, this.height, { background: "transparent" });
    if (this.canvasTexture && typeof this.canvasTexture.refresh === "function") {
      this.canvasTexture.refresh();
    }
    if (this.normalCtx && this.normalRuntime) {
      this.normalRuntime.render(this.normalCtx, this.width, this.height, { background: "#8080ff" });
      if (this.normalCanvasTexture && typeof this.normalCanvasTexture.refresh === "function") {
        this.normalCanvasTexture.refresh();
      }
    }
  }

  /**
   * 更新動畫與紋理。相容 Phaser `update(time, delta)` 傳入之毫秒 `deltaMs`。
   */
  update(deltaMs) {
    if (this.destroyed) return;
    const dtSec = Math.min(0.1, Math.max(0, (Number(deltaMs) || 0) / 1000));
    this.runtime.step(dtSec);
    if (this.normalRuntime) this.normalRuntime.step(dtSec);
    this._redraw();
  }

  play(anim, opts = {}) {
    const ok = this.runtime.play(anim, opts);
    this.playing = true;
    this._redraw();
    return ok;
  }

  pause() { this.playing = false; }
  resume() { this.playing = true; }
  setSpeed(v) { this.runtime.speed = Number(v) || 1; }
  setSkin(skinName) {
    this.runtime.setSkin(skinName);
    this.runtime.step(0);
    this._redraw();
  }
  setFlipX(flip) {
    this.flipX = !!flip;
    if (this.sprite && typeof this.sprite.setFlipX === "function") {
      this.sprite.setFlipX(this.flipX);
    }
  }
  setPosition(x, y) {
    if (this.sprite && typeof this.sprite.setPosition === "function") {
      this.sprite.setPosition(x, y);
    }
  }
  trigger(name) { return this.runtime.trigger(name); }
  onEvent(fn) {
    if (typeof fn === "function") this._eventListeners.push(fn);
    return () => {
      const i = this._eventListeners.indexOf(fn);
      if (i >= 0) this._eventListeners.splice(i, 1);
    };
  }
  getAnimations() { return this.runtime.getAnimations(); }
  getSkins() { return this.runtime.getSkins(); }

  destroy() {
    if (this.destroyed) return;
    this.destroyed = true;
    if (this.scene?.events?.off) {
      this.scene.events.off("update", this._boundUpdate);
      this.scene.events.off("shutdown", this._boundShutdown);
      this.scene.events.off("destroy", this._boundShutdown);
    }
    if (this.sprite && typeof this.sprite.destroy === "function") {
      this.sprite.destroy();
    }
    if (this.scene?.textures?.exists && this.scene.textures.exists(this.textureKey)) {
      this.scene.textures.remove(this.textureKey);
    }
    this.sprite = null;
    this.canvasTexture = null;
  }
}

export default ChibiPhaserSprite;
