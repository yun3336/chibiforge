/**
 * Chibi <chibi-player> 零依賴單檔 Web Component（Custom Element）與 Canvas 2D 骨骼渲染引擎。
 *
 * 特色：
 * - 零第三方依賴、免建置、單檔 ESM，一行 HTML `<chibi-player src="./chibi.json" autoplay loop>` 即可嵌入任何網頁或框架；
 * - 完整支援多骨權重網格（仿射紋理三角形繪製 + FFD 頂點變形）、IK / Transform / Path / Physics 約束管線、
 *   多套皮膚換裝（setSkin）、動態繪製順序（drawOrder）、跨動作平滑混合（mixDuration）、幀事件與狀態機觸發；
 * - 同時匯出純核心 `ChibiCanvasRuntime`，便於客製化 Canvas 整合或無頭測試。
 */

const DEG2RAD = Math.PI / 180;
const RAD2DEG = 180 / Math.PI;

function clamp(v, lo, hi) { return Math.max(lo, Math.min(hi, v)); }
function lerp(a, b, t) { return a + (b - a) * t; }
function shortestDeg(from, to) {
  let d = ((to - from + 180) % 360 + 360) % 360 - 180;
  if (d === -180 && to > from) d = 180;
  return d;
}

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
    out.push(isDeg ? a[1 + k] + shortestDeg(a[1 + k], b[1 + k]) * u : lerp(a[1 + k], b[1 + k], u));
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
  if (t <= track[0][0] || track.length === 1) return track[0].slice(1, 1 + cols);
  const last = track[track.length - 1];
  if (t >= last[0] - 1e-6) return last.slice(1, 1 + cols);
  for (let i = 0; i < track.length - 1; i++) {
    const a = track[i], b = track[i + 1];
    if (t >= a[0] && t <= b[0]) {
      const u = (t - a[0]) / Math.max(1e-6, b[0] - a[0]);
      const out = [];
      for (let k = 0; k < cols; k++) out.push(lerp(a[1 + k], b[1 + k], u));
      return out;
    }
  }
  return last.slice(1, 1 + cols);
}

function fromTRSS(x, y, rotDeg, sx, sy, shearDeg) {
  const r = rotDeg * DEG2RAD;
  const sh = Math.tan(shearDeg * DEG2RAD);
  const co = Math.cos(r), si = Math.sin(r);
  return { a: co * sx, b: si * sx, c: (co * sh - si) * sy, d: (si * sh + co) * sy, tx: x, ty: y };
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
  if (!Number.isFinite(det) || Math.abs(det) < 1e-8) return { a: 1, b: 0, c: 0, d: 1, tx: -m.tx, ty: -m.ty };
  const id = 1 / det;
  return { a: m.d * id, b: -m.b * id, c: -m.c * id, d: m.a * id, tx: (m.c * m.ty - m.d * m.tx) * id, ty: (m.b * m.tx - m.a * m.ty) * id };
}

function txPt(m, x, y) { return { x: m.a * x + m.c * y + m.tx, y: m.b * x + m.d * y + m.ty }; }

function decomposeMat(m) {
  const sx = Math.hypot(m.a, m.b) || 1;
  const det = m.a * m.d - m.b * m.c;
  const rot = Math.atan2(m.b, m.a) * RAD2DEG;
  const shear = Math.atan2(m.a * m.c + m.b * m.d, det) * RAD2DEG;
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

function solveTwoBone(l1, l2, x, y, bend, softness) {
  l1 = Math.max(0.001, Math.abs(l1 || 0));
  l2 = Math.max(0.001, Math.abs(l2 || 0));
  let d = Math.hypot(x, y);
  if (!Number.isFinite(d) || d < 1e-6) return null;
  const reach = Math.max(0.001, l1 + l2);
  const soft = clamp(Number.isFinite(softness) ? softness : 0, 0, reach);
  if (soft > 0 && d > reach - soft) {
    d = (reach - soft) + soft * (1 - Math.exp(-(d - (reach - soft)) / Math.max(0.001, soft)));
  }
  d = clamp(d, Math.abs(l1 - l2) + 1e-6, l1 + l2 - 1e-6);
  const cosA = clamp((l1 * l1 + d * d - l2 * l2) / (2 * l1 * d), -1, 1);
  const sign = bend < 0 ? -1 : 1;
  const target = Math.atan2(y, x);
  const shoulder = target - Math.acos(cosA) * sign;
  const ex = Math.cos(shoulder) * l1;
  const ey = Math.sin(shoulder) * l1;
  const elbow = Math.atan2(y - ey, x - ex);
  return [shoulder, elbow];
}

function sequenceFrameIndex(seq, tSec) {
  const frames = seq && Array.isArray(seq.frames) ? seq.frames : [];
  if (frames.length <= 1) return 0;
  const mode = seq.mode || "loop";
  if (mode === "hold") return clamp(Math.round(Number(seq.start) || 0), 0, frames.length - 1);
  const fps = Math.max(1, Number(seq.fps) || 12);
  const step = Math.floor(Math.max(0, tSec) * fps + 1e-6) + (Math.round(Number(seq.start) || 0));
  const n = frames.length;
  if (mode === "once") return clamp(step, 0, n - 1);
  if (mode === "pingpong") {
    const per = 2 * n - 2;
    const k = ((step % per) + per) % per;
    return k < n ? k : per - k;
  }
  return ((step % n) + n) % n;
}

function mapCompositeOp(blend) {
  if (blend === "multiply") return "multiply";
  if (blend === "screen") return "screen";
  if (blend === "additive" || blend === "plus-lighter") return "lighter";
  return "source-over";
}

/**
 * 單個仿射紋理三角形光柵化至 Canvas 2D Context（以微幅外擴抑制相鄰三角形間 0.5px 抗鋸齒白縫）。
 */
function drawTexturedTriangle(ctx, img, x0, y0, x1, y1, x2, y2, u0, v0, u1, v1, u2, v2) {
  const denom = (u0 * (v1 - v2) + u1 * (v2 - v0) + u2 * (v0 - v1));
  if (Math.abs(denom) < 1e-5) return;
  const cx = (x0 + x1 + x2) / 3;
  const cy = (y0 + y1 + y2) / 3;
  const pad = (x, y) => {
    const dx = x - cx, dy = y - cy;
    const len = Math.hypot(dx, dy) || 1;
    return [x + (dx / len) * 0.45, y + (dy / len) * 0.45];
  };
  const [px0, py0] = pad(x0, y0);
  const [px1, py1] = pad(x1, y1);
  const [px2, py2] = pad(x2, y2);

  ctx.save();
  ctx.beginPath();
  ctx.moveTo(px0, py0);
  ctx.lineTo(px1, py1);
  ctx.lineTo(px2, py2);
  ctx.closePath();
  ctx.clip();

  const a = (x0 * (v1 - v2) + x1 * (v2 - v0) + x2 * (v0 - v1)) / denom;
  const b = (y0 * (v1 - v2) + y1 * (v2 - v0) + y2 * (v0 - v1)) / denom;
  const c = (x0 * (u2 - u1) + x1 * (u0 - u2) + x2 * (u1 - u0)) / denom;
  const d = (y0 * (u2 - u1) + y1 * (u0 - u2) + y2 * (u1 - u0)) / denom;
  const e = (x0 * (u1 * v2 - u2 * v1) + x1 * (u2 * v0 - u0 * v2) + x2 * (u0 * v1 - u1 * v0)) / denom;
  const f = (y0 * (u1 * v2 - u2 * v1) + y1 * (u2 * v0 - u0 * v2) + y2 * (u0 * v1 - u1 * v0)) / denom;
  ctx.transform(a, b, c, d, e, f);
  ctx.drawImage(img, 0, 0);
  ctx.restore();
}

/**
 * 零依賴 Chibi 2D 骨骼動畫執行期核心（可獨立用於 Canvas 2D 或被 `<chibi-player>` 封裝）。
 */
export class ChibiCanvasRuntime {
  constructor(data, images = {}, callbacks = {}) {
    this.data = data || {};
    this.images = images || {};
    this.onEvent = typeof callbacks.onEvent === "function" ? callbacks.onEvent : null;
    this.onComplete = typeof callbacks.onComplete === "function" ? callbacks.onComplete : null;
    this.onStateChange = typeof callbacks.onStateChange === "function" ? callbacks.onStateChange : null;
    this.onInteraction = typeof callbacks.onInteraction === "function" ? callbacks.onInteraction : null;
    this.chibi = this.data.chibi || {};
    this.fps = Math.max(1, Number(this.data.fps) || 30);
    // engine::build_data 匯出的骨骼物件以 `name` 為識別鍵（亦相容手寫測試資料之 `id`）
    this.boneOrder = (Array.isArray(this.data.bones) ? this.data.bones : [])
      .filter((b) => b && (b.id || b.name))
      .map((b) => (b.id ? b : { ...b, id: b.name }));
    this.bonesById = new Map(this.boneOrder.map((b) => [b.id, b]));
    this.slots = Array.isArray(this.data.slots) ? this.data.slots : [];
    this.slotsById = new Map(this.slots.map((s) => [s.id, s]));
    // 與 chibi-core::rt::slots::order_at 一致：baseDrawOrder 依 z 升冪（前→後），繪製時再反轉為後→前
    this.baseDrawOrder = this.slots
      .slice()
      .sort((a, b) => (Number(a.z) || 0) - (Number(b.z) || 0))
      .map((s) => s.id);
    this.meshes = this.data.meshes || {};

    this.skin = "default";
    this.anim = Object.keys(this.data.animations || {})[0] || "";
    this.loop = true;
    this.speed = 1;
    this.time = 0;
    this.prevAnim = "";
    this.prevTime = 0;
    this.mixDuration = 0;
    this.mixElapsed = 0;
    this.physStates = [];
    this._lastWorldUp = new Map();
    this._lastPose = new Map();
    this._lastDrawList = [];
    const smInit = this.chibi.stateMachine || this.data.stateMachine || null;
    this._smState = smInit?.default || smInit?.initial || smInit?.states?.[0]?.name || "";
    this._smInputs = {};
    if (smInit && Array.isArray(smInit.inputs)) {
      for (const inp of smInit.inputs) {
        if (!inp || !inp.name) continue;
        if (inp.type === "bool") this._smInputs[inp.name] = !!inp.default;
        else if (inp.type === "number") this._smInputs[inp.name] = Number(inp.default) || 0;
      }
    }
    this._pointerLook = { x: 0, y: 0 };
    this._activeExpression = "";
    this._lastEventTime = -1;
    this._lastViewXform = { scale: 1, tx: 0, ty: 0 };
  }

  getAnimations() { return Object.keys(this.data.animations || {}); }
  getSkins() {
    const keys = Object.keys(this.data.skins || {});
    return keys.includes("default") ? keys : ["default", ...keys];
  }

  setSkin(name) {
    this.skin = name || "default";
  }

  resetPhysics() {
    this.physStates = [];
  }

  play(animName, opts = {}) {
    if (!this.data.animations || !this.data.animations[animName]) return false;
    const mix = Math.max(0, Number(opts.mixDuration ?? opts.mix ?? 0));
    if (mix > 0 && this.anim && this.anim !== animName) {
      this.prevAnim = this.anim;
      this.prevTime = this.time;
      this.mixDuration = mix;
      this.mixElapsed = 0;
    } else {
      this.prevAnim = "";
      this.mixDuration = 0;
    }
    this.anim = animName;
    this.loop = opts.loop !== undefined ? !!opts.loop : this.loop;
    this.time = Math.max(0, Number(opts.startTime) || 0);
    this._lastEventTime = -1;
    return true;
  }

  seek(sec) {
    const clip = this.data.animations?.[this.anim];
    const dur = clip?.duration || 1;
    this.time = clamp(Number(sec) || 0, 0, Math.max(0.001, dur));
    this.step(0);
  }

  _getSm() {
    return this.chibi.stateMachine || this.data.stateMachine || null;
  }

  getStateName() { return this._smState; }
  getInput(name) { return this._smInputs[name]; }
  getInputs() { return { ...this._smInputs }; }
  fire(triggerName) { return this.trigger(triggerName); }

  _evalCondition(c) {
    if (!c || !c.input) return true;
    const lhs = this._smInputs[c.input];
    const rhs = c.value;
    switch (c.op) {
      case "==": return lhs === rhs || (typeof lhs === "number" && Number(rhs) === lhs);
      case "!=": return lhs !== rhs;
      case ">": return Number(lhs) > Number(rhs);
      case ">=": return Number(lhs) >= Number(rhs);
      case "<": return Number(lhs) < Number(rhs);
      case "<=": return Number(lhs) <= Number(rhs);
      default: return lhs === rhs;
    }
  }

  _evalTransitions(triggerName, completed) {
    const sm = this._getSm();
    if (!sm || !Array.isArray(sm.transitions)) return false;
    const cands = sm.transitions
      .filter((t) => {
        if (!t || !t.to) return false;
        if (t.from && t.from !== "*" && t.from !== this._smState) return false;
        if (triggerName) {
          if (t.trigger !== triggerName) return false;
        } else if (completed) {
          if (!t.onComplete) return false;
        } else {
          if (t.trigger || t.onComplete) return false;
          if (!Array.isArray(t.conditions) || !t.conditions.length) return false;
        }
        if (Array.isArray(t.conditions) && t.conditions.length) {
          return t.conditions.every((c) => this._evalCondition(c));
        }
        return true;
      })
      .sort((a, b) => (Number(b.priority) || 0) - (Number(a.priority) || 0));
    const tr = cands[0];
    if (!tr) return false;
    const prevState = this._smState;
    const targetState = (sm.states || []).find((s) => s && (s.name === tr.to || s.id === tr.to));
    this._smState = tr.to;
    const targetAnim = targetState?.anim || tr.to;
    const ok = this.play(targetAnim, {
      loop: targetState?.loop !== false,
      mixDuration: Number(tr.mix ?? 0.2)
    });
    if (this.onStateChange) {
      this.onStateChange({ from: prevState, to: this._smState, anim: targetAnim });
    }
    return ok;
  }

  /**
   * 觸發 Chibi 狀態機轉移（支援條件檢查與優先級排序）。
   */
  trigger(triggerName) {
    return this._evalTransitions(triggerName, false);
  }

  /**
   * 設定狀態機 2.0 具型別輸入變數（bool / number）並立即求值條件轉場。
   */
  setInput(name, value) {
    if (!name) return false;
    this._smInputs[name] = value;
    return this._evalTransitions(null, false);
  }

  /** 設定游標標準化追蹤座標（-1..1）以驅動 2.5D 頭轉微動 */
  setPointerLook(nx, ny) {
    this._pointerLook.x = clamp(Number(nx) || 0, -1, 1);
    this._pointerLook.y = clamp(Number(ny) || 0, -1, 1);
  }

  /** 測試舞台座標 (stageX, stageY) 命中哪些 Hitbox 熱區 */
  hitTest(stageX, stageY) {
    const boxes = this.data.interact?.hitBoxes || this.chibi.interact?.hitBoxes || [];
    if (!Array.isArray(boxes) || !boxes.length) return [];
    const hits = [];
    for (const hb of boxes) {
      if (!hb || !hb.name) continue;
      const bw = this._lastWorldUp.get(hb.bone) || { x: 0, y: 0, rot: 0, sx: 1, sy: 1 };
      const rad = -(Number(bw.rot) || 0) * Math.PI / 180;
      const cos = Math.cos(rad), sin = Math.sin(rad);
      const dx = stageX - (Number(bw.x) || 0);
      const dy = -(stageY - (Number(bw.y) || 0));
      const lx = (dx * cos - dy * sin) / (Math.abs(bw.sx) > 1e-4 ? bw.sx : 1);
      const ly = (dx * sin + dy * cos) / (Math.abs(bw.sy) > 1e-4 ? bw.sy : 1);
      if (hb.type === "poly" && Array.isArray(hb.verts) && hb.verts.length >= 3) {
        let inside = false;
        const vs = hb.verts;
        for (let i = 0, j = vs.length - 1; i < vs.length; j = i++) {
          const xi = Number(vs[i][0]) || 0, yi = Number(vs[i][1]) || 0;
          const xj = Number(vs[j][0]) || 0, yj = Number(vs[j][1]) || 0;
          if (((yi > ly) !== (yj > ly)) && (lx < (xj - xi) * (ly - yi) / ((yj - yi) || 1e-9) + xi)) {
            inside = !inside;
          }
        }
        if (inside) hits.push(hb.name);
      } else {
        const ox = Number(hb.ox) || 0, oy = Number(hb.oy) || 0;
        const hw = (Number(hb.w) || 40) * 0.5, hh = (Number(hb.h) || 40) * 0.5;
        if (lx >= ox - hw && lx <= ox + hw && ly >= oy - hh && ly <= oy + hh) {
          hits.push(hb.name);
        }
      }
    }
    return hits;
  }

  /** 依舞台座標與事件類型派發狀態機 2.0 Hitbox 互動規則 */
  dispatchInteraction(eventType, stageX, stageY) {
    const sm = this._getSm();
    const rules = sm && Array.isArray(sm.interactions) ? sm.interactions : [];
    if (!rules.length) return [];
    const hitNames = new Set(this.hitTest(stageX, stageY));
    if (!hitNames.size) return [];
    const fired = [];
    for (const r of rules) {
      if (!r || r.event !== eventType || !hitNames.has(r.hitBox)) continue;
      if (r.action === "trigger") this.trigger(r.target);
      else if (r.action === "setBool") this.setInput(r.target, !!r.value);
      else if (r.action === "setNumber") this.setInput(r.target, Number(r.value) || 0);
      else if (r.action === "expression") this._activeExpression = r.target;
      const detail = { hitBox: r.hitBox, event: r.event, action: r.action, target: r.target, value: r.value };
      fired.push(detail);
      if (this.onInteraction) this.onInteraction(detail);
    }
    return fired;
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

  _worldUpOf(id, pose) { return this._computeWorldUp(id, pose, new Map()); }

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
    if (!b?.parent) { p.x = wx; p.y = wy; return; }
    const loc = txPt(invertMat(this._worldUpOf(b.parent, pose).m), wx, wy);
    p.x = loc.x; p.y = loc.y;
  }

  _applyConstraints(pose, dt) {
    // IK
    for (const c of (this.data.ik || [])) {
      if (!c || c.enabled === false || !pose.has(c.bone) || !pose.has(c.target)) continue;
      const mix = clamp(Number(c.mix ?? 1), 0, 1);
      if (mix <= 0.001) continue;
      const target = this._worldUpOf(c.target, pose);
      if (Number(c.chain) >= 1) {
        const lower = c.bone;
        const upper = this.bonesById.get(lower)?.parent;
        if (!upper || !pose.has(upper)) continue;
        const wu = this._worldUpOf(upper, pose);
        const wl = this._worldUpOf(lower, pose);
        const lenL = Math.max(1, Number(this.bonesById.get(lower)?.len) || 40);
        const rl = wl.rot * DEG2RAD;
        const l1 = Math.hypot(wl.x - wu.x, wl.y - wu.y) || 1;
        const l2 = Math.hypot(Math.sin(rl) * lenL * wl.sy, -Math.cos(rl) * lenL * wl.sy) || 1;
        const solved = solveTwoBone(l1, l2, target.x - wu.x, target.y - wu.y, Number(c.bend) < 0 ? -1 : 1, Number(c.softness) || 0);
        if (!solved) continue;
        const curU = this._worldUpOf(upper, pose).rot;
        this._setWorldRotUp(upper, pose, curU + shortestDeg(curU, solved[0] * RAD2DEG + 90) * mix);
        const curL = this._worldUpOf(lower, pose).rot;
        this._setWorldRotUp(lower, pose, curL + shortestDeg(curL, solved[1] * RAD2DEG + 90) * mix);
      } else {
        const w = this._worldUpOf(c.bone, pose);
        const want = Math.atan2(target.y - w.y, target.x - w.x) * RAD2DEG + 90;
        this._setWorldRotUp(c.bone, pose, w.rot + shortestDeg(w.rot, want) * mix);
      }
    }
    // Transform
    for (const c of (this.chibi.transformCs || [])) {
      if (!c || c.enabled === false || !pose.has(c.bone) || !pose.has(c.target)) continue;
      const mix = Number(c.mix ?? 1);
      const mr = Number(c.mixRotate ?? (c.copyRotate === false ? 0 : mix));
      const mx = Number(c.mixX ?? 0);
      const my = Number(c.mixY ?? 0);
      const msc = Number(c.mixScale ?? (c.copyScale === false ? 0 : mix));
      const src = this._worldUpOf(c.target, pose);
      if (mr > 0.001) {
        const dst = this._worldUpOf(c.bone, pose);
        this._setWorldRotUp(c.bone, pose, dst.rot + shortestDeg(dst.rot, src.rot) * mr);
      }
      if (msc > 0.001) {
        const tp = pose.get(c.target), bp = pose.get(c.bone);
        bp.sx = lerp(bp.sx, tp.sx, msc);
        bp.sy = lerp(bp.sy, tp.sy, msc);
      }
      if (mx > 0.001 || my > 0.001) {
        const cur = this._worldUpOf(c.bone, pose);
        this._setWorldPosUp(c.bone, pose, mx > 0.001 ? cur.x + (src.x - cur.x) * mx : cur.x, my > 0.001 ? cur.y + (src.y - cur.y) * my : cur.y);
      }
    }
    // Physics 彈簧
    (this.chibi.physics || []).forEach((src, index) => {
      if (!src || !src.enabled || !src.bone || !pose.has(src.bone)) return;
      const mix = Number(src.mix ?? 1);
      if (mix <= 0) return;
      const fk = this._worldUpOf(src.bone, pose);
      let st = this.physStates[index];
      if (!st) {
        st = { ux: fk.x, uy: fk.y, xOff: 0, yOff: 0, rOff: 0, xVel: 0, yVel: 0, rVel: 0, rem: 0 };
        this.physStates[index] = st;
      }
      const inertia = Number(src.inertia) || 0;
      const strength = Number(src.strength) || 0;
      const damping = clamp(Number(src.damping) || 0.85, 0, 0.98);
      const mass = Math.max(0.05, Number(src.mass) || 1);
      const wind = Number(src.wind) || 0;
      const gravity = -(Number(src.gravity) || 0);
      const step = 1 / Math.max(1, Number(src.fps) || 60);
      const wx = Number(src.x) || 0, wy = Number(src.y) || 0, wr = Number(src.rotate) || 0;
      if (wx > 0) { st.xOff += clamp((st.ux - fk.x) * inertia, -80, 80); st.ux = fk.x; }
      if (wy > 0) { st.yOff += clamp((st.uy - fk.y) * inertia, -80, 80); st.uy = fk.y; }
      st.rem = Math.min(0.25, st.rem + Math.max(0, dt));
      const damp = Math.pow(damping, 60 * step);
      const m = (1 / mass) * step;
      while (st.rem >= step) {
        if (wx > 0) { st.xVel += (wind - st.xOff * strength) * m; st.xOff += st.xVel * step; st.xVel *= damp; }
        if (wy > 0) { st.yVel += (gravity - st.yOff * strength) * m; st.yOff += st.yVel * step; st.yVel *= damp; }
        if (wr > 0) { st.rVel -= st.rOff * strength * m; st.rOff += st.rVel * step; st.rVel *= damp; }
        st.rem -= step;
      }
      this._setWorldPosUp(src.bone, pose, fk.x + st.xOff * mix * wx, fk.y + st.yOff * mix * wy);
      this._setWorldRotUp(src.bone, pose, fk.rot + st.rOff * mix * wr);
    });
  }

  _resolveRegion(slotId, attachName, isMesh) {
    const regions = this.data.atlas?.regions;
    if (!regions) return null;
    const skins = this.data.skins || {};
    const skinOrder = [this.skin, "default", ...Object.keys(skins)].filter((v, i, a) => v && a.indexOf(v) === i);
    let mapped = null;
    for (const sk of skinOrder) {
      const slotAt = skins[sk]?.[slotId];
      if (!slotAt) continue;
      if (slotAt[attachName]) { mapped = slotAt[attachName]; break; }
    }
    const candidates = [mapped, attachName, `${attachName}.png`, isMesh ? slotId : null, isMesh ? `${slotId}.png` : null].filter(Boolean);
    for (const key of candidates) {
      if (regions[key]) return { key, ...regions[key] };
    }
    return null;
  }

  _resolveImage(region, slotId, attachName) {
    if (region) {
      const pIdx = Number(region.page) || 0;
      const pName = this.data.atlas?.pages?.[pIdx]?.image || this.data.atlas?.image || "character.png";
      return this.images[pName] || this.images["character.png"] || Object.values(this.images)[0] || null;
    }
    return this.images[attachName] || this.images[`${attachName}.png`] || this.images[slotId] || this.images[`${slotId}.png`] || this.images["character.png"] || null;
  }

  step(deltaSec) {
    const dt = Math.max(0, Number(deltaSec) || 0) * this.speed;
    const clip = this.data.animations?.[this.anim];
    const prevT = this.time;
    if (clip) {
      const dur = Math.max(1e-4, clip.duration || 1);
      this.time += dt;
      if (this.time >= dur) {
        if (this.onComplete) this.onComplete(this.anim);
        const transitioned = this._evalTransitions(null, true);
        if (!transitioned) {
          if (this.loop) {
            this.time %= dur;
            this._lastEventTime = -1;
          } else {
            this.time = dur;
          }
        }
      }
      // 派發本步跨過的幀事件（相容 [t, { name, string, int, float }]、[t, "name", data] 與物件格式）
      if (this.onEvent && Array.isArray(clip.events)) {
        for (const ev of clip.events) {
          const et = Array.isArray(ev) ? Number(ev[0]) : Number(ev?.time || 0);
          if (et > this._lastEventTime && et <= this.time + 1e-6 && et >= prevT - 1e-6) {
            if (Array.isArray(ev)) {
              const payload = ev[1];
              if (payload && typeof payload === "object") {
                this.onEvent({
                  time: et,
                  ...payload,
                  name: String(payload.name || ""),
                  data: payload.string ?? payload.int ?? payload.float ?? ev[2],
                });
              } else {
                this.onEvent({ time: et, name: String(payload || ""), data: ev[2] });
              }
            } else if (ev && typeof ev === "object") {
              this.onEvent({ ...ev, time: et, name: String(ev.name || "") });
            }
          }
        }
        this._lastEventTime = this.time;
      }
    }
    if (this.prevAnim && this.mixDuration > 0) {
      const pDur = this.data.animations?.[this.prevAnim]?.duration || 1;
      this.prevTime = (this.prevTime + dt) % Math.max(1e-4, pDur);
      this.mixElapsed += dt;
      if (this.mixElapsed >= this.mixDuration) {
        this.prevAnim = "";
        this.mixDuration = 0;
      }
    }

    let pose = this._samplePoseForClip(this.anim, this.time);
    // 狀態機 2.0：1D Blend Tree 連續線性權重混合
    const smNow = this._getSm();
    const curSt = smNow && Array.isArray(smNow.states) ? smNow.states.find((s) => s && s.name === this._smState) : null;
    if (curSt && curSt.blend && curSt.blend.input && Array.isArray(curSt.blend.clips) && curSt.blend.clips.length >= 2) {
      const val = Number(this._smInputs[curSt.blend.input]) || 0;
      const pts = curSt.blend.clips;
      let aPt = pts[0], bPt = pts[pts.length - 1], w = 0;
      if (val <= pts[0].threshold) {
        aPt = bPt = pts[0]; w = 0;
      } else if (val >= pts[pts.length - 1].threshold) {
        aPt = bPt = pts[pts.length - 1]; w = 0;
      } else {
        for (let i = 0; i < pts.length - 1; i++) {
          if (val >= pts[i].threshold && val <= pts[i + 1].threshold) {
            aPt = pts[i]; bPt = pts[i + 1];
            const span = bPt.threshold - aPt.threshold;
            w = span > 1e-6 ? clamp((val - aPt.threshold) / span, 0, 1) : 0;
            break;
          }
        }
      }
      if (this.data.animations?.[aPt.anim]) {
        const dA = Math.max(1e-4, this.data.animations[aPt.anim].duration || 1);
        pose = this._samplePoseForClip(aPt.anim, this.time % dA);
        if (w > 1e-4 && bPt.anim !== aPt.anim && this.data.animations?.[bPt.anim]) {
          const dB = Math.max(1e-4, this.data.animations[bPt.anim].duration || 1);
          const poseB = this._samplePoseForClip(bPt.anim, this.time % dB);
          for (const [id, p] of pose.entries()) {
            const q = poseB.get(id);
            if (!q) continue;
            p.x = lerp(p.x, q.x, w);
            p.y = lerp(p.y, q.y, w);
            p.rot = p.rot + shortestDeg(p.rot, q.rot) * w;
            p.sx = lerp(p.sx, q.sx, w);
            p.sy = lerp(p.sy, q.sy, w);
            p.shear = p.shear + shortestDeg(p.shear, q.shear) * w;
          }
        }
      }
    }
    if (this.prevAnim && this.mixDuration > 0 && this.data.animations?.[this.prevAnim]) {
      const fp = this._samplePoseForClip(this.prevAnim, this.prevTime);
      const a = clamp(this.mixElapsed / this.mixDuration, 0, 1);
      for (const [id, p] of pose.entries()) {
        const f = fp.get(id);
        if (!f) continue;
        p.x = lerp(f.x, p.x, a);
        p.y = lerp(f.y, p.y, a);
        p.rot = f.rot + shortestDeg(f.rot, p.rot) * a;
        p.sx = lerp(f.sx, p.sx, a);
        p.sy = lerp(f.sy, p.sy, a);
        p.shear = f.shear + shortestDeg(f.shear, p.shear) * a;
      }
    }
    this._applyConstraints(pose, dt);
    this._lastPose = pose;
    const worldUp = new Map();
    for (const b of this.boneOrder) this._computeWorldUp(b.id, pose, worldUp);
    this._lastWorldUp = worldUp;

    // 繪製順序：order 為前→後（z 小在最前），實際繪製必須反轉為後→前（先畫背景、最後畫前景）
    let order = this.baseDrawOrder.slice();
    const doTrack = clip?.drawOrder;
    if (Array.isArray(doTrack) && doTrack.length) {
      let hit = null;
      for (const row of doTrack) {
        const tm = Array.isArray(row) ? row[0] : Number(row?.time || 0);
        if (tm <= this.time + 1e-6) hit = Array.isArray(row) ? row[1] : row;
      }
      if (Array.isArray(hit)) order = hit.slice();
    }
    const paintOrder = order.slice().reverse();

    const slotTracks = clip?.slots || {};
    const sequences = this.chibi.sequences || {};
    const scalesTable = this.data.attScale || {};
    const drawList = [];

    for (const id of paintOrder) {
      const slot = this.slotsById.get(id);
      if (!slot) continue;
      const tr = slotTracks[id];
      let vis = slot.vis !== false;
      let alpha = slot.alpha ?? 1;
      let attach = slot.attach != null ? slot.attach : slot.id;
      if (tr) {
        if (tr.vis?.length) vis = !!holdStepTrack(tr.vis, this.time, vis ? 1 : 0);
        if (tr.attach?.length) attach = holdStepTrack(tr.attach, this.time, attach);
        if (tr.color?.length) {
          const rgba = sampleColorTrack(tr.color, this.time, 4, [1, 1, 1, alpha]);
          if (Number.isFinite(rgba[3])) alpha = rgba[3];
        }
      }
      const seqSpec = sequences[id]?.[attach];
      if (seqSpec && Array.isArray(seqSpec.frames) && seqSpec.frames.length) {
        attach = seqSpec.frames[sequenceFrameIndex(seqSpec, this.time)] || attach;
      }
      if (!vis || !attach || alpha <= 0.001) continue;

      const meshDef = this.meshes[id];
      const region = this._resolveRegion(id, attach, !!meshDef);
      const img = this._resolveImage(region, id, attach);
      const wUp = worldUp.get(slot.bone) || decomposeMat(fromTRSS(0, 0, 0, 1, 1, 0));

      if (meshDef && Array.isArray(meshDef.verts) && meshDef.verts.length) {
        const defTrack = clip?.deform?.[id];
        const rawDef = Array.isArray(defTrack)
          ? interpTrack(defTrack, this.time, meshDef.verts.length * 2, new Array(meshDef.verts.length * 2).fill(0), "linear", false)
          : null;
        const perVertDef = defTrack && !Array.isArray(defTrack) && typeof defTrack === "object" ? defTrack : null;
        const pts = [];
        for (let i = 0; i < meshDef.verts.length; i++) {
          const v = meshDef.verts[i];
          let dx = rawDef ? (rawDef[i * 2] || 0) : 0;
          let dy = rawDef ? (rawDef[i * 2 + 1] || 0) : 0;
          if (perVertDef && Array.isArray(perVertDef[String(i)])) {
            const dv = interpTrack(perVertDef[String(i)], this.time, 2, [0, 0], "linear", false);
            dx = dv[0] || 0;
            dy = dv[1] || 0;
          }
          let wx = 0, wy = 0;
          if (v.weights && v.weights.length) {
            for (const wt of v.weights) {
              const bw = worldUp.get(wt.bone) || wUp;
              const bp = v.bind?.[wt.bone] || { x: v.x, y: v.y };
              const tp = txPt(bw.m, bp.x + dx, bp.y + dy);
              wx += tp.x * wt.w;
              wy += tp.y * wt.w;
            }
          } else {
            const tp = txPt(wUp.m, (v.x || 0) + dx, (v.y || 0) + dy);
            wx = tp.x; wy = tp.y;
          }
          pts.push([wx, -wy]);
        }
        drawList.push({ kind: "mesh", id, slot, meshDef, pts, region, img, alpha, blend: slot.blend });
      } else {
        const aSc = scalesTable[this.skin]?.[id]?.[attach] || scalesTable.default?.[id]?.[attach];
        const scX = aSc?.x != null ? Number(aSc.x) : (slot.asx ?? 1);
        const scY = aSc?.y != null ? Number(aSc.y) : (slot.asy ?? 1);
        const locUp = txPt(wUp.m, slot.ax || 0, -(slot.ay || 0));
        drawList.push({
          kind: "sprite",
          id, slot, region, img, alpha, blend: slot.blend,
          x: locUp.x,
          y: -locUp.y,
          rot: (-(slot.inheritRot === false ? 0 : wUp.rot) + (slot.arot || 0)) * DEG2RAD,
          sx: (wUp.sx || 1) * (slot.scale || 1) * scX,
          sy: (wUp.sy || 1) * (slot.scale || 1) * scY,
        });
      }
    }
    this._lastDrawList = drawList;
    return drawList;
  }

  /**
   * 將目前解算好之角色姿勢繪製至 2D Canvas Context。
   */
  render(ctx, width, height, opts = {}) {
    const bg = opts.background || "transparent";
    ctx.clearRect(0, 0, width, height);
    if (bg && bg !== "transparent") {
      ctx.fillStyle = bg;
      ctx.fillRect(0, 0, width, height);
    }
    const stageW = Number(this.data.stage?.w) || 520;
    const stageH = Number(this.data.stage?.h) || 640;
    const scale = Math.min(width / stageW, height / stageH) * (Number(opts.zoom) || 0.9);
    const ox = width * 0.5;
    const oy = height * 0.84;

    ctx.save();
    ctx.translate(ox, oy);
    ctx.scale(scale, scale);

    for (const item of this._lastDrawList) {
      if (!item.img) continue;
      ctx.save();
      ctx.globalAlpha = clamp(item.alpha, 0, 1);
      ctx.globalCompositeOperation = mapCompositeOp(item.blend);

      if (item.kind === "mesh") {
        const rx = item.region ? (item.region.x - (item.region.ox || 0)) : 0;
        const ry = item.region ? (item.region.y - (item.region.oy || 0)) : 0;
        const tris = item.meshDef.tris || [];
        const verts = item.meshDef.verts || [];
        for (let t = 0; t + 2 < tris.length; t += 3) {
          const i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
          const p0 = item.pts[i0], p1 = item.pts[i1], p2 = item.pts[i2];
          const v0 = verts[i0], v1 = verts[i1], v2 = verts[i2];
          if (!p0 || !p1 || !p2 || !v0 || !v1 || !v2) continue;
          drawTexturedTriangle(
            ctx, item.img,
            p0[0], p0[1], p1[0], p1[1], p2[0], p2[1],
            rx + (v0.u || 0), ry + (v0.v || 0),
            rx + (v1.u || 0), ry + (v1.v || 0),
            rx + (v2.u || 0), ry + (v2.v || 0)
          );
        }
      } else {
        const reg = item.region;
        const sw = reg ? reg.w : (item.img.naturalWidth || item.img.width || 64);
        const sh = reg ? reg.h : (item.img.naturalHeight || item.img.height || 64);
        const sx0 = reg ? reg.x : 0;
        const sy0 = reg ? reg.y : 0;
        const fw = Math.max(1e-9, reg?.fw || item.slot.w || sw);
        const fh = Math.max(1e-9, reg?.fh || item.slot.h || sh);
        const slotW = Number(item.slot.w) > 0 ? Number(item.slot.w) : fw;
        const slotH = Number(item.slot.h) > 0 ? Number(item.slot.h) : fh;
        const kx = slotW / fw;
        const ky = slotH / fh;
        const oxP = (item.slot.ox ?? 0.5) * slotW;
        const oyP = (item.slot.oy ?? 0.5) * slotH;
        ctx.translate(item.x, item.y);
        ctx.rotate(item.rot);
        ctx.scale(item.sx, item.sy);
        ctx.drawImage(item.img, sx0, sy0, sw, sh, (reg?.ox || 0) * kx - oxP, (reg?.oy || 0) * ky - oyP, sw * kx, sh * ky);
      }
      ctx.restore();
    }
    ctx.restore();
  }
}

function loadImg(url) {
  return new Promise((resolve, reject) => {
    const img = new Image();
    img.crossOrigin = "anonymous";
    img.onload = () => resolve(img);
    img.onerror = () => reject(new Error("圖片載入失敗: " + url));
    img.src = url;
  });
}

/**
 * 標準 `<chibi-player>` Web Component。
 */
export class ChibiPlayerElement extends (typeof HTMLElement !== "undefined" ? HTMLElement : class {}) {
  static get observedAttributes() {
    return ["src", "atlas", "anim", "skin", "autoplay", "loop", "speed", "background", "interactive"];
  }

  constructor() {
    super();
    this._runtime = null;
    this._raf = 0;
    this._lastTs = 0;
    this._playing = false;
    this._loadToken = 0;
    if (typeof this.attachShadow === "function") {
      const shadow = this.attachShadow({ mode: "open" });
      shadow.innerHTML = `<style>:host{display:inline-block;position:relative;width:360px;height:440px;contain:content;}canvas{width:100%;height:100%;display:block;}</style><canvas part="canvas"></canvas>`;
      this._canvas = shadow.querySelector("canvas");
      this._ctx = this._canvas.getContext("2d");
      const toStage = (ev) => {
        const rect = this._canvas.getBoundingClientRect();
        const cx = ev.clientX - rect.left;
        const cy = ev.clientY - rect.top;
        const nx = (cx / Math.max(1, rect.width)) * 2 - 1;
        const ny = (cy / Math.max(1, rect.height)) * 2 - 1;
        return { cx, cy, nx, ny, stageX: nx * 160, stageY: -ny * 200 };
      };
      this._canvas.addEventListener("pointermove", (ev) => {
        if (!this.hasAttribute("interactive") || !this._runtime) return;
        const pt = toStage(ev);
        this._runtime.setPointerLook(pt.nx, pt.ny);
        this._runtime.dispatchInteraction("hover", pt.stageX, pt.stageY);
      });
      this._canvas.addEventListener("pointerdown", (ev) => {
        if (!this.hasAttribute("interactive") || !this._runtime) return;
        const pt = toStage(ev);
        this._runtime.dispatchInteraction("down", pt.stageX, pt.stageY);
      });
      this._canvas.addEventListener("pointerup", (ev) => {
        if (!this.hasAttribute("interactive") || !this._runtime) return;
        const pt = toStage(ev);
        this._runtime.dispatchInteraction("up", pt.stageX, pt.stageY);
      });
      this._canvas.addEventListener("click", (ev) => {
        if (!this.hasAttribute("interactive")) return;
        const pt = toStage(ev);
        const fired = this._runtime ? this._runtime.dispatchInteraction("click", pt.stageX, pt.stageY) : [];
        this.dispatchEvent(new CustomEvent("chibi-click", {
          bubbles: true,
          composed: true,
          detail: { x: pt.cx, y: pt.cy, anim: this._runtime?.anim || "", interactions: fired }
        }));
      });
    }
  }

  connectedCallback() {
    this._resize();
    if (typeof ResizeObserver !== "undefined" && this._canvas) {
      this._ro = new ResizeObserver(() => this._resize());
      this._ro.observe(this);
    }
    if (this.getAttribute("src")) this._loadSrc(this.getAttribute("src"));
  }

  disconnectedCallback() {
    this.pause();
    if (this._ro) { this._ro.disconnect(); this._ro = null; }
  }

  attributeChangedCallback(name, oldVal, newVal) {
    if (oldVal === newVal) return;
    if (name === "src" && newVal) this._loadSrc(newVal);
    else if (name === "anim" && this._runtime && newVal) this.play(newVal, { mix: 0.15 });
    else if (name === "skin" && this._runtime && newVal) this.setSkin(newVal);
    else if (name === "loop" && this._runtime) this._runtime.loop = newVal !== "false" && newVal !== null;
    else if (name === "speed" && this._runtime) this._runtime.speed = Number(newVal) || 1;
  }

  _resize() {
    if (!this._canvas) return;
    const dpr = Math.min(2, window.devicePixelRatio || 1);
    const w = Math.max(1, Math.round((this.clientWidth || 360) * dpr));
    const h = Math.max(1, Math.round((this.clientHeight || 440) * dpr));
    if (this._canvas.width !== w || this._canvas.height !== h) {
      this._canvas.width = w;
      this._canvas.height = h;
    }
  }

  async _loadSrc(src) {
    const token = ++this._loadToken;
    try {
      const res = await fetch(src);
      if (!res.ok) throw new Error(`HTTP ${res.status}`);
      const data = await res.json();
      if (token !== this._loadToken) return;
      const base = new URL(src, location.href);
      const images = {};
      const atlasAttr = this.getAttribute("atlas");
      const pageList = data.atlas?.pages?.map((p) => p.image) || [data.atlas?.image || "character.png"];
      for (const pg of pageList) {
        const url = atlasAttr && pageList.length === 1 ? atlasAttr : new URL(pg, base).href;
        try { images[pg] = await loadImg(url); } catch (_) { /* 單頁缺圖時容錯 */ }
      }
      if (token !== this._loadToken) return;
      this._runtime = new ChibiCanvasRuntime(data, images, {
        onEvent: (ev) => this.dispatchEvent(new CustomEvent("chibi-event", { bubbles: true, composed: true, detail: ev })),
        onComplete: (anim) => this.dispatchEvent(new CustomEvent("chibi-complete", { bubbles: true, composed: true, detail: { anim } })),
        onStateChange: (detail) => this.dispatchEvent(new CustomEvent("chibi-state", { bubbles: true, composed: true, detail })),
        onInteraction: (detail) => this.dispatchEvent(new CustomEvent("chibi-interaction", { bubbles: true, composed: true, detail })),
      });
      this._runtime.loop = this.getAttribute("loop") !== "false";
      this._runtime.speed = Number(this.getAttribute("speed")) || 1;
      if (this.getAttribute("skin")) this._runtime.setSkin(this.getAttribute("skin"));
      if (this.getAttribute("anim")) this._runtime.play(this.getAttribute("anim"), { loop: this._runtime.loop });
      this._runtime.step(0);
      this._drawNow();
      this.dispatchEvent(new CustomEvent("chibi-ready", {
        bubbles: true,
        composed: true,
        detail: { animations: this.getAnimations(), skins: this.getSkins() }
      }));
      if (this.hasAttribute("autoplay")) this.resume();
    } catch (err) {
      this.dispatchEvent(new CustomEvent("chibi-error", { bubbles: true, composed: true, detail: { message: String(err) } }));
    }
  }

  _drawNow() {
    if (!this._runtime || !this._ctx || !this._canvas) return;
    this._runtime.render(this._ctx, this._canvas.width, this._canvas.height, {
      background: this.getAttribute("background") || "transparent"
    });
  }

  _tick = (ts) => {
    if (!this._playing) return;
    const dt = this._lastTs ? Math.min(0.1, (ts - this._lastTs) / 1000) : 0;
    this._lastTs = ts;
    if (this._runtime) {
      this._runtime.step(dt);
      this._drawNow();
    }
    this._raf = requestAnimationFrame(this._tick);
  };

  play(anim, opts) {
    if (!this._runtime) return false;
    const ok = this._runtime.play(anim, opts);
    this.resume();
    return ok;
  }
  pause() {
    this._playing = false;
    if (this._raf) { cancelAnimationFrame(this._raf); this._raf = 0; }
  }
  resume() {
    if (this._playing) return;
    this._playing = true;
    this._lastTs = 0;
    this._raf = requestAnimationFrame(this._tick);
  }
  seek(sec) { if (this._runtime) { this._runtime.seek(sec); this._drawNow(); } }
  setSkin(name) { if (this._runtime) { this._runtime.setSkin(name); this._runtime.step(0); this._drawNow(); } }
  setSpeed(v) { if (this._runtime) { this._runtime.speed = Number(v) || 1; } }
  trigger(name) { return this._runtime ? this._runtime.trigger(name) : false; }
  fire(name) { return this.trigger(name); }
  setInput(name, value) { return this._runtime ? this._runtime.setInput(name, value) : false; }
  getInput(name) { return this._runtime ? this._runtime.getInput(name) : undefined; }
  hitTest(stageX, stageY) { return this._runtime ? this._runtime.hitTest(stageX, stageY) : []; }
  getAnimations() { return this._runtime ? this._runtime.getAnimations() : []; }
  getSkins() { return this._runtime ? this._runtime.getSkins() : []; }
}

if (typeof customElements !== "undefined" && !customElements.get("chibi-player")) {
  customElements.define("chibi-player", ChibiPlayerElement);
}
