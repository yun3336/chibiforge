using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

/// <summary>Original chibi bone sprite player. MIT.</summary>
[DisallowMultipleComponent]
public class ChibiPlayer : MonoBehaviour
{
    [SerializeField] TextAsset dataAsset;
    [SerializeField] Texture2D atlasTex;
    /// <summary>All atlas pages in order: character.png, character_2.png, ... (empty: atlasTex only).</summary>
    [SerializeField] Texture2D[] atlasPages;
    [SerializeField] Sprite[] sprites;
    [SerializeField] string startAnim = "idle";
    [SerializeField] bool playOnStart = true;
    [SerializeField] bool ownRuntime = true;
    [SerializeField] bool ikOn = true;
    [SerializeField] bool physicsOn = true;
    [SerializeField] bool fxOn = true;

    [Serializable] class NamedSprite { public string id; public Sprite sprite; }

    Dictionary<string, Transform> _bones = new Dictionary<string, Transform>();
    Dictionary<string, SpriteRenderer> _slots = new Dictionary<string, SpriteRenderer>();
    Dictionary<string, MeshFilter> _meshes = new Dictionary<string, MeshFilter>();
    Dictionary<string, Sprite> _spr = new Dictionary<string, Sprite>();
    ChibiData _data;
    string _anim;
    float _time;
    bool _useClipRanges;
    Dictionary<string, List<AnimTable.ClipRange>> _clipWindow = new Dictionary<string, List<AnimTable.ClipRange>>();
    void SetClipWindow(Dictionary<string, List<AnimTable.ClipRange>> map, bool on)
    {
        _useClipRanges = on;
        _clipWindow = map ?? new Dictionary<string, List<AnimTable.ClipRange>>();
    }
    List<Vector2> RangeContour(Dictionary<string, Aff> aff, AnimTable.ClipRange range)
    {
        if (range == null || range.verts == null || range.verts.Count < 3) return null;
        Aff cm;
        var bone = string.IsNullOrEmpty(range.bone) ? "root" : range.bone;
        if (!aff.TryGetValue(bone, out cm)) return null;
        var pts = new List<Vector2>();
        // chibi.clipCs verts are already engine space (y up) in the export.
        foreach (var v in range.verts) pts.Add(AffPoint(cm, v.x, v.y));
        return pts.Count >= 3 ? pts : null;
    }
    bool _playing = true;
    bool _loop = true;
    bool _completed;
    string _smState = "";
    string _smPrev = "";
    string _smFromAnim = "";
    Dictionary<string, BoneLocal> _smFromPose;
    float _smFromTime, _smMixT, _smMixDur;
    Dictionary<string, BoneLocal> _rest = new Dictionary<string, BoneLocal>();
    List<PhysRun> _phys = new List<PhysRun>();
    List<FxP> _fx = new List<FxP>();
    Dictionary<string, float> _fxAcc = new Dictionary<string, float>();
    Dictionary<string, bool> _fxWas = new Dictionary<string, bool>();
    Mesh _fxQuad;
    Material _fxMat;
    class FxP
    {
        public float x, y, vx, vy, life, max, size, size1, a0, a1, g, drag, pathFrom, pathTo;
        public string color, pathMode, pathRef;
    }
    struct Aff { public float a, b, c, d, tx, ty; }
    struct BoneLocal { public float x, y, rot, sx, sy, shear, len; public string parent, transform; public bool inheritRot, inheritScale; }
    Dictionary<string, Mesh> _basis = new Dictionary<string, Mesh>();
    public Dictionary<string, Color> baseSlotColor = new Dictionary<string, Color>();
    public Dictionary<string, bool> baseSlotVis = new Dictionary<string, bool>();
    public Dictionary<string, string> baseSlotAttach = new Dictionary<string, string>();
    Dictionary<string, MeshFilter> _quads = new Dictionary<string, MeshFilter>();
    Dictionary<string, Vector2[]> _quadUv = new Dictionary<string, Vector2[]>();
    // Part of the image box a trimmed region covers: left, bottom, right, top (0..1).
    Dictionary<string, Vector4> _quadTrim = new Dictionary<string, Vector4>();
    Dictionary<string, string> _meshAttach = new Dictionary<string, string>();
    Dictionary<string, string> _imageOverride = new Dictionary<string, string>();
    class PhysRun
    {
        public bool init;
        public float ux, uy, xOffset, yOffset, rotateOffset, xVelocity, yVelocity, rotateVelocity, remaining;
    }
    class IkDef
    {
        public string name, bone, target, parent, refName;
        public float mix = 1f, bend = 1f, chain;
    }

    [Serializable] public class BoneDef {
        public string name, parent, transform;
        public float x, y, rot, sx, sy, shear, len;
        public bool inheritRot = true, inheritScale = true;
    }
    [Serializable] public class SlotDef {
        public string id, bone, sprite, attach, color, dark, blend, clip, clipBone;
        public float w, h, ox, oy, ax, ay, asx, asy, arot, alpha, scale;
        public bool vis; public int z;
        public bool inheritRot = true;
    }
    [Serializable] public class ChibiData {
        public int fps, frames;
        public float scale;
        public BoneDef[] bones;
        public SlotDef[] slots;
        public string rawJson;
    }

    void Awake()
    {
        if (sprites != null)
            foreach (var s in sprites)
                if (s) _spr[s.name] = s;
        if (dataAsset) Build(dataAsset.text);
        if (_wrapper != null && _wrapper.chibi != null)
        {
            var outfit = AnimTable.Str(_wrapper.chibi, "outfitActive", "");
            if (!string.IsNullOrEmpty(outfit)) SetOutfit(outfit);
            var expr = AnimTable.Str(_wrapper.chibi, "exprActive", "");
            if (!string.IsNullOrEmpty(expr)) SetExpr(expr);
        }
        if (playOnStart) Play(startAnim);
        if (_wrapper != null && _wrapper.sm != null)
        {
            var def = AnimTable.Str(_wrapper.sm, "default", "");
            if (!string.IsNullOrEmpty(def)) SetState(def);
        }
    }

    float _stepDt;
    int _fxA;
    bool _fxSeeded;
    public void SetFxSeed(int seed)
    {
        _fxA = seed;
        _fxSeeded = true;
        _fx.Clear();
        _fxAcc.Clear();
    }
    float FxRand()
    {
        if (!_fxSeeded) return UnityEngine.Random.value;
        unchecked
        {
            _fxA = (int)(_fxA + 0x6D2B79F5);
            int t = (int)((uint)(_fxA ^ (int)((uint)_fxA >> 15)) * (uint)(1 | _fxA));
            int mixed = (int)((uint)(t ^ (int)((uint)t >> 7)) * (uint)(61 | t));
            t = (t + mixed) ^ t;
            return ((uint)(t ^ (int)((uint)t >> 14))) / 4294967296f;
        }
    }
    void Update() { Advance(Time.deltaTime); }
    public void Advance(float dt)
    {
        if (_data == null || string.IsNullOrEmpty(_anim)) return;
        if (dt < 0f) return;
        if (dt == 0f) { _stepDt = 0f; UpdateDrive(0f); Sample(_anim, _time); return; }
        _stepDt = dt;
        AdvanceBlink(dt);
        UpdateDrive(dt);
        if (_playing)
        {
            if (_smMixDur > 0.001f)
            {
                _smMixT += dt;
                if (_smMixT >= _smMixDur) _smMixDur = 0;
            }
            _time += dt;
            var dur = AnimDuration(_anim);
            if (_loop && dur > 0 && _time >= dur) { _time = _time % dur; _evWrap = true; }
            else if (!_loop && dur > 0 && _time >= dur)
            {
                _time = dur;
                _playing = false;
                Sample(_anim, _time);
                _evFrom = _time;
                _evWrap = false;
                if (!_completed)
                {
                    _completed = true;
                    TrySmComplete();
                }
                return;
            }
        }
        Sample(_anim, _time);
        _evFrom = _time;
        _evWrap = false;
    }
    public void Seek(float t)
    {
        _time = Mathf.Max(0, t);
        _springs = null;
        _playing = false;
        _stepDt = 0f;
        _evWrap = false;
        UpdateDrive(0f);
        Sample(_anim, _time);
        _evFrom = _time;
    }
    public void Resume() { _playing = true; }

    public void Play(string name) { Play(name, true); }
    public void Play(string name, bool loop)
    {
        _anim = name;
        _time = 0;
        _springs = null;
        _playing = true;
        _loop = loop;
        _lastEv = -1;
        events.Clear();
        _phys.Clear();
        _stepDt = 0f;
        _evFrom = -1e-4f;
        _evWrap = false;
        _completed = false;
        _smMixDur = 0;
        if (_data != null)
        {
            Sample(_anim, _time);
            _evFrom = _time;
        }
    }
    public void PlayAnim(string name) { Play(name); }
    public void Pause() { _playing = false; _stepDt = 0f; }

    float AnimDuration(string name)
    {
        float d;
        if (_wrapper != null && _wrapper.durations.TryGetValue(name, out d) && d > 0.0001f) return d;
        var fps = _data != null && _data.fps > 0 ? _data.fps : 30;
        var frames = _data != null && _data.frames > 1 ? _data.frames - 1 : 1;
        return frames / (float)fps;
    }

    public void Trigger(string trigger)
    {
        if (_wrapper == null || _wrapper.sm == null) return;
        var trans = MatchTransition(_wrapper.sm, _smState, trigger, false);
        if (trans == null) return;
        GoTransition(trans);
    }

    public void SetState(string name)
    {
        SetState(name, 0f);
    }

    public void SetState(string name, float mixSec)
    {
        if (_wrapper == null || _wrapper.sm == null) return;
        var st = StateByName(_wrapper.sm, name);
        if (st == null) return;
        _smPrev = _smState;
        _smState = name;
        var anim = AnimTable.Str(st, "anim", name);
        var loop = !st.ContainsKey("loop") || Convert.ToBoolean(st["loop"]);
        Dictionary<string, BoneLocal> snap = null;
        if (mixSec > 0.001f && !string.IsNullOrEmpty(_anim) && _anim != anim)
            snap = _wrapper.SampleBlend(this, _anim, _time);
        Play(anim, loop);
        _smFromPose = null;
        _smFromAnim = "";
        if (snap != null)
        {
            _smFromPose = snap;
            _smMixT = 0;
            _smMixDur = mixSec;
        }
    }

    void TrySmComplete()
    {
        if (_wrapper == null || _wrapper.sm == null) return;
        var trans = MatchTransition(_wrapper.sm, _smState, "", true);
        if (trans == null) return;
        GoTransition(trans);
    }

    void GoTransition(Dictionary<string, object> trans)
    {
        var to = AnimTable.Str(trans, "to", "");
        if (string.IsNullOrEmpty(to))
            to = string.IsNullOrEmpty(_smPrev) ? AnimTable.Str(_wrapper.sm, "default", "") : _smPrev;
        SetState(to, AnimTable.F(trans, "mix", 0f));
    }

    static Dictionary<string, object> StateByName(Dictionary<string, object> sm, string name)
    {
        if (sm == null || !sm.ContainsKey("states")) return null;
        var list = sm["states"] as List<object>;
        if (list == null) return null;
        foreach (var row in list)
        {
            var d = row as Dictionary<string, object>;
            if (d != null && AnimTable.Str(d, "name", "") == name) return d;
        }
        return null;
    }

    static Dictionary<string, object> MatchTransition(Dictionary<string, object> sm, string from, string trigger, bool complete)
    {
        if (sm == null || !sm.ContainsKey("transitions")) return null;
        var list = sm["transitions"] as List<object>;
        if (list == null) return null;
        Dictionary<string, object> exact = null;
        Dictionary<string, object> star = null;
        foreach (var row in list)
        {
            var t = row as Dictionary<string, object>;
            if (t == null) continue;
            if (complete)
            {
                if (!t.ContainsKey("onComplete") || !Convert.ToBoolean(t["onComplete"])) continue;
                if (t.ContainsKey("trigger") && !string.IsNullOrEmpty(Convert.ToString(t["trigger"]))) continue;
            }
            else if (AnimTable.Str(t, "trigger", "") != trigger) continue;
            var fr = AnimTable.Str(t, "from", "");
            if (fr == from) exact = t;
            else if (fr == "*" && star == null) star = t;
        }
        return exact ?? star;
    }
    public event Action<string, int, float, string, bool> OnChibiEvent;
    int _lastEv = -1;
    float _evFrom = -1e-4f;
    bool _evWrap;

    public readonly List<string> events = new List<string>();
    public void FireEvent(string name, int iv, float fv, string sv, bool cancel)
    {
        events.Add(name);
        if (OnChibiEvent != null) OnChibiEvent(name, iv, fv, sv, cancel);
        if (fxOn && !string.IsNullOrEmpty(name)) BurstFxEvent(name, CopyRest());
    }

    MeshRenderer Visual(string id)
    {
        MeshFilter qf;
        if (_quads.TryGetValue(id, out qf) && qf) return qf.GetComponent<MeshRenderer>();
        MeshFilter mf;
        if (_meshes.TryGetValue(id, out mf) && mf) return mf.GetComponent<MeshRenderer>();
        return null;
    }

    public readonly List<string> baseOrder = new List<string>();
    public void ApplyOrder(List<string> order)
    {
        if (order == null) return;
        for (int i = 0; i < order.Count; i++)
        {
            var mr = Visual(order[i]);
            if (mr) mr.sortingOrder = order.Count - 1 - i;
        }
    }

    // Two-colour tint (Chibi/TwoColor): shadows move to the dark colour.
    public Dictionary<string, Color> baseSlotDark = new Dictionary<string, Color>();
    public void ApplySlotDark(string id, Color dark)
    {
        var mr = Visual(id);
        if (mr == null || mr.sharedMaterial == null || !mr.sharedMaterial.HasProperty("_Dark")) return;
        mr.sharedMaterial.SetColor("_Dark", dark);
    }
    Shader DarkShader(SlotDef s)
    {
        if (s.blend != null && s.blend != "normal" && s.blend != "") return null;
        var on = (!string.IsNullOrEmpty(s.dark) && s.dark.ToLowerInvariant() != "#000000") || (_wrapper != null && _wrapper.HasDarkTrack(s.id)) || OutfitDark(s.id);
        return on ? Shader.Find("Chibi/TwoColor") : null;
    }
    bool OutfitDark(string id)
    {
        var chibi = _wrapper != null ? _wrapper.chibi : null;
        var list = chibi != null && chibi.ContainsKey("outfits") ? chibi["outfits"] as List<object> : null;
        if (list == null) return false;
        foreach (var o in list)
        {
            var slots = AsDict(AsDict(o) != null && AsDict(o).ContainsKey("slots") ? AsDict(o)["slots"] : null);
            var spec = slots != null && slots.ContainsKey(id) ? AsDict(slots[id]) : null;
            if (spec != null && spec.ContainsKey("dark")) return true;
        }
        return false;
    }
    void InitDark(SlotDef s, Renderer r)
    {
        if (r == null || r.sharedMaterial == null || !r.sharedMaterial.HasProperty("_Dark")) return;
        Color d = Color.black;
        if (!string.IsNullOrEmpty(s.dark)) ColorUtility.TryParseHtmlString(s.dark, out d);
        d.a = 1f;
        r.sharedMaterial.SetColor("_Dark", d);
        baseSlotDark[s.id] = d;
    }

    /// <summary>Adds to the slot colour (rgb) and alpha, clamped to 0..1.</summary>
    public void AddSlotTint(string id, Vector4 delta)
    {
        var mr = Visual(id);
        if (mr == null || mr.sharedMaterial == null) return;
        var col = mr.sharedMaterial.color;
        col.r = Mathf.Clamp01(col.r + delta.x);
        col.g = Mathf.Clamp01(col.g + delta.y);
        col.b = Mathf.Clamp01(col.b + delta.z);
        col.a = Mathf.Clamp01(col.a + delta.w);
        mr.sharedMaterial.color = col;
    }

    /// <summary>Adds to the slot's dark colour (Chibi/TwoColor), clamped to 0..1.</summary>
    public void AddSlotDark(string id, Vector3 delta)
    {
        var mr = Visual(id);
        if (mr == null || mr.sharedMaterial == null || !mr.sharedMaterial.HasProperty("_Dark")) return;
        var d = mr.sharedMaterial.GetColor("_Dark");
        d.r = Mathf.Clamp01(d.r + delta.x);
        d.g = Mathf.Clamp01(d.g + delta.y);
        d.b = Mathf.Clamp01(d.b + delta.z);
        mr.sharedMaterial.SetColor("_Dark", d);
    }

    public void SetSlotActive(string id, bool on)
    {
        var mr = Visual(id);
        if (mr != null) mr.gameObject.SetActive(on);
    }

    public void AddSlotAlpha(string id, float delta)
    {
        var mr = Visual(id);
        if (mr == null || mr.sharedMaterial == null) return;
        var col = mr.sharedMaterial.color;
        col.a = Mathf.Clamp01(col.a + delta);
        mr.sharedMaterial.color = col;
    }

    // Whether the slot is drawn now (its visibility after skins, clips and overlays).
    public bool SlotShown(string id)
    {
        var mr = Visual(id);
        return mr != null && mr.gameObject.activeSelf;
    }

    public void ApplySlot(string id, bool vis, Color col)
    {
        var mr = Visual(id);
        if (mr == null) return;
        mr.gameObject.SetActive(vis);
        if (mr.sharedMaterial) mr.sharedMaterial.color = col;
    }

    public void SetSlotVisible(string id, bool on)
    {
        Color col = Color.white;
        SpriteRenderer sr;
        if (_slots.TryGetValue(id, out sr) && sr) col = sr.color;
        ApplySlot(id, on, col);
    }

    // Sequence attachments (chibi.sequences); see the Godot runtime.
    readonly Dictionary<string, string> _attachShown = new Dictionary<string, string>();
    internal HashSet<string> formAttached = new HashSet<string>();
    readonly Dictionary<string, string> _seqShown = new Dictionary<string, string>();
    readonly Dictionary<string, string> _seqFrom = new Dictionary<string, string>();
    static int SeqIndex(Dictionary<string, object> seq, int n, float t)
    {
        var start = Mathf.Clamp((int)AnimTable.F(seq, "start", 0f), 0, Mathf.Max(0, n - 1));
        var mode = AnimTable.Str(seq, "mode", "loop");
        if (n <= 1 || mode == "hold") return start;
        var step = Mathf.FloorToInt(Mathf.Max(0f, t) * AnimTable.F(seq, "fps", 12f) + 1e-6f) + start;
        if (mode == "once") return Mathf.Min(n - 1, step);
        if (mode == "pingpong")
        {
            var period = 2 * n - 2;
            var k = step % period;
            return k < n ? k : period - k;
        }
        return step % n;
    }
    public void ApplySequences(float t)
    {
        var chibi = _wrapper != null ? _wrapper.chibi : null;
        var seqs = chibi != null && chibi.ContainsKey("sequences") ? AsDict(chibi["sequences"]) : null;
        if (seqs == null) return;
        foreach (var kv in seqs)
        {
            var id = kv.Key;
            if (_imageOverride.ContainsKey(id)) continue;
            string shown;
            if (!_attachShown.TryGetValue(id, out shown)) shown = baseSlotAttach.ContainsKey(id) ? baseSlotAttach[id] : id;
            var logical = shown;
            string was;
            if (_seqShown.TryGetValue(id, out was) && was == shown) logical = _seqFrom[id];
            var row = AsDict(kv.Value);
            var seq = row != null && logical != null && row.ContainsKey(logical) ? AsDict(row[logical]) : null;
            var frames = seq != null && seq.ContainsKey("frames") ? seq["frames"] as List<object> : null;
            if (frames == null || frames.Count == 0)
            {
                if (logical != shown) ApplyAttachSpec(id, logical);
                _seqShown.Remove(id);
                _seqFrom.Remove(id);
                continue;
            }
            var frame = Convert.ToString(frames[SeqIndex(seq, frames.Count, t)]);
            if (frame != shown) ApplyAttachSpec(id, frame);
            _seqShown[id] = frame;
            _seqFrom[id] = logical;
        }
    }

    /// <summary>The attachment a slot shows now (after keys, forms, outfits, sequences).</summary>
    public string ShownAttach(string id)
    {
        string shown;
        if (_attachShown.TryGetValue(id, out shown)) return shown;
        return baseSlotAttach.ContainsKey(id) ? baseSlotAttach[id] : id;
    }

    void ApplyAttachSpec(string id, string attach)
    {
        _attachShown[id] = attach;
        var mr = Visual(id);
        if (string.IsNullOrEmpty(attach))
        {
            if (_meshes.ContainsKey(id)) _meshAttach[id] = "";
            if (mr) mr.enabled = false;
            return;
        }
        if (mr) mr.enabled = true;
        ApplyAttach(id, attach);
    }
    void ApplyAttach(string id, string attach)
    {
        if (string.IsNullOrEmpty(attach)) return;
        MeshFilter mf;
        if (_meshes.TryGetValue(id, out mf) && mf && _wrapper != null && _wrapper.meshes.ContainsKey(id))
        {
            var md = _wrapper.meshes[id];
            var key = MeshRegionKey(id, attach);
            _meshAttach[id] = key;
            var mr = mf.GetComponent<MeshRenderer>();
            if (mr)
            {
                OwnMeshMaterial(mr);
                mr.enabled = true;
                var page = PageTex(key);
                if (page && mr.sharedMaterial) mr.sharedMaterial.mainTexture = page;
            }
            WriteMeshUv(md, key);
            return;
        }
        Sprite sp = null;
        var path = SkinPath(id, attach);
        if (path != null && _spr.TryGetValue(path, out sp) && sp != null) attach = path;
        else if (!_spr.TryGetValue(attach, out sp) || sp == null)
            _spr.TryGetValue(attach + ".png", out sp);
        // An attachment name with no region of its own (item_L wearing
        // "sword") shows the slot's own region, as the Godot player does.
        if (sp == null && _spr.TryGetValue(id, out sp) && sp != null) attach = id;
        if (sp == null) return;
        MeshFilter qf;
        if (_quads.TryGetValue(id, out qf) && qf) BindRegion(qf, sp, attach);
    }
    string MeshRegionKey(string id, string attach)
    {
        var path = SkinPath(id, attach);
        if (path != null && _wrapper != null && _wrapper.regions.ContainsKey(path))
            return path;
        if (!string.IsNullOrEmpty(attach) && _wrapper != null && _wrapper.regions.ContainsKey(attach))
            return attach;
        return id;
    }
    // The region path a skin gives a slot's attachment, as the web player
    // finds it: the active outfit's skin (its "from"), the live skin and
    // stack, default, then the others; by attachment name or path. A wardrobe
    // outfit's attachment ("_") lives only in its own skin.
    string SkinPath(string id, string attach)
    {
        if (string.IsNullOrEmpty(attach) || _wrapper == null || _wrapper.skins == null) return null;
        var order = new List<string>();
        Action<string> add = (n) => { if (!string.IsNullOrEmpty(n) && !order.Contains(n)) order.Add(n); };
        var ch = ChibiDict();
        if (ch != null)
        {
            var active = AnimTable.Str(ch, "outfitActive", "");
            var outfits = AsList(ch.ContainsKey("outfits") ? ch["outfits"] : null);
            if (!string.IsNullOrEmpty(active) && outfits != null)
                foreach (var row in outfits)
                {
                    var d = AsDict(row);
                    if (d == null || AnimTable.Str(d, "name", "") != active) continue;
                    var slots = AsDict(d.ContainsKey("slots") ? d["slots"] : null);
                    var spec = slots != null && slots.ContainsKey(id) ? AsDict(slots[id]) : null;
                    if (spec != null) add(AnimTable.Str(spec, "from", ""));
                    break;
                }
            add(AnimTable.Str(ch, "skin", ""));
            var stack = AsList(ch.ContainsKey("skinStack") ? ch["skinStack"] : null);
            if (stack != null) foreach (var s in stack) add(Convert.ToString(s));
        }
        add(CurrentSkin);
        add("default");
        foreach (var k in _wrapper.skins.Keys) add(k);
        foreach (var name in order)
        {
            Dictionary<string, object> skin;
            if (!_wrapper.skins.TryGetValue(name, out skin) || skin == null || !skin.ContainsKey(id)) continue;
            var atts = AsDict(skin[id]);
            if (atts == null) continue;
            if (atts.ContainsKey(attach) && atts[attach] is string) return (string)atts[attach];
            foreach (var v in atts.Values) if (v is string && (string)v == attach) return attach;
        }
        return null;
    }
    // The active outfit's skin for a slot (its "from"), as SkinPath reads it.
    string OutfitFrom(string id)
    {
        var ch = ChibiDict();
        if (ch == null) return "";
        var active = AnimTable.Str(ch, "outfitActive", "");
        var outfits = AsList(ch.ContainsKey("outfits") ? ch["outfits"] : null);
        if (string.IsNullOrEmpty(active) || outfits == null) return "";
        foreach (var row in outfits)
        {
            var d = AsDict(row);
            if (d == null || AnimTable.Str(d, "name", "") != active) continue;
            var slots = AsDict(d.ContainsKey("slots") ? d["slots"] : null);
            var spec = slots != null && slots.ContainsKey(id) ? AsDict(slots[id]) : null;
            return spec != null ? AnimTable.Str(spec, "from", "") : "";
        }
        return "";
    }

    // runtimex attScaleOf: the shown attachment's own scale (an axis not set
    // keeps the slot's asx / asy), found as the editor's resolveSlotAttachment
    // finds the attachment: the outfit's skin (from), the live skin, wardrobe,
    // the skin stack, default; then the slot id (in the legacy skin named
    // attach and default, else in that order, else in default).
    // runtimex slotPlaceOf's expression step: the active expression's offset
    // added by its strength (exprMix), the scale moved toward its asx / asy.
    void ExprPlace(string id, ref float ax, ref float ay, ref float asx, ref float asy)
    {
        var ch = ChibiDict();
        if (ch == null) return;
        var active = AnimTable.Str(ch, "exprActive", "");
        var mix = AnimTable.F(ch, "exprMix", 1f);
        if (string.IsNullOrEmpty(active) || !(mix > 0f) || !ch.ContainsKey("expressions")) return;
        var list = AsList(ch["expressions"]);
        if (list == null) return;
        foreach (var row in list)
        {
            var d = AsDict(row);
            if (d == null || AnimTable.Str(d, "name", "") != active) continue;
            var slots = AsDict(d.ContainsKey("slots") ? d["slots"] : null);
            var spec = slots != null && slots.ContainsKey(id) ? AsDict(slots[id]) : null;
            if (spec == null) return;
            if (spec.ContainsKey("ax")) ax += Convert.ToSingle(spec["ax"]) * mix;
            if (spec.ContainsKey("ay")) ay += Convert.ToSingle(spec["ay"]) * mix;
            if (spec.ContainsKey("asx")) asx += (Convert.ToSingle(spec["asx"]) - asx) * mix;
            if (spec.ContainsKey("asy")) asy += (Convert.ToSingle(spec["asy"]) - asy) * mix;
            return;
        }
    }

    void AttScale(string id, string attach, ref float asx, ref float asy)
    {
        if (_wrapper == null || _wrapper.attScale.Count == 0 || string.IsNullOrEmpty(attach)) return;
        var table = _wrapper.attScale;
        var skins = _wrapper.skins;
        Func<Dictionary<string, Dictionary<string, object>>, string, string, bool> inMap = (m, skin, name) =>
        {
            Dictionary<string, object> slots;
            if (!m.TryGetValue(skin, out slots) || slots == null || !slots.ContainsKey(id)) return false;
            var atts = AsDict(slots[id]);
            return atts != null && atts.ContainsKey(name);
        };
        Func<string, string, bool> has = (skin, name) => inMap(skins, skin, name) || inMap(table, skin, name);
        Func<string, bool> known = (skin) => skins.ContainsKey(skin) || table.ContainsKey(skin);
        var ch = ChibiDict();
        var live = ch != null ? AnimTable.Str(ch, "skin", "") : "";
        var order = new List<string>();
        Action<string> add = (n) => { if (!string.IsNullOrEmpty(n) && !order.Contains(n)) order.Add(n); };
        add(live);
        var stack = ch != null ? AsList(ch.ContainsKey("skinStack") ? ch["skinStack"] : null) : null;
        if (stack != null) foreach (var s in stack) add(Convert.ToString(s));
        add("default");
        if (known("wardrobe") && !order.Contains("wardrobe"))
        {
            var at = order.IndexOf(live);
            order.Insert(at >= 0 ? at + 1 : 0, "wardrobe");
        }
        var from = OutfitFrom(id);
        if (!string.IsNullOrEmpty(from) && known(from)) { order.Remove(from); order.Insert(0, from); }
        Func<string, List<string>, string> find = (name, list) => { foreach (var s in list) if (has(s, name)) return s; return null; };
        var hitName = attach;
        var hit = find(attach, order);
        if (hit == null && known(attach)) { hit = find(id, new List<string> { attach, "default" }); hitName = id; }
        if (hit == null) { hit = find(id, order) ?? find(id, new List<string> { "default" }); hitName = id; }
        if (hit == null) return;
        Dictionary<string, object> rowSlots;
        if (!table.TryGetValue(hit, out rowSlots) || rowSlots == null || !rowSlots.ContainsKey(id)) return;
        var atts2 = AsDict(rowSlots[id]);
        var row = atts2 != null && atts2.ContainsKey(hitName) ? AsDict(atts2[hitName]) : null;
        if (row == null) return;
        if (row.ContainsKey("x") && row["x"] != null) asx = Convert.ToSingle(row["x"], System.Globalization.CultureInfo.InvariantCulture);
        if (row.ContainsKey("y") && row["y"] != null) asy = Convert.ToSingle(row["y"], System.Globalization.CultureInfo.InvariantCulture);
    }

    void OwnMeshMaterial(MeshRenderer mr)
    {
        if (mr == null) return;
        if (mr.sharedMaterial == null)
        {
            var sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
            if (sh) mr.sharedMaterial = new Material(sh);
            return;
        }
        foreach (var kv in _meshes)
        {
            var other = kv.Value ? kv.Value.GetComponent<MeshRenderer>() : null;
            if (other != null && other != mr && other.sharedMaterial == mr.sharedMaterial)
            {
                mr.sharedMaterial = new Material(mr.sharedMaterial);
                return;
            }
        }
    }
    Vector2[] AuthorUv(MeshDef md, string attach)
    {
        var uv = new Vector2[md.verts.Count];
        var key = MeshRegionKey(md.id, attach);
        Vector4 dst = Vector4.zero;
        var have = _wrapper != null && _wrapper.regions.TryGetValue(key, out dst);
        if (have) dst = RegionFrame(key, dst);
        var page = PageTex(key);
        var atlasW = PageW(key, page != null ? page.width : 0f);
        var atlasH = PageH(key, page != null ? page.height : 0f);
        var w = md.w > 1f ? md.w : 1f;
        var h = md.h > 1f ? md.h : 1f;
        for (int i = 0; i < md.verts.Count; i++)
        {
            var v = md.verts[i];
            if (have && atlasW > 0f && atlasH > 0f)
                uv[i] = new Vector2((dst.x + v.u) / atlasW, 1f - (dst.y + v.v) / atlasH);
            else
                uv[i] = new Vector2(v.u / w, 1f - v.v / h);
        }
        return uv;
    }
    void WriteMeshUv(MeshDef md, string attach)
    {
        if (md == null || md.mesh == null || md.verts == null) return;
        var uv = AuthorUv(md, attach);
        if (md.mesh.vertexCount == uv.Length) md.mesh.uv = uv;
    }
    void BindRegion(MeshFilter mf, Sprite sp, string spriteName)
    {
        var mr = mf.GetComponent<MeshRenderer>();
        if (mr == null || sp == null || sp.texture == null || mf.sharedMesh == null) return;
        var mat = mr.sharedMaterial != null ? new Material(mr.sharedMaterial) : new Material(Shader.Find("Sprites/Default"));
        mat.mainTexture = sp.texture;
        mr.sharedMaterial = mat;
        var tw = Mathf.Max(1, sp.texture.width);
        var th = Mathf.Max(1, sp.texture.height);
        float u0, v0, u1, v1;
        Vector4 reg;
        if (_wrapper != null && _wrapper.regions.TryGetValue(spriteName, out reg))
        {
            var texH = PageH(spriteName, th);
            var ry = texH - reg.y - reg.w;
            u0 = reg.x / tw; v0 = ry / th;
            u1 = (reg.x + reg.z) / tw; v1 = (ry + reg.w) / th;
        }
        else
        {
            var r = sp.textureRect;
            u0 = r.x / tw; v0 = r.y / th;
            u1 = r.xMax / tw; v1 = r.yMax / th;
        }
        var corner = new[] { new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u0, v1), new Vector2(u1, v1) };
        _quadUv[mf.gameObject.name] = corner;
        _quadTrim[mf.gameObject.name] = TrimBox(spriteName);
        if (mf.sharedMesh.vertexCount == corner.Length) mf.sharedMesh.uv = corner;
    }

    void CacheRest()
    {
        _rest.Clear();
        _lastPose = null;
        if (_data == null || _data.bones == null) return;
        foreach (var b in _data.bones)
        {
            _rest[b.name] = new BoneLocal {
                x = b.x, y = b.y, rot = b.rot, sx = b.sx, sy = b.sy, shear = b.shear,
                len = b.len > 0 ? b.len : 40, parent = b.parent,
                inheritRot = b.inheritRot, inheritScale = b.inheritScale,
                transform = b.transform
            };
        }
        _lastPose = CopyRest();
    }

    Dictionary<string, BoneLocal> CopyRest()
    {
        var pose = new Dictionary<string, BoneLocal>();
        foreach (var kv in _rest) pose[kv.Key] = kv.Value;
        return pose;
    }

    static float Shortest(float from, float to)
    {
        var d = to - from;
        while (d > 180f) d -= 360f;
        while (d < -180f) d += 360f;
        return d;
    }

    BoneLocal WorldOf(string id, Dictionary<string, BoneLocal> pose, Dictionary<string, BoneLocal> cache)
    {
        BoneLocal hit;
        if (cache.TryGetValue(id, out hit)) return hit;
        BoneLocal p;
        if (!pose.TryGetValue(id, out p)) p = _rest.ContainsKey(id) ? _rest[id] : new BoneLocal { sx = 1, sy = 1 };
        if (string.IsNullOrEmpty(p.parent) || !_rest.ContainsKey(p.parent))
        {
            cache[id] = p;
            return p;
        }
        var pw = WorldOf(p.parent, pose, cache);
        var r = pw.rot * Mathf.Deg2Rad;
        var c = Mathf.Cos(r); var s = Mathf.Sin(r);
        var w = new BoneLocal {
            x = pw.x + (p.x * c - p.y * s) * pw.sx,
            y = pw.y + (p.x * s + p.y * c) * pw.sy,
            rot = pw.rot + p.rot,
            sx = pw.sx * p.sx,
            sy = pw.sy * p.sy,
            parent = p.parent,
            len = p.len
        };
        cache[id] = w;
        return w;
    }

    void SetWorldRot(string id, Dictionary<string, BoneLocal> pose, float worldRot)
    {
        BoneLocal p;
        if (!pose.TryGetValue(id, out p)) return;
        var pr = 0f;
        if (!string.IsNullOrEmpty(p.parent))
            pr = WorldOf(p.parent, pose, new Dictionary<string, BoneLocal>()).rot;
        p.rot = worldRot - pr;
        pose[id] = p;
    }

    void SetWorldPos(string id, Dictionary<string, BoneLocal> pose, float wx, float wy)
    {
        BoneLocal p;
        if (!pose.TryGetValue(id, out p)) return;
        if (string.IsNullOrEmpty(p.parent) || !_rest.ContainsKey(p.parent))
        {
            p.x = wx; p.y = wy; pose[id] = p; return;
        }
        var pw = WorldOf(p.parent, pose, new Dictionary<string, BoneLocal>());
        var r = -pw.rot * Mathf.Deg2Rad;
        var dx = wx - pw.x; var dy = wy - pw.y;
        var sx = pw.sx == 0 ? 1 : pw.sx; var sy = pw.sy == 0 ? 1 : pw.sy;
        p.x = (dx * Mathf.Cos(r) - dy * Mathf.Sin(r)) / sx;
        p.y = (dx * Mathf.Sin(r) + dy * Mathf.Cos(r)) / sy;
        pose[id] = p;
    }

    Vector2 BoneTip(string id, Dictionary<string, BoneLocal> pose)
    {
        var w = WorldOf(id, pose, new Dictionary<string, BoneLocal>());
        var r = w.rot * Mathf.Deg2Rad;
        var len = w.len > 0 ? w.len : 40f;
        return new Vector2(w.x + Mathf.Sin(r) * len * w.sy, w.y - Mathf.Cos(r) * len * w.sy);
    }

    // Parameters (chibi.params, docs/params.md): a form is an animation read
    // at time 0; its change from rest is added with the weight for the value.
    // SetParameter overrides the animation's parameter keys until cleared.
    readonly Dictionary<string, float> _paramSet = new Dictionary<string, float>();

    // Auto drive (chibi.paramDrive, animx.driveValues): a look target, a lip
    // level and blinking feed parameters, like the web player. Order:
    // SetParameter > drive > spring > keys. Look and eye axes ease at
    // gaze.driveRate per second; Seek and Advance(0) jump.
    Vector2? _lookTarget;
    float _lipLevel = -1f, _blinkForce = -1f, _blinkT = -1f, _blinkWait = -1f, _blinkM;
    Dictionary<string, float> _drive = new Dictionary<string, float>();
    /// <summary>Look at a point in this player's local coordinates.</summary>
    public void SetLookTarget(Vector2 local) { _lookTarget = local; if (!_playing) Advance(0f); }
    public void ClearLookTarget() { _lookTarget = null; if (!_playing) Advance(0f); }
    /// <summary>Mouth level 0..1 for the lip parameter; negative clears it.</summary>
    public void SetLipLevel(float level) { _lipLevel = level; if (!_playing) Advance(0f); }
    /// <summary>Blink amount 0 (open)..1 (closed) instead of the idle blink; negative clears it.</summary>
    public void SetBlinkLevel(float level) { _blinkForce = level; if (!_playing) Advance(0f); }
    public Dictionary<string, float> DrivenParameters() { return new Dictionary<string, float>(_drive); }
    Dictionary<string, object> ParamRow(string id)
    {
        foreach (var r in ParamRows()) if (AnimTable.Str(r, "id", "") == id) return r;
        return null;
    }
    Dictionary<string, string> DriveMap()
    {
        var map = new Dictionary<string, string>();
        var ch = ChibiDict();
        var raw = ch != null && ch.ContainsKey("paramDrive") ? AsDict(ch["paramDrive"]) : null;
        if (raw == null) return map;
        foreach (var k in new[] { "lookX", "lookY", "eyeX", "eyeY", "mouth", "blink" })
        {
            var id = raw.ContainsKey(k) && raw[k] != null ? Convert.ToString(raw[k]).Trim() : "";
            if (id != "" && ParamRow(id) != null) map[k] = id;
        }
        return map;
    }
    bool IdleBlink()
    {
        var ch = ChibiDict();
        var idle = ch != null && ch.ContainsKey("idle") ? AsDict(ch["idle"]) : null;
        return idle != null && idle.ContainsKey("blink") && idle["blink"] is bool && (bool)idle["blink"];
    }
    // Idle blink: wait minGap..maxGap s, close and open over blinkDur s, sometimes twice.
    void AdvanceBlink(float dt)
    {
        _blinkM = 0f;
        if (!IdleBlink()) return;
        var ch = ChibiDict();
        var idle = AsDict(ch["idle"]);
        float lo = AnimTable.F(idle, "minGap", 2.2f), hi = AnimTable.F(idle, "maxGap", 5.6f);
        if (_blinkWait < 0f && _blinkT < 0f) _blinkWait = lo + UnityEngine.Random.value * Mathf.Max(0.2f, hi - lo);
        if (_blinkT >= 0f)
        {
            _blinkT += dt;
            var u = _blinkT / Mathf.Max(0.06f, AnimTable.F(idle, "blinkDur", 0.14f));
            if (u >= 1f)
            {
                _blinkT = -1f;
                _blinkWait = UnityEngine.Random.value < 0.14f ? 0.16f : lo + UnityEngine.Random.value * Mathf.Max(0.2f, hi - lo);
            }
            else if (u < 0.28f) _blinkM = u / 0.28f;
            else if (u < 0.72f) _blinkM = 1f;
            else _blinkM = 1f - (u - 0.72f) / 0.28f;
        }
        else
        {
            _blinkWait -= dt;
            if (_blinkWait <= 0f) _blinkT = 0f;
        }
    }
    void DriveAxis(Dictionary<string, float> outv, string id, float u)
    {
        var p = ParamRow(id);
        if (p == null) return;
        float lo = AnimTable.F(p, "min", -1f), hi = AnimTable.F(p, "max", 1f), def = AnimTable.F(p, "def", 0f);
        var v = u >= 0f ? def + u * (hi - def) : def + u * (def - lo);
        outv[id] = Mathf.Clamp(v, Mathf.Min(lo, hi), Mathf.Max(lo, hi));
    }
    void UpdateDrive(float dt)
    {
        var drive = DriveMap();
        if (drive.Count == 0) { _drive = new Dictionary<string, float>(); return; }
        var ch = ChibiDict();
        var g = ch != null && ch.ContainsKey("gaze") ? AsDict(ch["gaze"]) : null;
        var target = new Dictionary<string, float>();
        if (_lookTarget.HasValue)
        {
            var head = g != null ? AnimTable.Str(g, "head", "head") : "head";
            var pose = _lastPose ?? CopyRest();
            if (!pose.ContainsKey(head)) head = "head";
            var w = AffOf(head, pose, new Dictionary<string, Aff>());
            var r = g != null ? AnimTable.F(g, "range", 300f) : 300f;
            if (r <= 0f) r = 300f;
            var ax = Mathf.Clamp((_lookTarget.Value.x - w.tx) / r, -1f, 1f);
            var ay = Mathf.Clamp((_lookTarget.Value.y - w.ty) / r, -1f, 1f);
            string id;
            if (drive.TryGetValue("lookX", out id)) DriveAxis(target, id, ax);
            if (drive.TryGetValue("lookY", out id)) DriveAxis(target, id, ay);
            if (drive.TryGetValue("eyeX", out id)) DriveAxis(target, id, ax);
            if (drive.TryGetValue("eyeY", out id)) DriveAxis(target, id, ay);
        }
        string mouth, blinkId;
        if (drive.TryGetValue("mouth", out mouth) && _lipLevel >= 0f)
        {
            var p = ParamRow(mouth);
            var def = AnimTable.F(p, "def", 0f);
            target[mouth] = def + Mathf.Clamp01(_lipLevel) * (AnimTable.F(p, "max", 1f) - def);
        }
        if (drive.TryGetValue("blink", out blinkId) && (_blinkForce >= 0f || IdleBlink()))
        {
            var p = ParamRow(blinkId);
            var def = AnimTable.F(p, "def", 0f);
            var b = _blinkForce >= 0f ? _blinkForce : _blinkM;
            target[blinkId] = def - Mathf.Clamp01(b) * (def - AnimTable.F(p, "min", -1f));
        }
        var slow = new HashSet<string>();
        foreach (var k in new[] { "lookX", "lookY", "eyeX", "eyeY" }) { string sid; if (drive.TryGetValue(k, out sid)) slow.Add(sid); }
        var rate = g != null ? AnimTable.F(g, "driveRate", 12f) : 12f;
        if (rate <= 0f) rate = 12f;
        var next = new Dictionary<string, float>();
        foreach (var kv in target)
        {
            var v = kv.Value;
            float prev;
            if (slow.Contains(kv.Key) && dt > 0f && _drive.TryGetValue(kv.Key, out prev)) v = prev + (v - prev) * (1f - Mathf.Exp(-rate * dt));
            next[kv.Key] = v;
        }
        _drive = next;
    }

    public void SetParameter(string id, float value) { _paramSet[id] = value; }
    public void ClearParameter(string id = null) { if (id == null) _paramSet.Clear(); else _paramSet.Remove(id); }
    public float GetParameter(string id)
    {
        foreach (var raw in ParamRows()) if (AnimTable.Str(raw, "id", "") == id) return ParamValue(raw, _anim, _time);
        return 0f;
    }
    public List<string> ParameterIds()
    {
        var ids = new List<string>();
        foreach (var raw in ParamRows()) ids.Add(AnimTable.Str(raw, "id", ""));
        return ids;
    }
    List<Dictionary<string, object>> ParamRows()
    {
        var list = new List<Dictionary<string, object>>();
        var ch = ChibiDict();
        var rows = ch != null && ch.ContainsKey("params") ? AsList(ch["params"]) : null;
        if (rows != null) foreach (var r in rows) { var d = AsDict(r); if (d != null) list.Add(d); }
        return list;
    }
    float ParamValue(Dictionary<string, object> raw, string anim, float t)
    {
        var id = AnimTable.Str(raw, "id", "");
        float driven;
        if (!_paramSet.ContainsKey(id) && _drive.TryGetValue(id, out driven)) return driven;
        Spring sp;
        if (!_paramSet.ContainsKey(id) && _springs != null && _springs.TryGetValue(id, out sp))
        {
            var lo = AnimTable.F(raw, "min", -1f); var hi = AnimTable.F(raw, "max", 1f);
            var x = sp.bone ? AnimTable.F(raw, "def", 0f) + AnimTable.F(sp.cfg, "scale", 1f) * (sp.y - sp.u) : sp.x;
            return Mathf.Clamp(x, Mathf.Min(lo, hi), Mathf.Max(lo, hi));
        }
        return ParamBase(raw, anim, t);
    }

    // Parameter springs (chibi.paramSprings): 60 Hz steps on the animation
    // clock. Play and Seek clear them; the next Sample simulates from 0.
    class Spring { public float x, v, y, u; public bool bone; public int n; public Dictionary<string, object> cfg; }
    // Bone springs (animx.boneSpringStep): a point y chases the bone's world
    // x, y or angle from the animation's own keys; the output is
    // def + scale * (y - u), so it swings when the bone moves and settles.
    float SpringBoneAt(Dictionary<string, object> cfg, string anim, float seconds)
    {
        Dictionary<string, BoneLocal> pose;
        if (AnimTable.Str(cfg, "source", "") == "pose" && _wrapper != null) pose = _wrapper.SpringPose(this, anim, seconds);
        else
        {
            pose = CopyRest();
            if (_wrapper != null) _wrapper.FillPoseAt(pose, anim, seconds);
        }
        var w = AffOf(AnimTable.Str(cfg, "bone", ""), pose, new Dictionary<string, Aff>());
        var ch = AnimTable.Str(cfg, "channel", "rot");
        if (ch == "x") return w.tx;
        if (ch == "y") return w.ty;
        return Mathf.Atan2(w.b, w.a) * Mathf.Rad2Deg;
    }
    static void SpringBoneStep(Spring s, float u)
    {
        if (AnimTable.Str(s.cfg, "channel", "rot") == "rot") u = s.u + Mathf.Repeat(u - s.u + 180f, 360f) - 180f;
        const float h = 1f / 60f;
        var a = AnimTable.F(s.cfg, "stiffness", 60f) * (u - s.y) - AnimTable.F(s.cfg, "damping", 8f) * s.v;
        s.v += a * h;
        s.y += s.v * h;
        s.u = u;
    }
    Dictionary<string, Spring> _springs;
    string _springAnim;
    Dictionary<string, object> ParamRaw(string id)
    {
        foreach (var raw in ParamRows()) if (AnimTable.Str(raw, "id", "") == id) return raw;
        return null;
    }
    float SpringTarget(Dictionary<string, object> cfg, string anim, float seconds)
    {
        var inp = ParamRaw(AnimTable.Str(cfg, "input", ""));
        var outp = ParamRaw(AnimTable.Str(cfg, "output", ""));
        if (inp == null || outp == null) return 0f;
        return AnimTable.F(outp, "def", 0f) + AnimTable.F(cfg, "scale", 1f) * (ParamBase(inp, anim, seconds) - AnimTable.F(inp, "def", 0f));
    }
    static void SpringStep(Spring s, float target)
    {
        const float h = 1f / 60f;
        var a = AnimTable.F(s.cfg, "stiffness", 60f) * (target - s.x) - AnimTable.F(s.cfg, "damping", 8f) * s.v;
        s.v += a * h;
        s.x += s.v * h;
    }
    void SpringSync(string anim, float t)
    {
        var ch = ChibiDict();
        var list = ch != null && ch.ContainsKey("paramSprings") ? AsList(ch["paramSprings"]) : null;
        if (list == null || list.Count == 0) { _springs = null; return; }
        var want = Mathf.FloorToInt(Mathf.Max(0f, t) * 60f + 1e-4f);
        // Every spring steps together (animx.springSystem): all inputs are read
        // with the current outputs, then all states advance. While the start
        // states are made the outputs read as their defaults.
        if (_springs == null || _springAnim != anim)
        {
            _springs = new Dictionary<string, Spring>();
            _springAnim = anim;
            var rows = new List<Spring>();
            foreach (var o in list)
            {
                var cfg = AsDict(o);
                var outp = cfg != null ? ParamRaw(AnimTable.Str(cfg, "output", "")) : null;
                if (outp == null) continue;
                var boneId = AnimTable.Str(cfg, "bone", "");
                var s = new Spring { cfg = cfg, v = 0f, n = 0, bone = boneId != "" };
                if (s.bone) { if (!_rest.ContainsKey(boneId)) continue; s.u = s.y = 0f; }
                else { if (ParamRaw(AnimTable.Str(cfg, "input", "")) == null) continue; s.x = AnimTable.F(outp, "def", 0f); }
                _springs[AnimTable.Str(cfg, "output", "")] = s;
                rows.Add(s);
            }
            var starts = new float[rows.Count];
            for (int i = 0; i < rows.Count; i++) starts[i] = rows[i].bone ? SpringBoneAt(rows[i].cfg, anim, 0f) : SpringTarget(rows[i].cfg, anim, 0f);
            for (int i = 0; i < rows.Count; i++) { if (rows[i].bone) rows[i].u = rows[i].y = starts[i]; else rows[i].x = starts[i]; }
        }
        var all = new List<Spring>(_springs.Values);
        if (all.Count == 0) return;
        var n = want;
        foreach (var s in all) { if (want < s.n) s.n = want; n = Mathf.Min(n, s.n); }
        while (n < want)
        {
            n++;
            var ins = new float[all.Count];
            for (int i = 0; i < all.Count; i++)
                if (all[i].n < n) ins[i] = all[i].bone ? SpringBoneAt(all[i].cfg, anim, n / 60f) : SpringTarget(all[i].cfg, anim, n / 60f);
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].n >= n) continue;
                if (all[i].bone) SpringBoneStep(all[i], ins[i]);
                else SpringStep(all[i], ins[i]);
                all[i].n = n;
            }
        }
    }

    // Keys or default, then the active expression's value by its strength.
    float ParamBase(Dictionary<string, object> raw, string anim, float t)
    {
        var id = AnimTable.Str(raw, "id", "");
        var lo = AnimTable.F(raw, "min", -1f);
        var hi = AnimTable.F(raw, "max", 1f);
        var v = AnimTable.F(raw, "def", 0f);
        float set;
        if (_paramSet.TryGetValue(id, out set)) v = set;
        else
        {
            var ch = ChibiDict();
            var all = ch != null && ch.ContainsKey("paramClips") ? AsDict(ch["paramClips"]) : null;
            var frames = all != null && anim != null && all.ContainsKey(anim) ? AsDict(all[anim]) : null;
            if (frames != null)
            {
                var keys = new List<KeyValuePair<float, float>>();
                foreach (var kv in frames)
                {
                    float f;
                    var row = AsDict(kv.Value);
                    if (row == null || !row.ContainsKey(id)) continue;
                    if (!float.TryParse(kv.Key, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f)) continue;
                    keys.Add(new KeyValuePair<float, float>(f, Convert.ToSingle(row[id])));
                }
                if (keys.Count > 0)
                {
                    keys.Sort((a, b) => a.Key.CompareTo(b.Key));
                    var clock = t * (_data != null && _data.fps > 0 ? _data.fps : 30f);
                    if (clock <= keys[0].Key) v = keys[0].Value;
                    else if (clock >= keys[keys.Count - 1].Key) v = keys[keys.Count - 1].Value;
                    else
                    {
                        for (int i = 0; i < keys.Count - 1; i++)
                        {
                            if (clock >= keys[i].Key && clock <= keys[i + 1].Key)
                            {
                                var u = (clock - keys[i].Key) / Mathf.Max(1e-6f, keys[i + 1].Key - keys[i].Key);
                                v = Mathf.Lerp(keys[i].Value, keys[i + 1].Value, u);
                                break;
                            }
                        }
                    }
                }
            }
        }
        if (!_paramSet.ContainsKey(id))
        {
            var ch = ChibiDict();
            var active = ch != null ? AnimTable.Str(ch, "exprActive", "") : "";
            var exprs = ch != null && ch.ContainsKey("expressions") ? AsList(ch["expressions"]) : null;
            if (!string.IsNullOrEmpty(active) && exprs != null)
            {
                foreach (var eo in exprs)
                {
                    var e = AsDict(eo);
                    if (e == null || AnimTable.Str(e, "name", "") != active) continue;
                    var ps = e.ContainsKey("params") ? AsDict(e["params"]) : null;
                    if (ps != null && ps.ContainsKey(id)) v += (Convert.ToSingle(ps[id]) - v) * AnimTable.F(ch, "exprMix", 1f);
                }
            }
        }
        return Mathf.Clamp(v, Mathf.Min(lo, hi), Mathf.Max(lo, hi));
    }
    public List<KeyValuePair<string, float>> ParamForms(string anim, float t)
    {
        var outList = new List<KeyValuePair<string, float>>();
        foreach (var raw in ParamRows())
        {
            var def = AnimTable.F(raw, "def", 0f);
            var forms = new List<KeyValuePair<float, string>>();
            var hasDef = false;
            var fl = AsList(raw.ContainsKey("forms") ? raw["forms"] : null);
            if (fl == null) continue;
            foreach (var fo in fl)
            {
                var fd = AsDict(fo);
                if (fd == null) continue;
                var fv = AnimTable.F(fd, "value", 0f);
                forms.Add(new KeyValuePair<float, string>(fv, AnimTable.Str(fd, "anim", "")));
                if (Mathf.Abs(fv - def) < 1e-6f) hasDef = true;
            }
            if (forms.Count == 0) continue;
            if (!hasDef) forms.Add(new KeyValuePair<float, string>(def, ""));
            forms.Sort((a, b) => a.Key.CompareTo(b.Key));
            var x = Mathf.Clamp(ParamValue(raw, anim, t), forms[0].Key, forms[forms.Count - 1].Key);
            for (int i = 0; i < forms.Count - 1; i++)
            {
                var a = forms[i]; var b = forms[i + 1];
                if (x < a.Key || x > b.Key) continue;
                var u = (x - a.Key) / Mathf.Max(1e-9f, b.Key - a.Key);
                if (a.Value != "" && 1f - u > 1e-6f && _wrapper.HasClip(a.Value)) outList.Add(new KeyValuePair<string, float>(a.Value, 1f - u));
                if (b.Value != "" && u > 1e-6f && _wrapper.HasClip(b.Value)) outList.Add(new KeyValuePair<string, float>(b.Value, u));
                break;
            }
            if (forms.Count == 1 && forms[0].Value != "" && _wrapper.HasClip(forms[0].Value)) outList.Add(new KeyValuePair<string, float>(forms[0].Value, 1f));
        }
        // Parameter grids (animx.gridWeights): multilinear over the cell's 2^n corners.
        // Two-axis grids are saved as x / y / xs / ys, three or more as axes [{ p, vs }].
        var ch = ChibiDict();
        var grids = ch != null && ch.ContainsKey("paramGrids") ? AsList(ch["paramGrids"]) : null;
        if (grids != null)
        {
            foreach (var go in grids)
            {
                var g = AsDict(go);
                if (g == null) continue;
                var cells = AsDict(g.ContainsKey("cells") ? g["cells"] : null);
                var axes = new List<KeyValuePair<string, List<object>>>();
                var axesList = AsList(g.ContainsKey("axes") ? g["axes"] : null);
                if (axesList != null)
                {
                    foreach (var ao in axesList)
                    {
                        var a = AsDict(ao);
                        if (a != null) axes.Add(new KeyValuePair<string, List<object>>(AnimTable.Str(a, "p", ""), AsList(a.ContainsKey("vs") ? a["vs"] : null)));
                    }
                }
                else
                {
                    axes.Add(new KeyValuePair<string, List<object>>(AnimTable.Str(g, "x", ""), AsList(g.ContainsKey("xs") ? g["xs"] : null)));
                    axes.Add(new KeyValuePair<string, List<object>>(AnimTable.Str(g, "y", ""), AsList(g.ContainsKey("ys") ? g["ys"] : null)));
                }
                if (cells == null || axes.Count < 2) continue;
                var idx = new int[axes.Count];
                var us = new float[axes.Count];
                var ok = true;
                for (int k = 0; k < axes.Count && ok; k++)
                {
                    var raw = ParamRaw(axes[k].Key);
                    var vs = axes[k].Value;
                    if (raw == null || vs == null || vs.Count < 2) { ok = false; break; }
                    GridBracket(vs, ParamValue(raw, anim, t), out idx[k], out us[k]);
                }
                if (!ok) continue;
                for (int mask = 0; mask < (1 << axes.Count); mask++)
                {
                    var w = 1f;
                    var parts = new string[axes.Count];
                    for (int k = 0; k < axes.Count; k++)
                    {
                        var hi = (mask >> k) & 1;
                        w *= hi == 1 ? us[k] : 1f - us[k];
                        parts[k] = (idx[k] + hi).ToString();
                    }
                    var key = string.Join(",", parts);
                    if (w <= 1e-9f || !cells.ContainsKey(key)) continue;
                    var name = Convert.ToString(cells[key]);
                    if (_wrapper.HasClip(name)) outList.Add(new KeyValuePair<string, float>(name, w));
                }
            }
        }
        return outList;
    }
    static void GridBracket(List<object> list, float v, out int i, out float u)
    {
        var lo = Convert.ToSingle(list[0]); var hi = Convert.ToSingle(list[list.Count - 1]);
        var x = Mathf.Clamp(v, lo, hi);
        for (i = 0; i < list.Count - 1; i++)
        {
            var a = Convert.ToSingle(list[i]); var b = Convert.ToSingle(list[i + 1]);
            if (x <= b) { u = b != a ? (x - a) / (b - a) : 0f; return; }
        }
        i = list.Count - 2; u = 1f;
    }
    Dictionary<int, Vector2> AddParamDeform(Dictionary<int, Vector2> def, string slot, List<KeyValuePair<string, float>> forms)
    {
        foreach (var f in forms)
        {
            Dictionary<string, Dictionary<int, List<AnimTable.DeformKey>>> slots;
            Dictionary<int, List<AnimTable.DeformKey>> vis;
            if (!_wrapper.deform.TryGetValue(f.Key, out slots) || !slots.TryGetValue(slot, out vis)) continue;
            if (def == null) def = new Dictionary<int, Vector2>();
            foreach (var vk in vis)
            {
                Vector2 cur;
                def.TryGetValue(vk.Key, out cur);
                def[vk.Key] = cur + AnimTable.LerpDeform(vk.Value, 0f) * f.Value;
            }
        }
        return def;
    }

    List<AnimTable.MixLayer> MixLiveAt(string anim, float t)
    {
        var live = SampleKeyed("mixClips", anim, "", t);
        var list = new List<AnimTable.MixLayer>();
        if (_wrapper == null) return list;
        foreach (var layer in _wrapper.mixes)
        {
            if (layer.name == anim) continue;
            var amt = layer.amount;
            if (live != null && !string.IsNullOrEmpty(layer.field) && live.ContainsKey(layer.field))
                amt = Convert.ToSingle(live[layer.field]);
            if (amt <= 0.001f) continue;
            list.Add(new AnimTable.MixLayer { name = layer.name, amount = amt, bones = layer.bones, field = layer.field });
        }
        return list;
    }

    Dictionary<string, object> ChibiDict()
    {
        return _wrapper != null ? _wrapper.chibi : null;
    }

    static Dictionary<string, object> AsDict(object o) { return o as Dictionary<string, object>; }
    static List<object> AsList(object o) { return o as List<object>; }

    Dictionary<string, object> SampleKeyed(string group, string anim, string id, float t)
    {
        var ch = ChibiDict();
        if (ch == null || !ch.ContainsKey(group)) return null;
        var groups = AsDict(ch[group]);
        if (groups == null || !groups.ContainsKey(anim)) return null;
        var frames = AsDict(groups[anim]);
        if (frames == null || frames.Count == 0) return null;
        var fps = _data != null && _data.fps > 0 ? _data.fps : 30f;
        var clock = t * fps;
        var keys = new List<float>();
        foreach (var kv in frames)
        {
            float f;
            if (!float.TryParse(kv.Key, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f)) continue;
            var row = AsDict(kv.Value);
            if (row == null) continue;
            if (!string.IsNullOrEmpty(id) && !row.ContainsKey(id)) continue;
            keys.Add(f);
        }
        if (keys.Count == 0) return null;
        keys.Sort();
        var a = keys[0]; var b = keys[keys.Count - 1];
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i] <= clock) a = keys[i];
            if (keys[i] >= clock && keys[i] < b) b = keys[i];
        }
        Dictionary<string, object> pick(float f)
        {
            Dictionary<string, object> hit = null;
            foreach (var kv in frames)
            {
                float kf;
                if (!float.TryParse(kv.Key, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out kf)) continue;
                if (Mathf.Abs(kf - f) < 0.001f) hit = AsDict(kv.Value);
            }
            if (hit == null) return new Dictionary<string, object>();
            if (string.IsNullOrEmpty(id)) return hit;
            return AsDict(hit.ContainsKey(id) ? hit[id] : null) ?? new Dictionary<string, object>();
        }
        var A = pick(a); var B = pick(b);
        if (Mathf.Abs(a - b) < 1e-5f || clock <= a) return A;
        var u = (clock - a) / Mathf.Max(1e-6f, b - a);
        var outd = new Dictionary<string, object>();
        var seen = new HashSet<string>(A.Keys);
        foreach (var k in B.Keys) seen.Add(k);
        foreach (var k in seen)
        {
            object av, bv;
            A.TryGetValue(k, out av); B.TryGetValue(k, out bv);
            if (av is double || av is float || av is int || bv is double || bv is float || bv is int)
            {
                var x = av != null ? Convert.ToSingle(av) : 0f;
                var y = bv != null ? Convert.ToSingle(bv) : x;
                outd[k] = x + (y - x) * u;
            }
            else outd[k] = u > 0.5f ? (bv ?? av) : (av ?? bv);
        }
        return outd;
    }

    Vector2 PathPt(object p)
    {
        var arr = p as List<object>;
        if (arr != null && arr.Count >= 2) return new Vector2(Convert.ToSingle(arr[0]), Convert.ToSingle(arr[1]));
        var d = AsDict(p);
        if (d != null) return new Vector2(AnimTable.F(d, "x", 0), AnimTable.F(d, "y", 0));
        return Vector2.zero;
    }

    Vector2 CubicPt(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
    {
        var u = 1f - t;
        return p0 * (u * u * u) + p1 * (3f * u * u * t) + p2 * (3f * u * t * t) + p3 * (t * t * t);
    }

    Vector2 CubicDv(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
    {
        var u = 1f - t;
        return (p1 - p0) * (3f * u * u) + (p2 - p1) * (6f * u * t) + (p3 - p2) * (3f * t * t);
    }

    float CubicLen(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3)
    {
        var prev = p0; var n = 0f;
        for (int i = 1; i <= 16; i++)
        {
            var cur = CubicPt(p0, p1, p2, p3, i / 16f);
            n += Vector2.Distance(prev, cur);
            prev = cur;
        }
        return n;
    }

    Vector3 PathSample(Dictionary<string, object> c, float u)
    {
        var raw = AsList(c != null && c.ContainsKey("points") ? c["points"] : null);
        var pts = new List<Vector2>();
        if (raw != null) foreach (var p in raw) pts.Add(PathPt(p));
        if (pts.Count == 0) return Vector3.zero;
        if (pts.Count == 1) return new Vector3(pts[0].x, pts[0].y, 0);
        u = Mathf.Clamp01(u);
        var bezier = AnimTable.Str(c, "curve", "linear") == "bezier";
        if (!bezier)
        {
            var total = 0f;
            for (int i = 1; i < pts.Count; i++) total += Vector2.Distance(pts[i - 1], pts[i]);
            var walk = u * Mathf.Max(total, 1f);
            for (int i = 1; i < pts.Count; i++)
            {
                var d = pts[i] - pts[i - 1];
                var seg = Mathf.Max(d.magnitude, 1e-6f);
                if (walk <= seg || i == pts.Count - 1)
                {
                    var f = Mathf.Clamp01(walk / seg);
                    var p = pts[i - 1] + d * f;
                    return new Vector3(p.x, p.y, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
                }
                walk -= seg;
            }
        }
        var segs = new List<Vector2[]>();
        for (int i = 0; i < pts.Count - 1; i++)
        {
            var p0 = pts[i]; var p3 = pts[i + 1];
            var prev = i > 0 ? pts[i - 1] : p0;
            var nxt = i + 2 < pts.Count ? pts[i + 2] : p3;
            segs.Add(new[] { p0, p0 + (p3 - prev) / 6f, p3 - (nxt - p0) / 6f, p3 });
        }
        var totalb = 0f;
        var lens = new float[segs.Count];
        for (int i = 0; i < segs.Count; i++)
        {
            lens[i] = CubicLen(segs[i][0], segs[i][1], segs[i][2], segs[i][3]);
            totalb += lens[i];
        }
        var walkb = u * Mathf.Max(totalb, 1f);
        for (int i = 0; i < segs.Count; i++)
        {
            var sl = Mathf.Max(lens[i], 1e-6f);
            if (walkb <= sl || i == segs.Count - 1)
            {
                var uu = Mathf.Clamp01(walkb / sl);
                var s = segs[i];
                var p = CubicPt(s[0], s[1], s[2], s[3], uu);
                var d = CubicDv(s[0], s[1], s[2], s[3], uu);
                return new Vector3(p.x, p.y, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            }
            walkb -= sl;
        }
        var last = pts[pts.Count - 1];
        return new Vector3(last.x, last.y, 0);
    }

    Vector2 PathLive(Dictionary<string, object> c, int index, string anim, float t)
    {
        var pos = AnimTable.F(c, "pos", 0);
        var mix = AnimTable.F(c, "mix", 1);
        var id = AnimTable.Str(c, "ref", AnimTable.Str(c, "name", "path" + index));
        var row = SampleKeyed("pathClips", anim, id, t);
        if (row != null)
        {
            if (row.ContainsKey("pos")) pos = Convert.ToSingle(row["pos"]);
            if (row.ContainsKey("mix")) mix = Convert.ToSingle(row["mix"]);
        }
        return new Vector2(pos, mix);
    }

    void ApplyPathOwn(Dictionary<string, BoneLocal> pose, string anim, float t)
    {
        var ch = ChibiDict();
        var list = ch != null && ch.ContainsKey("pathCs") ? AsList(ch["pathCs"]) : null;
        if (list == null) return;
        for (int i = 0; i < list.Count; i++) ApplyPathOne(pose, AsDict(list[i]), i, anim, t);
    }

    void ApplyPathOne(Dictionary<string, BoneLocal> pose, Dictionary<string, object> c, int index, string anim, float t)
    {
        if (c == null || (c.ContainsKey("enabled") && !Convert.ToBoolean(c["enabled"]))) return;
        var bones = AsList(c.ContainsKey("bones") ? c["bones"] : null);
        var points = AsList(c.ContainsKey("points") ? c["points"] : null);
        if (bones == null || bones.Count == 0 || points == null || points.Count < 2) return;
        var live = PathLive(c, index, anim, t);
        if (_wrapper != null)
        {
            foreach (var layer in MixLiveAt(anim, t))
            {
                var other = PathLive(c, index, layer.name, t);
                live.x += (other.x - live.x) * layer.amount;
                live.y += (other.y - live.y) * layer.amount;
            }
        }
        if (live.y <= 0) return;
        var n = bones.Count;
        var span = AnimTable.F(c, "span", 1);
        var rotateMode = AnimTable.Str(c, "rotateMode", Convert.ToBoolean(c.ContainsKey("rotate") ? c["rotate"] : true) ? "tangent" : "none");
        var placed = new List<Vector4>();
        for (int i = 0; i < n; i++)
        {
            var u = live.x;
            if (n > 1) u = live.x + (i / (float)(n - 1)) * span;
            var s = PathSample(c, u);
            placed.Add(new Vector4(s.x, s.y, s.z, 1));
        }
        if (rotateMode == "none")
            for (int i = 0; i < placed.Count; i++) { var p = placed[i]; p.z = 99999f; placed[i] = p; }
        var mix = live.y;
        for (int i = 0; i < placed.Count; i++)
        {
            var id = Convert.ToString(bones[i]);
            if (!_rest.ContainsKey(id)) continue;
            var cur = WorldOf(id, pose, new Dictionary<string, BoneLocal>());
            var s = placed[i];
            SetWorldPos(id, pose, cur.x + (s.x - cur.x) * mix, cur.y + (s.y - cur.y) * mix);
            if (s.z < 90000f)
            {
                var now = WorldOf(id, pose, new Dictionary<string, BoneLocal>());
                SetWorldRot(id, pose, now.rot + Shortest(now.rot, s.z + 90f) * mix);
            }
        }
    }

    void ApplyTransformOne(Dictionary<string, BoneLocal> pose, Dictionary<string, object> c, int index, string anim, float t)
    {
        if (c == null || (c.ContainsKey("enabled") && !Convert.ToBoolean(c["enabled"]))) return;
        var bone = AnimTable.Str(c, "bone", "");
        var target = AnimTable.Str(c, "target", "");
        if (!_rest.ContainsKey(bone) || !_rest.ContainsKey(target)) return;
        var mix = AnimTable.F(c, "mix", 1);
        var mixR = AnimTable.F(c, "mixRotate", Convert.ToBoolean(c.ContainsKey("copyRotate") ? c["copyRotate"] : true) ? mix : 0);
        var mixX = AnimTable.F(c, "mixX", (Convert.ToBoolean(c.ContainsKey("copyPos") ? c["copyPos"] : false)) ? mix : 0);
        var mixY = AnimTable.F(c, "mixY", mixX);
        var mixS = AnimTable.F(c, "mixScale", Convert.ToBoolean(c.ContainsKey("copyScale") ? c["copyScale"] : true) ? mix : 0);
        var id = AnimTable.Str(c, "ref", AnimTable.Str(c, "name", "tf" + index));
        var row = SampleKeyed("transformClips", anim, id, t);
        if (row != null)
        {
            if (row.ContainsKey("mixRotate")) mixR = Convert.ToSingle(row["mixRotate"]);
            if (row.ContainsKey("mixX")) mixX = Convert.ToSingle(row["mixX"]);
            if (row.ContainsKey("mixY")) mixY = Convert.ToSingle(row["mixY"]);
            if (row.ContainsKey("mixScale")) mixS = Convert.ToSingle(row["mixScale"]);
        }
        var src = WorldOf(target, pose, new Dictionary<string, BoneLocal>());
        if (mixR > 0.001f)
        {
            var dst = WorldOf(bone, pose, new Dictionary<string, BoneLocal>());
            SetWorldRot(bone, pose, dst.rot + Shortest(dst.rot, src.rot) * mixR);
        }
        BoneLocal bp, tp;
        if (mixS > 0.001f && pose.TryGetValue(bone, out bp))
        {
            // The target's local scale, mixed in (the editor's transform).
            if (!pose.TryGetValue(target, out tp)) tp = _rest[target];
            bp.sx += (tp.sx - bp.sx) * mixS;
            bp.sy += (tp.sy - bp.sy) * mixS;
            pose[bone] = bp;
        }
        if (mixX > 0.001f || mixY > 0.001f)
        {
            var now = WorldOf(bone, pose, new Dictionary<string, BoneLocal>());
            SetWorldPos(bone, pose, now.x + (src.x - now.x) * mixX, now.y + (src.y - now.y) * mixY);
        }
    }

    void ApplyConstraintsOwn(Dictionary<string, BoneLocal> pose, string anim, float t, float dt, bool noPhys = false)
    {
        var ch = ChibiDict();
        var tfs = ch != null && ch.ContainsKey("transformCs") ? AsList(ch["transformCs"]) : new List<object>();
        var paths = ch != null && ch.ContainsKey("pathCs") ? AsList(ch["pathCs"]) : new List<object>();
        var phys = _wrapper != null ? _wrapper.physics : new List<AnimTable.PhysDef>();
        var order = ch != null && ch.ContainsKey("constraintOrder") ? AsList(ch["constraintOrder"]) : null;
        var steps = new List<string>();
        var args = new List<object>();
        if (order == null || order.Count == 0)
        {
            if (_wrapper != null) foreach (var ik in _wrapper.iks) { steps.Add("IK"); args.Add(ik); }
            if (tfs != null) for (int i = 0; i < tfs.Count; i++) { steps.Add("TF"); args.Add(new object[] { tfs[i], i }); }
            if (paths != null) for (int i = 0; i < paths.Count; i++) { steps.Add("Path"); args.Add(new object[] { paths[i], i }); }
            for (int i = 0; i < phys.Count; i++) { steps.Add("Phys"); args.Add(i); }
        }
        else
        {
            foreach (var o in order)
            {
                var r = Convert.ToString(o);
                var hit = false;
                if (_wrapper != null)
                    foreach (var ik in _wrapper.iks)
                        if (ik.name == r || ik.refName == r) { steps.Add("IK"); args.Add(ik); hit = true; break; }
                if (hit) continue;
                if (tfs != null)
                    for (int i = 0; i < tfs.Count; i++)
                    {
                        var d = AsDict(tfs[i]);
                        if (d != null && (AnimTable.Str(d, "ref", "") == r || AnimTable.Str(d, "name", "") == r))
                        { steps.Add("TF"); args.Add(new object[] { tfs[i], i }); hit = true; break; }
                    }
                if (hit) continue;
                if (paths != null)
                    for (int i = 0; i < paths.Count; i++)
                    {
                        var d = AsDict(paths[i]);
                        if (d != null && (AnimTable.Str(d, "ref", "") == r || AnimTable.Str(d, "name", "") == r))
                        { steps.Add("Path"); args.Add(new object[] { paths[i], i }); hit = true; break; }
                    }
                if (hit) continue;
                for (int i = 0; i < phys.Count; i++)
                    if (phys[i].bone == r) { steps.Add("Phys"); args.Add(i); break; }
            }
        }
        var hasPhys = false;
        for (int i = 0; i < steps.Count; i++)
        {
            if (steps[i] == "IK" && ikOn) ApplyIkOne(pose, (IkDef)args[i]);
            else if (steps[i] == "TF")
            {
                var pair = (object[])args[i];
                ApplyTransformOne(pose, AsDict(pair[0]), Convert.ToInt32(pair[1]), anim, t);
            }
            else if (steps[i] == "Path")
            {
                var pair = (object[])args[i];
                ApplyPathOne(pose, AsDict(pair[0]), Convert.ToInt32(pair[1]), anim, t);
            }
            else if (steps[i] == "Phys" && physicsOn && !noPhys)
            {
                hasPhys = true;
                ApplyPhysIndex(pose, dt, Convert.ToInt32(args[i]));
            }
        }
        if (!hasPhys && !noPhys) ApplyPhysOwn(pose, dt);
    }

    /// <summary>
    /// The two-bone solve as runtimex's solveTwoBone: in double, the reach
    /// kept 1e-6 inside full stretch. Near a straight limb acos amplifies
    /// float32 rounding (and a wider margin) into a visible bend.
    /// </summary>
    static bool SolveTwoBone(double ux, double uy, double lx, double ly, double tipX, double tipY, double tx, double ty, float bend, out float wantU, out float wantL)
    {
        wantU = 0f; wantL = 0f;
        var l1 = Math.Max(0.001, Math.Sqrt((lx - ux) * (lx - ux) + (ly - uy) * (ly - uy)));
        var l2 = Math.Max(0.001, Math.Sqrt((tipX - lx) * (tipX - lx) + (tipY - ly) * (tipY - ly)));
        var dx = tx - ux; var dy = ty - uy;
        var d = Math.Sqrt(dx * dx + dy * dy);
        if (d < 1e-6 || double.IsNaN(d)) return false;
        d = Math.Max(Math.Abs(l1 - l2) + 1e-6, Math.Min(l1 + l2 - 1e-6, d));
        var cosA = Math.Max(-1.0, Math.Min(1.0, (l1 * l1 + d * d - l2 * l2) / (2 * l1 * d)));
        var sign = bend < 0 ? -1.0 : 1.0;
        var shoulder = Math.Atan2(dy, dx) - Math.Acos(cosA) * sign;
        var ex = Math.Cos(shoulder) * l1; var ey = Math.Sin(shoulder) * l1;
        var elbow = Math.Atan2(dy - ey, dx - ex);
        wantU = (float)(shoulder * 180.0 / Math.PI + 90.0);
        wantL = (float)(elbow * 180.0 / Math.PI + 90.0);
        return true;
    }

    void ApplyIkOne(Dictionary<string, BoneLocal> pose, IkDef c)
    {
        if (!ikOn || c == null || !_rest.ContainsKey(c.bone) || !_rest.ContainsKey(c.target)) return;
        var mix = c.mix;
        var row = SampleKeyed("ikClips", _anim, string.IsNullOrEmpty(c.name) ? c.bone : c.name, _time);
        if (row != null && row.ContainsKey("mix")) mix = Convert.ToSingle(row["mix"]);
        if (mix <= 0.001f) return;
        var tw = WorldOf(c.target, pose, new Dictionary<string, BoneLocal>());
        if (c.chain >= 1f)
        {
            BoneLocal lb;
            if (!pose.TryGetValue(c.bone, out lb) || string.IsNullOrEmpty(lb.parent)) return;
            var upper = lb.parent;
            var wu = WorldOf(upper, pose, new Dictionary<string, BoneLocal>());
            var wl = WorldOf(c.bone, pose, new Dictionary<string, BoneLocal>());
            var tip = BoneTip(c.bone, pose);
            float wantU, wantL;
            if (!SolveTwoBone(wu.x, wu.y, wl.x, wl.y, tip.x, tip.y, tw.x, tw.y, c.bend, out wantU, out wantL)) return;
            var curU = WorldOf(upper, pose, new Dictionary<string, BoneLocal>()).rot;
            SetWorldRot(upper, pose, curU + Shortest(curU, wantU) * mix);
            var curL = WorldOf(c.bone, pose, new Dictionary<string, BoneLocal>()).rot;
            SetWorldRot(c.bone, pose, curL + Shortest(curL, wantL) * mix);
        }
        else
        {
            var w = WorldOf(c.bone, pose, new Dictionary<string, BoneLocal>());
            var want = Mathf.Atan2(tw.y - w.y, tw.x - w.x) * Mathf.Rad2Deg + 90f;
            SetWorldRot(c.bone, pose, w.rot + Shortest(w.rot, want) * mix);
        }
    }

    void BurstFxEvent(string evName, Dictionary<string, BoneLocal> pose)
    {
        if (!fxOn || string.IsNullOrEmpty(evName)) return;
        var ch = ChibiDict();
        var list = ch != null && ch.ContainsKey("particles") ? AsList(ch["particles"]) : null;
        if (list == null) return;
        foreach (var row in list)
        {
            var em = AsDict(row);
            if (em == null) continue;
            if (AnimTable.Str(em, "event", "") != evName) continue;
            var n = (int)AnimTable.F(em, "burst", 8);
            for (int i = 0; i < n; i++) FxSpawn(em, pose);
        }
    }

    void ApplyPhysIndex(Dictionary<string, BoneLocal> pose, float dt, int i)
    {
        ApplyPhysOneOwn(pose, dt, i);
    }

    Dictionary<string, object> PathByRef(string refName)
    {
        var ch = ChibiDict();
        var list = ch != null && ch.ContainsKey("pathCs") ? AsList(ch["pathCs"]) : null;
        if (list == null) return null;
        foreach (var row in list)
        {
            var d = AsDict(row);
            if (d != null && (AnimTable.Str(d, "ref", "") == refName || AnimTable.Str(d, "name", "") == refName)) return d;
        }
        return null;
    }

    Vector2 EmOrigin(Dictionary<string, object> em, Dictionary<string, BoneLocal> pose)
    {
        var ox = AnimTable.F(em, "ox", 0); var oy = AnimTable.F(em, "oy", 0);
        if (AnimTable.Str(em, "space", "bone") == "world")
        {
            var root = WorldOf("root", pose, new Dictionary<string, BoneLocal>());
            return new Vector2(root.x + ox, root.y + oy);
        }
        var w = WorldOf(AnimTable.Str(em, "bone", "root"), pose, new Dictionary<string, BoneLocal>());
        var r = w.rot * Mathf.Deg2Rad;
        return new Vector2(w.x + ox * Mathf.Cos(r) - oy * Mathf.Sin(r), w.y + ox * Mathf.Sin(r) + oy * Mathf.Cos(r));
    }

    void FxSpawn(Dictionary<string, object> em, Dictionary<string, BoneLocal> pose)
    {
        if (_fx.Count >= 400 || em == null) return;
        var origin = EmOrigin(em, pose);
        var mode = AnimTable.Str(em, "pathMode", "");
        var fromU = AnimTable.F(em, "pathFrom", 0);
        var toU = AnimTable.F(em, "pathTo", 1);
        var pathU = mode == "emit" ? fromU + FxRand() * (toU - fromU) : fromU;
        if (!string.IsNullOrEmpty(mode))
        {
            var path = PathByRef(AnimTable.Str(em, "pathRef", ""));
            if (path != null)
            {
                var at = PathSample(path, pathU);
                origin = new Vector2(at.x, at.y);
            }
        }
        var boneRot = 0f;
        if (AnimTable.Str(em, "space", "bone") != "world")
            boneRot = WorldOf(AnimTable.Str(em, "bone", "root"), pose, new Dictionary<string, BoneLocal>()).rot;
        var aw = Mathf.Max(0, AnimTable.F(em, "aw", 0));
        var ah = Mathf.Max(0, AnimTable.F(em, "ah", 0));
        origin.x += (FxRand() - 0.5f) * aw;
        origin.y += (FxRand() - 0.5f) * ah;
        var ang = (boneRot + AnimTable.F(em, "angle", -90) + (FxRand() - 0.5f) * AnimTable.F(em, "spread", 0)) * Mathf.Deg2Rad;
        var speed = Mathf.Max(0, AnimTable.F(em, "speed", 0) + (FxRand() - 0.5f) * 2f * AnimTable.F(em, "speedJitter", 0));
        var life = Mathf.Max(0.05f, AnimTable.F(em, "life", 0.6f) + (FxRand() - 0.5f) * 2f * AnimTable.F(em, "lifeJitter", 0));
        FxRand(); FxRand(); FxRand();
        _fx.Add(new FxP {
            x = origin.x, y = origin.y, vx = Mathf.Cos(ang) * speed, vy = Mathf.Sin(ang) * speed,
            life = life, max = life, size = AnimTable.F(em, "size", 4), size1 = AnimTable.F(em, "sizeEnd", 0),
            a0 = AnimTable.F(em, "alpha", 1), a1 = AnimTable.F(em, "alphaEnd", 0),
            g = AnimTable.F(em, "gravity", 0), drag = AnimTable.F(em, "drag", 0),
            color = AnimTable.Str(em, "color", "#ffffff"),
            pathMode = mode == "follow" ? "follow" : "",
            pathRef = AnimTable.Str(em, "pathRef", ""),
            pathFrom = fromU, pathTo = toU
        });
    }

    void StepFx(Dictionary<string, BoneLocal> pose, float dt)
    {
        if (!fxOn) return;
        dt = Mathf.Min(0.2f, Mathf.Max(0, dt));
        var born = _fx.Count;
        var ch = ChibiDict();
        var list = ch != null && ch.ContainsKey("particles") ? AsList(ch["particles"]) : null;
        if (_playing && list != null)
        {
            foreach (var row in list)
            {
                var em = AsDict(row);
                if (em == null) continue;
                var id = AnimTable.Str(em, "id", AnimTable.Str(em, "name", ""));
                var live = SampleKeyed("fxClips", _anim, id, _time);
                var on = !em.ContainsKey("enabled") || Convert.ToBoolean(em["enabled"]);
                var rate = AnimTable.F(em, "rate", 0);
                if (live != null)
                {
                    if (live.ContainsKey("enabled")) on = Convert.ToBoolean(live["enabled"]);
                    if (live.ContainsKey("rate")) rate = Convert.ToSingle(live["rate"]);
                }
                var was = _fxWas.ContainsKey(id) && _fxWas[id];
                _fxWas[id] = on;
                if (on && !was && AnimTable.Str(em, "mode", "") == "burst")
                {
                    var n = (int)AnimTable.F(em, "burst", 8);
                    for (int i = 0; i < n; i++) FxSpawn(em, pose);
                }
                if (!on || AnimTable.Str(em, "mode", "continuous") == "burst") continue;
                var acc = (_fxAcc.ContainsKey(id) ? _fxAcc[id] : 0) + rate * dt;
                while (acc >= 1f) { FxSpawn(em, pose); acc -= 1f; }
                _fxAcc[id] = acc;
            }
        }
        for (int i = born - 1; i >= 0; i--)
        {
            var p = _fx[i];
            if (p.pathMode == "follow")
            {
                p.life -= dt;
                var u = p.max > 0 ? Mathf.Clamp01(1f - p.life / p.max) : 1f;
                var path = PathByRef(p.pathRef);
                if (path != null)
                {
                    var at = PathSample(path, Mathf.Lerp(p.pathFrom, p.pathTo, u));
                    p.x = at.x; p.y = at.y;
                }
            }
            else
            {
                p.vy += p.g * dt;
                var damp = Mathf.Max(0, 1f - p.drag * dt);
                p.vx *= damp; p.vy *= damp;
                p.x += p.vx * dt; p.y += p.vy * dt;
                p.life -= dt;
            }
            if (p.life <= 0) _fx.RemoveAt(i);
            else _fx[i] = p;
        }
        DrawFx();
    }

    void DrawFx()
    {
        if (!fxOn || _fx.Count == 0) return;
        if (_fxQuad == null)
        {
            _fxQuad = new Mesh();
            _fxQuad.vertices = new[] { new Vector3(-0.5f,-0.5f,0), new Vector3(0.5f,-0.5f,0), new Vector3(-0.5f,0.5f,0), new Vector3(0.5f,0.5f,0) };
            _fxQuad.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            _fxQuad.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            _fxQuad.RecalculateBounds();
        }
        if (_fxMat == null)
        {
            var sh = Shader.Find("Sprites/Default");
            if (sh) _fxMat = new Material(sh);
        }
        if (_fxMat == null) return;
        foreach (var p in _fx)
        {
            var u = p.max > 0 ? Mathf.Clamp01(1f - p.life / p.max) : 1f;
            var size = Mathf.Lerp(p.size, p.size1, u);
            var a = Mathf.Lerp(p.a0, p.a1, u);
            Color col;
            ColorUtility.TryParseHtmlString(p.color, out col);
            col.a = a;
            _fxMat.color = col;
            var m = Matrix4x4.TRS(transform.TransformPoint(new Vector3(p.x, p.y, 0)), Quaternion.identity, Vector3.one * Mathf.Max(0.8f, size));
            Graphics.DrawMesh(_fxQuad, m, _fxMat, gameObject.layer);
        }
    }

    public void SetOutfit(string name)
    {
        var ch = ChibiDict();
        if (ch == null) return;
        ch["outfitActive"] = name ?? "";
        if (!string.IsNullOrEmpty(_anim) && _data != null) Sample(_anim, _time);
        else OverlayChibi();
    }

    public void OverlayChibi()
    {
        var ch = ChibiDict();
        if (ch == null) return;
        OverlayNamed("outfits", AnimTable.Str(ch, "outfitActive", ""));
        OverlayNamed("expressions", AnimTable.Str(ch, "exprActive", ""));
    }

    void OverlayNamed(string listKey, string active)
    {
        if (string.IsNullOrEmpty(active)) return;
        var ch = ChibiDict();
        if (ch == null || !ch.ContainsKey(listKey)) return;
        var list = AsList(ch[listKey]);
        if (list == null) return;
        foreach (var row in list)
        {
            var d = AsDict(row);
            if (d == null || AnimTable.Str(d, "name", "") != active) continue;
            var slots = AsDict(d.ContainsKey("slots") ? d["slots"] : null);
            if (slots == null) break;
            foreach (var kv in slots)
            {
                var spec = AsDict(kv.Value);
                if (spec == null) continue;
                var mr = Visual(kv.Key);
                if (mr == null) continue;
                var col = mr.sharedMaterial != null ? mr.sharedMaterial.color : Color.white;
                var vis = mr.gameObject.activeSelf;
                if (spec.ContainsKey("vis")) vis = Convert.ToBoolean(spec["vis"]);
                if (spec.ContainsKey("color"))
                {
                    Color parsed;
                    if (ColorUtility.TryParseHtmlString(Convert.ToString(spec["color"]), out parsed))
                    {
                        parsed.a = col.a;
                        col = parsed;
                    }
                }
                if (spec.ContainsKey("alpha")) col.a = Convert.ToSingle(spec["alpha"]);
                ApplySlot(kv.Key, vis, col);
                if (spec.ContainsKey("dark"))
                {
                    Color dk;
                    if (ColorUtility.TryParseHtmlString(Convert.ToString(spec["dark"]), out dk)) ApplySlotDark(kv.Key, dk);
                }
                if (spec.ContainsKey("attach")) ApplyAttachSpec(kv.Key, Convert.ToString(spec["attach"]));
            }
            break;
        }
    }

    public void SetSlotImage(string id, string url)
    {
        if (string.IsNullOrEmpty(id)) return;
        if (string.IsNullOrEmpty(url))
        {
            _imageOverride.Remove(id);
            if (!string.IsNullOrEmpty(_anim) && _data != null) Sample(_anim, _time);
            return;
        }
        if (_meshes.ContainsKey(id) && (_wrapper == null || !_wrapper.regions.ContainsKey(url)))
        {
            var external = TryLoadSlotTexture(url);
            if (external != null) return;
        }
        else if (!_spr.ContainsKey(url) && !_spr.ContainsKey(url + ".png"))
        {
            var tex = TryLoadSlotTexture(url);
            if (tex != null)
                _spr[url] = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        }
        _imageOverride[id] = url;
        ApplyAttach(id, url);
    }
    public void ApplyImageOverrides()
    {
        foreach (var kv in _imageOverride)
            ApplyAttach(kv.Key, kv.Value);
    }
    public bool IsMeshSlot(string id) { return _meshes.ContainsKey(id); }
    public List<string> MeshIds() { return new List<string>(_meshes.Keys); }

    Texture2D TryLoadSlotTexture(string url)
    {
        try
        {
            var path = url;
            if (url.StartsWith("file://")) path = url.Substring(7);
            if (!File.Exists(path)) return null;
            var bytes = File.ReadAllBytes(path);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!tex.LoadImage(bytes)) return null;
            tex.name = url;
            return tex;
        }
        catch { return null; }
    }

    public void SetExpr(string name)
    {
        var ch = ChibiDict();
        if (ch == null) return;
        ch["exprActive"] = name ?? "";
        if (!string.IsNullOrEmpty(_anim) && _data != null) Sample(_anim, _time);
        else
        {
            OverlayChibi();
            // The expression's offset and scale on the images.
            PlaceImages();
        }
    }


    void ApplyIkOwn(Dictionary<string, BoneLocal> pose)
    {
        if (!ikOn || _wrapper == null) return;
        foreach (var c in _wrapper.iks)
        {
            if (c.mix <= 0.001f || !_rest.ContainsKey(c.bone) || !_rest.ContainsKey(c.target)) continue;
            var tw = WorldOf(c.target, pose, new Dictionary<string, BoneLocal>());
            if (c.chain >= 1f)
            {
                BoneLocal lb;
                if (!pose.TryGetValue(c.bone, out lb) || string.IsNullOrEmpty(lb.parent)) continue;
                var upper = lb.parent;
                var wu = WorldOf(upper, pose, new Dictionary<string, BoneLocal>());
                var wl = WorldOf(c.bone, pose, new Dictionary<string, BoneLocal>());
                var tip = BoneTip(c.bone, pose);
                float wantU, wantL;
                if (!SolveTwoBone(wu.x, wu.y, wl.x, wl.y, tip.x, tip.y, tw.x, tw.y, c.bend, out wantU, out wantL)) continue;
                var curU = WorldOf(upper, pose, new Dictionary<string, BoneLocal>()).rot;
                SetWorldRot(upper, pose, curU + Shortest(curU, wantU) * c.mix);
                var curL = WorldOf(c.bone, pose, new Dictionary<string, BoneLocal>()).rot;
                SetWorldRot(c.bone, pose, curL + Shortest(curL, wantL) * c.mix);
            }
            else
            {
                var w = WorldOf(c.bone, pose, new Dictionary<string, BoneLocal>());
                var want = Mathf.Atan2(tw.y - w.y, tw.x - w.x) * Mathf.Rad2Deg + 90f;
                SetWorldRot(c.bone, pose, w.rot + Shortest(w.rot, want) * c.mix);
            }
        }
    }

    void ApplyPhysOwn(Dictionary<string, BoneLocal> pose, float dt)
    {
        if (!physicsOn || _wrapper == null) return;
        var list = _wrapper.physics;
        for (int i = 0; i < list.Count; i++) ApplyPhysOneOwn(pose, dt, i);
    }

    void ApplyPhysOneOwn(Dictionary<string, BoneLocal> pose, float dt, int i)
    {
        if (!physicsOn || _wrapper == null) return;
        var list = _wrapper.physics;
        if (i < 0 || i >= list.Count) return;
        while (_phys.Count < list.Count) _phys.Add(new PhysRun());
        var src = list[i];
        if (string.IsNullOrEmpty(src.bone) || !_rest.ContainsKey(src.bone)) return;
        dt = Mathf.Max(0f, dt);
        var p = _phys[i];
        var fk = WorldOf(src.bone, pose, new Dictionary<string, BoneLocal>());
        if (!p.init)
        {
            p.ux = fk.x; p.uy = fk.y; p.init = true;
        }
        var mix = src.mix;
        var inertia = src.inertia;
        var strength = src.strength;
        var damping = Mathf.Clamp(src.damping, 0f, 0.98f);
        var mass = Mathf.Max(0.05f, src.mass);
        var wind = src.wind;
        var gravity = -src.gravity;
        var lim = Mathf.Max(0f, src.limit) * dt;
        if (src.x > 0) { p.xOffset += Mathf.Clamp((p.ux - fk.x) * inertia, -lim, lim); p.ux = fk.x; }
        if (src.y > 0) { p.yOffset += Mathf.Clamp((p.uy - fk.y) * inertia, -lim, lim); p.uy = fk.y; }
        var remain = (double)p.remaining + dt;
        var stepD = 1.0 / Math.Max(1f, src.fps);
        var damp = Mathf.Pow(damping, 60f * (float)stepD);
        var m = (1f / mass) * (float)stepD;
        while (remain + 1e-12 >= stepD)
        {
            if (src.x > 0) { p.xVelocity += (wind - p.xOffset * strength) * m; p.xOffset += p.xVelocity * (float)stepD; p.xVelocity *= damp; }
            if (src.y > 0) { p.yVelocity += (gravity - p.yOffset * strength) * m; p.yOffset += p.yVelocity * (float)stepD; p.yVelocity *= damp; }
            if (src.rotate > 0) { p.rotateVelocity -= p.rotateOffset * strength * m; p.rotateOffset += p.rotateVelocity * (float)stepD; p.rotateVelocity *= damp; }
            remain -= stepD;
        }
        p.remaining = (float)remain;
        SetWorldPos(src.bone, pose, fk.x + p.xOffset * mix * src.x, fk.y + p.yOffset * mix * src.y);
        SetWorldRot(src.bone, pose, fk.rot + p.rotateOffset * mix * src.rotate);
    }

    static string Quote(string s) { return '"' + s + '"'; }
    Dictionary<string, BoneLocal> _lastPose;
    static Aff FromTRSS(float x, float y, float rot, float sx, float sy, float shear)
    {
        var r = rot * 0.0174532924f;
        var sh = Mathf.Tan(shear * 0.0174532924f);
        var co = Mathf.Cos(r); var si = Mathf.Sin(r);
        return new Aff { a = co * sx, b = si * sx, c = (co * sh - si) * sy, d = (si * sh + co) * sy, tx = x, ty = y };
    }
    static Aff MulAff(Aff p, Aff q)
    {
        return new Aff {
            a = p.a * q.a + p.c * q.b, b = p.b * q.a + p.d * q.b,
            c = p.a * q.c + p.c * q.d, d = p.b * q.c + p.d * q.d,
            tx = p.a * q.tx + p.c * q.ty + p.tx, ty = p.b * q.tx + p.d * q.ty + p.ty
        };
    }
    static Vector2 AffPoint(Aff m, float x, float y)
    {
        return new Vector2(m.a * x + m.c * y + m.tx, m.b * x + m.d * y + m.ty);
    }
    Aff AffOf(string id, Dictionary<string, BoneLocal> pose, Dictionary<string, Aff> cache)
    {
        Aff hit;
        if (cache.TryGetValue(id, out hit)) return hit;
        BoneLocal p;
        if (!pose.TryGetValue(id, out p)) p = new BoneLocal { sx = 1, sy = 1, inheritRot = true, inheritScale = true };
        var own = FromTRSS(0, 0, p.rot, p.sx, p.sy, p.shear);
        if (string.IsNullOrEmpty(p.parent) || !pose.ContainsKey(p.parent))
        {
            own.tx = p.x; own.ty = p.y;
            cache[id] = own;
            return own;
        }
        var parent = AffOf(p.parent, pose, cache);
        bool noPosScale = !p.inheritScale || p.transform == "noScale" || p.transform == "noScaleOrReflection";
        var posSpace = noPosScale ? new Aff { a = parent.a, b = parent.b, c = parent.c, d = parent.d, tx = parent.tx, ty = parent.ty } : parent;
        if (noPosScale)
        {
            var rotOnly = FromTRSS(0, 0, Mathf.Atan2(parent.b, parent.a) * 57.2957795f, 1, parent.a * parent.d - parent.b * parent.c < 0 ? -1 : 1, 0);
            posSpace = rotOnly; posSpace.tx = parent.tx; posSpace.ty = parent.ty;
        }
        var place = AffPoint(posSpace, p.x, p.y);
        Aff basis = new Aff { a = 1, b = 0, c = 0, d = 1 };
        if (p.transform == "onlyTranslation") basis = new Aff { a = 1, b = 0, c = 0, d = 1 };
        else if (p.transform == "noScale") basis = posSpace;
        else if (p.transform == "noScaleOrReflection")
        {
            float lenY = Mathf.Sqrt(parent.c * parent.c + parent.d * parent.d);
            if (lenY > 1e-6f)
            {
                float uyx = parent.c / lenY, uyy = parent.d / lenY;
                basis = new Aff { a = uyy, b = -uyx, c = uyx, d = uyy };
            }
        }
        else if (p.transform == "noRotationOrReflection")
        {
            float sxAbs = Mathf.Max(1e-6f, Mathf.Sqrt(parent.a * parent.a + parent.b * parent.b));
            float syAbs = Mathf.Abs(parent.a * parent.d - parent.b * parent.c) / sxAbs;
            basis = FromTRSS(0, 0, 0, sxAbs, syAbs, 0);
        }
        else if (p.inheritRot && p.inheritScale) basis = parent;
        else if (p.inheritRot) basis = posSpace;
        else if (p.inheritScale) basis = FromTRSS(0, 0, 0, Mathf.Sqrt(parent.a * parent.a + parent.b * parent.b), (parent.a * parent.d - parent.b * parent.c) / Mathf.Max(1e-6f, Mathf.Sqrt(parent.a * parent.a + parent.b * parent.b)), 0);
        basis.tx = 0; basis.ty = 0;
        var world = MulAff(basis, own);
        world.tx = place.x; world.ty = place.y;
        cache[id] = world;
        return world;
    }
    void WriteBasis(string id, Aff m)
    {
        Mesh mesh;
        if (!_basis.TryGetValue(id, out mesh))
        {
            var go = new GameObject(id + "-draw");
            go.transform.SetParent(transform, false);
            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            var sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
            if (sh) mr.sharedMaterial = new Material(sh);
            mr.enabled = false;
            mesh = new Mesh();
            mesh.MarkDynamic();
            mf.sharedMesh = mesh;
            _basis[id] = mesh;
        }
        var o = AffPoint(m, 0, 0);
        var x = AffPoint(m, 1, 0);
        var y = AffPoint(m, 0, 1);
        mesh.vertices = new[] { new Vector3(o.x, o.y, 0), new Vector3(x.x, x.y, 0), new Vector3(y.x, y.y, 0) };
        mesh.triangles = new[] { 0, 1, 2 };
        mesh.RecalculateBounds();
    }
    public string ReportBones()
    {
        if (_lastPose == null) return "{}";
        var cache = new Dictionary<string, Aff>();
        var parts = new List<string>();
        foreach (var id in _lastPose.Keys)
        {
            var m = AffOf(id, _lastPose, cache);
            parts.Add(Quote(id) + ":{" + Quote("a") + ":" + m.a + "," + Quote("b") + ":" + m.b + "," + Quote("c") + ":" + m.c + "," + Quote("d") + ":" + m.d + "," + Quote("tx") + ":" + m.tx + "," + Quote("ty") + ":" + m.ty + "}");
        }
        return "{" + string.Join(",", parts.ToArray()) + "}";
    }
    public bool TryBoneMatrix(string id, out float a, out float b, out float c, out float d, out float tx, out float ty)
    {
        a = b = c = d = tx = ty = 0f;
        if (string.IsNullOrEmpty(id) || _lastPose == null || !_lastPose.ContainsKey(id)) return false;
        var m = AffOf(id, _lastPose, new Dictionary<string, Aff>());
        a = m.a; b = m.b; c = m.c; d = m.d; tx = m.tx; ty = m.ty;
        return true;
    }
    public bool TryBonePoint(string id, float lx, float ly, out float x, out float y)
    {
        x = y = 0f;
        float a, b, c, d, tx, ty;
        if (!TryBoneMatrix(id, out a, out b, out c, out d, out tx, out ty)) return false;
        x = a * lx + c * ly + tx;
        y = b * lx + d * ly + ty;
        return true;
    }
    // Point attachments (chibi.points): named spots on bones. A point with a skin
    // set exists only while that skin is on; before any SetSkin it is "default".
    public string CurrentSkin = "";

    List<Dictionary<string, object>> LivePoints()
    {
        var list = new List<Dictionary<string, object>>();
        var chibi = ChibiDict();
        if (chibi == null || !chibi.ContainsKey("points")) return list;
        var rows = chibi["points"] as List<object>;
        if (rows == null) return list;
        var cur = string.IsNullOrEmpty(CurrentSkin) ? "default" : CurrentSkin;
        foreach (var row in rows)
        {
            var p = AsDict(row);
            if (p == null) continue;
            var sk = AnimTable.Str(p, "skin", "");
            if (sk != "" && sk != cur) continue;
            list.Add(p);
        }
        return list;
    }

    public string[] PointNames()
    {
        var names = new List<string>();
        foreach (var p in LivePoints()) names.Add(AnimTable.Str(p, "name", ""));
        return names.ToArray();
    }

    // Same space as TryBonePoint, rot in degrees. Same formula as animx.pointWorld.
    public bool TryGetPoint(string name, out float x, out float y, out float rot)
    {
        x = y = rot = 0f;
        foreach (var p in LivePoints())
        {
            if (AnimTable.Str(p, "name", "") != name) continue;
            float a, b, c, d, tx, ty;
            if (!TryBoneMatrix(AnimTable.Str(p, "bone", ""), out a, out b, out c, out d, out tx, out ty)) return false;
            float lx = AnimTable.F(p, "x", 0f), ly = AnimTable.F(p, "y", 0f);
            float r = AnimTable.F(p, "rot", 0f) * Mathf.Deg2Rad;
            x = a * lx + c * ly + tx;
            y = b * lx + d * ly + ty;
            float dx = a * Mathf.Cos(r) + c * Mathf.Sin(r);
            float dy = b * Mathf.Cos(r) + d * Mathf.Sin(r);
            rot = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
            return true;
        }
        return false;
    }

    // The point in Unity world space, for placing effects and child objects.
    public bool TryGetWorldPoint(string name, out Vector3 position, out float rot)
    {
        position = Vector3.zero;
        float x, y;
        if (!TryGetPoint(name, out x, out y, out rot)) return false;
        position = transform.localToWorldMatrix.MultiplyPoint3x4(new Vector3(x, y, 0f));
        return true;
    }

    public string ReportPoints()
    {
        var parts = new List<string>();
        foreach (var name in PointNames())
        {
            float x, y, rot;
            if (!TryGetPoint(name, out x, out y, out rot)) continue;
            parts.Add(Quote(name) + ":{" + Quote("x") + ":" + x.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," + Quote("y") + ":" + y.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," + Quote("rot") + ":" + rot.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "}");
        }
        return "{" + string.Join(",", parts.ToArray()) + "}";
    }

    public bool TryBoneWorldPoint(string id, float lx, float ly, out float x, out float y)
    {
        x = y = 0f;
        float cx, cy;
        if (!TryBonePoint(id, lx, ly, out cx, out cy)) return false;
        var w = transform.localToWorldMatrix.MultiplyPoint3x4(new Vector3(cx, cy, 0f));
        x = w.x; y = w.y;
        return true;
    }
    public string ReportLocal(string id)
    {
        if (_lastPose == null || !_lastPose.ContainsKey(id)) return "null";
        var p = _lastPose[id];
        return "{" + Quote("x") + ":" + p.x + "," + Quote("y") + ":" + p.y + "," + Quote("rot") + ":" + p.rot + "," + Quote("sx") + ":" + p.sx + "," + Quote("sy") + ":" + p.sy + "}";
    }
    public string ReportDrawn()
    {
        var parts = new List<string>();
        foreach (var kv in _basis)
        {
            var v = kv.Value.vertices;
            if (v == null || v.Length < 3) continue;
            parts.Add(Quote(kv.Key.Replace("-draw", "")) + ":{" + Quote("a") + ":" + (v[1].x - v[0].x) + "," + Quote("b") + ":" + (v[1].y - v[0].y) + "," + Quote("c") + ":" + (v[2].x - v[0].x) + "," + Quote("d") + ":" + (v[2].y - v[0].y) + "," + Quote("tx") + ":" + v[0].x + "," + Quote("ty") + ":" + v[0].y + "}");
        }
        return "{" + string.Join(",", parts.ToArray()) + "}";
    }
    public bool SlotCenter(string id, out Vector3 center)
    {
        center = Vector3.zero;
        MeshFilter mf;
        if (!_quads.TryGetValue(id, out mf) || mf == null || mf.sharedMesh == null) return false;
        var v = mf.sharedMesh.vertices;
        if (v == null || v.Length == 0) return false;
        var s = Vector3.zero;
        foreach (var p in v) s += p;
        center = s / v.Length;
        return true;
    }
    static Vector2 QuadUv(Vector2 p00, Vector2 p10, Vector2 p01, Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 p)
    {
        var e1 = p10 - p00; var e2 = p01 - p00; var d = p - p00;
        var det = e1.x * e2.y - e1.y * e2.x;
        if (Mathf.Abs(det) < 1e-8f) return uv0;
        var u = (d.x * e2.y - d.y * e2.x) / det;
        var v = (e1.x * d.y - e1.y * d.x) / det;
        return uv0 + (uv1 - uv0) * u + (uv2 - uv0) * v;
    }
    List<Vector2> ClipLocal(Dictionary<string, Aff> aff, SlotDef s, Aff slotM)
    {
        var bone = string.IsNullOrEmpty(s.clipBone) ? s.bone : s.clipBone;
        Aff cm;
        if (!aff.TryGetValue(bone, out cm)) return null;
        var same = bone == s.bone;
        var pts = new List<Vector2>();
        foreach (var part in s.clip.Split(';'))
        {
            var xy = part.Split(',');
            if (xy.Length < 2) continue;
            float x, y;
            if (!float.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) || !float.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)) continue;
            if (same) pts.Add(new Vector2(x, y));
            else
            {
                var wpt = AffPoint(cm, x, y);
                pts.Add(InvAff(slotM, wpt.x, wpt.y));
            }
        }
        return pts.Count >= 3 ? pts : null;
    }
    List<Vector2> ClipWorld(Dictionary<string, Aff> aff, SlotDef s)
    {
        var bone = string.IsNullOrEmpty(s.clipBone) ? s.bone : s.clipBone;
        Aff cm;
        if (!aff.TryGetValue(bone, out cm)) return null;
        var pts = new List<Vector2>();
        foreach (var part in s.clip.Split(';'))
        {
            var xy = part.Split(',');
            if (xy.Length < 2) continue;
            float x, y;
            if (!float.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) || !float.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)) continue;
            pts.Add(AffPoint(cm, x, y));
        }
        return pts.Count >= 3 ? pts : null;
    }
    static bool Inside(Vector2 a, Vector2 b, Vector2 p)
    {
        return (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x) >= -1e-5f;
    }
    static float SignedArea(List<Vector2> poly)
    {
        float a = 0f;
        for (int i = 0; i < poly.Count; i++)
        {
            var p = poly[i];
            var q = poly[(i + 1) % poly.Count];
            a += p.x * q.y - q.x * p.y;
        }
        return a * 0.5f;
    }
    static Vector2 CrossEdge(Vector2 a, Vector2 b, Vector2 p, Vector2 q)
    {
        var r = q - p; var s = b - a;
        var den = r.x * s.y - r.y * s.x;
        if (Mathf.Abs(den) < 1e-8f) return q;
        var u = ((a.x - p.x) * s.y - (a.y - p.y) * s.x) / den;
        return p + r * u;
    }
    static float PolyTurn(Vector2 a, Vector2 b, Vector2 c)
    {
        return (b.x - a.x) * (c.y - b.y) - (b.y - a.y) * (c.x - b.x);
    }
    static bool ConvexRing(List<Vector2> pts)
    {
        var n = pts.Count;
        if (n < 3) return false;
        for (int i = 0; i < n; i++)
            if (PolyTurn(pts[i], pts[(i + 1) % n], pts[(i + 2) % n]) < -1e-4f) return false;
        return true;
    }
    static bool RayInside(List<Vector2> pts, float x, float y)
    {
        var hits = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            if ((a.y > y) == (b.y > y)) continue;
            var xint = a.x + (b.x - a.x) * (y - a.y) / (b.y - a.y);
            if (xint > x) hits++;
        }
        return hits % 2 == 1;
    }
    static bool ProperCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        var o1 = PolyTurn(a, b, c);
        var o2 = PolyTurn(a, b, d);
        var o3 = PolyTurn(c, d, a);
        var o4 = PolyTurn(c, d, b);
        if (Mathf.Abs(o1) <= 1e-6f || Mathf.Abs(o2) <= 1e-6f || Mathf.Abs(o3) <= 1e-6f || Mathf.Abs(o4) <= 1e-6f) return false;
        return o1 * o2 < 0f && o3 * o4 < 0f;
    }
    static bool DiagonalInside(List<Vector2> pts, int i, int j)
    {
        var n = pts.Count;
        if (j == i || (j + 1) % n == i || (i + 1) % n == j) return false;
        var a = pts[i];
        var b = pts[j];
        for (int e = 0; e < n; e++)
        {
            var e2 = (e + 1) % n;
            if (e == i || e == j || e2 == i || e2 == j) continue;
            if (ProperCross(a, b, pts[e], pts[e2])) return false;
        }
        return RayInside(pts, (a.x + b.x) * 0.5f, (a.y + b.y) * 0.5f);
    }
    static List<Vector2> Walk(List<Vector2> pts, int from, int to)
    {
        var ring = new List<Vector2>();
        var k = from;
        while (true)
        {
            ring.Add(pts[k]);
            if (k == to) break;
            k = (k + 1) % pts.Count;
            if (ring.Count > pts.Count + 1) return new List<Vector2>();
        }
        return ring;
    }
    static bool FinitePoint(Vector2 p)
    {
        return !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsInfinity(p.x) && !float.IsInfinity(p.y);
    }
    static bool AreaOk(List<Vector2> poly)
    {
        var area = SignedArea(poly);
        if (float.IsNaN(area) || float.IsInfinity(area)) return false;
        return Mathf.Abs(area * 2f) >= 1e-4f;
    }
    // Null means a non-finite coordinate. An empty list is a ring that collapsed.
    static List<Vector2> CleanRing(List<Vector2> pts)
    {
        var cleaned = new List<Vector2>();
        if (pts == null) return cleaned;
        for (int i = 0; i < pts.Count; i++)
        {
            var p = pts[i];
            if (!FinitePoint(p)) return null;
            if (cleaned.Count == 0 || (cleaned[cleaned.Count - 1] - p).sqrMagnitude > 1e-10f)
                cleaned.Add(p);
        }
        while (cleaned.Count >= 2 && (cleaned[0] - cleaned[cleaned.Count - 1]).sqrMagnitude <= 1e-10f)
            cleaned.RemoveAt(cleaned.Count - 1);
        return cleaned;
    }
    static bool BlocksEar(Vector2 a, Vector2 b, Vector2 c, Vector2 p)
    {
        if ((p - a).sqrMagnitude <= 1e-8f || (p - b).sqrMagnitude <= 1e-8f || (p - c).sqrMagnitude <= 1e-8f) return false;
        var c1 = PolyTurn(a, b, p);
        var c2 = PolyTurn(b, c, p);
        var c3 = PolyTurn(c, a, p);
        return c1 >= -1e-4f && c2 >= -1e-4f && c3 >= -1e-4f;
    }
    static List<List<Vector2>> ConvexParts(List<Vector2> pts)
    {
        var empty = new List<List<Vector2>>();
        var ring = CleanRing(pts);
        if (ring == null || ring.Count < 3 || !AreaOk(ring)) return empty;
        if (SignedArea(ring) < 0f) ring.Reverse();
        if (ConvexRing(ring))
        {
            var only = new List<List<Vector2>>();
            only.Add(ring);
            return only;
        }
        var result = new List<List<Vector2>>();
        var guard = 0;
        var limit = ring.Count * ring.Count + 4;
        while (ring.Count > 3)
        {
            guard++;
            if (guard > limit) return empty;
            var n = ring.Count;
            var found = false;
            for (int i = 0; i < n; i++)
            {
                var prev = ring[(i + n - 1) % n];
                var cur = ring[i];
                var next = ring[(i + 1) % n];
                var turn = PolyTurn(prev, cur, next);
                if (turn < -1e-4f) continue;
                var blocked = false;
                for (int k = 0; k < n; k++)
                {
                    if (k == i || k == (i + n - 1) % n || k == (i + 1) % n) continue;
                    if (BlocksEar(prev, cur, next, ring[k])) { blocked = true; break; }
                }
                if (blocked) continue;
                if (turn > 1e-4f)
                {
                    var tri = new List<Vector2>();
                    tri.Add(prev); tri.Add(cur); tri.Add(next);
                    result.Add(tri);
                }
                ring.RemoveAt(i);
                found = true;
                break;
            }
            if (!found) return empty;
        }
        if (ring.Count == 3 && PolyTurn(ring[0], ring[1], ring[2]) > 1e-4f)
        {
            var last = new List<Vector2>();
            last.Add(ring[0]); last.Add(ring[1]); last.Add(ring[2]);
            result.Add(last);
        }
        foreach (var piece in result)
            if (!ConvexRing(piece)) return empty;
        return result;
    }
    static List<Vector2> ClipPoly(List<Vector2> subj, List<Vector2> clip)
    {
        var output = new List<Vector2>(subj);
        for (int i = 0; i < clip.Count; i++)
        {
            if (output.Count == 0) break;
            var a = clip[i]; var b = clip[(i + 1) % clip.Count];
            var input = output; output = new List<Vector2>();
            var prev = input[input.Count - 1];
            foreach (var cur in input)
            {
                var cin = Inside(a, b, cur); var pin = Inside(a, b, prev);
                if (cin)
                {
                    if (!pin) output.Add(CrossEdge(a, b, prev, cur));
                    output.Add(cur);
                }
                else if (pin) output.Add(CrossEdge(a, b, prev, cur));
                prev = cur;
            }
        }
        return output;
    }
    public string ReportUv(string id)
    {
        MeshFilter mf;
        if (!_quads.TryGetValue(id, out mf) || mf == null || mf.sharedMesh == null) return "null";
        var uv = mf.sharedMesh.uv;
        var parts = new List<string>();
        if (uv != null) foreach (var p in uv) parts.Add("[" + p.x + "," + p.y + "]");
        return "[" + string.Join(",", parts.ToArray()) + "]";
    }
    public string ReportMesh(string id)
    {
        MeshFilter mf;
        if (!_meshes.TryGetValue(id, out mf) || mf == null || mf.sharedMesh == null) return "null";
        var v = mf.sharedMesh.vertices;
        var parts = new List<string>();
        if (v != null) foreach (var p in v) parts.Add("[" + p.x + "," + p.y + "]");
        return "[" + string.Join(",", parts.ToArray()) + "]";
    }
    public string ReportMeshUv(string id)
    {
        MeshFilter mf;
        if (!_meshes.TryGetValue(id, out mf) || mf == null || mf.sharedMesh == null) return "null";
        var uv = mf.sharedMesh.uv;
        var parts = new List<string>();
        if (uv != null) foreach (var p in uv) parts.Add("[" + p.x + "," + p.y + "]");
        return "[" + string.Join(",", parts.ToArray()) + "]";
    }
    public string ReportMeshTris(string id)
    {
        MeshFilter mf;
        if (!_meshes.TryGetValue(id, out mf) || mf == null || mf.sharedMesh == null) return "null";
        var t = mf.sharedMesh.triangles;
        var parts = new List<string>();
        if (t != null) foreach (var n in t) parts.Add(n.ToString(CultureInfo.InvariantCulture));
        return "[" + string.Join(",", parts.ToArray()) + "]";
    }
    public int AuthorTriCount(string id)
    {
        if (_wrapper == null || _wrapper.meshes == null) return -1;
        MeshDef md;
        if (!_wrapper.meshes.TryGetValue(id, out md) || md.tris == null) return -1;
        return md.tris.Count;
    }
    public string ReportQuads()
    {
        var parts = new List<string>();
        foreach (var kv in _quads)
        {
            if (kv.Value == null || kv.Value.sharedMesh == null) continue;
            var v = kv.Value.sharedMesh.vertices;
            var pts = new List<string>();
            foreach (var p in v) pts.Add("[" + p.x + "," + p.y + "]");
            parts.Add(Quote(kv.Key) + ":[" + string.Join(",", pts.ToArray()) + "]");
        }
        return "{" + string.Join(",", parts.ToArray()) + "}";
    }
    public string ReportSlot(string id)
    {
        MeshFilter mf;
        if (!_quads.TryGetValue(id, out mf) || mf == null || mf.sharedMesh == null) return "null";
        var v = mf.sharedMesh.vertices;
        var parts = new List<string>();
        foreach (var p in v) parts.Add("[" + p.x + "," + p.y + "]");
        var tex = "";
        var mr = mf.GetComponent<MeshRenderer>();
        if (mr && mr.sharedMaterial && mr.sharedMaterial.mainTexture) tex = mr.sharedMaterial.mainTexture.name;
        return "{" + Quote("verts") + ":[" + string.Join(",", parts.ToArray()) + "]," + Quote("texture") + ":" + Quote(tex) + "}";
    }
    public string ReportRenderers()
    {
        var n = 0; var tex = 0; var mat = 0;
        foreach (var kv in _quads)
        {
            var mr = kv.Value ? kv.Value.GetComponent<MeshRenderer>() : null;
            if (mr) { n++; if (mr.sharedMaterial && mr.sharedMaterial.mainTexture) tex++; if (mr.sharedMaterial) mat++; }
        }
        foreach (var kv in _slots)
        {
            if (kv.Value && kv.Value.sprite) { n++; if (kv.Value.sprite.texture) tex++; if (kv.Value.sharedMaterial) mat++; }
        }
        foreach (var kv in _meshes)
        {
            var mr = kv.Value ? kv.Value.GetComponent<MeshRenderer>() : null;
            if (mr) { n++; if (mr.sharedMaterial && mr.sharedMaterial.mainTexture) tex++; if (mr.sharedMaterial) mat++; }
        }
        return "{" + Quote("renderers") + ":" + n + "," + Quote("textures") + ":" + tex + "," + Quote("materials") + ":" + mat + "}";
    }
    public string ReportFx()
    {
        var parts = new List<string>();
        foreach (var p in _fx) parts.Add("{" + Quote("x") + ":" + p.x + "," + Quote("y") + ":" + p.y + "," + Quote("life") + ":" + p.life + "}");
        return "[" + string.Join(",", parts.ToArray()) + "]";
    }
    public string ReportEvents()
    {
        var parts = new List<string>();
        foreach (var n in events) parts.Add(Quote(n));
        return "[" + string.Join(",", parts.ToArray()) + "]";
    }
    void WritePose(Dictionary<string, BoneLocal> pose)
    {
        _lastPose = pose;
        var aff = new Dictionary<string, Aff>();
        foreach (var kv in pose)
        {
            var m = AffOf(kv.Key, pose, aff);
            WriteBasis(kv.Key, m);
            Transform tr;
            if (!_bones.TryGetValue(kv.Key, out tr) || !tr) continue;
            var p = kv.Value;
            tr.localPosition = new Vector3(p.x, p.y, 0);
            tr.localRotation = Quaternion.Euler(0, 0, p.rot);
            tr.localScale = new Vector3(p.sx, p.sy, 1);
        }
        PlaceQuads(aff);
    }
    static string SlotShader(string blend)
    {
        if (blend == "multiply") return "Chibi/Multiply";
        if (blend == "add" || blend == "additive" || blend == "plus-lighter") return "Chibi/Add";
        return "Sprites/Default";
    }
    Vector2[] ImageCornerUv(string id)
    {
        Vector4 reg;
        var page = PageTex(id);
        if (page != null && _wrapper != null && !string.IsNullOrEmpty(id) && _wrapper.regions.TryGetValue(id, out reg) && reg.z > 1f && reg.w > 1f)
        {
            reg = RegionFrame(id, reg);
            var tw = Mathf.Max(1f, page.width);
            var th = Mathf.Max(1f, page.height);
            var texH = PageH(id, th);
            var u0 = reg.x / tw;
            var u1 = (reg.x + reg.z) / tw;
            var vTop = (texH - reg.y) / th;
            var vBot = (texH - reg.y - reg.w) / th;
            // p00 is the low local Y (y up), the bottom of the image, as in ShowSprite.
            return new[] { new Vector2(u0, vBot), new Vector2(u1, vBot), new Vector2(u0, vTop), new Vector2(u1, vTop) };
        }
        return new[] { new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 0f), new Vector2(1f, 0f) };
    }
    List<List<List<Vector2>>> PieceSets(List<List<Vector2>> contours)
    {
        if (contours == null || contours.Count == 0) return null;
        var sets = new List<List<List<Vector2>>>();
        foreach (var contour in contours)
        {
            if (contour == null || contour.Count < 3) return null;
            if (SignedArea(contour) < 0f) contour.Reverse();
            var pieces = ConvexParts(contour);
            if (pieces == null || pieces.Count == 0) return null;
            sets.Add(pieces);
        }
        return sets;
    }
    bool ClipSubjects(List<List<Vector2>> subjP, List<List<Vector2>> subjU, List<List<List<Vector2>>> pieceSets, out List<List<Vector2>> outP, out List<List<Vector2>> outU)
    {
        outP = subjP;
        outU = subjU;
        if (pieceSets == null)
        {
            outP = new List<List<Vector2>>();
            outU = new List<List<Vector2>>();
            return false;
        }
        foreach (var pieces in pieceSets)
        {
            var nextP = new List<List<Vector2>>();
            var nextU = new List<List<Vector2>>();
            for (int si = 0; si < outP.Count; si++)
            {
                foreach (var piece in pieces)
                {
                    var pp = new List<Vector2>();
                    var pu = new List<Vector2>();
                    ClipPolyUv(new List<Vector2>(outP[si]), new List<Vector2>(outU[si]), piece, pp, pu);
                    if (pp.Count < 3 || pu.Count != pp.Count) continue;
                    var bad = false;
                    for (int k = 0; k < pp.Count; k++)
                    {
                        if (float.IsNaN(pp[k].x) || float.IsNaN(pp[k].y) || float.IsNaN(pu[k].x) || float.IsNaN(pu[k].y)
                            || float.IsInfinity(pp[k].x) || float.IsInfinity(pp[k].y) || float.IsInfinity(pu[k].x) || float.IsInfinity(pu[k].y)) bad = true;
                    }
                    if (bad) continue;
                    nextP.Add(pp);
                    nextU.Add(pu);
                }
            }
            outP = nextP;
            outU = nextU;
            if (outP.Count == 0) return false;
        }
        return outP.Count > 0;
    }
    void PlaceQuads(Dictionary<string, Aff> aff)
    {
        if (_data == null || _data.slots == null) return;
        foreach (var s in _data.slots)
        {
            MeshFilter mf;
            if (!_quads.TryGetValue(s.id, out mf) || !mf) continue;
            Aff m;
            if (!aff.TryGetValue(s.bone, out m)) continue;
            var sc = s.scale > 0 ? s.scale : 1f;
            float asx = s.asx, asy = s.asy, sax = s.ax, say = s.ay;
            AttScale(s.id, ShownAttach(s.id), ref asx, ref asy);
            ExprPlace(s.id, ref sax, ref say, ref asx, ref asy);
            var w = (s.w > 0 ? s.w : 16f) * sc * asx;
            var h = (s.h > 0 ? s.h : 16f) * sc * asy;
            // y up and oy from the image's top: bottom -(1 - oy) h, top oy h.
            var x0 = -s.ox * w;
            var y0 = -(1f - s.oy) * h;
            var x1 = (1f - s.ox) * w;
            var y1 = s.oy * h;
            var rad = -s.arot * Mathf.Deg2Rad;
            var co = Mathf.Cos(rad); var si = Mathf.Sin(rad);
            // inheritRot false (eyes by default): placed through the bone, the
            // image keeps its own angle and takes only the bone's world scale.
            var bsx = Mathf.Sqrt(m.a * m.a + m.b * m.b);
            var bsy = bsx > 1e-8f ? (m.a * m.d - m.b * m.c) / bsx : 1f;
            var own = AffPoint(m, sax, -say);
            Vector2 Place(float x, float y)
            {
                if (!s.inheritRot)
                {
                    float xs = x * bsx, ys = y * bsy;
                    return new Vector2(own.x + xs * co - ys * si, own.y + xs * si + ys * co);
                }
                return AffPoint(m, sax + x * co - y * si, -say + x * si + y * co);
            }
            var p00 = Place(x0, y0);
            var p10 = Place(x1, y0);
            var p01 = Place(x0, y1);
            var p11 = Place(x1, y1);
            // A trimmed region covers only part of the image box; the plain quad shrinks to it.
            Vector4 trim;
            var q00 = p00; var q10 = p10; var q01 = p01; var q11 = p11;
            if (_quadTrim.TryGetValue(s.id, out trim) && (trim.x > 0f || trim.y > 0f || trim.z < 1f || trim.w < 1f))
            {
                Vector2 At(float fx, float fy)
                {
                    return Place(x0 + (x1 - x0) * fx, y0 + (y1 - y0) * fy);
                }
                q00 = At(trim.x, trim.y); q10 = At(trim.z, trim.y);
                q01 = At(trim.x, trim.w); q11 = At(trim.z, trim.w);
            }
            List<AnimTable.ClipRange> ranges = null;
            var inWindow = _useClipRanges && _clipWindow != null && _clipWindow.TryGetValue(s.id, out ranges) && ranges != null && ranges.Count > 0;
            if (_useClipRanges)
            {
                if (!inWindow)
                {
                    mf.sharedMesh.Clear();
                    mf.sharedMesh.vertices = new[] {
                        new Vector3(q00.x, q00.y, 0), new Vector3(q10.x, q10.y, 0),
                        new Vector3(q01.x, q01.y, 0), new Vector3(q11.x, q11.y, 0)
                    };
                    mf.sharedMesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
                    Vector2[] plain;
                    if (_quadUv.TryGetValue(s.id, out plain) && plain != null && plain.Length == 4)
                        mf.sharedMesh.uv = plain;
                    mf.sharedMesh.RecalculateBounds();
                    continue;
                }
            }
            else if (string.IsNullOrEmpty(s.clip))
            {
                mf.sharedMesh.vertices = new[] {
                    new Vector3(q00.x, q00.y, 0), new Vector3(q10.x, q10.y, 0),
                    new Vector3(q01.x, q01.y, 0), new Vector3(q11.x, q11.y, 0)
                };
                Vector2[] plain;
                if (_quadUv.TryGetValue(s.id, out plain) && plain != null && plain.Length == 4)
                    mf.sharedMesh.uv = plain;
                mf.sharedMesh.RecalculateBounds();
                continue;
            }
            var contours = new List<List<Vector2>>();
            if (_useClipRanges)
            {
                foreach (var range in ranges) contours.Add(RangeContour(aff, range));
            }
            else contours.Add(ClipWorld(aff, s));
            var pieceSets = PieceSets(contours);
            // The attachment shown now (keys, outfits, sequences), not the setup one.
            var shownKey = ShownAttach(s.id);
            var uvKey = string.IsNullOrEmpty(shownKey) ? s.id : shownKey;
            var srcUv = ImageCornerUv(uvKey);
            var uv00 = srcUv[0];
            var uv10 = srcUv[1];
            var uv01 = srcUv[2];
            var uv11 = srcUv.Length > 3 ? srcUv[3] : uv00 + (uv10 - uv00) + (uv01 - uv00);
            var triP = new[] {
                new[] { new Vector2(p00.x, p00.y), new Vector2(p10.x, p10.y), new Vector2(p11.x, p11.y) },
                new[] { new Vector2(p00.x, p00.y), new Vector2(p11.x, p11.y), new Vector2(p01.x, p01.y) }
            };
            var triU = new[] {
                new[] { uv00, uv10, uv11 },
                new[] { uv00, uv11, uv01 }
            };
            var subjP = new List<List<Vector2>>();
            var subjU = new List<List<Vector2>>();
            for (int ti = 0; ti < triP.Length; ti++)
            {
                subjP.Add(new List<Vector2>(triP[ti]));
                subjU.Add(new List<Vector2>(triU[ti]));
            }
            List<List<Vector2>> doneP;
            List<List<Vector2>> doneU;
            var clippedOk = ClipSubjects(subjP, subjU, pieceSets, out doneP, out doneU);
            var outV = new List<Vector3>();
            var outU = new List<Vector2>();
            var outT = new List<int>();
            if (clippedOk)
            {
                for (int pi = 0; pi < doneP.Count; pi++)
                {
                    var pp = doneP[pi];
                    var pu = doneU[pi];
                    var basis = outV.Count;
                    for (int k = 0; k < pp.Count; k++)
                    {
                        outV.Add(new Vector3(pp[k].x, pp[k].y, 0f));
                        outU.Add(pu[k]);
                    }
                    for (int k = 1; k < pp.Count - 1; k++)
                    {
                        outT.Add(basis);
                        outT.Add(basis + k);
                        outT.Add(basis + k + 1);
                    }
                }
            }
            if (outV.Count < 3 || outT.Count < 3)
            {
                ClearRenderMesh(mf.sharedMesh);
                continue;
            }
            mf.sharedMesh.Clear();
            mf.sharedMesh.vertices = outV.ToArray();
            mf.sharedMesh.uv = outU.ToArray();
            mf.sharedMesh.triangles = outT.ToArray();
            mf.sharedMesh.RecalculateBounds();
        }
    }
    public void PlaceImages()
    {
        if (_lastPose == null) return;
        var aff = new Dictionary<string, Aff>();
        foreach (var id in new List<string>(_lastPose.Keys)) AffOf(id, _lastPose, aff);
        PlaceQuads(aff);
    }

    void SliceAtlas()
    {
        if (atlasTex == null || _wrapper == null || _wrapper.regions.Count == 0) return;
        foreach (var kv in _wrapper.regions)
        {
            var r = kv.Value;
            var page = PageTex(kv.Key);
            if (page == null) continue;
            var rect = new Rect(r.x, PageH(kv.Key, page.height) - r.y - r.w, r.z, r.w);
            try
            {
                var sp = Sprite.Create(page, rect, new Vector2(0.5f, 0.5f), 1f);
                sp.name = kv.Key;
                _spr[kv.Key] = sp;
            }
            catch { }
        }
    }

    public void SetAtlas(Texture2D tex) { atlasTex = tex; }
    /// <summary>All atlas pages in order: character.png, character_2.png, ...</summary>
    public void SetAtlasPages(Texture2D[] pages)
    {
        atlasPages = pages;
        if (pages != null && pages.Length > 0 && pages[0] != null) atlasTex = pages[0];
    }
    // Page texture holding a region; character.png when the region is unknown.
    Texture2D PageTex(string name)
    {
        int i;
        if (_wrapper != null && !string.IsNullOrEmpty(name) && _wrapper.regionPage.TryGetValue(name, out i) && i > 0
            && atlasPages != null && i < atlasPages.Length && atlasPages[i] != null) return atlasPages[i];
        return atlasTex;
    }
    int PageOf(string name)
    {
        int i = 0;
        if (_wrapper != null && !string.IsNullOrEmpty(name)) _wrapper.regionPage.TryGetValue(name, out i);
        return i;
    }
    // Page size in atlas pixels (region y counts down from the top).
    float PageW(string name, float fallback)
    {
        var i = PageOf(name);
        if (_wrapper != null && i < _wrapper.pageW.Count && _wrapper.pageW[i] > 0) return _wrapper.pageW[i];
        if (i == 0 && _wrapper != null && _wrapper.atlasW > 0) return _wrapper.atlasW;
        return fallback;
    }
    float PageH(string name, float fallback)
    {
        var i = PageOf(name);
        if (_wrapper != null && i < _wrapper.pageH.Count && _wrapper.pageH[i] > 0) return _wrapper.pageH[i];
        if (i == 0 && _wrapper != null && _wrapper.atlasH > 0) return _wrapper.atlasH;
        return fallback;
    }
    // Untrimmed image box on its page (x, y, w, h); the region itself when not trimmed.
    Vector4 RegionFrame(string name, Vector4 reg)
    {
        Vector4 f;
        if (_wrapper != null && _wrapper.regionFrame.TryGetValue(name, out f))
            return new Vector4(reg.x - f.x, reg.y - f.y, f.z, f.w);
        return reg;
    }
    // Left, bottom, right, top of a trimmed region inside its image box (0..1, y up).
    Vector4 TrimBox(string name)
    {
        Vector4 reg, f;
        if (_wrapper == null || string.IsNullOrEmpty(name) || !_wrapper.regions.TryGetValue(name, out reg)
            || !_wrapper.regionFrame.TryGetValue(name, out f) || f.z <= 0f || f.w <= 0f) return new Vector4(0f, 0f, 1f, 1f);
        return new Vector4(f.x / f.z, (f.w - f.y - reg.w) / f.w, (f.x + reg.z) / f.z, (f.w - f.y) / f.w);
    }
    public bool ShowSprite(string slot, string spriteName)
    {
        Sprite sp;
        if (!_spr.TryGetValue(spriteName, out sp) || sp == null || sp.texture == null) return false;
        MeshFilter mf;
        if (!_quads.TryGetValue(slot, out mf) || !mf || mf.sharedMesh == null) return false;
        var mr = mf.GetComponent<MeshRenderer>();
        if (mr == null || mr.sharedMaterial == null) return false;
        var mat = new Material(mr.sharedMaterial);
        mat.mainTexture = sp.texture;
        var tw = Mathf.Max(1, sp.texture.width);
        var th = Mathf.Max(1, sp.texture.height);
        float u0, v0, u1, v1;
        Vector4 reg;
        if (_wrapper != null && _wrapper.regions.TryGetValue(spriteName, out reg))
        {
            var texH = PageH(spriteName, th);
            var ry = texH - reg.y - reg.w;
            u0 = reg.x / tw; v0 = ry / th;
            u1 = (reg.x + reg.z) / tw; v1 = (ry + reg.w) / th;
        }
        else
        {
            var r = sp.textureRect;
            u0 = r.x / tw; v0 = r.y / th;
            u1 = r.xMax / tw; v1 = r.yMax / th;
        }
        mr.sharedMaterial = mat;
        var corner = new[] { new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u0, v1), new Vector2(u1, v1) };
        _quadUv[mf.gameObject.name] = corner;
        _quadTrim[mf.gameObject.name] = TrimBox(spriteName);
        if (mf.sharedMesh.vertexCount == corner.Length) mf.sharedMesh.uv = corner;
        return u1 > u0 && v1 > v0;
    }
    public string SpriteRect(string name)
    {
        Sprite sp;
        if (!_spr.TryGetValue(name, out sp) || sp == null) return "missing";
        var r = sp.textureRect;
        return r.x + "," + r.y + "," + r.width + "," + r.height;
    }
    public string SpriteNames()
    {
        var names = new List<string>(_spr.Keys);
        return string.Join(",", names.ToArray());
    }
    public void Build(string json)
    {
        _lastPose = null;
        _rest.Clear();
        _data = JsonUtility.FromJson<ChibiData>(json);
        _data.rawJson = json;
        var kids = new List<GameObject>();
        foreach (Transform c in transform) kids.Add(c.gameObject);
        foreach (var kid in kids) { if (Application.isPlaying) Destroy(kid); else DestroyImmediate(kid); }
        baseSlotDark.Clear();
        _attachShown.Clear(); _seqShown.Clear(); _seqFrom.Clear(); formAttached.Clear();
        _bones.Clear(); _slots.Clear(); _meshes.Clear(); _quads.Clear(); _quadUv.Clear(); _quadTrim.Clear(); _basis.Clear(); _phys.Clear();
        _meshAttach.Clear(); _imageOverride.Clear();
        CacheRest();
        var root = new GameObject("root").transform;
        root.SetParent(transform, false);
        _bones["root"] = root;
        if (_data.bones == null) return;
        foreach (var b in _data.bones)
        {
            if (b.name == "root") { root.localPosition = new Vector3(b.x, b.y, 0); continue; }
            var t = new GameObject(b.name).transform;
            var p = (!string.IsNullOrEmpty(b.parent) && _bones.ContainsKey(b.parent)) ? _bones[b.parent] : root;
            t.SetParent(p, false);
            t.localPosition = new Vector3(b.x, b.y, 0);
            t.localRotation = Quaternion.Euler(0, 0, b.rot);
            t.localScale = new Vector3(b.sx == 0 ? 1 : b.sx, b.sy == 0 ? 1 : b.sy, 1);
            _bones[b.name] = t;
        }
        _wrapper = new AnimTable(json);
        SliceAtlas();
        baseSlotColor.Clear();
        baseSlotVis.Clear();
        baseSlotAttach.Clear();
        if (_data.slots == null) return;
        foreach (var s in _data.slots)
        {
            if (!_bones.ContainsKey(s.bone)) continue;
            Sprite sp = null;
            _spr.TryGetValue(s.id, out sp);
            if (!sp) _spr.TryGetValue(s.id + ".png", out sp);
            MeshDef md;
            if (_wrapper.meshes.TryGetValue(s.id, out md) && md.verts.Count >= 3)
            {
                var go = new GameObject(s.id);
                go.transform.SetParent(transform, false);
                var mf = go.AddComponent<MeshFilter>();
                var mr = go.AddComponent<MeshRenderer>();
                // Mesh slots take the multiply / add shader like image quads.
                var sh = DarkShader(s) ?? Shader.Find(SlotShader(s.blend)) ?? Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
                if (sh) {
                    var mat = new Material(sh);
                    if (atlasTex) mat.mainTexture = PageTex(s.id);
                    else if (sp) mat.mainTexture = sp.texture;
                    mr.sharedMaterial = mat;
                }
                mr.sortingOrder = 0;
                Color meshCol = Color.white;
                if (!string.IsNullOrEmpty(s.color)) ColorUtility.TryParseHtmlString(s.color, out meshCol);
                meshCol.a = Mathf.Clamp01(s.alpha);
                if (mr.sharedMaterial) mr.sharedMaterial.color = meshCol;
                InitDark(s, mr);
                baseSlotColor[s.id] = meshCol;
                baseSlotVis[s.id] = s.vis;
                baseSlotAttach[s.id] = s.attach == null ? s.id : s.attach;
                mr.enabled = baseSlotAttach[s.id] != "";
                var mesh = new Mesh();
                mesh.MarkDynamic();
                md.mesh = mesh;
                md.go = go.transform;
                mf.sharedMesh = mesh;
                go.SetActive(s.vis);
                _meshes[s.id] = mf;
                BindMesh(md);
                WriteMesh(md, null);
                continue;
            }
            var quadGo = new GameObject(s.id);
            quadGo.transform.SetParent(transform, false);
            var qf = quadGo.AddComponent<MeshFilter>();
            var qr = quadGo.AddComponent<MeshRenderer>();
            var qsh = DarkShader(s) ?? Shader.Find(SlotShader(s.blend)) ?? Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
            if (qsh)
            {
                var mat = new Material(qsh);
                if (sp && sp.texture) mat.mainTexture = sp.texture;
                else if (atlasTex) mat.mainTexture = atlasTex;
                qr.sharedMaterial = mat;
            }
            Color col = Color.white;
            if (!string.IsNullOrEmpty(s.color)) ColorUtility.TryParseHtmlString(s.color, out col);
            col.a = Mathf.Clamp01(s.alpha);
            if (qr.sharedMaterial) qr.sharedMaterial.color = col;
            InitDark(s, qr);
            baseSlotColor[s.id] = col;
            baseSlotVis[s.id] = s.vis;
            baseSlotAttach[s.id] = s.attach == null ? s.id : s.attach;
            qr.enabled = baseSlotAttach[s.id] != "";
            qr.sortingOrder = 0;
            quadGo.SetActive(s.vis);
            var qmesh = new Mesh();
            qmesh.MarkDynamic();
            qmesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up, new Vector3(1, 1, 0) };
            qmesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            qmesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            qf.sharedMesh = qmesh;
            _quads[s.id] = qf;
        }
        baseOrder.Clear();
        if (_data.slots != null)
        {
            var rows = new List<SlotDef>();
            foreach (var s in _data.slots) if (s != null && !string.IsNullOrEmpty(s.id)) rows.Add(s);
            rows.Sort((a, b) => a.z.CompareTo(b.z));
            foreach (var s in rows) baseOrder.Add(s.id);
            ApplyOrder(baseOrder);
        }
        // Every image takes its own attachment's atlas region (uv, trim) before
        // any skin: an empty default skin is left out of the export, and a slot
        // no skin or outfit names would otherwise show the whole atlas page.
        foreach (var kv in baseSlotAttach)
            if (_quads.ContainsKey(kv.Key) && !string.IsNullOrEmpty(kv.Value)) ApplyAttach(kv.Key, kv.Value);
        _booting = true;
        try { SetSkin("default"); } finally { _booting = false; }
    }
    // While Build puts the default skin on: an empty (left out) default skin
    // keeps the exported slot visibility.
    bool _booting;
    public void SetSkin(string name)
    {
        if (_wrapper == null || _wrapper.skins == null) return;
        // The worn skin is the live chibi's (as runtimex setSkin): attachments
        // and their own scale are looked up from it first.
        var live = ChibiDict();
        if (!_booting && live != null && !string.IsNullOrEmpty(name)) live["skin"] = name;
        Dictionary<string, object> skin;
        if (!_wrapper.skins.TryGetValue(name, out skin) || skin == null)
        {
            // An empty default skin is left out of the export; going back to
            // it still puts the project's own slot visibility back.
            if (name == "default" && !_booting) { CurrentSkin = name; ApplyCharacterLayout(); ApplyCharacterVis(); }
            return;
        }
        CurrentSkin = name;
        foreach (var slot in skin)
        {
            var atts = slot.Value as Dictionary<string, object>;
            if (atts == null || atts.Count == 0) continue;
            string path = null;
            if (atts.ContainsKey(slot.Key) && atts[slot.Key] != null) path = Convert.ToString(atts[slot.Key]);
            else foreach (var att in atts) { path = Convert.ToString(att.Value); break; }
            if (!string.IsNullOrEmpty(path)) ApplyAttach(slot.Key, path);
        }
        if (!_booting) ApplyCharacterLayout();
        ApplyCharacterVis();
        // The worn skin changes regions (uv, trim) and attachments' own
        // scale: the quads are placed again now, not on the next sample.
        PlaceImages();
    }

    // A character's own face layout (chibi.characterLayout): the worn skin's
    // place and size of a slot in its bone, else the project's
    // (characterLayoutBase), over the slot's own ax/ay/asx/asy.
    void ApplyCharacterLayout()
    {
        var ch = ChibiDict();
        var bas = ch != null && ch.ContainsKey("characterLayoutBase") ? AsDict(ch["characterLayoutBase"]) : null;
        if (bas == null || bas.Count == 0 || _data == null || _data.slots == null) return;
        var all = ch.ContainsKey("characterLayout") ? AsDict(ch["characterLayout"]) : null;
        var rows = all != null && all.ContainsKey(CurrentSkin) ? AsDict(all[CurrentSkin]) : null;
        foreach (var s in _data.slots)
        {
            if (s == null || s.id == null || !bas.ContainsKey(s.id)) continue;
            var row = rows != null && rows.ContainsKey(s.id) ? AsDict(rows[s.id]) : AsDict(bas[s.id]);
            if (row == null) continue;
            s.ax = LayoutNum(row, "ax", s.ax);
            s.ay = LayoutNum(row, "ay", s.ay);
            s.asx = LayoutNum(row, "asx", s.asx);
            s.asy = LayoutNum(row, "asy", s.asy);
        }
        PlaceImages();
    }

    static float LayoutNum(Dictionary<string, object> row, string key, float fallback)
    {
        object v;
        if (!row.TryGetValue(key, out v) || v == null) return fallback;
        try { return Convert.ToSingle(v, System.Globalization.CultureInfo.InvariantCulture); }
        catch { return fallback; }
    }

    // A character's own slot visibility (chibi.characterVis): the worn skin's
    // value, else the project's (characterVisBase), as the slots' setup value.
    void ApplyCharacterVis()
    {
        var ch = ChibiDict();
        var bas = ch != null && ch.ContainsKey("characterVisBase") ? AsDict(ch["characterVisBase"]) : null;
        if (bas == null || bas.Count == 0) return;
        var all = ch.ContainsKey("characterVis") ? AsDict(ch["characterVis"]) : null;
        var rows = all != null && all.ContainsKey(CurrentSkin) ? AsDict(all[CurrentSkin]) : null;
        foreach (var kv in bas)
        {
            if (!baseSlotVis.ContainsKey(kv.Key)) continue;
            var on = rows != null && rows.ContainsKey(kv.Key) ? Convert.ToBoolean(rows[kv.Key]) : Convert.ToBoolean(kv.Value);
            baseSlotVis[kv.Key] = on;
            Color col = baseSlotColor.ContainsKey(kv.Key) ? baseSlotColor[kv.Key] : Color.white;
            ApplySlot(kv.Key, on, col);
        }
        if (!string.IsNullOrEmpty(_anim) && _data != null) Sample(_anim, _time);
        else OverlayChibi();
    }

    void BindMesh(MeshDef md)
    {
        var rest = RestWorlds();
        foreach (var v in md.verts)
        {
            if (v.weights.Count == 0 || v.bindsAuthored) continue;
            var home = v.weights[0].bone;
            Matrix4x4 xf;
            if (!rest.TryGetValue(home, out xf)) xf = Matrix4x4.identity;
            var world = xf.MultiplyPoint3x4(new Vector3(v.x, v.y, 0));
            v.binds.Clear();
            foreach (var wt in v.weights)
            {
                Matrix4x4 bxf;
                if (!rest.TryGetValue(wt.bone, out bxf)) bxf = Matrix4x4.identity;
                v.binds[wt.bone] = bxf.inverse.MultiplyPoint3x4(world);
            }
        }
    }

    Dictionary<string, Matrix4x4> RestWorlds()
    {
        var rest = new Dictionary<string, Matrix4x4>();
        if (_data.bones == null) return rest;
        foreach (var b in _data.bones)
        {
            var local = Matrix4x4.TRS(new Vector3(b.x, b.y, 0), Quaternion.Euler(0, 0, b.rot), new Vector3(b.sx == 0 ? 1 : b.sx, b.sy == 0 ? 1 : b.sy, 1));
            if (string.IsNullOrEmpty(b.parent) || !rest.ContainsKey(b.parent)) rest[b.name] = local;
            else rest[b.name] = rest[b.parent] * local;
        }
        return rest;
    }

    static Vector2 InvAff(Aff m, float x, float y)
    {
        var det = m.a * m.d - m.b * m.c;
        var dx = x - m.tx; var dy = y - m.ty;
        if (Mathf.Abs(det) < 1e-8f) return Vector2.zero;
        return new Vector2((m.d * dx - m.c * dy) / det, (-m.b * dx + m.a * dy) / det);
    }
    // Where a mesh slot's skinned points are drawn (runtimex meshPlace, the
    // editor's meshWorldPts): moved by the slot's offset through its bone
    // (no translation), then scaled about the slot's point by its scale
    // along the world axes; the shown attachment's own scale replaces an
    // axis it sets (AttScale), as PlaceQuads sizes an image.
    void PlaceMesh(string id, Vector3[] pts, Dictionary<string, BoneLocal> pose, Dictionary<string, Aff> poseC)
    {
        if (_data == null || _data.slots == null) return;
        SlotDef s = null;
        foreach (var row in _data.slots) if (row != null && row.id == id) { s = row; break; }
        if (s == null) return;
        float sx = s.asx, sy = s.asy, ax = s.ax, ay = s.ay;
        AttScale(s.id, ShownAttach(s.id), ref sx, ref sy);
        ExprPlace(s.id, ref ax, ref ay, ref sx, ref sy);
        sx = Mathf.Max(0.05f, sx);
        sy = Mathf.Max(0.05f, sy);
        var m = AffOf(string.IsNullOrEmpty(s.bone) ? "root" : s.bone, pose, poseC);
        var o = new Vector2(m.a * ax + m.c * -ay, m.b * ax + m.d * -ay);
        var c = AffPoint(m, ax, -ay);
        var scaled = Mathf.Abs(sx - 1f) > 0.001f || Mathf.Abs(sy - 1f) > 0.001f;
        if (Mathf.Abs(o.x) < 0.001f && Mathf.Abs(o.y) < 0.001f && !scaled) return;
        for (int i = 0; i < pts.Length; i++)
        {
            float x = pts[i].x + o.x, y = pts[i].y + o.y;
            if (scaled) { x = c.x + (x - c.x) * sx; y = c.y + (y - c.y) * sy; }
            pts[i] = new Vector3(x, y, 0);
        }
    }
    void WriteMesh(MeshDef md, Dictionary<int, Vector2> deform)
    {
        if (md.mesh == null || md.go == null || _rest == null) return;
        md.go.SetParent(transform, false);
        md.go.localPosition = Vector3.zero;
        md.go.localRotation = Quaternion.identity;
        md.go.localScale = Vector3.one;
        var pose = _lastPose ?? _rest;
        var restC = new Dictionary<string, Aff>();
        var poseC = new Dictionary<string, Aff>();
        var pts = new Vector3[md.verts.Count];
        var home = string.IsNullOrEmpty(md.bone) ? "root" : md.bone;
        var homePose = AffOf(home, pose, poseC);
        var sx = Mathf.Sqrt(homePose.a * homePose.a + homePose.b * homePose.b);
        var det = homePose.a * homePose.d - homePose.b * homePose.c;
        var sy = sx > 1e-6f ? det / sx : 0f;
        var co = sx > 1e-6f ? homePose.a / sx : 1f;
        var si = sx > 1e-6f ? homePose.b / sx : 0f;
        for (int i = 0; i < md.verts.Count; i++)
        {
            var v = md.verts[i];
            var hp = AffPoint(AffOf(home, _rest, restC), v.x, v.y);
            var x = 0f; var y = 0f; var wsum = 0f;
            foreach (var wt in v.weights)
            {
                if (wt.w <= 0 || string.IsNullOrEmpty(wt.bone)) continue;
                Vector2 bind;
                Vector3 storedB;
                if (v.bindsAuthored && v.binds.TryGetValue(wt.bone, out storedB))
                    bind = new Vector2(storedB.x, storedB.y);
                else
                    bind = InvAff(AffOf(wt.bone, _rest, restC), hp.x, hp.y);
                var p = AffPoint(AffOf(wt.bone, pose, poseC), bind.x, bind.y);
                x += p.x * wt.w; y += p.y * wt.w; wsum += wt.w;
            }
            if (wsum > 1e-6f) { x /= wsum; y /= wsum; }
            Vector2 d;
            if (deform != null && deform.TryGetValue(i, out d))
            {
                var ox = d.x * sx; var oy = d.y * sy;
                x += ox * co - oy * si;
                y += ox * si + oy * co;
            }
            pts[i] = new Vector3(x, y, 0);
        }
        PlaceMesh(md.id, pts, pose, poseC);
        md.mesh.Clear();
        md.mesh.vertices = pts;
        md.mesh.triangles = md.tris.ToArray();
        md.mesh.RecalculateBounds();
        string shown;
        if (!_meshAttach.TryGetValue(md.id, out shown) || string.IsNullOrEmpty(shown))
            shown = baseSlotAttach.ContainsKey(md.id) ? baseSlotAttach[md.id] : md.id;
        if (string.IsNullOrEmpty(shown)) shown = md.id;
        WriteMeshUv(md, shown);
    }

    // chibi.noDeform: attachments that skip their slot's FFD while shown
    // (Spine's linked mesh deform: false); see the Godot runtime.
    readonly Dictionary<string, bool> _noDefUsed = new Dictionary<string, bool>();
    List<object> NoDeformList(string id)
    {
        var chibi = _wrapper != null ? _wrapper.chibi : null;
        var nd = chibi != null && chibi.ContainsKey("noDeform") ? AsDict(chibi["noDeform"]) : null;
        return nd != null && nd.ContainsKey(id) ? nd[id] as List<object> : null;
    }
    bool NoDeformNow(string id)
    {
        var list = NoDeformList(id);
        if (list == null || list.Count == 0) return false;
        var shown = ShownAttach(id);
        foreach (var o in list) if (Convert.ToString(o) == shown) return true;
        return false;
    }
    public void ResyncNoDeform(string anim, float t)
    {
        if (_wrapper == null || _noDefUsed.Count == 0) return;
        List<KeyValuePair<string, float>> forms = null;
        foreach (var id in new List<string>(_noDefUsed.Keys))
        {
            MeshDef md;
            if (!_wrapper.meshes.TryGetValue(id, out md) || NoDeformNow(id) == _noDefUsed[id]) continue;
            if (forms == null) forms = ParamForms(anim, t);
            SkinOne(id, md, anim, t, forms);
        }
    }
    void SkinOne(string id, MeshDef md, string anim, float t, List<KeyValuePair<string, float>> forms)
    {
        var list = NoDeformList(id);
        if (list != null && list.Count > 0)
        {
            var skip = NoDeformNow(id);
            _noDefUsed[id] = skip;
            if (skip) { WriteMesh(md, null); return; }
        }
        Dictionary<int, Vector2> def = null;
        Dictionary<string, Dictionary<int, List<AnimTable.DeformKey>>> slots;
        Dictionary<int, List<AnimTable.DeformKey>> vis;
        if (_wrapper.deform.TryGetValue(anim, out slots) && slots.TryGetValue(id, out vis))
        {
            def = new Dictionary<int, Vector2>();
            foreach (var vk in vis)
                def[vk.Key] = AnimTable.LerpDeform(vk.Value, t);
        }
        WriteMesh(md, AddParamDeform(def, id, forms));
    }
    public void SkinMeshes(string anim, float t)
    {
        if (_wrapper == null) return;
        var forms = ParamForms(anim, t);
        foreach (var kv in _wrapper.meshes)
        {
            SkinOne(kv.Key, kv.Value, anim, t, forms);
        }
    }
    static void ClipEdgeHit(Vector2 prev, Vector2 prevUv, Vector2 cur, Vector2 curUv, Vector2 ca, Vector2 cb, out Vector2 pos, out Vector2 uv)
    {
        var r = cur - prev;
        var s = cb - ca;
        var den = r.x * s.y - r.y * s.x;
        var u = 0f;
        if (Mathf.Abs(den) > 1e-8f)
            u = ((ca.x - prev.x) * s.y - (ca.y - prev.y) * s.x) / den;
        if (u < 0f) u = 0f;
        if (u > 1f) u = 1f;
        pos = prev + r * u;
        uv = prevUv + (curUv - prevUv) * u;
    }
    static void ClipPolyUv(List<Vector2> subj, List<Vector2> subjUv, List<Vector2> clip, List<Vector2> outP, List<Vector2> outUv)
    {
        var sp = new List<Vector2>(subj);
        var su = new List<Vector2>(subjUv);
        for (int i = 0; i < clip.Count; i++)
        {
            if (sp.Count == 0) break;
            var ca = clip[i];
            var cb = clip[(i + 1) % clip.Count];
            var ip = sp;
            var iu = su;
            sp = new List<Vector2>();
            su = new List<Vector2>();
            var prev = ip[ip.Count - 1];
            var prevUv = iu[iu.Count - 1];
            for (int j = 0; j < ip.Count; j++)
            {
                var cur = ip[j];
                var curUv = iu[j];
                var cin = Inside(ca, cb, cur);
                var pin = Inside(ca, cb, prev);
                if (cin)
                {
                    if (!pin)
                    {
                        Vector2 hp, hu;
                        ClipEdgeHit(prev, prevUv, cur, curUv, ca, cb, out hp, out hu);
                        sp.Add(hp);
                        su.Add(hu);
                    }
                    sp.Add(cur);
                    su.Add(curUv);
                }
                else if (pin)
                {
                    Vector2 hp, hu;
                    ClipEdgeHit(prev, prevUv, cur, curUv, ca, cb, out hp, out hu);
                    sp.Add(hp);
                    su.Add(hu);
                }
                prev = cur;
                prevUv = curUv;
            }
        }
        outP.Clear();
        outUv.Clear();
        outP.AddRange(sp);
        outUv.AddRange(su);
    }
    static void ClearRenderMesh(Mesh mesh)
    {
        if (mesh == null) return;
        mesh.Clear();
        mesh.vertices = new Vector3[0];
        mesh.uv = new Vector2[0];
        mesh.triangles = new int[0];
        mesh.RecalculateBounds();
    }
    public void ClipMeshes()
    {
        if (_wrapper == null || _wrapper.meshes == null || _data == null || _data.slots == null || _lastPose == null) return;
        var aff = new Dictionary<string, Aff>();
        foreach (var id in new List<string>(_lastPose.Keys)) AffOf(id, _lastPose, aff);
        foreach (var s in _data.slots)
        {
            if (s == null || string.IsNullOrEmpty(s.id)) continue;
            List<AnimTable.ClipRange> ranges = null;
            var inWindow = _useClipRanges && _clipWindow != null && _clipWindow.TryGetValue(s.id, out ranges) && ranges != null && ranges.Count > 0;
            if (_useClipRanges)
            {
                if (!inWindow) continue;
            }
            else if (string.IsNullOrEmpty(s.clip)) continue;
            MeshDef md;
            if (!_wrapper.meshes.TryGetValue(s.id, out md) || md == null || md.mesh == null || md.verts == null || md.tris == null) continue;
            var skinned = md.mesh.vertices;
            var contours = new List<List<Vector2>>();
            if (inWindow)
            {
                foreach (var range in ranges) contours.Add(RangeContour(aff, range));
            }
            else contours.Add(ClipWorld(aff, s));
            var pieceSets = PieceSets(contours);
            if (skinned == null || skinned.Length != md.verts.Count || md.tris.Count < 3 || pieceSets == null)
            {
                ClearRenderMesh(md.mesh);
                continue;
            }
            string shown = "";
            if (_meshAttach.TryGetValue(md.id, out shown) && string.IsNullOrEmpty(shown))
            {
                ClearRenderMesh(md.mesh);
                continue;
            }
            if (string.IsNullOrEmpty(shown))
                shown = baseSlotAttach.ContainsKey(md.id) ? baseSlotAttach[md.id] : md.id;
            if (string.IsNullOrEmpty(shown)) shown = md.id;
            var srcUv = AuthorUv(md, shown);
            var outV = new List<Vector3>();
            var outU = new List<Vector2>();
            var outT = new List<int>();
            for (int i = 0; i + 2 < md.tris.Count; i += 3)
            {
                var ia = md.tris[i];
                var ib = md.tris[i + 1];
                var ic = md.tris[i + 2];
                if (ia < 0 || ib < 0 || ic < 0 || ia >= skinned.Length || ib >= skinned.Length || ic >= skinned.Length) continue;
                if (ia >= srcUv.Length || ib >= srcUv.Length || ic >= srcUv.Length) continue;
                var sp = new List<Vector2> {
                    new Vector2(skinned[ia].x, skinned[ia].y),
                    new Vector2(skinned[ib].x, skinned[ib].y),
                    new Vector2(skinned[ic].x, skinned[ic].y)
                };
                var su = new List<Vector2> { srcUv[ia], srcUv[ib], srcUv[ic] };
                var oneP = new List<List<Vector2>>();
                var oneU = new List<List<Vector2>>();
                oneP.Add(sp);
                oneU.Add(su);
                List<List<Vector2>> doneP;
                List<List<Vector2>> doneU;
                if (!ClipSubjects(oneP, oneU, pieceSets, out doneP, out doneU)) continue;
                for (int pi = 0; pi < doneP.Count; pi++)
                {
                    var pp = doneP[pi];
                    var pu = doneU[pi];
                    var basis = outV.Count;
                    for (int k = 0; k < pp.Count; k++)
                    {
                        var drawn = pp[k];
                        outV.Add(new Vector3(drawn.x, drawn.y, 0f));
                        outU.Add(pu[k]);
                    }
                    for (int k = 1; k < pp.Count - 1; k++)
                    {
                        outT.Add(basis);
                        outT.Add(basis + k);
                        outT.Add(basis + k + 1);
                    }
                }
            }
            if (outV.Count < 3 || outU.Count != outV.Count || outT.Count < 3)
            {
                ClearRenderMesh(md.mesh);
                continue;
            }
            md.mesh.Clear();
            md.mesh.vertices = outV.ToArray();
            md.mesh.uv = outU.ToArray();
            md.mesh.triangles = outT.ToArray();
            md.mesh.RecalculateBounds();
        }
    }

    void Sample(string anim, float t)
    {
        var dur = AnimDuration(anim);
        if (dur <= 0) return;
        var u = t;
        if (_loop && dur > 0f) u = t % dur;
        else if (dur > 0f && t > dur) u = dur;
        SpringSync(anim, u);
        // Lightweight: lerp nearest keys from raw JSON via simple parser
        SampleRaw(_data.rawJson, anim, u);
    }

    void SampleRaw(string json, string anim, float t)
    {
        // Keys written as absolute local pose. Parse with MiniJSON-less scans for this subset.
        if (_wrapper == null) _wrapper = new AnimTable(json);
        _wrapper.Apply(this, anim, t);
    }

    AnimTable _wrapper;

    class AnimTable
    {
        public readonly Dictionary<string, Dictionary<string, BoneKeys>> clips = new Dictionary<string, Dictionary<string, BoneKeys>>();
        public readonly Dictionary<string, float> durations = new Dictionary<string, float>();
        public readonly Dictionary<string, MeshDef> meshes = new Dictionary<string, MeshDef>();
        public class DeformKey { public float t, x, y; public string step; public float[] curve; }
        public readonly Dictionary<string, Dictionary<string, Dictionary<int, List<DeformKey>>>> deform = new Dictionary<string, Dictionary<string, Dictionary<int, List<DeformKey>>>>();
        public readonly Dictionary<string, Dictionary<string, SlotKeys>> slotAnims = new Dictionary<string, Dictionary<string, SlotKeys>>();
        public readonly Dictionary<string, List<OrderKey>> orderAnims = new Dictionary<string, List<OrderKey>>();
        public readonly Dictionary<string, List<EvKey>> eventAnims = new Dictionary<string, List<EvKey>>();
        public Dictionary<string, object> sm;
        public Dictionary<string, Dictionary<string, object>> skins = new Dictionary<string, Dictionary<string, object>>();
        // Attachments' own scale (attScale): skin -> slot -> attachment -> { x, y }.
        public Dictionary<string, Dictionary<string, object>> attScale = new Dictionary<string, Dictionary<string, object>>();
        public readonly Dictionary<string, Vector4> regions = new Dictionary<string, Vector4>();
        public Dictionary<string, object> chibi;
        public class ClipRange { public string slot, end, bone; public List<Vector2> verts = new List<Vector2>(); }
        public readonly List<ClipRange> clipRanges = new List<ClipRange>();
        public readonly List<IkDef> iks = new List<IkDef>();
        public readonly List<PhysDef> physics = new List<PhysDef>();
        public readonly List<MixLayer> mixes = new List<MixLayer>();
        public int atlasW, atlasH;
        public readonly Dictionary<string, int> regionPage = new Dictionary<string, int>();
        // Trimmed regions: ox, oy (cut left / top edge), fw, fh (untrimmed size).
        public readonly Dictionary<string, Vector4> regionFrame = new Dictionary<string, Vector4>();
        public readonly List<float> pageW = new List<float>();
        public readonly List<float> pageH = new List<float>();
        public class PhysDef { public string bone; public float x = 1, y = 1, rotate = 1, mix = 1, inertia = 0.5f, strength = 20, damping = 0.5f, mass = 1, wind, gravity, limit = 5000, fps = 60; }
        public class MixLayer { public string name, field; public float amount; public List<string> bones = new List<string>(); }
        public class AttachKey { public float t; public string name; }
        public class SlotKeys { public List<float[]> vis = new List<float[]>(); public List<float[]> color = new List<float[]>(); public List<float[]> dark = new List<float[]>(); public List<AttachKey> attach = new List<AttachKey>(); }
        public bool HasClip(string name)
        {
            return !string.IsNullOrEmpty(name) && (clips.ContainsKey(name) || deform.ContainsKey(name) || slotAnims.ContainsKey(name));
        }
        public bool HasDarkTrack(string id)
        {
            foreach (var kv in slotAnims)
            {
                SlotKeys row;
                if (kv.Value.TryGetValue(id, out row) && row.dark.Count > 0) return true;
            }
            return false;
        }
        List<AttachKey> AttachKeys(Dictionary<string, object> d, string key)
        {
            var list = new List<AttachKey>();
            if (d == null || !d.ContainsKey(key)) return list;
            var arr = d[key] as List<object>;
            if (arr == null) return list;
            foreach (var row in arr)
            {
                var r = row as List<object>;
                if (r == null || r.Count < 2) continue;
                list.Add(new AttachKey { t = Convert.ToSingle(r[0]), name = Convert.ToString(r[1]) });
            }
            return list;
        }
        public class OrderKey { public float t; public List<string> ids = new List<string>(); }
        public class EvKey { public float t; public string name; public int iv; public float fv; public string sv; public bool cancel; }
        public AnimTable(string json)
        {
            // Expect chibi-engine JSON. Use Unity's JsonUtility-incompatible nested arrays → tiny scanner.
            var root = Mini.Parse(json);
            if (root == null) return;
            ParseAtlas(root);
            ParseSkins(root);
            ParseMeshes(root);
            ParseIk(root);
            if (root.ContainsKey("chibi"))
            {
                var c = root["chibi"] as Dictionary<string, object>;
                if (c != null && c.ContainsKey("stateMachine"))
                    sm = c["stateMachine"] as Dictionary<string, object>;
                ParseChibi(c);
            }
            if (!root.ContainsKey("animations")) return;
            var anims = root["animations"] as Dictionary<string, object>;
            if (anims == null) return;
            foreach (var kv in anims)
            {
                var bones = new Dictionary<string, BoneKeys>();
                var ad = kv.Value as Dictionary<string, object>;
                var bl = ad != null && ad.ContainsKey("bones") ? ad["bones"] as Dictionary<string, object> : null;
                if (bl != null)
                foreach (var b in bl)
                {
                    var d = b.Value as Dictionary<string, object>;
                    if (d == null) continue;
                    bones[b.Key] = new BoneKeys {
                        rotate = BoneTrack(d, "rotate", 2),
                        translate = BoneTrack(d, "translate", 3),
                        scale = BoneTrack(d, "scale", 3),
                        shear = BoneTrack(d, "shear", 2)
                    };
                }
                clips[kv.Key] = bones;
                if (ad != null)
                    durations[kv.Key] = F(ad, "duration", 0);
                if (ad != null && ad.ContainsKey("deform"))
                    ParseDeform(kv.Key, ad["deform"] as Dictionary<string, object>);
                if (ad != null && ad.ContainsKey("slots"))
                    ParseSlots(kv.Key, ad["slots"] as Dictionary<string, object>);
                if (ad != null && ad.ContainsKey("drawOrder"))
                    ParseOrder(kv.Key, ad["drawOrder"] as List<object>);
                if (ad != null && ad.ContainsKey("events"))
                    ParseEvents(kv.Key, ad["events"] as List<object>);
            }
        }
        void ParseSkins(Dictionary<string, object> root)
        {
            var own = root.ContainsKey("attScale") ? root["attScale"] as Dictionary<string, object> : null;
            if (own != null)
                foreach (var skin in own)
                {
                    var slots = skin.Value as Dictionary<string, object>;
                    if (slots != null) attScale[skin.Key] = slots;
                }
            if (!root.ContainsKey("skins")) return;
            var all = root["skins"] as Dictionary<string, object>;
            if (all == null) return;
            foreach (var skin in all)
            {
                var slots = skin.Value as Dictionary<string, object>;
                if (slots != null) skins[skin.Key] = slots;
            }
        }
        void ParseSlots(string anim, Dictionary<string, object> slots)
        {
            if (slots == null) return;
            var map = new Dictionary<string, SlotKeys>();
            foreach (var sk in slots)
            {
                var d = sk.Value as Dictionary<string, object>;
                if (d == null) continue;
                map[sk.Key] = new SlotKeys {
                    vis = NumPairs(d, "vis", 2),
                    color = NumPairs(d, "color", 5),
                    dark = NumPairs(d, "dark", 4),
                    attach = AttachKeys(d, "attach")
                };
            }
            slotAnims[anim] = map;
        }
        void ParseOrder(string anim, List<object> rows)
        {
            if (rows == null) return;
            var list = new List<OrderKey>();
            foreach (var row in rows)
            {
                var r = row as List<object>;
                if (r == null || r.Count < 2) continue;
                var ids = r[1] as List<object>;
                if (ids == null) continue;
                var k = new OrderKey { t = Convert.ToSingle(r[0]) };
                foreach (var id in ids) k.ids.Add(Convert.ToString(id));
                list.Add(k);
            }
            orderAnims[anim] = list;
        }
        void ParseEvents(string anim, List<object> rows)
        {
            if (rows == null) return;
            var list = new List<EvKey>();
            foreach (var row in rows)
            {
                var r = row as List<object>;
                if (r == null || r.Count < 2) continue;
                var d = r[1] as Dictionary<string, object>;
                if (d == null) continue;
                list.Add(new EvKey {
                    t = Convert.ToSingle(r[0]),
                    name = d.ContainsKey("name") ? Convert.ToString(d["name"]) : "",
                    iv = d.ContainsKey("int") ? Convert.ToInt32(d["int"]) : 0,
                    fv = d.ContainsKey("float") ? Convert.ToSingle(d["float"]) : 0f,
                    sv = d.ContainsKey("string") ? Convert.ToString(d["string"]) : "",
                    cancel = d.ContainsKey("bool") && Convert.ToBoolean(d["bool"])
                });
            }
            eventAnims[anim] = list;
        }
        void ParseIk(Dictionary<string, object> root)
        {
            if (root == null || !root.ContainsKey("ik")) return;
            var arr = root["ik"] as List<object>;
            if (arr == null) return;
            foreach (var row in arr)
            {
                var d = row as Dictionary<string, object>;
                if (d == null) continue;
                iks.Add(new IkDef {
                    name = Str(d, "name", ""),
                    refName = Str(d, "ref", ""),
                    bone = Str(d, "bone", ""),
                    target = Str(d, "target", ""),
                    mix = F(d, "mix", 1),
                    bend = F(d, "bend", 1),
                    chain = F(d, "chain", 0)
                });
            }
        }
        Dictionary<string, List<ClipRange>> ClipWindow(ChibiPlayer p, string anim, float t)
        {
            var map = new Dictionary<string, List<ClipRange>>();
            if (clipRanges.Count == 0) return map;
            var ids = new List<string>(p.baseOrder);
            List<OrderKey> keys;
            if (orderAnims.TryGetValue(anim, out keys) && keys != null)
            {
                List<string> picked = null;
                for (int i = 0; i < keys.Count; i++)
                    if (keys[i].t <= t + 1e-6f) picked = keys[i].ids;
                if (picked != null)
                {
                    var seen = new HashSet<string>();
                    var next = new List<string>();
                    foreach (var id in picked)
                    {
                        if (string.IsNullOrEmpty(id) || seen.Contains(id)) continue;
                        seen.Add(id);
                        next.Add(id);
                    }
                    foreach (var id in p.baseOrder)
                    {
                        if (seen.Contains(id)) continue;
                        seen.Add(id);
                        next.Add(id);
                    }
                    ids = next;
                }
            }
            var paint = new List<string>();
            for (int i = ids.Count - 1; i >= 0; i--) paint.Add(ids[i]);
            foreach (var c in clipRanges)
            {
                var start = c.slot ?? "";
                var end = string.IsNullOrEmpty(c.end) ? start : c.end;
                var on = false;
                foreach (var id in paint)
                {
                    if (id == start) on = true;
                    if (on && !string.IsNullOrEmpty(id))
                    {
                        List<ClipRange> bucket;
                        if (!map.TryGetValue(id, out bucket))
                        {
                            bucket = new List<ClipRange>();
                            map[id] = bucket;
                        }
                        bucket.Add(c);
                    }
                    if (on && id == end) on = false;
                }
            }
            return map;
        }
        void ParseChibi(Dictionary<string, object> c)
        {
            if (c == null) return;
            chibi = c;
            clipRanges.Clear();
            if (c.ContainsKey("clipCs"))
            {
                var rows = c["clipCs"] as List<object>;
                if (rows != null)
                foreach (var row in rows)
                {
                    var d = row as Dictionary<string, object>;
                    if (d == null) continue;
                    if (d.ContainsKey("enabled") && d["enabled"] is bool && !(bool)d["enabled"]) continue;
                    var slot = Str(d, "slot", "");
                    if (string.IsNullOrEmpty(slot)) continue;
                    var vs = d.ContainsKey("verts") ? d["verts"] as List<object> : null;
                    if (vs == null || vs.Count < 3) continue;
                    var range = new ClipRange { slot = slot, end = Str(d, "end", slot), bone = Str(d, "bone", "root") };
                    foreach (var item in vs)
                    {
                        var vd = item as Dictionary<string, object>;
                        if (vd == null) continue;
                        range.verts.Add(new Vector2(F(vd, "x", 0), F(vd, "y", 0)));
                    }
                    if (range.verts.Count >= 3) clipRanges.Add(range);
                }
            }
            if (c.ContainsKey("physics"))
            {
                var arr = c["physics"] as List<object>;
                if (arr != null)
                foreach (var row in arr)
                {
                    var d = row as Dictionary<string, object>;
                    if (d == null) continue;
                    physics.Add(new PhysDef {
                        bone = Str(d, "bone", ""),
                        x = F(d, "x", 1), y = F(d, "y", 1), rotate = F(d, "rotate", 1),
                        mix = F(d, "mix", 1), inertia = F(d, "inertia", 0.5f),
                        strength = F(d, "strength", 20), damping = F(d, "damping", 0.5f),
                        mass = F(d, "mass", 1), wind = F(d, "wind", 0), gravity = F(d, "gravity", 0),
                        limit = F(d, "limit", 5000), fps = F(d, "fps", 60)
                    });
                }
            }
            foreach (var field in new[] { "mix", "mix2", "mix3", "mix4" })
            {
                if (!c.ContainsKey(field)) continue;
                var d = c[field] as Dictionary<string, object>;
                if (d == null) continue;
                var name = Str(d, "name", "");
                if (string.IsNullOrEmpty(name)) continue;
                var layer = new MixLayer { name = name, field = field, amount = F(d, "amount", F(d, "mix", 0.5f)) };
                if (d.ContainsKey("bones"))
                {
                    var bones = d["bones"] as List<object>;
                    if (bones != null) foreach (var b in bones) layer.bones.Add(Convert.ToString(b));
                }
                mixes.Add(layer);
            }
        }
        void ParseAtlas(Dictionary<string, object> root)
        {
            if (!root.ContainsKey("atlas")) return;
            var a = root["atlas"] as Dictionary<string, object>;
            if (a == null) return;
            atlasW = (int)F(a, "width", 0);
            atlasH = (int)F(a, "height", 0);
            var pages = a.ContainsKey("pages") ? a["pages"] as List<object> : null;
            if (pages != null)
                foreach (var pg in pages)
                {
                    var d = pg as Dictionary<string, object>;
                    pageW.Add(d != null ? F(d, "width", 0) : 0f);
                    pageH.Add(d != null ? F(d, "height", 0) : 0f);
                }
            var regs = a.ContainsKey("regions") ? a["regions"] as Dictionary<string, object> : null;
            if (regs == null) return;
            foreach (var kv in regs)
            {
                var d = kv.Value as Dictionary<string, object>;
                if (d == null) continue;
                regions[kv.Key] = new Vector4(F(d, "x", 0), F(d, "y", 0), F(d, "w", 0), F(d, "h", 0));
                var page = (int)F(d, "page", 0);
                if (page > 0) regionPage[kv.Key] = page;
                if (d.ContainsKey("fw") && d.ContainsKey("fh"))
                    regionFrame[kv.Key] = new Vector4(F(d, "ox", 0), F(d, "oy", 0), F(d, "fw", 0), F(d, "fh", 0));
            }
        }
        void ParseMeshes(Dictionary<string, object> root)
        {
            if (!root.ContainsKey("meshes")) return;
            var ms = root["meshes"] as Dictionary<string, object>;
            if (ms == null) return;
            foreach (var kv in ms)
            {
                var d = kv.Value as Dictionary<string, object>;
                if (d == null) continue;
                var md = new MeshDef { id = kv.Key, bone = Str(d, "bone", "root"), w = F(d, "w", 1), h = F(d, "h", 1) };
                var tris = d.ContainsKey("tris") ? d["tris"] as List<object> : null;
                if (tris != null)
                    foreach (var n in tris) md.tris.Add(Convert.ToInt32(n));
                var verts = d.ContainsKey("verts") ? d["verts"] as List<object> : null;
                if (verts != null)
                foreach (var row in verts)
                {
                    var vd = row as Dictionary<string, object>;
                    if (vd == null) continue;
                    var vert = new MeshVert { x = F(vd, "x", 0), y = F(vd, "y", 0), u = F(vd, "u", 0), v = F(vd, "v", 0) };
                    var wts = vd.ContainsKey("weights") ? vd["weights"] as List<object> : null;
                    if (wts != null)
                    foreach (var wrow in wts)
                    {
                        var wd = wrow as Dictionary<string, object>;
                        if (wd == null) continue;
                        vert.weights.Add(new MeshWt { bone = Str(wd, "bone", md.bone), w = F(wd, "w", 1) });
                    }
                    if (vert.weights.Count == 0) vert.weights.Add(new MeshWt { bone = md.bone, w = 1 });
                    var bsrc = vd.ContainsKey("binds") ? vd["binds"] as Dictionary<string, object> : null;
                    if (bsrc != null)
                    foreach (var bk in bsrc)
                    {
                        var bd = bk.Value as Dictionary<string, object>;
                        if (bd == null) continue;
                        vert.binds[bk.Key] = new Vector3(F(bd, "x", 0), F(bd, "y", 0), 0);
                    }
                    vert.bindsAuthored = vert.binds.Count > 0;
                    md.verts.Add(vert);
                }
                meshes[kv.Key] = md;
            }
        }
        void ParseDeform(string anim, Dictionary<string, object> slots)
        {
            if (slots == null) return;
            var slotMap = new Dictionary<string, Dictionary<int, List<DeformKey>>>();
            foreach (var sk in slots)
            {
                var vis = sk.Value as Dictionary<string, object>;
                if (vis == null) continue;
                var row = new Dictionary<int, List<DeformKey>>();
                foreach (var vk in vis)
                {
                    int vi;
                    if (!int.TryParse(vk.Key, out vi)) continue;
                    row[vi] = DeformKeys(vk.Value as List<object>);
                }
                slotMap[sk.Key] = row;
            }
            deform[anim] = slotMap;
        }
        static List<DeformKey> DeformKeys(List<object> arr)
        {
            var list = new List<DeformKey>();
            if (arr == null) return list;
            foreach (var row in arr)
            {
                var r = row as List<object>;
                if (r == null || r.Count < 3) continue;
                var key = new DeformKey {
                    t = Convert.ToSingle(r[0]),
                    x = Convert.ToSingle(r[1]),
                    y = Convert.ToSingle(r[2])
                };
                if (r.Count >= 4)
                {
                    var step = r[3] as string;
                    if (step == "stepped") key.step = "stepped";
                    else
                    {
                        var curve = r[3] as List<object>;
                        if (curve != null && curve.Count >= 4)
                            key.curve = new float[] {
                                Convert.ToSingle(curve[0]), Convert.ToSingle(curve[1]),
                                Convert.ToSingle(curve[2]), Convert.ToSingle(curve[3])
                            };
                    }
                }
                list.Add(key);
            }
            return list;
        }
        static List<float[]> NumPairsRaw(List<object> arr, int n)
        {
            var list = new List<float[]>();
            if (arr == null) return list;
            foreach (var row in arr)
            {
                var r = row as List<object>;
                if (r == null || r.Count < n) continue;
                var f = new float[n];
                for (int i = 0; i < n; i++) f[i] = Convert.ToSingle(r[i]);
                list.Add(f);
            }
            return list;
        }
        public static string Str(Dictionary<string, object> d, string k, string fb)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return fb;
            return Convert.ToString(d[k]);
        }
        public static float F(Dictionary<string, object> d, string k, float fb)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return fb;
            return Convert.ToSingle(d[k]);
        }
        static bool IsNum(object o)
        {
            return o is float || o is double || o is int || o is long;
        }
        static List<BoneKey> BoneTrack(Dictionary<string, object> d, string key, int n)
        {
            var list = new List<BoneKey>();
            if (d == null || !d.ContainsKey(key)) return list;
            var arr = d[key] as List<object>;
            if (arr == null) return list;
            foreach (var row in arr)
            {
                var r = row as List<object>;
                if (r == null || r.Count < n) continue;
                var nums = true;
                for (int i = 0; i < n; i++) if (!IsNum(r[i])) nums = false;
                if (!nums) continue;
                var sample = new BoneKey {
                    t = Convert.ToSingle(r[0]),
                    a = Convert.ToSingle(r[1]),
                    b = n >= 3 ? Convert.ToSingle(r[2]) : 0f
                };
                if (r.Count > n)
                {
                    var step = r[n] as string;
                    if (step == "stepped") sample.step = "stepped";
                    else
                    {
                        var curve = r[n] as List<object>;
                        if (curve != null && curve.Count >= 4 && IsNum(curve[0]) && IsNum(curve[1]) && IsNum(curve[2]) && IsNum(curve[3]))
                            sample.curve = new float[] {
                                Convert.ToSingle(curve[0]), Convert.ToSingle(curve[1]),
                                Convert.ToSingle(curve[2]), Convert.ToSingle(curve[3])
                            };
                    }
                }
                list.Add(sample);
            }
            list.Sort((p, q) => p.t.CompareTo(q.t));
            return list;
        }
        static List<float[]> NumPairs(Dictionary<string, object> d, string key, int n)
        {
            var list = new List<float[]>();
            if (!d.ContainsKey(key)) return list;
            var arr = d[key] as List<object>;
            if (arr == null) return list;
            foreach (var row in arr)
            {
                var r = row as List<object>;
                if (r == null || r.Count < n) continue;
                var f = new float[n];
                for (int i = 0; i < n; i++) f[i] = Convert.ToSingle(r[i]);
                list.Add(f);
            }
            return list;
        }
        public Dictionary<string, BoneLocal> SampleBlend(ChibiPlayer p, string anim, float t)
        {
            var pose = p.CopyRest();
            FillPose(pose, anim, t);
            if (p._smFromPose != null && p._smMixDur > 0.001f)
            {
                var from = new Dictionary<string, BoneLocal>(p._smFromPose);
                BlendInto(from, pose, Mathf.Clamp01(p._smMixT / p._smMixDur), null);
                pose = from;
            }
            else if (p._smMixDur > 0.001f && !string.IsNullOrEmpty(p._smFromAnim))
            {
                var from = p.CopyRest();
                FillPose(from, p._smFromAnim, p._smFromTime);
                BlendInto(from, pose, Mathf.Clamp01(p._smMixT / p._smMixDur), null);
                pose = from;
            }
            return pose;
        }
        public void Apply(ChibiPlayer p, string anim, float t)
        {
            p.SetClipWindow(ClipWindow(p, anim, t), clipRanges.Count > 0);
            if (p.ownRuntime)
            {
                var pose = p.CopyRest();
                FillPose(pose, anim, t);
                if (p._smFromPose != null && p._smMixDur > 0.001f)
                {
                    var from = new Dictionary<string, BoneLocal>(p._smFromPose);
                    var u = Mathf.Clamp01(p._smMixT / p._smMixDur);
                    BlendInto(from, pose, u, null);
                    pose = from;
                }
                else if (p._smMixDur > 0.001f && !string.IsNullOrEmpty(p._smFromAnim))
                {
                    var from = p.CopyRest();
                    FillPose(from, p._smFromAnim, p._smFromTime);
                    var u = Mathf.Clamp01(p._smMixT / p._smMixDur);
                    BlendInto(from, pose, u, null);
                    pose = from;
                }
                foreach (var layer in p.MixLiveAt(anim, t))
                {
                    if (layer.amount <= 0.001f) continue;
                    var other = p.CopyRest();
                    FillPose(other, layer.name, t);
                    BlendInto(pose, other, layer.amount, layer.bones);
                }
                foreach (var form in p.ParamForms(anim, t))
                {
                    var rest = p.CopyRest();
                    var other = p.CopyRest();
                    FillPose(other, form.Key, 0f);
                    foreach (var id in new List<string>(pose.Keys))
                    {
                        BoneLocal a, g, r;
                        if (!other.TryGetValue(id, out g) || !rest.TryGetValue(id, out r)) continue;
                        a = pose[id];
                        var w = form.Value;
                        a.x += w * (g.x - r.x); a.y += w * (g.y - r.y); a.rot += w * (g.rot - r.rot);
                        a.sx += w * (g.sx - r.sx); a.sy += w * (g.sy - r.sy); a.shear += w * (g.shear - r.shear);
                        pose[id] = a;
                    }
                }
                p.ApplyConstraintsOwn(pose, anim, t, p._stepDt);
                p.WritePose(pose);
                p.StepFx(pose, p._stepDt);
                p.SkinMeshes(anim, t);
                ApplySlots(p, anim, t);
                p.ClipMeshes();
                ApplyOrder(p, anim, t);
                ApplyEvents(p, anim, t);
                return;
            }
            if (!clips.ContainsKey(anim)) { p.SkinMeshes(anim, t); ApplySlots(p, anim, t); p.ClipMeshes(); ApplyOrder(p, anim, t); ApplyEvents(p, anim, t); return; }
            var direct = p.CopyRest();
            FillPose(direct, anim, t);
            p.WritePose(direct);
            p.SkinMeshes(anim, t);
            ApplySlots(p, anim, t);
            p.ClipMeshes();
            ApplyOrder(p, anim, t);
            ApplyEvents(p, anim, t);
        }
        internal void FillPoseAt(Dictionary<string, BoneLocal> pose, string anim, float t) { FillPose(pose, anim, t); }
        // A "pose" bone spring's input pose: keys, mix layers, parameter forms
        // (spring outputs are their states, one step behind) and constraints
        // without physics; no state-machine mix.
        internal Dictionary<string, BoneLocal> SpringPose(ChibiPlayer p, string anim, float t)
        {
            var pose = p.CopyRest();
            FillPose(pose, anim, t);
            foreach (var layer in p.MixLiveAt(anim, t))
            {
                if (layer.amount <= 0.001f) continue;
                var other = p.CopyRest();
                FillPose(other, layer.name, t);
                BlendInto(pose, other, layer.amount, layer.bones);
            }
            foreach (var form in p.ParamForms(anim, t))
            {
                var rest = p.CopyRest();
                var other = p.CopyRest();
                FillPose(other, form.Key, 0f);
                foreach (var id in new List<string>(pose.Keys))
                {
                    BoneLocal a, g, r;
                    if (!other.TryGetValue(id, out g) || !rest.TryGetValue(id, out r)) continue;
                    a = pose[id];
                    var w = form.Value;
                    a.x += w * (g.x - r.x); a.y += w * (g.y - r.y); a.rot += w * (g.rot - r.rot);
                    a.sx += w * (g.sx - r.sx); a.sy += w * (g.sy - r.sy); a.shear += w * (g.shear - r.shear);
                    pose[id] = a;
                }
            }
            p.ApplyConstraintsOwn(pose, anim, t, 0f, true);
            return pose;
        }
        void FillPose(Dictionary<string, BoneLocal> pose, string anim, float t)
        {
            Dictionary<string, BoneKeys> bones;
            if (!clips.TryGetValue(anim, out bones)) return;
            foreach (var kv in bones)
            {
                BoneLocal p;
                if (!pose.TryGetValue(kv.Key, out p)) continue;
                var k = kv.Value;
                if (k.rotate.Count > 0) p.rot = Lerp1(k.rotate, t, p.rot);
                if (k.translate.Count > 0)
                {
                    var xy = Lerp2(k.translate, t, new Vector2(p.x, p.y));
                    p.x = xy.x; p.y = xy.y;
                }
                if (k.scale.Count > 0)
                {
                    var xy = Lerp2(k.scale, t, new Vector2(p.sx, p.sy));
                    p.sx = xy.x; p.sy = xy.y;
                }
                if (k.shear != null && k.shear.Count > 0) p.shear = Lerp1(k.shear, t, p.shear);
                pose[kv.Key] = p;
            }
        }
        void BlendInto(Dictionary<string, BoneLocal> dest, Dictionary<string, BoneLocal> src, float amt, List<string> mask)
        {
            HashSet<string> allow = null;
            if (mask != null && mask.Count > 0) allow = new HashSet<string>(mask);
            var ids = new List<string>(dest.Keys);
            foreach (var id in ids)
            {
                if (allow != null && !allow.Contains(id)) continue;
                BoneLocal a = dest[id];
                BoneLocal b;
                if (!src.TryGetValue(id, out b)) continue;
                a.x = a.x + (b.x - a.x) * amt;
                a.y = a.y + (b.y - a.y) * amt;
                a.rot = a.rot + Shortest(a.rot, b.rot) * amt;
                a.sx = a.sx + (b.sx - a.sx) * amt;
                a.sy = a.sy + (b.sy - a.sy) * amt;
                a.shear = a.shear + (b.shear - a.shear) * amt;
                dest[id] = a;
            }
        }
        void ApplySlots(ChibiPlayer p, string anim, float t)
        {
            ApplySlotsCore(p, anim, t);
            p.ResyncNoDeform(anim, t);
        }
        void ApplySlotsCore(ChibiPlayer p, string anim, float t)
        {
            foreach (var id in new List<string>(p.baseSlotColor.Keys))
            {
                var vis0 = p.baseSlotVis.ContainsKey(id) ? p.baseSlotVis[id] : true;
                p.ApplySlot(id, vis0, p.baseSlotColor[id]);
            }
            foreach (var kv in p.baseSlotDark) p.ApplySlotDark(kv.Key, kv.Value);
            Dictionary<string, SlotKeys> sl = null;
            slotAnims.TryGetValue(anim, out sl);
            if (sl != null)
            {
                foreach (var kv in sl)
                {
                    var col = p.baseSlotColor.ContainsKey(kv.Key) ? p.baseSlotColor[kv.Key] : Color.white;
                    var vis = p.baseSlotVis.ContainsKey(kv.Key) ? p.baseSlotVis[kv.Key] : true;
                    if (kv.Value.vis.Count > 0 && t + 1e-6f >= kv.Value.vis[0][0]) vis = Hold1(kv.Value.vis, t) > 0.5f;
                    if (kv.Value.color.Count > 0 && t + 1e-6f >= kv.Value.color[0][0])
                    {
                        var c = LerpColor(kv.Value.color, t);
                        col = new Color(c.x, c.y, c.z, c.w);
                    }
                    p.ApplySlot(kv.Key, vis, col);
                    if (kv.Value.dark.Count > 0 && t + 1e-6f >= kv.Value.dark[0][0])
                    {
                        var d = LerpDark(kv.Value.dark, t);
                        p.ApplySlotDark(kv.Key, new Color(d.x, d.y, d.z, 1f));
                    }
                    if (kv.Value.attach != null && kv.Value.attach.Count > 0 && !p.IsMeshSlot(kv.Key))
                    {
                        var name = p.baseSlotAttach.ContainsKey(kv.Key) ? p.baseSlotAttach[kv.Key] : kv.Key;
                        if (t + 1e-6f >= kv.Value.attach[0].t)
                        {
                            foreach (var a in kv.Value.attach)
                                if (a.t <= t + 1e-6f) name = a.name ?? "";
                        }
                        p.ApplyAttachSpec(kv.Key, name);
                    }
                }
            }
            // Parameter forms (animx.addFormSlot): colour, alpha and the dark colour add
            // w * (form - setup); the heaviest form keying an attachment or visibility
            // wins at weight 0.5 or more.
            var formAttach = new Dictionary<string, KeyValuePair<float, string>>();
            var formVis = new Dictionary<string, KeyValuePair<float, bool>>();
            foreach (var form in p.ParamForms(anim, t))
            {
                Dictionary<string, SlotKeys> fs;
                if (!slotAnims.TryGetValue(form.Key, out fs)) continue;
                foreach (var kv in fs)
                {
                    if (kv.Value.color.Count > 0)
                    {
                        var c = LerpColor(kv.Value.color, 0f);
                        var b = p.baseSlotColor.ContainsKey(kv.Key) ? p.baseSlotColor[kv.Key] : Color.white;
                        p.AddSlotTint(kv.Key, form.Value * new Vector4(c.x - b.r, c.y - b.g, c.z - b.b, c.w - b.a));
                    }
                    if (kv.Value.dark.Count > 0)
                    {
                        var d = LerpDark(kv.Value.dark, 0f);
                        var d0 = p.baseSlotDark.ContainsKey(kv.Key) ? p.baseSlotDark[kv.Key] : Color.black;
                        p.AddSlotDark(kv.Key, form.Value * new Vector3(d.x - d0.r, d.y - d0.g, d.z - d0.b));
                    }
                    if (kv.Value.vis.Count > 0 && kv.Value.vis[0][0] <= 1e-6f)
                    {
                        KeyValuePair<float, bool> cur;
                        if (!formVis.TryGetValue(kv.Key, out cur) || form.Value > cur.Key)
                            formVis[kv.Key] = new KeyValuePair<float, bool>(form.Value, kv.Value.vis[0][1] > 0.5f);
                    }
                    if (kv.Value.attach != null && kv.Value.attach.Count > 0 && kv.Value.attach[0].t <= 1e-6f)
                    {
                        KeyValuePair<float, string> cur;
                        if (!formAttach.TryGetValue(kv.Key, out cur) || form.Value > cur.Key)
                            formAttach[kv.Key] = new KeyValuePair<float, string>(form.Value, kv.Value.attach[0].name ?? "");
                    }
                }
            }
            foreach (var id in p.MeshIds())
            {
                var name = p.baseSlotAttach.ContainsKey(id) ? p.baseSlotAttach[id] : id;
                SlotKeys row = null;
                if (sl != null) sl.TryGetValue(id, out row);
                if (row != null && row.attach != null && row.attach.Count > 0 && t + 1e-6f >= row.attach[0].t)
                {
                    foreach (var a in row.attach)
                        if (a.t <= t + 1e-6f) name = a.name ?? "";
                }
                p.ApplyAttachSpec(id, name);
            }
            foreach (var kv in formVis)
                if (kv.Value.Key >= 0.5f - 1e-6f) p.SetSlotActive(kv.Key, kv.Value.Value);
            var formNow = new HashSet<string>();
            foreach (var kv in formAttach)
                if (kv.Value.Key >= 0.5f - 1e-6f) { p.ApplyAttachSpec(kv.Key, kv.Value.Value); formNow.Add(kv.Key); }
            // A slot a form switched last time goes back when no form holds it now.
            foreach (var id in p.formAttached)
            {
                if (formNow.Contains(id) || (sl != null && sl.ContainsKey(id) && sl[id].attach != null && sl[id].attach.Count > 0)) continue;
                p.ApplyAttachSpec(id, p.baseSlotAttach.ContainsKey(id) ? p.baseSlotAttach[id] : id);
            }
            p.formAttached = formNow;
            p.OverlayChibi();
            p.ApplySequences(t);
            p.ApplyImageOverrides();
            p.PlaceImages();
        }
        void ApplyOrder(ChibiPlayer p, string anim, float t)
        {
            var ids = new List<string>(p.baseOrder);
            List<OrderKey> keys;
            List<string> picked = null;
            if (orderAnims.TryGetValue(anim, out keys) && keys != null)
                for (int i = 0; i < keys.Count; i++)
                    if (keys[i].t <= t + 1e-6f) picked = keys[i].ids;
            // Parameter forms (animx.formOrder): the heaviest form keying a draw order
            // at time 0 replaces the animation's when its weight is at least 0.5.
            var bestW = 0f;
            List<string> bestIds = null;
            foreach (var form in p.ParamForms(anim, t))
            {
                List<OrderKey> fk;
                if (!orderAnims.TryGetValue(form.Key, out fk) || fk == null || fk.Count == 0) continue;
                if (fk[0].t > 1e-6f || fk[0].ids == null || fk[0].ids.Count == 0) continue;
                if (form.Value > bestW) { bestW = form.Value; bestIds = fk[0].ids; }
            }
            if (bestIds != null && bestW >= 0.5f - 1e-6f) picked = bestIds;
            if (picked != null)
            {
                var seen = new HashSet<string>();
                var next = new List<string>();
                foreach (var id in picked)
                {
                    if (string.IsNullOrEmpty(id) || seen.Contains(id)) continue;
                    seen.Add(id);
                    next.Add(id);
                }
                foreach (var id in p.baseOrder)
                {
                    if (seen.Contains(id)) continue;
                    seen.Add(id);
                    next.Add(id);
                }
                ids = next;
            }
            p.ApplyOrder(ids);
        }
        void ApplyEvents(ChibiPlayer p, string anim, float t)
        {
            List<EvKey> keys;
            if (!eventAnims.TryGetValue(anim, out keys) || keys == null) return;
            var from = p._evFrom;
            var dur = p.AnimDuration(anim);
            if (p._evWrap)
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    var k = keys[i];
                    if (k.t > from && k.t <= dur + 1e-9f) p.FireEvent(k.name, k.iv, k.fv, k.sv, k.cancel);
                }
                for (int i = 0; i < keys.Count; i++)
                {
                    var k = keys[i];
                    if (k.t <= t + 1e-9f) p.FireEvent(k.name, k.iv, k.fv, k.sv, k.cancel);
                }
            }
            else if (t + 1e-9f >= from)
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    var k = keys[i];
                    if (k.t > from && k.t <= t + 1e-9f) p.FireEvent(k.name, k.iv, k.fv, k.sv, k.cancel);
                }
            }
        }
        static float Hold1(List<float[]> keys, float t)
        {
            if (keys == null || keys.Count == 0) return 1f;
            var now = t + 1e-6f;
            if (now < keys[0][0]) return keys[0][1];
            var v = keys[0][1];
            for (int i = 0; i < keys.Count; i++)
            {
                if (keys[i][0] <= now) v = keys[i][1];
                else break;
            }
            return v;
        }
        static Vector3 LerpDark(List<float[]> keys, float t)
        {
            var last = keys[keys.Count - 1];
            if (keys.Count == 1 || t <= keys[0][0]) return new Vector3(keys[0][1], keys[0][2], keys[0][3]);
            if (t >= last[0]) return new Vector3(last[1], last[2], last[3]);
            for (int i = 0; i < keys.Count - 1; i++)
            {
                if (t >= keys[i][0] && t <= keys[i + 1][0])
                {
                    var u = (t - keys[i][0]) / Mathf.Max(1e-5f, keys[i + 1][0] - keys[i][0]);
                    return Vector3.Lerp(new Vector3(keys[i][1], keys[i][2], keys[i][3]), new Vector3(keys[i + 1][1], keys[i + 1][2], keys[i + 1][3]), u);
                }
            }
            return new Vector3(last[1], last[2], last[3]);
        }
        static Vector4 LerpColor(List<float[]> keys, float t)
        {
            if (keys.Count == 1) return new Vector4(keys[0][1], keys[0][2], keys[0][3], keys[0][4]);
            if (t <= keys[0][0]) return new Vector4(keys[0][1], keys[0][2], keys[0][3], keys[0][4]);
            var last = keys[keys.Count - 1];
            if (t >= last[0]) return new Vector4(last[1], last[2], last[3], last[4]);
            for (int i = 0; i < keys.Count - 1; i++)
            {
                if (t >= keys[i][0] && t <= keys[i + 1][0])
                {
                    var u = (t - keys[i][0]) / Mathf.Max(1e-5f, keys[i + 1][0] - keys[i][0]);
                    return Vector4.Lerp(
                        new Vector4(keys[i][1], keys[i][2], keys[i][3], keys[i][4]),
                        new Vector4(keys[i + 1][1], keys[i + 1][2], keys[i + 1][3], keys[i + 1][4]),
                        u);
                }
            }
            return new Vector4(last[1], last[2], last[3], last[4]);
        }
        static float BoneEase(float u, BoneKey key)
        {
            if (key == null) return u;
            if (key.step == "stepped") return 0f;
            if (key.curve != null && key.curve.Length >= 4)
                return BezierU(u, key.curve[0], key.curve[1], key.curve[2], key.curve[3]);
            return u;
        }
        static float Lerp1(List<BoneKey> keys, float t, float fb)
        {
            if (keys == null || keys.Count == 0) return fb;
            if (t + 0.0000005f < keys[0].t) return fb;
            if (keys.Count == 1 || t <= keys[0].t) return keys[0].a;
            var last = keys[keys.Count - 1];
            if (t >= last.t) return last.a;
            for (int i = 0; i < keys.Count - 1; i++)
            {
                var a = keys[i];
                var b = keys[i + 1];
                if (t >= a.t && t <= b.t)
                {
                    var span = Mathf.Max(1e-5f, b.t - a.t);
                    var landed = t >= b.t - 0.0000005f;
                    var u = landed ? 1f : BoneEase((t - a.t) / span, a);
                    return Mathf.Lerp(a.a, b.a, u);
                }
            }
            return last.a;
        }
        public static Vector2 Lerp2(List<BoneKey> keys, float t, Vector2 fb)
        {
            if (keys == null || keys.Count == 0) return fb;
            if (t + 0.0000005f < keys[0].t) return fb;
            if (keys.Count == 1 || t <= keys[0].t) return new Vector2(keys[0].a, keys[0].b);
            var last = keys[keys.Count - 1];
            if (t >= last.t) return new Vector2(last.a, last.b);
            for (int i = 0; i < keys.Count - 1; i++)
            {
                var a = keys[i];
                var b = keys[i + 1];
                if (t >= a.t && t <= b.t)
                {
                    var span = Mathf.Max(1e-5f, b.t - a.t);
                    var landed = t >= b.t - 0.0000005f;
                    var u = landed ? 1f : BoneEase((t - a.t) / span, a);
                    return Vector2.Lerp(new Vector2(a.a, a.b), new Vector2(b.a, b.b), u);
                }
            }
            return new Vector2(last.a, last.b);
        }
        static float BezierU(float t, float p1x, float p1y, float p2x, float p2y)
        {
            t = Mathf.Clamp01(t);
            float u = t;
            for (int i = 0; i < 6; i++)
            {
                float om = 1f - u;
                float x = 3f * om * om * u * p1x + 3f * om * u * u * p2x + u * u * u;
                float dx = 3f * om * om * p1x + 6f * om * u * (p2x - p1x) + 3f * u * u * (1f - p2x);
                if (Mathf.Abs(dx) < 1e-6f) break;
                u = Mathf.Clamp01(u - (x - t) / dx);
            }
            float om2 = 1f - u;
            return 3f * om2 * om2 * u * p1y + 3f * om2 * u * u * p2y + u * u * u;
        }
        static float DeformEase(float u, DeformKey key)
        {
            if (key == null) return u;
            if (key.step == "stepped") return 0f;
            if (key.curve != null && key.curve.Length >= 4)
                return BezierU(u, key.curve[0], key.curve[1], key.curve[2], key.curve[3]);
            return u;
        }
        public static Vector2 LerpDeform(List<DeformKey> keys, float t)
        {
            if (keys == null || keys.Count == 0) return Vector2.zero;
            if (keys.Count == 1 || t <= keys[0].t) return new Vector2(keys[0].x, keys[0].y);
            var last = keys[keys.Count - 1];
            if (t >= last.t) return new Vector2(last.x, last.y);
            for (int i = 0; i < keys.Count - 1; i++)
            {
                var a = keys[i];
                var b = keys[i + 1];
                if (t >= a.t && t <= b.t)
                {
                    var span = Mathf.Max(1e-6f, b.t - a.t);
                    var landed = t >= b.t - 0.0000005f;
                    var u = landed ? 1f : DeformEase((t - a.t) / span, a);
                    return Vector2.Lerp(new Vector2(a.x, a.y), new Vector2(b.x, b.y), u);
                }
            }
            return new Vector2(last.x, last.y);
        }
    }
    class BoneKey {
        public float t, a, b;
        public string step;
        public float[] curve;
    }
    class BoneKeys {
        public List<BoneKey> rotate = new List<BoneKey>();
        public List<BoneKey> translate = new List<BoneKey>();
        public List<BoneKey> scale = new List<BoneKey>();
        public List<BoneKey> shear = new List<BoneKey>();
    }
    class MeshWt { public string bone; public float w; }
    class MeshVert {
        public float x, y, u, v;
        public List<MeshWt> weights = new List<MeshWt>();
        public Dictionary<string, Vector3> binds = new Dictionary<string, Vector3>();
        public bool bindsAuthored;
    }
    class MeshDef {
        public string id, bone;
        public float w, h;
        public List<int> tris = new List<int>();
        public List<MeshVert> verts = new List<MeshVert>();
        public Mesh mesh;
        public Transform go;
    }

    /// <summary>Minimal JSON object/array reader for this export only.</summary>
    static class Mini
    {
        public static Dictionary<string, object> Parse(string s)
        {
            int i = 0;
            var v = Read(s, ref i);
            return v as Dictionary<string, object>;
        }
        static object Read(string s, ref int i)
        {
            Skip(s, ref i);
            if (i >= s.Length) return null;
            if (s[i] == '{') return ReadObj(s, ref i);
            if (s[i] == '[') return ReadArr(s, ref i);
            if (s[i] == '"') return ReadStr(s, ref i);
            if (s[i] == 't') { i += 4; return true; }
            if (s[i] == 'f') { i += 5; return false; }
            if (s[i] == 'n') { i += 4; return null; }
            return ReadNum(s, ref i);
        }
        static Dictionary<string, object> ReadObj(string s, ref int i)
        {
            var d = new Dictionary<string, object>();
            i++;
            while (i < s.Length)
            {
                Skip(s, ref i);
                if (s[i] == '}') { i++; break; }
                var k = ReadStr(s, ref i);
                Skip(s, ref i); i++;
                d[k] = Read(s, ref i);
                Skip(s, ref i);
                if (s[i] == ',') i++;
            }
            return d;
        }
        static List<object> ReadArr(string s, ref int i)
        {
            var a = new List<object>();
            i++;
            while (i < s.Length)
            {
                Skip(s, ref i);
                if (s[i] == ']') { i++; break; }
                a.Add(Read(s, ref i));
                Skip(s, ref i);
                if (s[i] == ',') i++;
            }
            return a;
        }
        static string ReadStr(string s, ref int i)
        {
            i++;
            var st = i;
            while (i < s.Length && s[i] != '"') { if (s[i] == '\\') i++; i++; }
            var v = s.Substring(st, i - st);
            i++;
            return v;
        }
        static object ReadNum(string s, ref int i)
        {
            var st = i;
            while (i < s.Length && "0123456789+-.eE".IndexOf(s[i]) >= 0) i++;
            return float.Parse(s.Substring(st, i - st), System.Globalization.CultureInfo.InvariantCulture);
        }
        static void Skip(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }
    }

    public List<string> HitTest(Vector3 world)
    {
        var names = new List<string>();
        foreach (var kv in _slots)
        {
            var sr = kv.Value;
            if (!sr || !sr.sprite || !sr.gameObject.activeInHierarchy) continue;
            if (sr.bounds.Contains(world)) names.Add(kv.Key);
        }
        foreach (var kv in _meshes)
        {
            var mf = kv.Value;
            if (!mf || !mf.gameObject.activeInHierarchy) continue;
            var mr = mf.GetComponent<MeshRenderer>();
            if (mr && mr.bounds.Contains(world)) names.Add(kv.Key);
        }
        return names;
    }
}
