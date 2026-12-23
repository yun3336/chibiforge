/**
 * ChibiForge PixiJS v8 全功能執行期（無第三方商業執行期授權依賴）
 * 支援：多骨權重網格 + FFD 變形、csOrder 約束管線（IK 雙骨/單骨、Transform、Path、Physics 彈簧）、
 * 多皮膚 setSkin 切換、插槽 vis/alpha/tint/attach/blendMode 與序列幀 sequences、
 * 動態 drawOrder、跨動作平滑混合 play(name, { loop, mixDuration }) 及掛點查詢 pointNames()/getPoint()。
 */

let _defaultPixi = null;
if (typeof window !== "undefined") {
  try {
    _defaultPixi = await import("pixi.js");
  } catch (_) {
    // 允許在無全域 importmap 時透過 createPixiActorClass(pixiModule) 顯式注入 Pixi 類別
  }
}

const DEG2RAD = Math.PI / 180;
const RAD2DEG = 180 / Math.PI;

/**
 * Node 無頭測試或純邏輯模擬時使用的輕量 Fallback Pixi 顯示類別。
 */
function createFallbackPixi() {
  class FallbackRectangle {
    constructor(x = 0, y = 0, width = 0, height = 0) {
      this.x = x; this.y = y; this.width = width; this.height = height;
    }
  }
  class FallbackTexture {
    constructor(opts = {}) {
      this.source = opts.source ?? opts;
      this.frame = opts.frame ?? new FallbackRectangle(0, 0, opts.width || 64, opts.height || 64);
      this.width = this.frame.width || 64;
      this.height = this.frame.height || 64;
    }
  }
  class FallbackNode {
    constructor() {
      this.children = [];
      this.position = { x: 0, y: 0, set(x = 0, y = x) { this.x = x; this.y = y; } };
      this.scale = { x: 1, y: 1, set(x = 1, y = x) { this.x = x; this.y = y; } };
      this.anchor = { x: 0, y: 0, set(x = 0, y = x) { this.x = x; this.y = y; } };
      this.rotation = 0;
      this.skew = { x: 0, y: 0, set(x = 0, y = x) { this.x = x; this.y = y; } };
      this.alpha = 1;
      this.visible = true;
      this.tint = 0xffffff;
      this.blendMode = "normal";
      this.zIndex = 0;
    }
    addChild(...nodes) {
      for (const n of nodes) {
        this.removeChild(n);
        this.children.push(n);
      }
      return nodes[0];
    }
    removeChild(n) {
      const idx = this.children.indexOf(n);
      if (idx >= 0) this.children.splice(idx, 1);
      return n;
    }
    setChildIndex(n, idx) {
      this.removeChild(n);
      const clamped = Math.max(0, Math.min(this.children.length, idx));
      this.children.splice(clamped, 0, n);
    }
  }
  class FallbackSprite extends FallbackNode {
    constructor(texture) {
      super();
      this.texture = texture || null;
      this.width = texture?.width || 0;
      this.height = texture?.height || 0;
    }
  }
  class FallbackMeshSimple extends FallbackNode {
    constructor(opts = {}) {
      super();
      this.texture = opts.texture || null;
      this.vertices = opts.vertices || new Float32Array(0);
      this.uvs = opts.uvs || new Float32Array(0);
      this.indices = opts.indices || new Uint32Array(0);
    }
  }
  return {
    Container: FallbackNode,
    Sprite: FallbackSprite,
    MeshSimple: FallbackMeshSimple,
    Texture: FallbackTexture,
    Rectangle: FallbackRectangle,
  };
}

function clamp(v, lo, hi) {
  return Math.max(lo, Math.min(hi, v));
}

function lerp(a, b, t) {
  return a + (b - a) * t;
}

function shortestDeg(from, to) {
  let d = ((to - from + 180) % 360 + 360) % 360 - 180;
  if (d === -180 && to > from) d = 180;
  return d;
}

/**
 * 計算三次貝茲曲線緩動值，與編輯器及 Spine 4.2 曲線一致。
 */
function bezierEase(u, c) {
  if (!Array.isArray(c) || c.length < 4 || u <= 0 || u >= 1) return clamp(u, 0, 1);
  const [x1, y1, x2, y2] = c;
  let t = u;
  for (let i = 0; i < 8; i++) {
    const mt = 1 - t;
    const x = 3 * mt * mt * t * x1 + 3 * mt * t * t * x2 + t * t * t;
    const dx = 3 * mt * mt * x1 + 6 * mt * t * (x2 - x1) + 3 * t * t * (1 - x2);
    if (Math.abs(dx) < 1e-6) break;
    t = clamp(t - (x - u) / dx, 0, 1);
  }
  const mt = 1 - t;
  return 3 * mt * mt * t * y1 + 3 * mt * t * t * y2 + t * t * t;
}

function interpTrack(track, t, cols, def, easeKind, isDeg) {
  if (!track || !track.length) return def.slice();
  if (t <= track[0][0] || track.length === 1) return track[0].slice(1, 1 + cols);
  const last = track[track.length - 1];
  if (t >= last[0]) return last.slice(1, 1 + cols);
  let i = 0;
  while (i + 1 < track.length && track[i + 1][0] <= t) i++;
  const a = track[i];
  const b = track[i + 1];
  const curve = a[1 + cols];
  if (curve === "stepped") return a.slice(1, 1 + cols);
  const span = Math.max(1e-6, b[0] - a[0]);
  let u = clamp((t - a[0]) / span, 0, 1);
  if (Array.isArray(curve)) u = bezierEase(u, curve);
  else if (curve === "easeIn" || easeKind === "easeIn") u = u * u;
  else if (curve === "easeOut" || easeKind === "easeOut") u = 1 - (1 - u) * (1 - u);
  else if (curve === "easeInOut") u = u < 0.5 ? 2 * u * u : 1 - Math.pow(-2 * u + 2, 2) / 2;
  const out = [];
  for (let k = 0; k < cols; k++) {
    if (isDeg) out.push(a[1 + k] + shortestDeg(a[1 + k], b[1 + k]) * u);
    else out.push(lerp(a[1 + k], b[1 + k], u));
  }
  return out;
}

function holdStepTrack(track, t, def) {
  if (!track || !track.length) return def;
  if (t < track[0][0] - 1e-6) return def;
  let cur = track[0][1];
  for (let i = 1; i < track.length; i++) {
    if (track[i][0] <= t + 1e-6) cur = track[i][1];
    else break;
  }
  return cur;
}

function sampleColorTrack(track, t, cols, def) {
  if (!track || !track.length) return def.slice();
  if (t < track[0][0] - 1e-6) return def.slice();
  if (t <= track[0][0] || track.length === 1) return track[0].slice(1, 1 + cols);
  const last = track[track.length - 1];
  if (t >= last[0] - 1e-6) return last.slice(1, 1 + cols);
  for (let i = 0; i < track.length - 1; i++) {
    const a = track[i];
    const b = track[i + 1];
    if (t >= b[0] - 1e-6 && t <= b[0]) return b.slice(1, 1 + cols);
    if (t >= a[0] && t <= b[0]) {
      const u = (t - a[0]) / Math.max(1e-6, b[0] - a[0]);
      const out = [];
      for (let k = 0; k < cols; k++) out.push(lerp(a[1 + k], b[1 + k], u));
      return out;
    }
  }
  return last.slice(1, 1 + cols);
}

/**
 * Chibi 2x3 仿射矩陣運算（在 Y-up 引擎空間內精確對齊 core affine.rs）。
 */
function fromTRSS(x, y, rotDeg, sx, sy, shearDeg) {
  const r = rotDeg * DEG2RAD;
  const sh = Math.tan(shearDeg * DEG2RAD);
  const co = Math.cos(r);
  const si = Math.sin(r);
  return {
    a: co * sx,
    b: si * sx,
    c: (co * sh - si) * sy,
    d: (si * sh + co) * sy,
    tx: x,
    ty: y,
  };
}

function mulMat(p, q) {
  return {
    a: p.a * q.a + p.c * q.b,
    b: p.b * q.a + p.d * q.b,
    c: p.a * q.c + p.c * q.d,
    d: p.b * q.c + p.d * q.d,
    tx: p.a * q.tx + p.c * q.ty + p.tx,
    ty: p.b * q.tx + p.d * q.ty + p.ty,
  };
}

function invertMat(m) {
  const det = m.a * m.d - m.b * m.c;
  if (!Number.isFinite(det) || Math.abs(det) < 1e-8) {
    return { a: 1, b: 0, c: 0, d: 1, tx: -m.tx, ty: -m.ty };
  }
  const id = 1 / det;
  return {
    a: m.d * id,
    b: -m.b * id,
    c: -m.c * id,
    d: m.a * id,
    tx: (m.c * m.ty - m.d * m.tx) * id,
    ty: (m.b * m.tx - m.a * m.ty) * id,
  };
}

function txPt(m, x, y) {
  return { x: m.a * x + m.c * y + m.tx, y: m.b * x + m.d * y + m.ty };
}

function decomposeMat(m) {
  const sx = Math.hypot(m.a, m.b) || 1;
  const det = m.a * m.d - m.b * m.c;
  const rot = Math.atan2(m.b, m.a) * RAD2DEG;
  const dot = m.a * m.c + m.b * m.d;
  const perp = m.a * m.d - m.b * m.c;
  const shear = Math.atan2(dot, perp) * RAD2DEG;
  let sy = Math.hypot(m.c, m.d) * Math.cos(shear * DEG2RAD);
  if (det < 0 && sy > 0) sy = -sy;
  if (!Number.isFinite(sy) || Math.abs(sy) < 1e-8) sy = det < 0 ? -1 : 1;
  return { x: m.tx, y: m.ty, rot, sx, sy, shear, m };
}

function composeChildMode(pm, lx, ly, rot, sx, sy, shear, inheritRot, inheritScale, transformMode) {
  const mode = transformMode || "normal";
  if (mode === "onlyTranslation") {
    const loc = fromTRSS(0, 0, rot, sx, sy, shear);
    return { ...loc, tx: pm.a * lx + pm.c * ly + pm.tx, ty: pm.b * lx + pm.d * ly + pm.ty };
  }
  const pd = decomposeMat(pm);
  const effRot = inheritRot === false ? false : (mode !== "noRotationOrReflection");
  const effScale = inheritScale === false ? false : (mode !== "noScale" && mode !== "noScaleOrReflection");
  const refl = mode === "noScaleOrReflection" || mode === "noRotationOrReflection" ? 1 : (pd.sy < 0 ? -1 : 1);
  if (effRot && effScale && refl === (pd.sy < 0 ? -1 : 1)) {
    return mulMat(pm, fromTRSS(lx, ly, rot, sx, sy, shear));
  }
  const loc = fromTRSS(0, 0, (effRot ? pd.rot : 0) + rot, (effScale ? pd.sx : 1) * sx, (effScale ? Math.abs(pd.sy) * refl : 1) * sy, shear);
  return { ...loc, tx: pm.a * lx + pm.c * ly + pm.tx, ty: pm.b * lx + pm.d * ly + pm.ty };
}

/**
 * 雙骨解析 IK（對齊 rt/constraints.rs solve_two_bone）。
 */
function solveTwoBone(l1, l2, x, y, bend, softness, prevSign) {
  l1 = Math.max(0.001, Math.abs(l1 || 0));
  l2 = Math.max(0.001, Math.abs(l2 || 0));
  let d = Math.hypot(x, y);
  if (!Number.isFinite(d) || d < 1e-6) return null;
  const reach = Math.max(0.001, l1 + l2);
  const soft = clamp(Number.isFinite(softness) ? softness : 0, 0, reach);
  if (soft > 0 && d > reach - soft) {
    const u = d - (reach - soft);
    d = (reach - soft) + soft * (1 - Math.exp(-u / Math.max(0.001, soft)));
  }
  d = clamp(d, Math.abs(l1 - l2) + 1e-6, l1 + l2 - 1e-6);
  const cosA = clamp((l1 * l1 + d * d - l2 * l2) / (2 * l1 * d), -1, 1);
  const elbowSin = Math.sqrt(Math.max(0, 1 - cosA * cosA));
  const next = bend < 0 ? -1 : 1;
  const sign = (Math.abs(elbowSin) < 0.06 && prevSign) ? (prevSign < 0 ? -1 : 1) : next;
  const target = Math.atan2(y, x);
  const shoulder = target - Math.acos(cosA) * sign;
  const ex = Math.cos(shoulder) * l1;
  const ey = Math.sin(shoulder) * l1;
  const elbow = Math.atan2(y - ey, x - ex);
  return [shoulder, elbow];
}

function bezierSegs(pts) {
  const segs = [];
  for (let i = 0; i < pts.length - 1; i++) {
    const p0 = pts[i];
    const p3 = pts[i + 1];
    const prev = i > 0 ? pts[i - 1] : p0;
    const next = i + 2 < pts.length ? pts[i + 2] : p3;
    segs.push({
      p0, p3,
      p1: { x: p0.x + (p3.x - prev.x) / 6, y: p0.y + (p3.y - prev.y) / 6 },
      p2: { x: p3.x - (next.x - p0.x) / 6, y: p3.y - (next.y - p0.y) / 6 },
    });
  }
  return segs;
}

function cubicPoint(s, t) {
  const u = 1 - t;
  const uu = u * u;
  const tt = t * t;
  return {
    x: uu * u * s.p0.x + 3 * uu * t * s.p1.x + 3 * u * tt * s.p2.x + tt * t * s.p3.x,
    y: uu * u * s.p0.y + 3 * uu * t * s.p1.y + 3 * u * tt * s.p2.y + tt * t * s.p3.y,
  };
}

function cubicDeriv(s, t) {
  const u = 1 - t;
  return {
    x: 3 * u * u * (s.p1.x - s.p0.x) + 6 * u * t * (s.p2.x - s.p1.x) + 3 * t * t * (s.p3.x - s.p2.x),
    y: 3 * u * u * (s.p1.y - s.p0.y) + 6 * u * t * (s.p2.y - s.p1.y) + 3 * t * t * (s.p3.y - s.p2.y),
  };
}

function cubicLen(s) {
  let len = 0;
  let prev = s.p0;
  for (let i = 1; i <= 16; i++) {
    const cur = cubicPoint(s, i / 16);
    len += Math.hypot(cur.x - prev.x, cur.y - prev.y);
    prev = cur;
  }
  return len;
}

function samplePathPoints(pts, t, bezier) {
  if (!pts.length) return { x: 0, y: 0, ang: 0 };
  if (pts.length === 1) return { x: pts[0].x, y: pts[0].y, ang: 0 };
  if (bezier) {
    const segs = bezierSegs(pts);
    const lens = segs.map(cubicLen);
    const total = lens.reduce((a, b) => a + b, 0) || 1;
    let walk = clamp(t, 0, 1) * total;
    for (let i = 0; i < segs.length; i++) {
      const segLen = lens[i] || 1e-6;
      if (walk <= segLen || i === segs.length - 1) {
        const u = clamp(walk / segLen, 0, 1);
        const p = cubicPoint(segs[i], u);
        const d = cubicDeriv(segs[i], u);
        return { x: p.x, y: p.y, ang: Math.atan2(d.y, d.x) * RAD2DEG };
      }
      walk -= segLen;
    }
  }
  let total = 0;
  for (let i = 1; i < pts.length; i++) total += Math.hypot(pts[i].x - pts[i - 1].x, pts[i].y - pts[i - 1].y);
  let walk = clamp(t, 0, 1) * (total || 1);
  for (let i = 1; i < pts.length; i++) {
    const dx = pts[i].x - pts[i - 1].x;
    const dy = pts[i].y - pts[i - 1].y;
    const seg = Math.hypot(dx, dy) || 1e-6;
    if (walk <= seg || i === pts.length - 1) {
      const f = clamp(walk / seg, 0, 1);
      return { x: pts[i - 1].x + dx * f, y: pts[i - 1].y + dy * f, ang: Math.atan2(dy, dx) * RAD2DEG };
    }
    walk -= seg;
  }
  const last = pts[pts.length - 1];
  const prev = pts[pts.length - 2];
  return { x: last.x, y: last.y, ang: Math.atan2(last.y - prev.y, last.x - prev.x) * RAD2DEG };
}

function pathPlace(c, pos) {
  const bones = Array.isArray(c.bones) ? c.bones : [];
  const rawPts = Array.isArray(c.points) ? c.points : [];
  const pts = rawPts.map((p) => ({
    x: Number(p?.x ?? p?.[0] ?? 0) || 0,
    y: Number(p?.y ?? p?.[1] ?? 0) || 0,
  }));
  const n = bones.length;
  const bezier = c.curve === "bezier";
  const rotateMode = c.rotateMode || (c.rotate === false ? "none" : "tangent");
  const spacingMode = c.spacingMode || (Number(c.spacing) > 0 ? "length" : "percent");
  const spacing = Number(c.spacing) || 0;
  const span = c.span == null ? 1 : Number(c.span);
  let total = 0;
  if (bezier) total = bezierSegs(pts).reduce((acc, s) => acc + cubicLen(s), 0);
  else {
    for (let i = 1; i < pts.length; i++) total += Math.hypot(pts[i].x - pts[i - 1].x, pts[i].y - pts[i - 1].y);
  }
  total = total || 1;
  const placed = bones.map((id, i) => {
    const u = (spacingMode === "length" && spacing > 0)
      ? clamp((pos * total + i * spacing) / total, 0, 1)
      : pos + (n <= 1 ? 0 : (i / (n - 1)) * span);
    const s = samplePathPoints(pts, u, bezier);
    return { id, x: s.x, y: s.y, ang: rotateMode === "none" ? null : s.ang, dist: null };
  });
  if ((rotateMode === "chain" || rotateMode === "chainScale") && placed.length > 1) {
    const doScale = rotateMode === "chainScale";
    for (let i = 0; i < placed.length - 1; i++) {
      const dx = placed[i + 1].x - placed[i].x;
      const dy = placed[i + 1].y - placed[i].y;
      placed[i].ang = Math.atan2(dy, dx) * RAD2DEG;
      if (doScale) placed[i].dist = Math.hypot(dx, dy);
    }
    if (doScale) placed[placed.length - 1].dist = placed[placed.length - 2].dist;
  }
  return placed;
}

function sequenceFrameIndex(seq, timeSec) {
  const frames = seq?.frames;
  if (!Array.isArray(frames) || !frames.length) return 0;
  const n = frames.length;
  const start = clamp(Math.round(Number(seq.start) || 0), 0, n - 1);
  const mode = seq.mode || "loop";
  if (n === 1 || mode === "hold") return start;
  const fps = clamp(Number(seq.fps) || 12, 1, 120);
  const raw = Math.floor(Math.max(0, timeSec) * fps) + start;
  if (mode === "once") return Math.min(n - 1, raw);
  if (mode === "pingpong") {
    const period = Math.max(1, 2 * n - 2);
    const p = ((raw % period) + period) % period;
    return p < n ? p : period - p;
  }
  return ((raw % n) + n) % n;
}

function parseColorNumber(hexStr) {
  if (typeof hexStr === "number" && Number.isFinite(hexStr)) return hexStr & 0xffffff;
  let s = String(hexStr || "#ffffff").replace(/^#/, "");
  if (s.length === 3) s = s[0] + s[0] + s[1] + s[1] + s[2] + s[2];
  const n = parseInt(s.slice(0, 6), 16);
  return Number.isFinite(n) ? (n & 0xffffff) : 0xffffff;
}

function rgbFloatToTint(rgb) {
  const r = clamp(Math.round((rgb[0] ?? 1) * 255), 0, 255);
  const g = clamp(Math.round((rgb[1] ?? 1) * 255), 0, 255);
  const b = clamp(Math.round((rgb[2] ?? 1) * 255), 0, 255);
  return (r << 16) | (g << 8) | b;
}

function mapBlendMode(blend) {
  if (blend === "add" || blend === "lighter") return "add";
  if (blend === "multiply") return "multiply";
  if (blend === "screen") return "screen";
  return "normal";
}

function sampleClipFrameRow(framesObj, clock, refId) {
  if (!framesObj || typeof framesObj !== "object") return null;
  const keys = Object.keys(framesObj)
    .map((f) => [Number(f), framesObj[f]])
    .filter(([fn, row]) => Number.isFinite(fn) && row && row[refId] != null)
    .sort((a, b) => a[0] - b[0]);
  if (!keys.length) return null;
  let a = keys[0];
  let b = keys[keys.length - 1];
  for (const k of keys) {
    if (k[0] <= clock) a = k;
    if (k[0] >= clock && k[0] < b[0]) b = k;
  }
  if (a[0] === b[0] || clock <= a[0]) return { rowA: a[1][refId], rowB: a[1][refId], u: 0 };
  if (clock >= b[0]) return { rowA: b[1][refId], rowB: b[1][refId], u: 0 };
  return { rowA: a[1][refId], rowB: b[1][refId], u: (clock - a[0]) / Math.max(1e-6, b[0] - a[0]) };
}

function lerpRowField(sampled, key, defVal) {
  if (!sampled) return defVal;
  const va = sampled.rowA?.[key];
  const vb = sampled.rowB?.[key];
  if (va == null && vb == null) return defVal;
  const na = va != null ? Number(va) : Number(vb);
  const nb = vb != null ? Number(vb) : na;
  if (!Number.isFinite(na)) return defVal;
  return lerp(na, Number.isFinite(nb) ? nb : na, sampled.u);
}

/**
 * 依據注入或預設的 PixiJS 類別建立 ChibiPixiActor 類別。
 * 既可用於瀏覽器真實 PixiJS v8，亦可在 Node 無頭環境傳入 Mock 進行邏輯與渲染輸出驗證。
 */
export function createPixiActorClass(pixi = null) {
  const fallback = createFallbackPixi();
  const ContainerCls = pixi?.Container || _defaultPixi?.Container || fallback.Container;
  const SpriteCls = pixi?.Sprite || _defaultPixi?.Sprite || fallback.Sprite;
  const MeshSimpleCls = pixi?.MeshSimple || _defaultPixi?.MeshSimple || fallback.MeshSimple;
  const TextureCls = pixi?.Texture || _defaultPixi?.Texture || fallback.Texture;
  const RectangleCls = pixi?.Rectangle || _defaultPixi?.Rectangle || fallback.Rectangle;

  return class ChibiPixiActor extends ContainerCls {
    /**
     * @param {Object} data 從 chibi.json 載入的角色資料
     * @param {Object} textures 圖片資源映射（例如 { "character.png": Texture } 或逐插槽貼圖映射）
     */
    constructor(data, textures) {
      super();
      this.data = data || {};
      this.chibi = this.data.chibi || {};
      this.textures = textures || {};
      this.fps = Math.max(1, Number(this.data.fps) || 30);

      this.bonesById = new Map();
      this.boneOrder = [];
      for (const b of this.data.bones || []) {
        this.bonesById.set(b.id, b);
        this.boneOrder.push(b);
      }

      const animNames = Object.keys(this.data.animations || {});
      this.anim = animNames[0] || "";
      this.time = 0;
      this.loop = true;

      // Crossfade 跨動作平滑混合狀態
      this.prevAnim = "";
      this.prevTime = 0;
      this.mixElapsed = 0;
      this.mixDuration = 0;

      // 皮膚與物理累積狀態
      this.skin = this.chibi.skin || "default";
      this.skinStack = Array.isArray(this.chibi.skinStack) ? this.chibi.skinStack.slice() : [];
      this.physStates = [];
      this._regionTexCache = new Map();
      this._lastWorldUp = new Map();
      this._lastPose = new Map();

      // 依預設 drawOrder (data.slots 順序) 建立 Pixi 顯示節點
      const rawSlots = (this.data.slots || []).slice().sort((a, b) => (a.z ?? 0) - (b.z ?? 0));
      this.baseDrawOrder = rawSlots.map((s) => s.id);
      this.slotDefs = rawSlots;
      this.slotNodes = new Map();

      for (const slot of rawSlots) {
        const meshDef = this.data.meshes && this.data.meshes[slot.id];
        const tex = this._resolveSlotTexture(slot.id, slot.attach != null ? slot.attach : slot.id, !!meshDef);
        let node;
        if (meshDef && Array.isArray(meshDef.verts) && meshDef.verts.length >= 3 && MeshSimpleCls) {
          const verts = new Float32Array(meshDef.verts.length * 2);
          const uvs = new Float32Array(meshDef.verts.length * 2);
          const indices = new Uint32Array(meshDef.tris || []);
          const region = this._resolveRegion(slot.id, slot.attach != null ? slot.attach : slot.id, true);
          this._fillMeshUvs(uvs, meshDef, region, tex);
          node = new MeshSimpleCls({ texture: tex, vertices: verts, uvs, indices });
        } else {
          node = new SpriteCls(tex);
          if (node.anchor?.set) node.anchor.set(slot.ox ?? 0.5, slot.oy ?? 0.5);
          else if (node.anchor) { node.anchor.x = slot.ox ?? 0.5; node.anchor.y = slot.oy ?? 0.5; }
        }
        node.blendMode = mapBlendMode(slot.blend);
        node._slotId = slot.id;
        this.addChild(node);
        this.slotNodes.set(slot.id, { slot, node, meshDef, curAttach: slot.attach != null ? slot.attach : slot.id });
      }

      this._buildFrames(0);
    }

    /**
     * 切換並播放指定動畫；支援 bool（loop）或選項物件 { loop, mixDuration }。
     */
    play(name, loopOrOpts = true) {
      if (!this.data.animations || !this.data.animations[name]) return;
      const opts = typeof loopOrOpts === "object" && loopOrOpts !== null
        ? loopOrOpts
        : { loop: loopOrOpts !== false, mixDuration: 0 };
      const mixDur = Math.max(0, Number(opts.mixDuration) || 0);
      if (this.anim && this.anim !== name && mixDur > 0) {
        this.prevAnim = this.anim;
        this.prevTime = this.time;
        this.mixDuration = mixDur;
        this.mixElapsed = 0;
      } else {
        this.prevAnim = "";
        this.mixDuration = 0;
        this.mixElapsed = 0;
      }
      this.anim = name;
      this.time = 0;
      this.loop = opts.loop !== false;
      this._buildFrames(0);
    }

    /**
     * 切換當前使用皮膚並更新插槽顯示貼圖。
     */
    setSkin(name) {
      this.skin = name || "default";
      this._buildFrames(0);
    }

    /**
     * 重置所有物理彈簧累積狀態。
     */
    resetPhysics() {
      this.physStates = [];
    }

    /**
     * 取得目前定義的所有掛點名稱列表。
     */
    pointNames() {
      const list = Array.isArray(this.chibi.points) ? this.chibi.points : [];
      const seen = new Set();
      const out = [];
      for (const p of list) {
        if (p?.name && !seen.has(p.name)) {
          seen.add(p.name);
          out.push(p.name);
        }
      }
      return out;
    }

    /**
     * 取得指定掛點在當前骨架姿勢下的 Actor 螢幕空間（Y-down）座標與角度（deg）。
     */
    getPoint(name) {
      const list = Array.isArray(this.chibi.points) ? this.chibi.points : [];
      const pt = list.find((p) => p && p.name === name && (!p.skin || p.skin === this.skin));
      if (!pt) return null;
      const boneW = this._lastWorldUp.get(pt.bone || "root") || { x: 0, y: 0, rot: 0, m: fromTRSS(0, 0, 0, 1, 1, 0) };
      const pUp = txPt(boneW.m, Number(pt.x) || 0, Number(pt.y) || 0);
      const rotUp = (boneW.rot || 0) + (Number(pt.rot) || 0);
      return { x: pUp.x, y: -pUp.y, rotation: -rotUp };
    }

    update(deltaSec) {
      const dt = Math.max(0, Number(deltaSec) || 0);
      const clip = this.data.animations && this.data.animations[this.anim];
      if (clip) {
        const dur = clip.duration || 1;
        this.time += dt;
        if (this.loop) this.time = ((this.time % dur) + dur) % dur;
        else if (this.time > dur) this.time = dur;
      }
      if (this.prevAnim && this.mixDuration > 0) {
        const pClip = this.data.animations && this.data.animations[this.prevAnim];
        const pDur = pClip?.duration || 1;
        this.prevTime += dt;
        if (pDur > 0) this.prevTime = ((this.prevTime % pDur) + pDur) % pDur;
        this.mixElapsed += dt;
        if (this.mixElapsed >= this.mixDuration) {
          this.prevAnim = "";
          this.mixDuration = 0;
          this.mixElapsed = 0;
        }
      }
      this._buildFrames(dt);
    }

    _resolveRegion(slotId, attachName, isMesh) {
      const atlas = this.data.atlas;
      const regions = atlas?.regions;
      if (!regions) return null;
      const skins = this.data.skins || {};
      const skinOrder = [];
      const pushSkin = (n) => { if (n && !skinOrder.includes(n)) skinOrder.push(n); };
      pushSkin(this.skin);
      for (const s of this.skinStack) pushSkin(s);
      pushSkin("default");
      for (const k of Object.keys(skins)) pushSkin(k);

      let mapped = null;
      for (const sk of skinOrder) {
        const slotAt = skins[sk]?.[slotId];
        if (!slotAt) continue;
        if (slotAt[attachName]) { mapped = slotAt[attachName]; break; }
        const matchVal = Object.values(slotAt).find((v) => v === attachName);
        if (matchVal) { mapped = matchVal; break; }
      }
      const candidates = [
        mapped,
        attachName,
        `${attachName}.png`,
        `${this.skin}/${slotId}/${attachName}`,
        `${this.skin}_${slotId}_${attachName}`,
        isMesh ? slotId : null,
        isMesh ? `${slotId}.png` : null,
      ].filter(Boolean);
      for (const key of candidates) {
        if (regions[key]) return { key, ...regions[key] };
      }
      return null;
    }

    _resolveSlotTexture(slotId, attachName, isMesh) {
      const region = this._resolveRegion(slotId, attachName, isMesh);
      if (region) {
        const cacheKey = `${region.key}@${region.page || 0}`;
        if (this._regionTexCache.has(cacheKey)) return this._regionTexCache.get(cacheKey);
        const pageIdx = Number(region.page) || 0;
        const pageName = this.data.atlas?.pages?.[pageIdx]?.image || this.data.atlas?.image || "character.png";
        const baseTex = this.textures[pageName] || this.textures["character.png"] || this.textures;
        let tex = baseTex;
        if (TextureCls && RectangleCls && baseTex && (baseTex.source || baseTex.width)) {
          tex = new TextureCls({
            source: baseTex.source || baseTex,
            frame: new RectangleCls(region.x, region.y, region.w, region.h),
          });
        }
        this._regionTexCache.set(cacheKey, tex);
        return tex;
      }
      return this.textures[attachName]
        || this.textures[`${attachName}.png`]
        || this.textures[slotId]
        || this.textures[`${slotId}.png`]
        || this.textures["character.png"]
        || this.textures;
    }

    _fillMeshUvs(uvs, meshDef, region, tex) {
      const baseW = tex?.source?.width || tex?.width || 1;
      const baseH = tex?.source?.height || tex?.height || 1;
      const rx = region ? (region.x - (region.ox || 0)) : 0;
      const ry = region ? (region.y - (region.oy || 0)) : 0;
      const verts = meshDef.verts || [];
      for (let i = 0; i < verts.length; i++) {
        uvs[i * 2] = (rx + (Number(verts[i].u) || 0)) / baseW;
        uvs[i * 2 + 1] = (ry + (Number(verts[i].v) || 0)) / baseH;
      }
    }

    _samplePoseForClip(clipName, tSec) {
      const clip = this.data.animations?.[clipName];
      const easeKind = clip?.curve || "linear";
      const pose = new Map();
      for (const b of this.boneOrder) {
        const tr = clip?.bones?.[b.id];
        const p = { x: b.x ?? 0, y: b.y ?? 0, rot: b.rot ?? 0, sx: b.sx ?? 1, sy: b.sy ?? 1, shear: b.shear ?? 0 };
        if (tr) {
          if (tr.rotate) p.rot = interpTrack(tr.rotate, tSec, 1, [p.rot], easeKind, true)[0];
          if (tr.translate) {
            const tv = interpTrack(tr.translate, tSec, 2, [p.x, p.y], easeKind, false);
            p.x = tv[0]; p.y = tv[1];
          }
          if (tr.scale) {
            const sv = interpTrack(tr.scale, tSec, 2, [p.sx, p.sy], easeKind, false);
            p.sx = sv[0]; p.sy = sv[1];
          }
          if (tr.shear) p.shear = interpTrack(tr.shear, tSec, 1, [p.shear], easeKind, true)[0];
        }
        pose.set(b.id, p);
      }
      return pose;
    }

    _computeWorldUp(id, pose, cache, depth = 0) {
      if (cache.has(id)) return cache.get(id);
      const b = this.bonesById.get(id);
      const p = pose.get(id) || { x: 0, y: 0, rot: 0, sx: 1, sy: 1, shear: 0 };
      let m;
      if (b?.parent && this.bonesById.has(b.parent) && depth < 1024) {
        const pw = this._computeWorldUp(b.parent, pose, cache, depth + 1);
        m = composeChildMode(pw.m, p.x, p.y, p.rot, p.sx, p.sy, p.shear, b.inheritRot, b.inheritScale, b.transform);
      } else {
        m = fromTRSS(p.x, p.y, p.rot, p.sx, p.sy, p.shear);
      }
      const w = decomposeMat(m);
      cache.set(id, w);
      return w;
    }

    _worldUpOf(id, pose) {
      return this._computeWorldUp(id, pose, new Map());
    }

    _setWorldRotUp(id, pose, worldRot) {
      const b = this.bonesById.get(id);
      const p = pose.get(id);
      if (!p) return;
      const parentRot = b?.parent ? (this._worldUpOf(b.parent, pose).rot || 0) : 0;
      p.rot = worldRot - parentRot;
    }

    _setWorldPosUp(id, pose, wx, wy) {
      const b = this.bonesById.get(id);
      const p = pose.get(id);
      if (!p) return;
      if (!b?.parent) {
        p.x = wx;
        p.y = wy;
        return;
      }
      const pm = this._worldUpOf(b.parent, pose).m;
      const inv = invertMat(pm);
      const loc = txPt(inv, wx, wy);
      p.x = loc.x;
      p.y = loc.y;
    }

    _boneTipUp(id, pose) {
      const b = this.bonesById.get(id);
      const w = this._worldUpOf(id, pose);
      const len = Math.max(1, Number(b?.len) || 40);
      const r = w.rot * DEG2RAD;
      return { x: w.x + Math.sin(r) * len * w.sy, y: w.y - Math.cos(r) * len * w.sy };
    }

    _constraintSteps() {
      const iks = Array.isArray(this.data.ik) ? this.data.ik : [];
      const tfs = Array.isArray(this.chibi.transformCs) ? this.chibi.transformCs : [];
      const paths = Array.isArray(this.chibi.pathCs) ? this.chibi.pathCs : [];
      const phys = Array.isArray(this.chibi.physics) ? this.chibi.physics : [];
      const order = Array.isArray(this.chibi.constraintOrder) ? this.chibi.constraintOrder : [];
      if (!order.length) {
        return [
          ...iks.map((c) => ({ kind: "ik", c })),
          ...tfs.map((c, i) => ({ kind: "transform", c, i })),
          ...paths.map((c, i) => ({ kind: "path", c, i })),
          ...phys.map((c, i) => ({ kind: "physics", c, i })),
        ];
      }
      const exts = Array.isArray(this.chibi.ikExtensions) ? this.chibi.ikExtensions : [];
      const steps = [];
      for (const r of order) {
        const ext = exts.find((x) => x?.ref === r);
        const ik = iks.find((k) => k?.name === r || k?.ref === r || (ext?.name && k?.name === ext.name));
        if (ik) { steps.push({ kind: "ik", c: ik }); continue; }
        const hit = (x) => x?.ref === r || x?.name === r;
        const ti = tfs.findIndex(hit);
        if (ti >= 0) { steps.push({ kind: "transform", c: tfs[ti], i: ti }); continue; }
        const pi = paths.findIndex(hit);
        if (pi >= 0) { steps.push({ kind: "path", c: paths[pi], i: pi }); continue; }
        const phi = phys.findIndex(hit);
        if (phi >= 0) { steps.push({ kind: "physics", c: phys[phi], i: phi }); }
      }
      return steps;
    }

    _applyIkOne(pose, c, clock) {
      if (!c || c.enabled === false || !c.bone || !c.target) return;
      if (!pose.has(c.bone) || !pose.has(c.target)) return;
      const refId = c.ref || c.name || "undefined";
      const sampled = sampleClipFrameRow(this.chibi.ikClips?.[this.anim], clock, refId);
      const mix = lerpRowField(sampled, "mix", c.mix ?? 1);
      if (mix <= 0.001) return;
      const target = this._worldUpOf(c.target, pose);
      const bend = Number(c.bend) < 0 ? -1 : 1;
      if (Number(c.chain) >= 1) {
        const lower = c.bone;
        const upper = this.bonesById.get(lower)?.parent;
        if (!upper || !pose.has(upper)) return;
        const wu = this._worldUpOf(upper, pose);
        const wl = this._worldUpOf(lower, pose);
        const tip = this._boneTipUp(lower, pose);
        const l1 = Math.hypot(wl.x - wu.x, wl.y - wu.y) || 1;
        const l2 = Math.hypot(tip.x - wl.x, tip.y - wl.y) || 1;
        const ext = (this.chibi.ikExtensions || []).find((x) => x?.name === c.name || (c.ref && x?.ref === c.ref));
        const soft = Number(ext?.softness) || Number(c.softness) || 0;
        const solved = solveTwoBone(l1, l2, target.x - wu.x, target.y - wu.y, bend, soft, bend);
        if (!solved) return;
        const [shoulder, elbow] = solved;
        const wantU = shoulder * RAD2DEG + 90;
        const wantL = elbow * RAD2DEG + 90;
        const curU = this._worldUpOf(upper, pose).rot;
        this._setWorldRotUp(upper, pose, curU + shortestDeg(curU, wantU) * mix);
        const curL = this._worldUpOf(lower, pose).rot;
        this._setWorldRotUp(lower, pose, curL + shortestDeg(curL, wantL) * mix);
      } else {
        const w = this._worldUpOf(c.bone, pose);
        const want = Math.atan2(target.y - w.y, target.x - w.x) * RAD2DEG + 90;
        this._setWorldRotUp(c.bone, pose, w.rot + shortestDeg(w.rot, want) * mix);
      }
    }

    _applyTransformOne(pose, c, index, clock) {
      if (!c || c.enabled === false || !c.bone || !c.target) return;
      if (!pose.has(c.bone) || !pose.has(c.target)) return;
      const mix = c.mix ?? 1;
      const defRot = c.mixRotate != null ? Number(c.mixRotate) : (c.copyRotate === false ? 0 : mix);
      const defX = c.mixX != null ? Number(c.mixX) : ((c.copyPos || c.copyX) ? mix : 0);
      const defY = c.mixY != null ? Number(c.mixY) : ((c.copyPos || c.copyY) ? mix : 0);
      const defSc = c.mixScale != null ? Number(c.mixScale) : (c.copyScale === false ? 0 : mix);
      const refId = c.ref || c.name || `tf${index}`;
      const sampled = sampleClipFrameRow(this.chibi.transformClips?.[this.anim], clock, refId);
      const mixRot = lerpRowField(sampled, "mixRotate", defRot);
      const mixX = lerpRowField(sampled, "mixX", defX);
      const mixY = lerpRowField(sampled, "mixY", defY);
      const mixScale = lerpRowField(sampled, "mixScale", defSc);
      const src = this._worldUpOf(c.target, pose);
      if (mixRot > 0.001) {
        const dst = this._worldUpOf(c.bone, pose);
        this._setWorldRotUp(c.bone, pose, dst.rot + shortestDeg(dst.rot, src.rot) * mixRot);
      }
      if (mixScale > 0.001) {
        const tp = pose.get(c.target);
        const bp = pose.get(c.bone);
        bp.sx = lerp(bp.sx, tp.sx, mixScale);
        bp.sy = lerp(bp.sy, tp.sy, mixScale);
      }
      if (mixX > 0.001 || mixY > 0.001) {
        const cur = this._worldUpOf(c.bone, pose);
        const wx = mixX > 0.001 ? cur.x + (src.x - cur.x) * mixX : cur.x;
        const wy = mixY > 0.001 ? cur.y + (src.y - cur.y) * mixY : cur.y;
        this._setWorldPosUp(c.bone, pose, wx, wy);
      }
    }

    _applyPathOne(pose, c, index, clock) {
      if (!c || c.enabled === false) return;
      const refId = c.ref || c.name || `path${index}`;
      const sampled = sampleClipFrameRow(this.chibi.pathClips?.[this.anim], clock, refId);
      const pos = lerpRowField(sampled, "pos", Number(c.pos) || 0);
      const mix = lerpRowField(sampled, "mix", c.mix ?? 1);
      if (mix <= 0) return;
      for (const s of pathPlace(c, pos)) {
        if (!pose.has(s.id)) continue;
        const cur = this._worldUpOf(s.id, pose);
        this._setWorldPosUp(s.id, pose, cur.x + (s.x - cur.x) * mix, cur.y + (s.y - cur.y) * mix);
        if (s.ang != null) {
          const now = this._worldUpOf(s.id, pose);
          this._setWorldRotUp(s.id, pose, now.rot + shortestDeg(now.rot, s.ang + 90) * mix);
        }
        const len = Number(this.bonesById.get(s.id)?.len) || 0;
        if (s.dist != null && len) {
          const bp = pose.get(s.id);
          const want = s.dist / Math.max(1, len);
          bp.sy = lerp(bp.sy || 1, want, mix);
        }
      }
    }

    _physParam(src, key, global) {
      if (src[`${key}Global`] && global && global[key] != null) return Number(global[key]) || 0;
      return Number(src[key]) || 0;
    }

    _applyPhysicsOne(pose, src, index, dt) {
      if (!src || src.enabled === false || !src.bone || !pose.has(src.bone)) return;
      const global = this.chibi.physGlobal || null;
      const mix = this._physParam(src, "mix", global);
      if (mix <= 0) return;
      const fk = this._worldUpOf(src.bone, pose);
      let st = this.physStates[index];
      if (!st) {
        st = {
          init: true, ux: fk.x, uy: fk.y,
          xOffset: 0, yOffset: 0, rotateOffset: 0,
          xVelocity: 0, yVelocity: 0, rotateVelocity: 0,
          remaining: 0,
        };
        this.physStates[index] = st;
      }
      const inertia = this._physParam(src, "inertia", global);
      const strength = this._physParam(src, "strength", global);
      const damping = clamp(this._physParam(src, "damping", global), 0, 0.98);
      const mass = Math.max(0.05, this._physParam(src, "mass", global));
      const wind = this._physParam(src, "wind", global);
      const rawG = this._physParam(src, "gravity", global);
      const gravity = rawG ? -rawG : 0;
      const step = 1 / Math.max(1, Number(src.fps) || 60);
      const lim = Math.max(0, Number(src.limit) || 0) * Math.max(dt, 1e-6);
      const wx = Number(src.x) || 0;
      const wy = Number(src.y) || 0;
      const wr = Number(src.rotate) || 0;
      if (wx > 0) {
        st.xOffset += clamp((st.ux - fk.x) * inertia, -lim || -1e6, lim || 1e6);
        if (lim === 0 && dt > 0) st.xOffset += clamp((st.ux - fk.x) * inertia, -100, 100);
        st.ux = fk.x;
      }
      if (wy > 0) {
        st.yOffset += clamp((st.uy - fk.y) * inertia, -lim || -1e6, lim || 1e6);
        st.uy = fk.y;
      }
      st.remaining = Math.min(0.25, (st.remaining || 0) + Math.max(0, dt));
      const damp = Math.pow(damping, 60 * step);
      const m = (1 / mass) * step;
      while (st.remaining >= step) {
        if (wx > 0) {
          st.xVelocity += (wind - st.xOffset * strength) * m;
          st.xOffset += st.xVelocity * step;
          st.xVelocity *= damp;
        }
        if (wy > 0) {
          st.yVelocity += (gravity - st.yOffset * strength) * m;
          st.yOffset += st.yVelocity * step;
          st.yVelocity *= damp;
        }
        if (wr > 0) {
          st.rotateVelocity -= st.rotateOffset * strength * m;
          st.rotateOffset += st.rotateVelocity * step;
          st.rotateVelocity *= damp;
        }
        st.remaining -= step;
      }
      this._setWorldPosUp(src.bone, pose, fk.x + st.xOffset * mix * wx, fk.y + st.yOffset * mix * wy);
      this._setWorldRotUp(src.bone, pose, fk.rot + st.rotateOffset * mix * wr);
    }

    _solveDrawOrder(clip, tSec) {
      let order = this.baseDrawOrder.slice();
      const tracks = clip?.drawOrder;
      if (Array.isArray(tracks) && tracks.length) {
        let hit = null;
        for (const row of tracks) {
          if (Array.isArray(row)) {
            if (row[0] <= tSec + 1e-6) hit = row[1];
          } else if (row && typeof row === "object") {
            const tm = Number(row.time) || 0;
            if (tm <= tSec + 1e-6) hit = row;
          }
        }
        if (Array.isArray(hit)) {
          order = hit.slice();
        } else if (hit && Array.isArray(hit.offsets)) {
          const moved = order.slice();
          const unchanged = new Array(order.length).fill(true);
          const result = new Array(order.length).fill(null);
          for (const off of hit.offsets) {
            const origIdx = order.indexOf(off.slot);
            if (origIdx < 0) continue;
            unchanged[origIdx] = false;
            const dstIdx = clamp(origIdx + (Number(off.offset) || 0), 0, order.length - 1);
            result[dstIdx] = off.slot;
          }
          let ui = 0;
          for (let i = 0; i < result.length; i++) {
            if (result[i] === null) {
              while (ui < order.length && !unchanged[ui]) ui++;
              if (ui < order.length) result[i] = moved[ui++];
            }
          }
          order = result.filter(Boolean);
        }
      }
      // 同步容器子節點繪製順序（維持不屬於 order 的遺漏節點在最前方）
      let childPos = 0;
      for (const id of order) {
        const entry = this.slotNodes.get(id);
        if (!entry) continue;
        if (typeof this.setChildIndex === "function") {
          this.setChildIndex(entry.node, Math.min(childPos, Math.max(0, this.children.length - 1)));
        }
        childPos++;
      }
    }

    _buildFrames(dt) {
      const clip = this.data.animations?.[this.anim];
      const pose = this._samplePoseForClip(this.anim, this.time);

      // 若仍在 Crossfade 混合期間，將前動作姿勢混入目前姿勢
      if (this.prevAnim && this.mixDuration > 0 && this.data.animations?.[this.prevAnim]) {
        const fromPose = this._samplePoseForClip(this.prevAnim, this.prevTime);
        const alpha = clamp(this.mixElapsed / this.mixDuration, 0, 1);
        for (const [id, p] of pose.entries()) {
          const fp = fromPose.get(id);
          if (!fp) continue;
          p.x = lerp(fp.x, p.x, alpha);
          p.y = lerp(fp.y, p.y, alpha);
          p.rot = fp.rot + shortestDeg(fp.rot, p.rot) * alpha;
          p.sx = lerp(fp.sx, p.sx, alpha);
          p.sy = lerp(fp.sy, p.sy, alpha);
          p.shear = fp.shear + shortestDeg(fp.shear, p.shear) * alpha;
        }
      }

      // 依 csOrder 求解約束（IK -> Transform -> Path -> Physics）
      const clock = this.time * this.fps;
      const steps = this._constraintSteps();
      const hasPhysInOrder = steps.some((s) => s.kind === "physics");
      for (const st of steps) {
        if (st.kind === "ik") this._applyIkOne(pose, st.c, clock);
        else if (st.kind === "transform") this._applyTransformOne(pose, st.c, st.i, clock);
        else if (st.kind === "path") this._applyPathOne(pose, st.c, st.i, clock);
        else if (st.kind === "physics") this._applyPhysicsOne(pose, st.c, st.i, dt);
      }
      if (!hasPhysInOrder) {
        const physList = Array.isArray(this.chibi.physics) ? this.chibi.physics : [];
        physList.forEach((c, idx) => this._applyPhysicsOne(pose, c, idx, dt));
      }

      this._lastPose = pose;
      const worldUpCache = new Map();
      for (const b of this.boneOrder) this._computeWorldUp(b.id, pose, worldUpCache);
      this._lastWorldUp = worldUpCache;

      // 更新繪製順序
      this._solveDrawOrder(clip, this.time);

      // 更新所有插槽視覺屬性（序列幀、vis、alpha、tint、attach、blendMode、蒙皮/Sprite 座標）
      const slotTracks = clip?.slots || {};
      const sequences = this.chibi.sequences || {};
      const scalesTable = this.data.attScale || {};

      for (const entry of this.slotNodes.values()) {
        const { slot, node, meshDef } = entry;
        const tr = slotTracks[slot.id];

        let vis = slot.vis !== false;
        let alpha = slot.alpha ?? 1;
        let tint = parseColorNumber(slot.color || "#ffffff");
        let attach = slot.attach != null ? slot.attach : slot.id;

        if (tr) {
          if (tr.vis?.length) vis = !!holdStepTrack(tr.vis, this.time, vis ? 1 : 0);
          if (tr.attach?.length) attach = holdStepTrack(tr.attach, this.time, attach);
          if (tr.color?.length) {
            const rgba = sampleColorTrack(tr.color, this.time, 4, [1, 1, 1, alpha]);
            tint = rgbFloatToTint(rgba);
            if (Number.isFinite(rgba[3])) alpha = rgba[3];
          }
        }

        // 檢查序列幀覆蓋
        const seqSpec = sequences[slot.id]?.[attach];
        if (seqSpec && Array.isArray(seqSpec.frames) && seqSpec.frames.length) {
          attach = seqSpec.frames[sequenceFrameIndex(seqSpec, this.time)] || attach;
        }

        node.visible = vis && attach != null && alpha > 0;
        node.alpha = clamp(alpha, 0, 1);
        node.tint = tint;
        node.blendMode = mapBlendMode(slot.blend);

        if (attach && attach !== entry.curAttach || entry._lastSkin !== this.skin) {
          entry.curAttach = attach;
          entry._lastSkin = this.skin;
          const nextTex = this._resolveSlotTexture(slot.id, attach, !!meshDef);
          if (nextTex) {
            node.texture = nextTex;
            if (meshDef && node.uvs) {
              const region = this._resolveRegion(slot.id, attach, true);
              this._fillMeshUvs(node.uvs, meshDef, region, nextTex);
            }
          }
        }

        const wUp = worldUpCache.get(slot.bone) || decomposeMat(fromTRSS(0, 0, 0, 1, 1, 0));
        if (meshDef) {
          const rawDef = clip?.deform?.[slot.id] ? interpTrack(clip.deform[slot.id], this.time, meshDef.verts.length * 2, new Array(meshDef.verts.length * 2).fill(0), "linear", false) : null;
          const outV = node.vertices;
          for (let i = 0; i < meshDef.verts.length; i++) {
            const v = meshDef.verts[i];
            const dx = rawDef ? (rawDef[i * 2] || 0) : 0;
            const dy = rawDef ? (rawDef[i * 2 + 1] || 0) : 0;
            let wx = 0, wy = 0;
            if (v.weights && v.weights.length) {
              for (let j = 0; j < v.weights.length; j++) {
                const wt = v.weights[j];
                const bw = worldUpCache.get(wt.bone) || wUp;
                const bp = v.bind?.[wt.bone] || { x: v.x, y: v.y };
                const tp = txPt(bw.m, bp.x + dx, bp.y + dy);
                wx += tp.x * wt.w;
                wy += tp.y * wt.w;
              }
            } else {
              const tp = txPt(wUp.m, (v.x || 0) + dx, (v.y || 0) + dy);
              wx = tp.x;
              wy = tp.y;
            }
            outV[i * 2] = wx;
            outV[i * 2 + 1] = -wy;
          }
        } else {
          // Sprite 依所在骨世界座標（Y-down 投影）與插槽局部偏移擺放
          const aSc = scalesTable[this.skin]?.[slot.id]?.[attach] || scalesTable.default?.[slot.id]?.[attach];
          const scX = aSc?.x != null ? Number(aSc.x) : (slot.asx ?? 1);
          const scY = aSc?.y != null ? Number(aSc.y) : (slot.asy ?? 1);
          const locUp = txPt(wUp.m, slot.ax || 0, -(slot.ay || 0));
          node.position.set(locUp.x, -locUp.y);
          node.rotation = (-(slot.inheritRot === false ? 0 : wUp.rot) + (slot.arot || 0)) * DEG2RAD;
          node.scale.set((wUp.sx || 1) * (slot.scale || 1) * scX, (wUp.sy || 1) * (slot.scale || 1) * scY);
        }
      }
    }
  };
}

export const ChibiPixiActor = createPixiActorClass(_defaultPixi);
