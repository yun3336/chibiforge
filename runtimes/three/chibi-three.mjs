/**
 * ChibiForge Three.js (HD-2D) 骨骼立牌執行期整合模組（chibi-three.mjs）
 *
 * 特色：
 * - 專為 HD-2D（如《八方旅人》風格 3D 場景＋高解析 2D 骨骼角色）打造；
 * - 透過同目錄 `ChibiCanvasRuntime` 離屏渲染完整多骨加權網格、FFD 變形、IK/Transform/Path/Physics 約束，
 *   並即時同步為 `THREE.CanvasTexture` 貼於 3D 平面網格（支援柱面/球面 Billboard 面向鏡頭、3D 受光與投射陰影）；
 * - 零額外編譯依賴，直接相容 Three.js r150–r170+。
 */

import { ChibiCanvasRuntime } from "./chibi-player.mjs";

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

export class ChibiThreeBillboard {
  /**
   * @param {object} THREE Three.js 模組命名空間（傳入 `import * as THREE from "three"`）
   * @param {object} data chibi.json 內容物件
   * @param {Record<string, HTMLImageElement>} images 圖集頁對應表
   * @param {object} [opts]
   */
  constructor(THREE, data, images, opts = {}) {
    this.THREE = THREE;
    this.canvasWidth = Math.max(64, Math.round(opts.canvasWidth || 512));
    this.canvasHeight = Math.max(64, Math.round(opts.canvasHeight || 640));
    this.worldHeight = Number.isFinite(opts.worldHeight) ? opts.worldHeight : 2.6;
    this.worldWidth = this.worldHeight * (this.canvasWidth / this.canvasHeight);
    /** @type {"cylindrical" | "spherical" | "none"} */
    this.billboard = opts.billboard || "cylindrical";
    this.flipX = !!opts.flipX;
    this.playing = opts.autoplay !== false;
    this.disposed = false;

    this.canvas = makeOffscreenCanvas(this.canvasWidth, this.canvasHeight);
    this.ctx = this.canvas.getContext("2d");

    // 可選：同步法線貼圖離屏畫布與執行期（讓 HD-2D 立牌在 3D 光源下呈現立體受光）
    this.hasNormalMap = !!(opts.normalImages && Object.keys(opts.normalImages).length > 0);
    this.normalCanvas = this.hasNormalMap ? makeOffscreenCanvas(this.canvasWidth, this.canvasHeight) : null;
    this.normalCtx = this.normalCanvas ? this.normalCanvas.getContext("2d") : null;
    this.normalRuntime = this.hasNormalMap ? new ChibiCanvasRuntime(data, opts.normalImages) : null;
    this.normalTexture = null;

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
    if (opts.skin) {
      this.runtime.setSkin(opts.skin);
      if (this.normalRuntime) this.normalRuntime.setSkin(opts.skin);
    }
    if (opts.anim) {
      this.runtime.play(opts.anim, { loop: opts.loop !== false });
      if (this.normalRuntime) this.normalRuntime.play(opts.anim, { loop: opts.loop !== false });
    }
    if (Number.isFinite(opts.speed)) {
      this.runtime.speed = opts.speed;
      if (this.normalRuntime) this.normalRuntime.speed = opts.speed;
    }

    // 建立 Three.js 動態貼圖與 3D 立牌網格（腳底基準點貼齊 y=0）
    this.texture = null;
    this.geometry = null;
    this.material = null;
    this.mesh = null;
    this.group = null;

    if (THREE && typeof THREE.CanvasTexture === "function") {
      this.texture = new THREE.CanvasTexture(this.canvas);
      if ("SRGBColorSpace" in THREE) this.texture.colorSpace = THREE.SRGBColorSpace;
      this.texture.needsUpdate = true;

      if (this.hasNormalMap && this.normalCanvas) {
        this.normalTexture = new THREE.CanvasTexture(this.normalCanvas);
        this.normalTexture.needsUpdate = true;
      }

      this.geometry = new THREE.PlaneGeometry(this.worldWidth, this.worldHeight);
      // 將幾何基準點向上平移使腳底自然踩在 y = 0 地面
      this.geometry.translate(0, this.worldHeight * 0.44, 0);

      const matOpts = {
        map: this.texture,
        transparent: true,
        alphaTest: Number.isFinite(opts.alphaTest) ? opts.alphaTest : 0.08,
        side: THREE.DoubleSide,
      };
      const useLit = !!(opts.lit || this.normalTexture);
      if (useLit && typeof THREE.MeshStandardMaterial === "function") {
        const stdOpts = { ...matOpts, roughness: 0.78, metalness: 0.06 };
        if (this.normalTexture) stdOpts.normalMap = this.normalTexture;
        this.material = new THREE.MeshStandardMaterial(stdOpts);
      } else {
        this.material = new THREE.MeshBasicMaterial(matOpts);
      }

      this.mesh = new THREE.Mesh(this.geometry, this.material);
      this.mesh.castShadow = opts.castShadow !== false;
      this.mesh.receiveShadow = !!opts.receiveShadow;
      if (this.flipX) this.mesh.scale.x = -1;

      this.group = typeof THREE.Group === "function" ? new THREE.Group() : this.mesh;
      if (this.group !== this.mesh && typeof this.group.add === "function") {
        this.group.add(this.mesh);
      }
    }

    this.runtime.step(0);
    if (this.normalRuntime) this.normalRuntime.step(0);
    this._redraw();
  }

  /**
   * 從 URL 非同步載入 `chibi.json` 與全部圖集頁（若同目錄存在 `*_n.png` 法線貼圖亦自動載入）並回傳 `ChibiThreeBillboard`。
   */
  static async load(THREE, jsonUrl, opts = {}) {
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
    return new ChibiThreeBillboard(THREE, data, images, mergedOpts);
  }

  _redraw() {
    if (!this.ctx || !this.runtime) return;
    this.runtime.render(this.ctx, this.canvasWidth, this.canvasHeight, { background: "transparent" });
    if (this.texture) this.texture.needsUpdate = true;
    if (this.normalCtx && this.normalRuntime) {
      this.normalRuntime.render(this.normalCtx, this.canvasWidth, this.canvasHeight, { background: "#8080ff" });
      if (this.normalTexture) this.normalTexture.needsUpdate = true;
    }
  }

  /**
   * 每幀更新骨骼動畫、Canvas 貼圖與 HD-2D Billboard 面向。
   * @param {number} dtSec 經過秒數
   * @param {object} [camera] Three.js Camera（啟用 billboard 時自動朝向鏡頭）
   */
  update(dtSec, camera) {
    if (this.disposed) return;
    if (this.playing) {
      const dt = Math.min(0.1, Math.max(0, Number(dtSec) || 0));
      this.runtime.step(dt);
      if (this.normalRuntime) this.normalRuntime.step(dt);
      this._redraw();
    }
    if (camera && this.mesh && this.billboard !== "none") {
      if (this.billboard === "spherical" && camera.quaternion && this.mesh.quaternion?.copy) {
        this.mesh.quaternion.copy(camera.quaternion);
      } else if (this.billboard === "cylindrical" && camera.position && this.group?.position) {
        const dx = camera.position.x - this.group.position.x;
        const dz = camera.position.z - this.group.position.z;
        this.mesh.rotation.y = Math.atan2(dx, dz);
      }
    }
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
    if (this.mesh?.scale) {
      const mag = Math.abs(this.mesh.scale.x || 1);
      this.mesh.scale.x = this.flipX ? -mag : mag;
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

  dispose() {
    if (this.disposed) return;
    this.disposed = true;
    if (this.texture && typeof this.texture.dispose === "function") this.texture.dispose();
    if (this.material && typeof this.material.dispose === "function") this.material.dispose();
    if (this.geometry && typeof this.geometry.dispose === "function") this.geometry.dispose();
  }
}

export default ChibiThreeBillboard;
