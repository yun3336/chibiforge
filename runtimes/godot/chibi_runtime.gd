extends Node2D
## Own chibi runtime. MIT. Not a third-party official bone player.

@export var player: AnimationPlayer
@export var own_runtime: bool = true
@export var ik_on: bool = true
@export var physics_on: bool = true
@export var fx_on: bool = true
var data: Dictionary = {}
var bone_nodes: Dictionary = {}
var mesh_defs: Dictionary = {}
var rest_xf: Dictionary = {}
var deform_keys: Dictionary = {}
var slot_keys: Dictionary = {}
var order_keys: Dictionary = {}
var event_keys: Dictionary = {}
var _last_ev_i: int = -1
var _sm_state := ""
var _sm_prev := ""
var _sm_mix := {}
var _anim := ""
var _time := 0.0
var _playing := true
var _loop := true
var _phys: Array = []
var _ik_prev: Dictionary = {}
var _fx: Array = []
var _fx_acc: Dictionary = {}
var _fx_was: Dictionary = {}
var _outfit_slots := {}
var _slot_attach := {}
var _base_visible := {}
var _base_attach := {}
var _base_modulate := {}
var _base_ready := false
var _atlas_tex: Texture2D
var _pose := {}
var _clip_src := {}
var _img_quad := {}
var _image_clipped := {}
var _range_contours: Array = []
var _range_contour_on := false
var _atlas_regions := {}
var _atlas_pages: Array = []
var _mesh_uv := {}
var _mesh_uv_now := {}
var _mesh_origin := {}
var _mesh_uv_ready := false

signal chibi_event(ev_name, frame, int_v, float_v, string_v, cancel)

func _ready() -> void:
	if player == null:
		player = get_node_or_null("AnimationPlayer")
	var f := FileAccess.open("res://chibi/chibi.json", FileAccess.READ)
	if f:
		var parsed = JSON.parse_string(f.get_as_text())
		if typeof(parsed) == TYPE_DICTIONARY:
			data = parsed
	_cache_bones()
	_build_rest()
	_index_meshes()
	_index_deform()
	_index_slots()
	_capture_slot_base()
	_index_order()
	_index_events()
	_index_atlas()
	_capture_mesh_uv()
	var names: Array = data.get("animations", {}).keys()
	_anim = _data_anim(str(player.autoplay)) if player and player.autoplay != "" else (str(names[0]) if names.size() else "idle")
	if own_runtime:
		if player:
			player.active = false
		_playing = true
		_time = 0.0
		_write_pose(_solve_pose(0.0))
	elif player and player.has_animation(player.autoplay):
		player.play(player.autoplay)
	_boot_state_machine()
	_skin_all()
	_setup_darks()
	_apply_slots()
	_apply_order()
	_apply_blends()
	set_outfit(str(data.get("chibi", {}).get("outfitActive", "")))
	set_expr(str(data.get("chibi", {}).get("exprActive", "")))
	_place_att_scales()

func _process(dt: float) -> void:
	var before := _time
	if own_runtime:
		_tick_own(dt)
	if _param_dirty and own_runtime:
		_param_dirty = false
		if not _playing:
			_update_drive(0.0)
		_write_pose(_solve_pose(0.0))
		_apply_slots()
		_apply_order()
	if _playing or _time != before:
		_apply_slots()
		_apply_order()
	_emit_events()
	if mesh_defs.is_empty():
		return
	_skin_all()
	_apply_clips()

func pause() -> void:
	_playing = false

func resume() -> void:
	_playing = true

func stop() -> void:
	pause()
	seek(0.0)

func release() -> void:
	pause()
	set_process(false)
	_fx.clear()
	_phys.clear()
	_fx_acc.clear()
	_atlas_tex = null
	_atlas_pages.clear()
	for n in find_children("*", "Sprite2D", true, false):
		(n as Sprite2D).texture = null
	for n in find_children("*", "Polygon2D", true, false):
		(n as Polygon2D).texture = null

func seek(t: float) -> void:
	var from_t := _ev_from
	_time = maxf(0.0, t)
	_springs = {}
	_playing = false
	_update_drive(0.0)
	_write_pose(_solve_pose(0.0))
	_note_events(from_t, _time, false)
	_ev_from = _time
	_skin_all()
	_apply_clips()
	_apply_slots()
	_apply_order()

func advance(dt: float) -> void:
	if dt < 0.0:
		return
	if dt == 0.0:
		_write_pose(_solve_pose(0.0))
		_skin_all()
		_apply_clips()
		_apply_slots()
		_apply_order()
		return
	_playing = true
	_tick_own(dt)
	_skin_all()
	_apply_slots()
	_apply_order()

var current_skin := ""

# Point attachments (chibi.points): named spots on bones. A point with a skin
# set exists only while that skin is on; before any set_skin it is "default".
func _live_points() -> Array:
	var cur := current_skin if current_skin != "" else "default"
	var out := []
	var rows = data.get("chibi", {}).get("points", [])
	if typeof(rows) != TYPE_ARRAY:
		return out
	for p in rows:
		if typeof(p) != TYPE_DICTIONARY:
			continue
		var sk := str(p.get("skin", ""))
		if sk != "" and sk != cur:
			continue
		out.append(p)
	return out

func point_names() -> PackedStringArray:
	var names := PackedStringArray()
	for p in _live_points():
		names.append(str(p.get("name", "")))
	return names

func _point_row(point_name: String) -> Dictionary:
	for p in _live_points():
		if str(p.get("name", "")) == point_name:
			return p
	return {}

# Same space as report_world: {"x", "y", "rot"} with rot in degrees, or {} if
# there is no such point. Same formula as animx.pointWorld in the web player.
func get_point(point_name: String) -> Dictionary:
	var p := _point_row(point_name)
	if p.is_empty():
		return {}
	var bone := str(p.get("bone", ""))
	var pose := _solve_pose(0.0)
	var w: Dictionary = _world_of(bone, pose, {})
	if w.is_empty():
		return {}
	var a := float(w.get("a", 1.0))
	var b := float(w.get("b", 0.0))
	var c := float(w.get("c", 0.0))
	var d := float(w.get("d", 1.0))
	var x := float(p.get("x", 0.0))
	var y := float(p.get("y", 0.0))
	var r := deg_to_rad(float(p.get("rot", 0.0)))
	var dx := a * cos(r) + c * sin(r)
	var dy := b * cos(r) + d * sin(r)
	return {
		"x": a * x + c * y + float(w.get("tx", 0.0)),
		"y": b * x + d * y + float(w.get("ty", 0.0)),
		"rot": rad_to_deg(atan2(dy, dx))
	}

# The point as a global Transform2D, for parenting effects and nodes; uses the
# bone node, the way the hit box areas hang under it.
func get_point_global(point_name: String) -> Transform2D:
	var p := _point_row(point_name)
	if p.is_empty():
		return Transform2D.IDENTITY
	var bone_xf := _bone_global(str(p.get("bone", "")))
	var local := Transform2D(deg_to_rad(float(p.get("rot", 0.0))), Vector2(float(p.get("x", 0.0)), float(p.get("y", 0.0))))
	return bone_xf * local

func report_points() -> String:
	var out := {}
	for name in point_names():
		out[name] = get_point(name)
	return JSON.stringify(out)

func report_world() -> String:
	var pose := _solve_pose(0.0)
	var cache := {}
	var out := {}
	for b in data.get("bones", []):
		if typeof(b) != TYPE_DICTIONARY:
			continue
		var id := str(b.get("name", ""))
		var w: Dictionary = _world_of(id, pose, cache)
		out[id] = {
			"a": float(w.get("a", 1.0)), "b": float(w.get("b", 0.0)),
			"c": float(w.get("c", 0.0)), "d": float(w.get("d", 1.0)),
			"tx": float(w.get("tx", 0.0)), "ty": float(w.get("ty", 0.0)),
			"x": float(w.get("x", 0.0)), "y": float(w.get("y", 0.0)),
			"rot": float(w.get("rot", 0.0)),
			"sx": float(w.get("sx", 1.0)), "sy": float(w.get("sy", 1.0))
		}
	return JSON.stringify(out)

func play_anim(anim_name: String, reset_phys: bool = true) -> void:
	_anim = anim_name
	_time = 0.0
	_springs = {}
	_playing = true
	if reset_phys:
		_phys.clear()
		_fx.clear()
		_fx_acc.clear()
		_fx_was.clear()
		_sm_mix = {}
	_ev_from = -0.0001
	_ev_names = []
	if own_runtime:
		_write_pose(_solve_pose(0.0))
		_skin_all()
		_apply_clips()
		_apply_slots()
		_apply_order()
		return
	if player and player.has_animation(_player_anim(anim_name)):
		player.play(_player_anim(anim_name))

func trigger(trig: String) -> void:
	var sm := _sm()
	if sm.is_empty():
		return
	var trans := _match_transition(sm, _sm_state, trig, false)
	if trans.is_empty():
		return
	_go_transition(sm, trans)

func set_state(state_name: String, mix_sec: float = 0.0) -> void:
	var sm := _sm()
	var st := _state_by(sm, state_name)
	if st.is_empty():
		return
	_sm_prev = _sm_state
	_sm_state = state_name
	var anim := str(st.get("anim", state_name))
	var loop := bool(st.get("loop", true))
	_play_state_anim(anim, loop, mix_sec)

func _sm() -> Dictionary:
	var chibi: Dictionary = data.get("chibi", {})
	var sm = chibi.get("stateMachine", {})
	return sm if typeof(sm) == TYPE_DICTIONARY else {}

func _state_by(sm: Dictionary, name: String) -> Dictionary:
	for s in sm.get("states", []):
		if typeof(s) == TYPE_DICTIONARY and str(s.get("name", "")) == name:
			return s
	return {}

func _match_transition(sm: Dictionary, from_state: String, trig: String, complete: bool) -> Dictionary:
	var exact := {}
	var star := {}
	for t in sm.get("transitions", []):
		if typeof(t) != TYPE_DICTIONARY:
			continue
		if complete:
			if not bool(t.get("onComplete", false)):
				continue
			if str(t.get("trigger", "")) != "":
				continue
		elif str(t.get("trigger", "")) != trig:
			continue
		var fr := str(t.get("from", ""))
		if fr == from_state:
			exact = t
		elif fr == "*" and star.is_empty():
			star = t
	if not exact.is_empty():
		return exact
	return star

func _go_transition(sm: Dictionary, trans: Dictionary) -> void:
	var to_name := str(trans.get("to", ""))
	if to_name == "":
		to_name = _sm_prev if _sm_prev != "" else str(sm.get("default", ""))
	set_state(to_name, float(trans.get("mix", 0.0)))

func _play_state_anim(anim: String, loop: bool, mix_sec: float) -> void:
	_loop = loop
	var keep := own_runtime and mix_sec > 0.001 and _anim != "" and _anim != anim
	var snap := {}
	if keep:
		snap = _state_visual()
	play_anim(anim, not keep)
	if keep:
		_sm_mix = {"from_pose": snap, "dur": mix_sec, "t": 0.0}
	else:
		_sm_mix = {}
	if own_runtime:
		return
	if player == null or not player.has_animation(_player_anim(anim)):
		return
	var a := player.get_animation(_player_anim(anim))
	if a:
		a.loop_mode = Animation.LOOP_LINEAR if loop else Animation.LOOP_NONE
	player.play(_player_anim(anim), mix_sec)

func _on_anim_finished(_anim_name: StringName) -> void:
	var sm := _sm()
	if sm.is_empty():
		return
	var trans := _match_transition(sm, _sm_state, "", true)
	if trans.is_empty():
		return
	_go_transition(sm, trans)

func _boot_state_machine() -> void:
	if player and not player.animation_finished.is_connected(_on_anim_finished):
		player.animation_finished.connect(_on_anim_finished)
	var sm := _sm()
	if sm.is_empty():
		return
	var states: Array = sm.get("states", [])
	if states.is_empty():
		return
	var def := str(sm.get("default", ""))
	if def == "" and typeof(states[0]) == TYPE_DICTIONARY:
		def = str(states[0].get("name", ""))
	if def != "":
		set_state(def, 0.0)

func set_skin(skin_name: String) -> void:
	var skins = data.get("skins", {})
	if typeof(skins) != TYPE_DICTIONARY:
		return
	# The worn skin is the live chibi's (as runtimex setSkin): attachments and
	# their own scale are looked up from it first.
	if skin_name != "" and typeof(data.get("chibi", null)) == TYPE_DICTIONARY:
		data["chibi"]["skin"] = skin_name
	if not skins.has(skin_name):
		# An empty default skin is left out of the export; going back to it
		# still puts the project's own slot visibility back.
		if skin_name == "default":
			current_skin = skin_name
			_apply_character_layout()
			if _apply_character_vis():
				_apply_slots()
				_enforce_mutex()
		return
	current_skin = skin_name
	var skin = skins[skin_name]
	if typeof(skin) != TYPE_DICTIONARY:
		return
	for slot_id in skin.keys():
		var atts = skin[slot_id]
		if typeof(atts) != TYPE_DICTIONARY or atts.is_empty():
			continue
		var path := ""
		for att_name in atts.keys():
			var row = atts[att_name]
			var got := str(row.get("path", row)) if typeof(row) == TYPE_DICTIONARY else str(row)
			if path == "" or str(att_name) == str(slot_id):
				path = got
		_apply_attach(str(slot_id), path)
	_apply_character_layout()
	if _apply_character_vis():
		_apply_slots()
		_enforce_mutex()

# A character's own slot visibility (chibi.characterVis): the worn skin's
# value, else the project's (characterVisBase), as the slots' setup value.
func _apply_character_vis() -> bool:
	var chibi: Dictionary = data.get("chibi", {})
	var base = chibi.get("characterVisBase", {})
	if typeof(base) != TYPE_DICTIONARY or base.is_empty():
		return false
	var all = chibi.get("characterVis", {})
	var rows = all.get(current_skin, {}) if typeof(all) == TYPE_DICTIONARY else {}
	if typeof(rows) != TYPE_DICTIONARY:
		rows = {}
	for id in base:
		var on := bool(rows[id]) if rows.has(id) else bool(base[id])
		var n := find_child(str(id), true, false)
		if n == null:
			continue
		n.visible = on
		_base_visible[str(id)] = on
		_sync_view(n)
	return true

# A character's own face layout (chibi.characterLayout): the worn skin's
# place and size of a slot in its bone, else the project's
# (characterLayoutBase). The scene is baked with the exported values; each
# slot's nodes are moved from those to the wanted ones.
var _layout_baked := {}

func _apply_character_layout() -> void:
	for s in data.get("slots", []):
		if typeof(s) == TYPE_DICTIONARY:
			_place_slot_box(s)
	_place_own_angle()

# The characterLayout row a slot wants in the worn skin (else the project's
# base), null when the layout does not name the slot.
func _layout_want(id: String):
	var chibi: Dictionary = data.get("chibi", {})
	var base = chibi.get("characterLayoutBase", {})
	if typeof(base) != TYPE_DICTIONARY or not base.has(id):
		return null
	var all = chibi.get("characterLayout", {})
	var rows = all.get(current_skin, {}) if typeof(all) == TYPE_DICTIONARY else {}
	if typeof(rows) != TYPE_DICTIONARY:
		rows = {}
	var want = rows[id] if rows.has(id) else base[id]
	return want if typeof(want) == TYPE_DICTIONARY else null

# Moves a slot's nodes from the baked place and size to the wanted ones:
# the layout's ax, ay, asx, asy (else the baked), each scale axis replaced
# by the shown attachment's own scale when it has one (_att_scale). With
# layout false the slot keeps its baked (or last) place: the scene is baked
# in the exported skin's layout.
# The active expression's row for slot id and its strength, as runtimex
# exprLayer: [spec, mix], or null without an active expression or strength.
func _expr_row(id: String) -> Variant:
	var chibi: Dictionary = data.get("chibi", {})
	var name := str(chibi.get("exprActive", ""))
	var mix := float(chibi.get("exprMix", 1.0))
	if name == "" or mix <= 0.0:
		return null
	for e in chibi.get("expressions", []):
		if typeof(e) != TYPE_DICTIONARY or str(e.get("name", "")) != name:
			continue
		var slots = e.get("slots", {})
		if typeof(slots) == TYPE_DICTIONARY and typeof(slots.get(id, null)) == TYPE_DICTIONARY:
			return [slots[id], mix]
		return null
	return null

# runtimex slotPlaceOf's expression step: the offset plus the expression's by
# its strength, the scale moved toward the expression's. [ax, ay, sx, sy].
func _expr_place(id: String, ax: float, ay: float, sx: float, sy: float) -> Array:
	var ex: Variant = _expr_row(id)
	if ex != null:
		var row: Array = ex
		var e: Dictionary = row[0]
		var mix: float = row[1]
		if e.has("ax"):
			ax += float(e["ax"]) * mix
		if e.has("ay"):
			ay += float(e["ay"]) * mix
		if e.has("asx"):
			sx += (float(e["asx"]) - sx) * mix
		if e.has("asy"):
			sy += (float(e["asy"]) - sy) * mix
	return [ax, ay, sx, sy]

func _place_slot_box(s: Dictionary, layout := true) -> void:
	var id := str(s.get("id", ""))
	var want = _layout_want(id) if layout else null
	var own := _att_scale(id, str(_slot_attach.get(id, _base_attach.get(id, id))))
	if want == null and own[0] == null and own[1] == null and _expr_row(id) == null and not _layout_baked.has(id):
		return
	var bone: Node2D = bone_nodes.get(str(s.get("bone", "")))
	if bone == null:
		return
	var poly := bone.get_node_or_null(NodePath(id)) as Node2D
	var view := bone.get_node_or_null(NodePath(id + "_view")) as Node2D
	if poly == null and view == null:
		return
	if not _layout_baked.has(id):
		var own_xf = _own_base.get(id, null)
		_layout_baked[id] = {
			"xf": own_xf if own_xf != null else [poly.transform if poly else Transform2D.IDENTITY, view.transform if view else Transform2D.IDENTITY],
			"ax": float(s.get("ax", 0.0)), "ay": float(s.get("ay", 0.0)),
			"asx": float(s.get("asx", 1.0)), "asy": float(s.get("asy", 1.0))
		}
	var b: Dictionary = _layout_baked[id]
	var w: Dictionary = want if want != null else {}
	# Without a layout row: where the layout last put it (s), else baked.
	var ax := float(w.get("ax", s.get("ax", b["ax"])))
	var ay := float(w.get("ay", s.get("ay", b["ay"])))
	var asx := float(w.get("asx", s.get("asx", b["asx"])))
	var asy := float(w.get("asy", s.get("asy", b["asy"])))
	var dx := float(own[0]) if own[0] != null else asx
	var dy := float(own[1]) if own[1] != null else asy
	# The active expression moves and scales it on top (not kept on s).
	var ex := _expr_place(id, ax, ay, dx, dy)
	var eax: float = ex[0]
	var eay: float = ex[1]
	dx = ex[2]
	dy = ex[3]
	var kx := dx / float(b["asx"]) if absf(float(b["asx"])) > 0.000001 else 1.0
	var ky := dy / float(b["asy"]) if absf(float(b["asy"])) > 0.000001 else 1.0
	# The image box scales about the slot's own point, along its turn.
	var meshes: Dictionary = data.get("meshes", {})
	var ar := 0.0 if meshes.has(id) else -deg_to_rad(float(s.get("arot", 0.0)))
	var fix := Transform2D(0.0, Vector2(eax, -eay)) * Transform2D(ar, Vector2.ZERO) \
		* Transform2D(Vector2(kx, 0.0), Vector2(0.0, ky), Vector2.ZERO) \
		* Transform2D(-ar, Vector2.ZERO) * Transform2D(0.0, -Vector2(float(b["ax"]), -float(b["ay"])))
	var xf: Array = b["xf"]
	if _own_base.has(id):
		_own_base[id] = [fix * xf[0], fix * xf[1]]
	else:
		# A mesh's points are placed when it is skinned (_mesh_place).
		if poly and not meshes.has(id):
			poly.transform = fix * xf[0]
		if view:
			view.transform = fix * xf[1]
	s["ax"] = ax
	s["ay"] = ay
	s["asx"] = asx
	s["asy"] = asy

# Every slot an attachment's own scale names, once the scene is built.
func _place_att_scales() -> void:
	var table = data.get("attScale", null)
	if typeof(table) != TYPE_DICTIONARY or table.is_empty():
		return
	for s in data.get("slots", []):
		if typeof(s) != TYPE_DICTIONARY:
			continue
		var id := str(s.get("id", ""))
		for skin in table.values():
			if typeof(skin) == TYPE_DICTIONARY and skin.has(id):
				_place_slot_box(s, false)
				break
	_place_own_angle()

# The active outfit's spec for a slot (outfit slots first), as _skin_path.
func _outfit_spec(id: String):
	var spec = _outfit_slots.get(id, null)
	if typeof(spec) == TYPE_DICTIONARY:
		return spec
	var chibi: Dictionary = data.get("chibi", {})
	var active := str(chibi.get("outfitActive", ""))
	if active == "":
		return null
	for o in chibi.get("outfits", []):
		if typeof(o) == TYPE_DICTIONARY and str(o.get("name", "")) == active:
			var slots = o.get("slots", {})
			if typeof(slots) == TYPE_DICTIONARY and typeof(slots.get(id, null)) == TYPE_DICTIONARY:
				return slots[id]
			return null
	return null

func _att_named(m, skin: String, id: String, name: String) -> bool:
	if typeof(m) != TYPE_DICTIONARY:
		return false
	var row = m.get(skin, null)
	if typeof(row) != TYPE_DICTIONARY:
		return false
	var atts = row.get(id, null)
	return typeof(atts) == TYPE_DICTIONARY and atts.has(name)

# runtimex attScaleOf: the attachment's own scale [x, y] (null for an axis
# not set) for slot id showing attach, found as the editor's
# resolveSlotAttachment: the outfit's skin (from), the live skin, wardrobe,
# the skin stack, default; then the slot id (in the legacy skin named
# attach and default, else in that order, else in default).
func _att_scale(id: String, attach: String) -> Array:
	var table = data.get("attScale", null)
	if typeof(table) != TYPE_DICTIONARY or table.is_empty() or attach == "":
		return [null, null]
	var skins = data.get("skins", {})
	var chibi: Dictionary = data.get("chibi", {})
	var known := func(skin: String) -> bool:
		return (typeof(skins) == TYPE_DICTIONARY and skins.has(skin)) or table.has(skin)
	var has := func(skin: String, name: String) -> bool:
		return _att_named(skins, skin, id, name) or _att_named(table, skin, id, name)
	var live := str(chibi.get("skin", "")) if chibi.get("skin", null) != null else ""
	var order: Array = []
	if live != "":
		order.append(live)
	var stack = chibi.get("skinStack", [])
	if typeof(stack) == TYPE_ARRAY:
		for n in stack:
			if str(n) != "" and not order.has(str(n)):
				order.append(str(n))
	if not order.has("default"):
		order.append("default")
	if known.call("wardrobe") and not order.has("wardrobe"):
		var at := order.find(live) if live != "" else -1
		order.insert(at + 1 if at >= 0 else 0, "wardrobe")
	var spec = _outfit_spec(id)
	var from := str(spec.get("from", "")) if typeof(spec) == TYPE_DICTIONARY and spec.get("from", null) != null else ""
	if from != "" and known.call(from):
		order.erase(from)
		order.insert(0, from)
	var hit := ""
	var hit_name := attach
	for n in order:
		if has.call(n, attach):
			hit = n
			break
	if hit == "" and known.call(attach):
		hit_name = id
		for n in [attach, "default"]:
			if has.call(n, id):
				hit = n
				break
	if hit == "":
		hit_name = id
		for n in order:
			if has.call(n, id):
				hit = n
				break
		if hit == "" and has.call("default", id):
			hit = "default"
	if hit == "" or not _att_named(table, hit, id, hit_name):
		return [null, null]
	var row = table[hit][id][hit_name]
	if typeof(row) != TYPE_DICTIONARY:
		return [null, null]
	return [row.get("x", null), row.get("y", null)]

func set_slot_visible(slot_id: String, on: bool) -> void:
	var n := find_child(slot_id, true, false)
	if n:
		n.visible = on
		var view := n.get_parent().get_node_or_null(slot_id + "_view") if n.get_parent() else null
		if view:
			view.visible = on
	_enforce_mutex()

func _wrap_with_normal(img_name: String, diff: Texture2D) -> Texture2D:
	if diff == null or img_name == "":
		return diff
	var nname := img_name.replace(".png", "_n.png")
	var npath := "res://chibi/" + nname
	if ResourceLoader.exists(npath):
		var ntex := load(npath) as Texture2D
		if ntex != null:
			var ct := CanvasTexture.new()
			ct.diffuse_texture = diff
			ct.normal_texture = ntex
			return ct
	return diff

func _index_atlas() -> void:
	var atlas = data.get("atlas", {})
	if typeof(atlas) != TYPE_DICTIONARY:
		return
	var regs = atlas.get("regions", {})
	if typeof(regs) == TYPE_DICTIONARY:
		_atlas_regions = regs
	var img := str(atlas.get("image", "character.png"))
	if img != "":
		_atlas_tex = _wrap_with_normal(img, load("res://chibi/" + img) as Texture2D)
	_atlas_pages = []
	var pages = atlas.get("pages", [])
	if typeof(pages) == TYPE_ARRAY:
		for i in pages.size():
			var pg = pages[i]
			var t: Texture2D = _atlas_tex if i == 0 else null
			if i > 0 and typeof(pg) == TYPE_DICTIONARY and str(pg.get("image", "")) != "":
				var pname := str(pg.get("image", ""))
				t = _wrap_with_normal(pname, load("res://chibi/" + pname) as Texture2D)
			_atlas_pages.append(t)

# Page texture holding a region; page 0 when the region is unknown.
func _page_tex(name: String) -> Texture2D:
	var r = _atlas_regions.get(name, null)
	if typeof(r) == TYPE_DICTIONARY:
		var i := int(r.get("page", 0))
		if i > 0 and i < _atlas_pages.size() and _atlas_pages[i] != null:
			return _atlas_pages[i]
	return _atlas_tex

# Top-left of the untrimmed image on its page (a trimmed region starts ox, oy in).
func _region_origin(name: String) -> Vector2:
	var r = _atlas_regions.get(name, null)
	if typeof(r) != TYPE_DICTIONARY:
		return Vector2.ZERO
	return Vector2(float(r.get("x", 0.0)) - float(r.get("ox", 0.0)), float(r.get("y", 0.0)) - float(r.get("oy", 0.0)))

func _capture_slot_base() -> void:
	_base_visible.clear()
	_base_attach.clear()
	for s in data.get("slots", []):
		if typeof(s) != TYPE_DICTIONARY:
			continue
		var id := str(s.get("id", ""))
		if id == "":
			continue
		var n := find_child(id, true, false)
		if n:
			# The drawn node (the _view sprite beside a polygon) holds the
			# setup visibility; the polygon itself stays visible.
			var item := _slot_visual(id)
			_base_visible[id] = item.visible if item else n.visible
		_base_attach[id] = str(s.get("attach", id))

func _capture_mesh_uv() -> void:
	if _mesh_uv_ready:
		return
	_mesh_uv_ready = true
	for id in mesh_defs:
		var sid := str(id)
		var poly := _find_poly(sid)
		if poly == null:
			continue
		if poly.get_parent() and poly.get_parent().get_node_or_null(sid + "_view"):
			continue
		_mesh_uv[sid] = poly.uv
		_mesh_uv_now[sid] = PackedVector2Array(poly.uv)
		_mesh_origin[sid] = _region_origin(sid)
		var page := _page_tex(sid)
		if page:
			poly.texture = page

func _mapped_mesh_uv(id: String, attach: String) -> PackedVector2Array:
	if not _mesh_uv.has(id):
		return PackedVector2Array()
	var src: PackedVector2Array = _mesh_uv[id]
	var origin: Vector2 = _mesh_origin.get(id, Vector2.ZERO)
	var key := attach if attach != "" and _atlas_regions.has(attach) else id
	var target := origin
	if _atlas_regions.has(key):
		target = _region_origin(key)
	var out := PackedVector2Array()
	out.resize(src.size())
	for i in src.size():
		out[i] = target + (src[i] - origin)
	return out

func _remap_mesh_uv(id: String, attach: String) -> void:
	var poly := _find_poly(id)
	if poly == null or not _mesh_uv.has(id):
		return
	var out := _mapped_mesh_uv(id, attach)
	_mesh_uv_now[id] = out
	if poly.polygon.size() == out.size():
		poly.uv = out
	var page := _page_tex(attach if attach != "" and _atlas_regions.has(attach) else id)
	if page:
		poly.texture = page

# The region path a skin gives a slot's attachment, as the web player finds
# it: the active outfit's skin (its "from"), the live skin and stack,
# default, then the others; by attachment name or path. A wardrobe outfit's
# attachment ("_") lives only in its own skin.
func _skin_path(id: String, attach: String) -> String:
	var skins = data.get("skins", {})
	if attach == "" or typeof(skins) != TYPE_DICTIONARY:
		return ""
	var chibi: Dictionary = data.get("chibi", {})
	var order: Array = []
	var spec = _outfit_slots.get(id, null)
	if typeof(spec) != TYPE_DICTIONARY:
		var active := str(chibi.get("outfitActive", ""))
		if active != "":
			for o in chibi.get("outfits", []):
				if typeof(o) == TYPE_DICTIONARY and str(o.get("name", "")) == active:
					var slots = o.get("slots", {})
					if typeof(slots) == TYPE_DICTIONARY:
						spec = slots.get(id, null)
					break
	var names: Array = []
	if typeof(spec) == TYPE_DICTIONARY:
		names.append(str(spec.get("from", "")))
	names.append(str(chibi.get("skin", "")))
	var stack = chibi.get("skinStack", [])
	if typeof(stack) == TYPE_ARRAY:
		for s in stack:
			names.append(str(s))
	names.append(current_skin)
	names.append("default")
	for k in skins.keys():
		names.append(str(k))
	for n in names:
		if n != "" and not order.has(n):
			order.append(n)
	for n in order:
		var skin = skins.get(n, null)
		if typeof(skin) != TYPE_DICTIONARY:
			continue
		var atts = skin.get(id, null)
		if typeof(atts) != TYPE_DICTIONARY:
			continue
		if atts.has(attach) and typeof(atts[attach]) == TYPE_STRING:
			return str(atts[attach])
		for v in atts.values():
			if typeof(v) == TYPE_STRING and str(v) == attach:
				return attach
	return ""

func _apply_attach(id: String, attach: String) -> void:
	_apply_attach_tex(id, attach)
	# The attachment's own scale stands in for the slot's while it is shown.
	var table = data.get("attScale", null)
	if typeof(table) == TYPE_DICTIONARY and not table.is_empty():
		for s in data.get("slots", []):
			if typeof(s) == TYPE_DICTIONARY and str(s.get("id", "")) == id:
				_place_slot_box(s, false)
				break

func _apply_attach_tex(id: String, attach: String) -> void:
	_slot_attach[id] = attach
	var n := find_child(id, true, false)
	if n == null:
		return
	var view := n.get_parent().get_node_or_null(str(id) + "_view") as Sprite2D if n.get_parent() else null
	if attach == "":
		var blank: CanvasItem = null
		if view:
			blank = view
		elif n is CanvasItem:
			blank = n
		if blank:
			var hidden := blank.modulate
			hidden.a = 0.0
			blank.modulate = hidden
		return
	var path := _skin_path(id, attach)
	if path != "" and _atlas_regions.has(path):
		attach = path
	if view:
		var stex := _atlas_region_tex(attach if _atlas_regions.has(attach) else id)
		if stex == null:
			return
		view.texture = stex
		return
	if _mesh_uv.has(id) and n is Polygon2D:
		_remap_mesh_uv(id, attach)
		return
	var tex := _atlas_region_tex(attach)
	if tex == null:
		tex = load("res://chibi/sprites/" + attach + ".png") as Texture2D
	if tex == null:
		return
	if n is Sprite2D:
		(n as Sprite2D).texture = tex
	elif n is Polygon2D:
		(n as Polygon2D).texture = tex

func _atlas_region_tex(name: String) -> Texture2D:
	if name == "" or _atlas_tex == null or not _atlas_regions.has(name):
		return null
	var r = _atlas_regions[name]
	if typeof(r) != TYPE_DICTIONARY:
		return null
	var at := AtlasTexture.new()
	at.atlas = _page_tex(name)
	at.filter_clip = true
	var w := float(r.get("w", 0.0))
	var h := float(r.get("h", 0.0))
	at.region = Rect2(float(r.get("x", 0.0)), float(r.get("y", 0.0)), w, h)
	if r.has("fw"):
		at.margin = Rect2(float(r.get("ox", 0.0)), float(r.get("oy", 0.0)), float(r.get("fw", w)) - w, float(r.get("fh", h)) - h)
	return at

func set_outfit(name: String) -> void:
	var chibi: Dictionary = data.get("chibi", {})
	chibi["outfitActive"] = name
	_outfit_slots = {}
	if name != "":
		for o in chibi.get("outfits", []):
			if typeof(o) == TYPE_DICTIONARY and str(o.get("name", "")) == name:
				var slots = o.get("slots", {})
				if typeof(slots) == TYPE_DICTIONARY:
					_outfit_slots = slots.duplicate(true)
				break
	_apply_slots()
	_enforce_mutex()

func set_slot_image(id: String, url: String) -> void:
	if id == "":
		return
	if not _outfit_slots.has(id):
		_outfit_slots[id] = {}
	if url == "":
		_outfit_slots[id].erase("attach")
		_apply_slots()
		return
	if _mesh_uv.has(id):
		_outfit_slots[id]["attach"] = url
		_apply_slots()
		return
	var tex: Texture2D = null
	if ResourceLoader.exists(url):
		tex = load(url) as Texture2D
	if tex == null and ResourceLoader.exists("res://chibi/sprites/" + url):
		tex = load("res://chibi/sprites/" + url) as Texture2D
	if tex == null and ResourceLoader.exists("res://chibi/sprites/" + url + ".png"):
		tex = load("res://chibi/sprites/" + url + ".png") as Texture2D
	if tex == null and FileAccess.file_exists(url):
		var img := Image.load_from_file(url)
		if img:
			tex = ImageTexture.create_from_image(img)
	_outfit_slots[id]["attach"] = url
	if tex == null:
		_apply_attach(id, url)
		return
	_slot_attach[id] = url
	var n := find_child(id, true, false)
	if n is Sprite2D:
		(n as Sprite2D).texture = tex
	elif n is Polygon2D:
		(n as Polygon2D).texture = tex

func set_expr(name: String) -> void:
	var chibi: Dictionary = data.get("chibi", {})
	chibi["exprActive"] = name
	_apply_slots()
	_enforce_mutex()
	# The expression's offset and scale: images moved now (each slot keeps
	# where the layout last put it), meshes when skinned.
	for s in data.get("slots", []):
		if typeof(s) == TYPE_DICTIONARY:
			_place_slot_box(s, false)
	_place_own_angle()

func _slot_visual(id: String) -> CanvasItem:
	var n := find_child(id, true, false)
	if n == null:
		return null
	if n.get_parent() != null:
		var view := n.get_parent().get_node_or_null(id + "_view")
		if view is CanvasItem:
			return view
	return n as CanvasItem

func _set_slot_modulate(id: String, col: Color) -> void:
	var n := find_child(id, true, false)
	if n is CanvasItem:
		(n as CanvasItem).modulate = col
	if n != null and n.get_parent() != null:
		var view := n.get_parent().get_node_or_null(id + "_view")
		if view is CanvasItem:
			(view as CanvasItem).modulate = col

func _capture_base_modulate() -> void:
	if _base_ready:
		return
	_base_ready = true
	for s in data.get("slots", []):
		if typeof(s) != TYPE_DICTIONARY:
			continue
		var id := str(s.get("id", ""))
		var item := _slot_visual(id)
		if item:
			_base_modulate[id] = item.modulate

func _restore_base_colors() -> void:
	_capture_base_modulate()
	for id in _base_modulate:
		_set_slot_modulate(str(id), _base_modulate[id])

func _overlay_spec(id: String, spec: Dictionary) -> void:
	var n := find_child(id, true, false)
	if n == null:
		return
	if spec.has("vis"):
		n.visible = bool(spec["vis"])
		_sync_view(n)
	if spec.has("attach"):
		_apply_attach(id, str(spec["attach"]))
	if spec.has("alpha") or spec.has("color"):
		var item := _slot_visual(id)
		var col := Color.WHITE
		if item:
			col = item.modulate
		if spec.has("color"):
			var hex := str(spec.get("color", "")).replace("#", "")
			if hex.length() >= 6:
				var kept := col.a
				col = Color8(hex.substr(0, 2).hex_to_int(), hex.substr(2, 2).hex_to_int(), hex.substr(4, 2).hex_to_int())
				col.a = kept
		if spec.has("alpha"):
			col.a = float(spec["alpha"])
		_set_slot_modulate(id, col)
	if spec.has("dark"):
		_set_slot_dark(id, _hex_color(str(spec["dark"])))

func _apply_outfit_slots() -> void:
	for id in _outfit_slots:
		var spec = _outfit_slots[id]
		if typeof(spec) == TYPE_DICTIONARY:
			_overlay_spec(str(id), spec)

func _apply_expr_slots() -> void:
	var chibi: Dictionary = data.get("chibi", {})
	var name := str(chibi.get("exprActive", ""))
	if name == "":
		return
	for e in chibi.get("expressions", []):
		if typeof(e) != TYPE_DICTIONARY or str(e.get("name", "")) != name:
			continue
		var slots = e.get("slots", {})
		if typeof(slots) == TYPE_DICTIONARY:
			for id in slots:
				var spec = slots[id]
				if typeof(spec) == TYPE_DICTIONARY:
					_overlay_spec(str(id), spec)
		break

func _enforce_mutex() -> void:
	var chibi: Dictionary = data.get("chibi", {})
	var groups: Array = chibi.get("mutex", [])
	for g in groups:
		var slots: Array = g.get("slots", [])
		var shown := []
		for s in slots:
			var n := find_child(str(s), true, false)
			if n and n.visible:
				shown.append(n)
		for i in range(1, shown.size()):
			shown[i].visible = false
			_sync_view(shown[i])

func _sync_view(n: Node) -> void:
	if n == null or n.get_parent() == null:
		return
	var view := n.get_parent().get_node_or_null(str(n.name) + "_view")
	if view:
		if bool(_image_clipped.get(str(n.name), false)):
			view.visible = false
		else:
			view.visible = n.visible

func hit_names(local_pos: Vector2) -> PackedStringArray:
	var names := PackedStringArray()
	for child in find_children("hit_*", "Area2D", true, false):
		var col := child.get_node_or_null("col") as CollisionPolygon2D
		if col == null:
			continue
		var xf := col.global_transform
		var det := xf.x.x * xf.y.y - xf.x.y * xf.y.x
		if absf(det) < 1e-8:
			continue
		if Geometry2D.is_point_in_polygon(xf.affine_inverse() * (global_transform * local_pos), col.polygon):
			names.append(str(child.name).trim_prefix("hit_"))
	return names

func _cache_bones() -> void:
	var sk := get_node_or_null("Skeleton2D")
	if sk == null:
		return
	for b in data.get("bones", []):
		var id := str(b.get("name", ""))
		var n := sk.find_child(id, true, false)
		if n:
			bone_nodes[id] = n

func _build_rest() -> void:
	rest_xf.clear()
	for b in data.get("bones", []):
		var id := str(b.get("name", ""))
		var local := Transform2D(deg_to_rad(float(b.get("rot", 0.0))), Vector2(float(b.get("sx", 1.0)), float(b.get("sy", 1.0))), 0.0, Vector2(float(b.get("x", 0.0)), float(b.get("y", 0.0))))
		var parent = b.get("parent", null)
		if parent == null or str(parent) == "" or not rest_xf.has(str(parent)):
			rest_xf[id] = local
		else:
			rest_xf[id] = rest_xf[str(parent)] * local

func _index_meshes() -> void:
	mesh_defs = data.get("meshes", {})
	if typeof(mesh_defs) != TYPE_DICTIONARY:
		mesh_defs = {}
	for id in mesh_defs:
		var mesh: Dictionary = mesh_defs[id]
		var verts: Array = mesh.get("verts", [])
		for v in verts:
			var weights: Array = v.get("weights", [])
			if weights.is_empty():
				continue
			var stored = v.get("binds", {})
			if typeof(stored) != TYPE_DICTIONARY:
				stored = {}
			var home := str(weights[0].get("bone", mesh.get("bone", "root")))
			var local := Vector2(float(v.get("x", 0.0)), float(v.get("y", 0.0)))
			var home_xf: Transform2D = rest_xf.get(home, Transform2D.IDENTITY)
			var world: Vector2 = home_xf * local
			var filled := false
			for wt in weights:
				var bn := str(wt.get("bone", "root"))
				if bn == "" or stored.has(bn):
					continue
				var bone_xf: Transform2D = rest_xf.get(bn, Transform2D.IDENTITY)
				var bdet := bone_xf.x.x * bone_xf.y.y - bone_xf.x.y * bone_xf.y.x
				if absf(bdet) < 1e-8:
					if bn == home:
						stored[bn] = local
						filled = true
				else:
					stored[bn] = bone_xf.affine_inverse() * world
					filled = true
			if filled:
				v["binds"] = stored
		var node := find_child(str(id), true, false) as Polygon2D
		if node:
			var polys: Array = []
			var tris: Array = mesh.get("tris", [])
			var i := 0
			while i + 2 < tris.size():
				polys.append(PackedInt32Array([int(tris[i]), int(tris[i + 1]), int(tris[i + 2])]))
				i += 3
			if not polys.is_empty():
				node.polygons = polys

func _index_deform() -> void:
	deform_keys.clear()
	var anims: Dictionary = data.get("animations", {})
	for name in anims:
		var d = anims[name].get("deform", {})
		if typeof(d) == TYPE_DICTIONARY and not d.is_empty():
			deform_keys[name] = d

func _index_slots() -> void:
	slot_keys.clear()
	var anims: Dictionary = data.get("animations", {})
	for name in anims:
		var s = anims[name].get("slots", {})
		if typeof(s) == TYPE_DICTIONARY and not s.is_empty():
			slot_keys[name] = s

func _index_order() -> void:
	order_keys.clear()
	var anims: Dictionary = data.get("animations", {})
	for name in anims:
		var o = anims[name].get("drawOrder", [])
		if typeof(o) == TYPE_ARRAY and not o.is_empty():
			order_keys[name] = o

func _index_events() -> void:
	event_keys.clear()
	var anims: Dictionary = data.get("animations", {})
	for name in anims:
		var e = anims[name].get("events", [])
		if typeof(e) == TYPE_ARRAY and not e.is_empty():
			event_keys[name] = e

func _base_order() -> Array:
	var ids: Array = []
	var zs: Array = []
	for s in data.get("slots", []):
		if typeof(s) != TYPE_DICTIONARY:
			continue
		var id := str(s.get("id", ""))
		if id == "":
			continue
		var z := int(s.get("z", 0))
		var at := ids.size()
		for i in range(ids.size()):
			if z < int(zs[i]):
				at = i
				break
		ids.insert(at, id)
		zs.insert(at, z)
	return ids

func _normalize_order(ids: Array, base: Array) -> Array:
	var out: Array = []
	var seen := {}
	for id in ids:
		var name := str(id)
		if name == "" or seen.has(name):
			continue
		seen[name] = true
		out.append(name)
	for id in base:
		var name := str(id)
		if seen.has(name):
			continue
		seen[name] = true
		out.append(name)
	return out

func _paint_order(ids: Array) -> void:
	var n := ids.size()
	for i in range(n):
		var rank := n - 1 - i
		var id := str(ids[i])
		var node := find_child(id, true, false)
		if node is CanvasItem:
			(node as CanvasItem).z_as_relative = false
			(node as CanvasItem).z_index = rank
		if node != null and node.get_parent() != null:
			var view := node.get_parent().get_node_or_null(id + "_view")
			if view is CanvasItem:
				(view as CanvasItem).z_as_relative = false
				(view as CanvasItem).z_index = rank

func _order_front() -> Array:
	var base := _base_order()
	var ids := base
	var at := _anim_time()
	var anim := str(at[0])
	var t := float(at[1])
	if anim == "" and player:
		anim = player.autoplay
	if order_keys.has(anim):
		var keys: Array = order_keys[anim]
		var picked: Array = []
		var have := false
		for row in keys:
			if typeof(row) == TYPE_ARRAY and row.size() >= 2 and t + 0.000001 >= float(row[0]):
				if typeof(row[1]) == TYPE_ARRAY:
					picked = row[1]
					have = true
		if have:
			ids = _normalize_order(picked, base)
	# Parameter forms (animx.formOrder): the heaviest form keying a draw order
	# at time 0 replaces the animation's when its weight is at least 0.5.
	var best_w := 0.0
	var best_ids: Array = []
	for row in _param_forms():
		var w := float(row[1])
		var fk = order_keys.get(str(row[0]), [])
		if typeof(fk) != TYPE_ARRAY or fk.is_empty() or typeof(fk[0]) != TYPE_ARRAY or fk[0].size() < 2:
			continue
		if float(fk[0][0]) > 0.000001 or typeof(fk[0][1]) != TYPE_ARRAY or (fk[0][1] as Array).is_empty():
			continue
		if w > best_w:
			best_w = w
			best_ids = fk[0][1]
	if best_w >= 0.5 - 0.000000001:
		ids = _normalize_order(best_ids, base)
	return ids

func _apply_order() -> void:
	_paint_order(_order_front())

var _ev_from := -0.0001
var _ev_names := []

func take_events() -> Array:
	var out := _ev_names.duplicate()
	_ev_names = []
	return out

func _note_events(from_t: float, to_t: float, wrap: bool) -> void:
	if not event_keys.has(_anim):
		return
	var keys: Array = event_keys[_anim]
	var dur := _anim_duration(_anim)
	var hit := []
	if wrap:
		for row in keys:
			if typeof(row) == TYPE_ARRAY and row.size() >= 2 and float(row[0]) > from_t and float(row[0]) <= dur + 1e-9:
				hit.append(row)
		for row in keys:
			if typeof(row) == TYPE_ARRAY and row.size() >= 2 and float(row[0]) <= to_t + 1e-9:
				hit.append(row)
	elif to_t + 1e-9 >= from_t:
		for row in keys:
			if typeof(row) == TYPE_ARRAY and row.size() >= 2 and float(row[0]) > from_t and float(row[0]) <= to_t + 1e-9:
				hit.append(row)
	for row in hit:
		var rec: Dictionary = row[1]
		var ev_name := str(rec.get("name", ""))
		_ev_names.append(ev_name)
		emit_signal("chibi_event", ev_name, 0, int(rec.get("int", 0)), float(rec.get("float", 0.0)), str(rec.get("string", "")), bool(rec.get("bool", false)))
		if fx_on and ev_name != "":
			_fx_burst_event(ev_name)

func _emit_events() -> void:
	pass

func _apply_slots() -> void:
	_restore_base_colors()
	_restore_base_darks()
	var at := _anim_time()
	var anim := str(at[0])
	var t := float(at[1])
	if anim == "" and player:
		anim = player.autoplay
	if slot_keys.has(anim):
		var slots: Dictionary = slot_keys[anim]
		for id in slots:
			var n := find_child(str(id), true, false)
			if n == null:
				continue
			var row: Dictionary = slots[id]
			if row.has("vis"):
				var show := bool(_base_visible.get(str(id), true))
				var vis_keys: Array = row["vis"]
				if vis_keys.size() > 0 and t + 0.000001 >= float(vis_keys[0][0]):
					show = _sample_hold(vis_keys, t) > 0.5
				n.visible = show
				_sync_view(n)
			if row.has("color"):
				var color_keys: Array = row["color"]
				if color_keys.size() > 0 and t + 0.000001 < float(color_keys[0][0]):
					pass
				else:
					var c: Array = _sample_rgba(color_keys, t)
					_set_slot_modulate(str(id), Color(float(c[0]), float(c[1]), float(c[2]), float(c[3])))
			if row.has("dark"):
				var dark_keys: Array = row["dark"]
				if dark_keys.size() > 0 and t + 0.000001 >= float(dark_keys[0][0]):
					var d: Array = _sample_rgb(dark_keys, t)
					_set_slot_dark(str(id), Color(float(d[0]), float(d[1]), float(d[2]), 1.0))
			if row.has("attach") and typeof(row["attach"]) == TYPE_ARRAY:
				var attach_name := str(_base_attach.get(str(id), str(id)))
				var attach_keys: Array = row["attach"]
				if attach_keys.size() > 0 and t + 0.000001 >= float(attach_keys[0][0]):
					for key in attach_keys:
						if typeof(key) == TYPE_ARRAY and key.size() >= 2 and float(key[0]) <= t + 0.000001:
							attach_name = str(key[1])
				_apply_attach(str(id), attach_name)
	_apply_param_slots()
	_apply_outfit_slots()
	_apply_expr_slots()
	_apply_sequences(t)
	_resync_no_deform()
	_apply_clips()

# Sequence attachments (chibi.sequences): while a slot shows a sequence's
# attachment, it shows frames[index] instead. _seq_shown remembers what this
# set, so the logical attachment survives until something else changes it.
var _seq_shown := {}
var _seq_from := {}

func _seq_index(seq: Dictionary, t: float) -> int:
	var frames: Array = seq.get("frames", [])
	var n := frames.size()
	var start := int(seq.get("start", 0))
	var mode := str(seq.get("mode", "loop"))
	if n <= 1 or mode == "hold":
		return clampi(start, 0, maxi(0, n - 1))
	var step := int(floor(maxf(0.0, t) * float(seq.get("fps", 12)) + 0.000001)) + start
	if mode == "once":
		return mini(n - 1, step)
	if mode == "pingpong":
		var period := 2 * n - 2
		var k := step % period
		return k if k < n else period - k
	return step % n

func _apply_sequences(t: float) -> void:
	var seqs = data.get("chibi", {}).get("sequences", {})
	if typeof(seqs) != TYPE_DICTIONARY or seqs.is_empty():
		return
	for id in seqs:
		var sid := str(id)
		var shown := str(_slot_attach.get(sid, _base_attach.get(sid, sid)))
		var logical := shown
		if _seq_shown.has(sid) and str(_seq_shown[sid]) == shown:
			logical = str(_seq_from[sid])
		var row = seqs[id]
		if typeof(row) != TYPE_DICTIONARY or not row.has(logical) or typeof(row[logical]) != TYPE_DICTIONARY:
			if logical != shown:
				_apply_attach(sid, logical)
			_seq_shown.erase(sid)
			_seq_from.erase(sid)
			continue
		var seq: Dictionary = row[logical]
		var frames: Array = seq.get("frames", [])
		if frames.is_empty():
			continue
		var frame := str(frames[_seq_index(seq, t)])
		if frame != shown:
			_apply_attach(sid, frame)
		_seq_shown[sid] = frame
		_seq_from[sid] = logical

func _sample_hold(keys, t: float) -> float:
	if typeof(keys) != TYPE_ARRAY or keys.is_empty():
		return 1.0
	if t <= float(keys[0][0]):
		return float(keys[0][1])
	var v := float(keys[0][1])
	for i in range(keys.size()):
		if t + 0.000001 >= float(keys[i][0]):
			v = float(keys[i][1])
		else:
			break
	return v

func _sample_rgba(keys, t: float) -> Array:
	if typeof(keys) != TYPE_ARRAY or keys.is_empty():
		return [1.0, 1.0, 1.0, 1.0]
	var a = keys[0]
	var b = keys[keys.size() - 1]
	if t <= float(a[0]) or keys.size() == 1:
		return [float(a[1]), float(a[2]), float(a[3]), float(a[4])]
	if t >= float(b[0]):
		return [float(b[1]), float(b[2]), float(b[3]), float(b[4])]
	for i in range(keys.size() - 1):
		var k0 = keys[i]
		var k1 = keys[i + 1]
		if t >= float(k0[0]) and t <= float(k1[0]):
			var u := (t - float(k0[0])) / maxf(1e-5, float(k1[0]) - float(k0[0]))
			return [
				lerpf(float(k0[1]), float(k1[1]), u),
				lerpf(float(k0[2]), float(k1[2]), u),
				lerpf(float(k0[3]), float(k1[3]), u),
				lerpf(float(k0[4]), float(k1[4]), u)
			]
	return [float(b[1]), float(b[2]), float(b[3]), float(b[4])]

# AnimationPlayer names escape % / : , [ (Godot rejects the last four).
func _player_anim(n: String) -> String:
	return n.replace("%", "%25").replace("/", "%2F").replace(":", "%3A").replace(",", "%2C").replace("[", "%5B")

func _data_anim(n: String) -> String:
	return n.replace("%2F", "/").replace("%3A", ":").replace("%2C", ",").replace("%5B", "[").replace("%25", "%")

func _anim_time() -> Array:
	if own_runtime:
		return [_anim, _time]
	if player and player.is_playing():
		return [_data_anim(player.current_animation), player.current_animation_position]
	if player and player.current_animation != "":
		return [_data_anim(player.current_animation), player.current_animation_position]
	return [str(data.get("chibi", {}).get("outfitActive", "")), 0.0]

# Two-colour tint: rgb = tex * light + (1 - tex) * dark, light being the
# modulate colour, which Godot 4 puts in the vertex COLOR.
var _dark_shader: Shader
var _dark_base := {}

func _hex_color(text: String) -> Color:
	var hex := text.replace("#", "")
	if hex.length() < 6:
		return Color(0, 0, 0, 1)
	return Color8(hex.substr(0, 2).hex_to_int(), hex.substr(2, 2).hex_to_int(), hex.substr(4, 2).hex_to_int())

func _dark_material() -> ShaderMaterial:
	if _dark_shader == null:
		_dark_shader = Shader.new()
		_dark_shader.code = "shader_type canvas_item;
uniform vec4 dark : source_color = vec4(0.0, 0.0, 0.0, 1.0);
varying vec4 light;
void vertex() {
	light = COLOR;
}
void fragment() {
	vec4 tex = texture(TEXTURE, UV);
	COLOR = vec4(tex.rgb * light.rgb + (vec3(1.0) - tex.rgb) * dark.rgb, tex.a * light.a);
}
"
	var mat := ShaderMaterial.new()
	mat.shader = _dark_shader
	mat.set_meta("chibi_dark", true)
	return mat

var _dark_now := {}

func _set_slot_dark(id: String, col: Color) -> void:
	_dark_now[id] = col
	var items: Array = []
	var n := find_child(id, true, false)
	if n is CanvasItem:
		items.append(n)
	if n != null and n.get_parent() != null:
		var view := n.get_parent().get_node_or_null(id + "_view")
		if view is CanvasItem:
			items.append(view)
	for item in items:
		var ci := item as CanvasItem
		var mat := ci.material as ShaderMaterial
		if mat == null or not (mat.has_meta("chibi_dark") or mat.has_meta("chibi_blend")):
			# Other materials (clip masks) are left alone.
			if ci.material != null:
				continue
			mat = _dark_material()
			ci.material = mat
		mat.set_shader_parameter("dark", col)

func _setup_darks() -> void:
	var tracked := {}
	for anim in slot_keys:
		var slots = slot_keys[anim]
		if typeof(slots) != TYPE_DICTIONARY:
			continue
		for id in slots:
			if typeof(slots[id]) == TYPE_DICTIONARY and slots[id].has("dark"):
				tracked[str(id)] = true
	for s in data.get("slots", []):
		if typeof(s) != TYPE_DICTIONARY:
			continue
		var id := str(s.get("id", ""))
		var dark := str(s.get("dark", ""))
		if dark != "" or tracked.has(id):
			_dark_base[id] = _hex_color(dark) if dark != "" else Color(0, 0, 0, 1)
	_restore_base_darks()

func _restore_base_darks() -> void:
	for id in _dark_base:
		_set_slot_dark(str(id), _dark_base[id])

func _sample_rgb(keys, t: float) -> Array:
	if typeof(keys) != TYPE_ARRAY or keys.is_empty():
		return [0.0, 0.0, 0.0]
	var a = keys[0]
	var b = keys[keys.size() - 1]
	if t <= float(a[0]) or keys.size() == 1:
		return [float(a[1]), float(a[2]), float(a[3])]
	if t >= float(b[0]):
		return [float(b[1]), float(b[2]), float(b[3])]
	for i in range(keys.size() - 1):
		var k0 = keys[i]
		var k1 = keys[i + 1]
		if t >= float(k0[0]) and t <= float(k1[0]):
			var u := (t - float(k0[0])) / maxf(1e-5, float(k1[0]) - float(k0[0]))
			return [lerpf(float(k0[1]), float(k1[1]), u), lerpf(float(k0[2]), float(k1[2]), u), lerpf(float(k0[3]), float(k1[3]), u)]
	return [float(b[1]), float(b[2]), float(b[3])]

var _blend_shader: Shader

func _blend_mat(mode: int, tex: Texture2D) -> ShaderMaterial:
	if _blend_shader == null:
		_blend_shader = Shader.new()
		_blend_shader.code = "shader_type canvas_item;
render_mode unshaded;
uniform int mode = 1;
uniform vec4 dark : source_color = vec4(0.0, 0.0, 0.0, 1.0);
uniform sampler2D albedo : filter_nearest;
uniform sampler2D screen_tex : hint_screen_texture, filter_nearest;
varying vec4 light;
void vertex() {
	light = COLOR;
}
void fragment() {
	vec4 tex = texture(TEXTURE, UV);
	float as = tex.a * light.a;
	vec3 Cs = tex.rgb * light.rgb + (vec3(1.0) - tex.rgb) * dark.rgb;
	vec4 bg = texture(screen_tex, SCREEN_UV);
	float ab = bg.a;
	vec3 Cb = bg.rgb;
	vec3 straight = Cb;
	float ao = ab;
	if (mode == 1) {
		vec3 mixed = (1.0 - ab) * Cs + ab * (Cb * Cs);
		vec3 Co = as * mixed + (1.0 - as) * Cb;
		ao = as + ab * (1.0 - as);
		straight = ao > 0.001 ? Co / ao : Cb;
	} else {
		vec3 premul = as * Cs + ab * Cb;
		ao = min(1.0, as + ab);
		straight = ao > 0.001 ? premul / ao : vec3(0.0);
	}
	COLOR = vec4(straight, ao);
}
"
	var mat := ShaderMaterial.new()
	mat.shader = _blend_shader
	mat.set_shader_parameter("mode", mode)
	mat.set_shader_parameter("albedo", tex)
	mat.set_meta("chibi_blend", true)
	return mat

func _apply_blends() -> void:
	for s in data.get("slots", []):
		if typeof(s) != TYPE_DICTIONARY:
			continue
		var mode_name := str(s.get("blend", "normal"))
		var mode := 0
		if mode_name == "multiply":
			mode = 1
		elif mode_name == "add" or mode_name == "additive" or mode_name == "plus-lighter":
			mode = 2
		else:
			continue
		var id := str(s.get("id", ""))
		var view := find_child(id + "_view", true, false) as CanvasItem
		if view == null:
			view = _find_poly(id)
		if view == null:
			continue
		var tex: Texture2D = null
		if view is Sprite2D:
			tex = (view as Sprite2D).texture
		elif view is Polygon2D:
			tex = (view as Polygon2D).texture
		if tex == null:
			continue
		view.material = _blend_mat(mode, tex)
		# Multiply and add take the two-colour dark colour too.
		if _dark_now.has(id):
			view.material.set_shader_parameter("dark", _dark_now[id])

func _find_poly(id: String) -> Polygon2D:
	for n in find_children(id, "Polygon2D", true, false):
		if str(n.name) == id:
			return n as Polygon2D
	return null

func _bone_global(id: String) -> Transform2D:
	if bone_nodes.has(id) and is_instance_valid(bone_nodes[id]) and bone_nodes[id] is Node2D:
		return (bone_nodes[id] as Node2D).global_transform
	var sk := get_node_or_null("Skeleton2D")
	if sk != null:
		var found := sk.find_child(id, true, false)
		if found is Node2D:
			return (found as Node2D).global_transform
	return global_transform

func _hide_image_clip(node: Polygon2D, view: Sprite2D) -> void:
	node.polygon = PackedVector2Array()
	node.uv = PackedVector2Array()
	node.polygons = []
	var blank := node.color
	blank.a = 0.0
	node.color = blank
	if view:
		view.visible = false

func _intersect_contours(subjects: Array, clips: Array) -> Array:
	if clips.is_empty():
		return []
	var acc: Array = subjects
	for clip in clips:
		if typeof(clip) != TYPE_ARRAY or clip.size() < 3:
			return []
		var pieces: Array = _convex_parts(clip)
		if pieces.is_empty():
			return []
		var nxt: Array = []
		for subj in acc:
			if typeof(subj) != TYPE_ARRAY:
				continue
			for piece in pieces:
				var clipped: Array = _clip_poly_uv(subj, piece)
				if clipped.size() >= 3:
					nxt.append(clipped)
		acc = nxt
		if acc.is_empty():
			return []
	return acc

func _apply_image_clip(s: Dictionary, node: Polygon2D, view: Sprite2D) -> void:
	var id := str(s.get("id", ""))
	_image_clipped[id] = true
	if view:
		view.visible = false
	if not _img_quad.has(id):
		_img_quad[id] = PackedVector2Array(node.polygon)
	var quad: PackedVector2Array = _img_quad[id]
	var attach := str(s.get("attach", id))
	if _slot_attach.has(id):
		attach = str(_slot_attach[id])
	if attach == "" or quad.size() < 3:
		_hide_image_clip(node, view)
		return
	var clip_bone := str(s.get("clipBone", s.get("bone", "root")))
	if clip_bone == "":
		clip_bone = str(s.get("bone", "root"))
	var clip_xf := _bone_global(clip_bone)
	var to_world := node.global_transform
	var clips: Array = []
	if _range_contour_on:
		clips = _range_contours
	else:
		var one: Array = []
		for part in str(s.get("clip", "")).split(";"):
			var xy := part.split(",")
			if xy.size() < 2:
				continue
			# clipBake already wrote engine space (y up).
			one.append(clip_xf * Vector2(float(xy[0]), float(xy[1])))
		clips = [_clip_orient(one)]
	if clips.is_empty() or quad.size() < 4:
		_hide_image_clip(node, view)
		return
	var back := to_world.affine_inverse()
	node.texture_filter = CanvasItem.TEXTURE_FILTER_NEAREST
	node.color = Color(1, 1, 1, 1)
	var rkey := attach if _atlas_regions.has(attach) else id
	var region = _atlas_regions.get(rkey, {})
	var tex: Texture2D = _page_tex(rkey)
	var rx := 0.0
	var ry := 0.0
	var rw := 1.0
	var rh := 1.0
	if typeof(region) == TYPE_DICTIONARY and float(region.get("w", 0.0)) > 0.0 and tex != null:
		var o := _region_origin(rkey)
		rx = o.x
		ry = o.y
		rw = float(region.get("fw", region.get("w", 1.0)))
		rh = float(region.get("fh", region.get("h", 1.0)))
	elif view.texture:
		tex = view.texture
		rw = float(tex.get_width())
		rh = float(tex.get_height())
	node.texture = tex
	if tex == null:
		_hide_image_clip(node, view)
		return
	var l00: Vector2 = quad[0]
	var l10: Vector2 = quad[1]
	var l11: Vector2 = quad[2]
	var l01: Vector2 = quad[3]
	var e1 := l10 - l00
	var e2 := l01 - l00
	var det := e1.x * e2.y - e1.y * e2.x
	var corner_uv: Array = []
	for corner in [l00, l10, l11, l01]:
		var u := 0.0
		var v := 0.0
		if absf(det) > 1e-8:
			var d: Vector2 = corner - l00
			u = (d.x * e2.y - d.y * e2.x) / det
			v = (e1.x * d.y - e1.y * d.x) / det
		# l00 is the low-y corner: the image's bottom in engine space (y up).
		corner_uv.append(Vector2(rx + u * rw, ry + (1.0 - v) * rh))
	var tris := [[0, 1, 2], [0, 2, 3]]
	var subjects: Array = []
	for tri in tris:
		var tri_subj: Array = []
		for idx in tri:
			tri_subj.append([to_world * quad[idx], corner_uv[idx]])
		subjects.append(tri_subj)
	var pts := PackedVector2Array()
	var uvs := PackedVector2Array()
	var polys: Array = []
	for clipped in _intersect_contours(subjects, clips):
		if typeof(clipped) != TYPE_ARRAY or clipped.size() < 3:
			continue
		var local_pos: Array = []
		var local_uv: Array = []
		var fine := true
		for row in clipped:
			var lp: Vector2 = back * row[0]
			var luv: Vector2 = row[1]
			if not is_finite(lp.x) or not is_finite(lp.y) or not is_finite(luv.x) or not is_finite(luv.y):
				fine = false
				break
			local_pos.append(lp)
			local_uv.append(luv)
		if not fine:
			continue
		var base := pts.size()
		for k in range(local_pos.size()):
			pts.append(local_pos[k])
			uvs.append(local_uv[k])
		for k in range(1, local_pos.size() - 1):
			polys.append(PackedInt32Array([base, base + k, base + k + 1]))
	if pts.size() < 3 or polys.is_empty():
		_hide_image_clip(node, view)
		return
	node.polygon = pts
	node.uv = uvs
	node.polygons = polys
	view.visible = false

func _clip_hit(prev: Array, cur: Array, ca: Vector2, cb: Vector2) -> Array:
	var a: Vector2 = prev[0]
	var b: Vector2 = cur[0]
	var r := b - a
	var s := cb - ca
	var den := r.x * s.y - r.y * s.x
	var u := 0.0
	if absf(den) > 1e-8:
		u = ((ca.x - a.x) * s.y - (ca.y - a.y) * s.x) / den
	u = clampf(u, 0.0, 1.0)
	var au: Vector2 = prev[1]
	var bu: Vector2 = cur[1]
	return [a + r * u, au.lerp(bu, u)]

func _clip_poly_uv(subj: Array, clip: Array) -> Array:
	var output := subj.duplicate()
	for i in range(clip.size()):
		if output.is_empty():
			break
		var ca: Vector2 = clip[i]
		var cb: Vector2 = clip[(i + 1) % clip.size()]
		var input := output
		output = []
		var prev: Array = input[input.size() - 1]
		for cur in input:
			var cin := _clip_inside(ca, cb, cur[0])
			var pin := _clip_inside(ca, cb, prev[0])
			if cin:
				if not pin:
					output.append(_clip_hit(prev, cur, ca, cb))
				output.append(cur)
			elif pin:
				output.append(_clip_hit(prev, cur, ca, cb))
			prev = cur
	return output

func _source_mesh_polys(mesh: Dictionary) -> Array:
	var tris = mesh.get("tris", [])
	var polys: Array = []
	if typeof(tris) != TYPE_ARRAY:
		return polys
	var i := 0
	while i + 2 < tris.size():
		polys.append(PackedInt32Array([int(tris[i]), int(tris[i + 1]), int(tris[i + 2])]))
		i += 3
	return polys

func _clear_mesh_clip(node: Polygon2D) -> void:
	node.polygon = PackedVector2Array()
	node.uv = PackedVector2Array()
	node.polygons = []
	var blank := node.color
	blank.a = 0.0
	node.color = blank

func _apply_mesh_clip(s: Dictionary, node: Polygon2D) -> void:
	var id := str(s.get("id", ""))
	var mesh: Dictionary = mesh_defs.get(id, {})
	var tris = mesh.get("tris", [])
	var anim := _anim
	var t := _time
	var skinned := node.polygon
	var attach := str(s.get("attach", id))
	if _slot_attach.has(id):
		attach = str(_slot_attach[id])
	if attach == "" or skinned.size() < 3 or typeof(tris) != TYPE_ARRAY:
		_clear_mesh_clip(node)
		return
	var uvs := _mapped_mesh_uv(id, attach)
	if uvs.size() != skinned.size():
		uvs = _mesh_uv_now.get(id, PackedVector2Array())
	if uvs.size() != skinned.size():
		return
	var clip_bone := str(s.get("clipBone", s.get("bone", "root")))
	if clip_bone == "":
		clip_bone = str(s.get("bone", "root"))
	var clip_xf := _bone_global(clip_bone)
	var clips: Array = []
	if _range_contour_on:
		clips = _range_contours
	else:
		var one: Array = []
		for part in str(s.get("clip", "")).split(";"):
			var xy := part.split(",")
			if xy.size() < 2:
				continue
			one.append(clip_xf * Vector2(float(xy[0]), float(xy[1])))
		clips = [_clip_orient(one)]
	if clips.is_empty():
		_clear_mesh_clip(node)
		return
	var to_world := node.global_transform
	var back := to_world.affine_inverse()
	var pts := PackedVector2Array()
	var out_uv := PackedVector2Array()
	var polys: Array = []
	var subjects: Array = []
	var i := 0
	while i + 2 < tris.size():
		var ids := [int(tris[i]), int(tris[i + 1]), int(tris[i + 2])]
		var subj: Array = []
		var ok := true
		for vi in ids:
			if vi < 0 or vi >= skinned.size():
				ok = false
				break
			var pos: Vector2 = to_world * skinned[vi]
			if not is_finite(pos.x) or not is_finite(pos.y):
				ok = false
				break
			subj.append([pos, uvs[vi]])
		if ok:
			subjects.append(subj)
		i += 3
	for clipped in _intersect_contours(subjects, clips):
		if typeof(clipped) != TYPE_ARRAY or clipped.size() < 3:
			continue
		var local_pos: Array = []
		var local_uv: Array = []
		var fine := true
		for k in range(clipped.size()):
			var lp: Vector2 = back * clipped[k][0]
			var luv: Vector2 = clipped[k][1]
			if not is_finite(lp.x) or not is_finite(lp.y) or not is_finite(luv.x) or not is_finite(luv.y):
				fine = false
				break
			local_pos.append(lp)
			local_uv.append(luv)
		if fine:
			var base := pts.size()
			for k in range(local_pos.size()):
				pts.append(local_pos[k])
				out_uv.append(local_uv[k])
			for k in range(1, local_pos.size() - 1):
				polys.append(PackedInt32Array([base, base + k, base + k + 1]))
	if pts.size() < 3 or polys.is_empty():
		_clear_mesh_clip(node)
		return
	node.polygon = pts
	node.uv = out_uv
	node.polygons = polys
	var page := _page_tex(attach if _atlas_regions.has(attach) else id)
	node.texture = page if page != null else node.texture
	node.texture_filter = CanvasItem.TEXTURE_FILTER_NEAREST
	node.color = Color(1, 1, 1, 1)

func _clip_defs() -> Array:
	var chibi: Dictionary = data.get("chibi", {})
	var list = chibi.get("clipCs", [])
	var out: Array = []
	if typeof(list) != TYPE_ARRAY:
		return out
	for c in list:
		if typeof(c) != TYPE_DICTIONARY:
			continue
		if c.get("enabled", true) == false:
			continue
		var verts = c.get("verts", [])
		if typeof(verts) != TYPE_ARRAY or verts.size() < 3:
			continue
		if str(c.get("slot", "")) == "":
			continue
		out.append(c)
	return out

func _contour_of(c: Dictionary) -> Array:
	var bone := str(c.get("bone", "root"))
	if bone == "":
		bone = "root"
	var xf := _bone_global(bone)
	var pts: Array = []
	for v in c.get("verts", []):
		if typeof(v) != TYPE_DICTIONARY:
			continue
		# chibi.clipCs verts are already engine space (y up) in the export.
		pts.append(xf * Vector2(float(v.get("x", 0.0)), float(v.get("y", 0.0))))
	return _clip_orient(pts)

func _clip_map() -> Dictionary:
	var map := {}
	var defs := _clip_defs()
	if defs.is_empty():
		return map
	var front := _order_front()
	var paint: Array = []
	var i := front.size() - 1
	while i >= 0:
		paint.append(str(front[i]))
		i -= 1
	# One window per clip. A slot keeps every window that contains it.
	for c in defs:
		var start := str(c.get("slot", ""))
		var end_id := str(c.get("end", start))
		if end_id == "":
			end_id = start
		var on := false
		for id in paint:
			if id == start:
				on = true
			if on and id != "":
				var bucket = map[id] if map.has(id) else []
				bucket.append(c)
				map[id] = bucket
			if on and id == end_id:
				on = false
	return map

func _restore_image(id: String, node: Polygon2D, view: Sprite2D) -> void:
	_image_clipped[id] = false
	if _img_quad.has(id):
		node.polygon = _img_quad[id]
	node.polygons = []
	var blank := node.color
	blank.a = 0.0
	node.color = blank
	if view:
		view.visible = node.visible

func _apply_ranged_clips(ranged: Dictionary) -> void:
	var at := _anim_time()
	var anim := str(at[0])
	var t := float(at[1])
	if anim == "" and player:
		anim = player.autoplay
	for s in data.get("slots", []):
		if typeof(s) != TYPE_DICTIONARY:
			continue
		var id := str(s.get("id", ""))
		var node := _find_poly(id)
		if node == null:
			continue
		var view := node.get_parent().get_node_or_null(id + "_view") as Sprite2D if node.get_parent() else null
		if ranged.has(id):
			var contours: Array = []
			var defs: Array = ranged[id]
			for row in defs:
				if typeof(row) == TYPE_DICTIONARY:
					contours.append(_contour_of(row))
			_range_contours = contours
			_range_contour_on = true
			if view != null:
				_apply_image_clip(s, node, view)
			elif mesh_defs.has(id):
				_skin_slot(id, anim, t)
				node = _find_poly(id)
				if node != null:
					_apply_mesh_clip(s, node)
			_range_contour_on = false
		else:
			_range_contour_on = false
			if view != null:
				_restore_image(id, node, view)
			elif mesh_defs.has(id):
				_skin_slot(id, anim, t)

func _apply_clips() -> void:
	if not _clip_defs().is_empty():
		_apply_ranged_clips(_clip_map())
		return
	for s in data.get("slots", []):
		if typeof(s) != TYPE_DICTIONARY or str(s.get("clip", "")) == "":
			continue
		var id := str(s.get("id", ""))
		var node := _find_poly(id)
		if node == null:
			continue
		var view := node.get_parent().get_node_or_null(id + "_view") as Sprite2D if node.get_parent() else null
		if view != null:
			_apply_image_clip(s, node, view)
		else:
			_apply_mesh_clip(s, node)

func _poly_turn(a: Vector2, b: Vector2, c: Vector2) -> float:
	return (b.x - a.x) * (c.y - b.y) - (b.y - a.y) * (c.x - b.x)

func _convex_ring(pts: Array) -> bool:
	var n := pts.size()
	if n < 3:
		return false
	for i in range(n):
		if _poly_turn(pts[i], pts[(i + 1) % n], pts[(i + 2) % n]) < -1e-4:
			return false
	return true

func _ray_inside(pts: Array, x: float, y: float) -> bool:
	var hits := 0
	for i in range(pts.size()):
		var a: Vector2 = pts[i]
		var b: Vector2 = pts[(i + 1) % pts.size()]
		if (a.y > y) == (b.y > y):
			continue
		var xint := a.x + (b.x - a.x) * (y - a.y) / (b.y - a.y)
		if xint > x:
			hits += 1
	return hits % 2 == 1

func _proper_cross(a: Vector2, b: Vector2, c: Vector2, d: Vector2) -> bool:
	var o1 := _poly_turn(a, b, c)
	var o2 := _poly_turn(a, b, d)
	var o3 := _poly_turn(c, d, a)
	var o4 := _poly_turn(c, d, b)
	if absf(o1) <= 1e-6 or absf(o2) <= 1e-6 or absf(o3) <= 1e-6 or absf(o4) <= 1e-6:
		return false
	return o1 * o2 < 0.0 and o3 * o4 < 0.0

func _diagonal_inside(pts: Array, i: int, j: int) -> bool:
	var n := pts.size()
	if j == i or (j + 1) % n == i or (i + 1) % n == j:
		return false
	var a: Vector2 = pts[i]
	var b: Vector2 = pts[j]
	for e in range(n):
		var e2 := (e + 1) % n
		if e == i or e == j or e2 == i or e2 == j:
			continue
		if _proper_cross(a, b, pts[e], pts[e2]):
			return false
	var mid := (a + b) * 0.5
	return _ray_inside(pts, mid.x, mid.y)

func _split_ring(pts: Array, i: int, j: int) -> Array:
	var left: Array = []
	var k := i
	while true:
		left.append(pts[k])
		if k == j:
			break
		k = (k + 1) % pts.size()
		if left.size() > pts.size() + 1:
			return []
	var right: Array = []
	k = j
	while true:
		right.append(pts[k])
		if k == i:
			break
		k = (k + 1) % pts.size()
		if right.size() > pts.size() + 1:
			return []
	if left.size() < 3 or right.size() < 3:
		return []
	return [left, right]

# Drop a non-finite ring, adjacent duplicates, and a repeated closing vertex.
# A line or a shorter ring comes back empty so the caller clears the clip.
func _ring_clean(pts: Array) -> Array:
	var cleaned: Array = []
	for p in pts:
		var v: Vector2 = p
		if not is_finite(v.x) or not is_finite(v.y):
			return []
		if cleaned.is_empty():
			cleaned.append(v)
			continue
		var prev: Vector2 = cleaned[cleaned.size() - 1]
		if prev.distance_to(v) > 1e-5:
			cleaned.append(v)
	while cleaned.size() >= 2:
		var a: Vector2 = cleaned[0]
		var b: Vector2 = cleaned[cleaned.size() - 1]
		if a.distance_to(b) > 1e-5:
			break
		cleaned.remove_at(cleaned.size() - 1)
	return cleaned

# Another ring vertex inside the ear, or lying on its edges, blocks the cut.
# Touching an edge is not an empty ear: the diagonal would pass through that vertex.
func _blocks_ear(a: Vector2, b: Vector2, c: Vector2, p: Vector2) -> bool:
	if p.distance_to(a) <= 1e-4 or p.distance_to(b) <= 1e-4 or p.distance_to(c) <= 1e-4:
		return false
	var c1 := _poly_turn(a, b, p)
	var c2 := _poly_turn(b, c, p)
	var c3 := _poly_turn(c, a, p)
	return c1 >= -1e-4 and c2 >= -1e-4 and c3 >= -1e-4

# Clip ears off a simple ring. A convex ring stays one piece. Collinear points
# are removed without adding area. If an ear cannot be found, the result is
# empty rather than a partial set of pieces. This is not a convex hull.
func _convex_parts(pts: Array) -> Array:
	var ring := _clip_orient(_ring_clean(pts))
	if ring.is_empty():
		return []
	if _convex_ring(ring):
		return [ring]
	var out: Array = []
	var guard := 0
	var limit := ring.size() * ring.size() + 4
	while ring.size() > 3:
		guard += 1
		if guard > limit:
			return []
		var n := ring.size()
		var found := false
		for i in range(n):
			var prev: Vector2 = ring[(i + n - 1) % n]
			var cur: Vector2 = ring[i]
			var nxt: Vector2 = ring[(i + 1) % n]
			var turn := _poly_turn(prev, cur, nxt)
			if turn < -1e-4:
				continue
			var blocked := false
			for k in range(n):
				if k == i or k == (i + n - 1) % n or k == (i + 1) % n:
					continue
				if _blocks_ear(prev, cur, nxt, ring[k]):
					blocked = true
					break
			if blocked:
				continue
			if turn > 1e-4:
				out.append([prev, cur, nxt])
			ring.remove_at(i)
			found = true
			break
		if not found:
			return []
	if ring.size() == 3 and _poly_turn(ring[0], ring[1], ring[2]) > 1e-4:
		out.append([ring[0], ring[1], ring[2]])
	for piece in out:
		if not _convex_ring(piece):
			return []
	return out

func _clip_inside(a: Vector2, b: Vector2, p: Vector2) -> bool:
	return (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x) >= -1e-5

# Left of each directed edge is inside, so the ring must be CCW after the bone transform.
# A negative scale flips the sign. Zero area clears the clip instead of showing the whole slot.
func _clip_orient(pts: Array) -> Array:
	var n := pts.size()
	if n < 3:
		return []
	var area := 0.0
	for i in range(n):
		var p: Vector2 = pts[i]
		var q: Vector2 = pts[(i + 1) % n]
		if not is_finite(p.x) or not is_finite(p.y) or not is_finite(q.x) or not is_finite(q.y):
			return []
		area += p.x * q.y - q.x * p.y
	if absf(area) < 1e-4:
		return []
	if area < 0.0:
		pts.reverse()
	return pts

func _clip_cross(a: Vector2, b: Vector2, p: Vector2, q: Vector2) -> Vector2:
	var r := q - p
	var s := b - a
	var den := r.x * s.y - r.y * s.x
	if absf(den) < 1e-8:
		return q
	var u := ((a.x - p.x) * s.y - (a.y - p.y) * s.x) / den
	return p + r * u

func _clip_poly(subj: Array, clip: Array) -> Array:
	var output := subj.duplicate()
	for i in range(clip.size()):
		if output.is_empty():
			break
		var a: Vector2 = clip[i]
		var b: Vector2 = clip[(i + 1) % clip.size()]
		var input := output
		output = []
		var prev: Vector2 = input[input.size() - 1]
		for cur in input:
			var cin := _clip_inside(a, b, cur)
			var pin := _clip_inside(a, b, prev)
			if cin:
				if not pin:
					output.append(_clip_cross(a, b, prev, cur))
				output.append(cur)
			elif pin:
				output.append(_clip_cross(a, b, prev, cur))
			prev = cur
	return output

func _skin_all() -> void:
	var at := _anim_time()
	var anim := str(at[0])
	var t := float(at[1])
	if anim == "" and player:
		anim = player.autoplay
	for id in mesh_defs:
		_skin_slot(str(id), anim, t)

# chibi.noDeform: attachments that skip their slot's FFD while shown (Spine's
# linked mesh deform: false). Skinning runs before _apply_slots picks this
# frame's attachment, so _no_def_used remembers what skinning assumed and
# _resync_no_deform re-skins a slot whose answer changed.
var _no_def_used := {}

func _no_deform_list(slot: String) -> Array:
	var nd = data.get("chibi", {}).get("noDeform", {})
	if typeof(nd) != TYPE_DICTIONARY or not nd.has(slot) or typeof(nd[slot]) != TYPE_ARRAY:
		return []
	return nd[slot]

func _no_deform_now(slot: String) -> bool:
	var list := _no_deform_list(slot)
	return not list.is_empty() and list.has(str(_slot_attach.get(slot, _base_attach.get(slot, slot))))

func _resync_no_deform() -> void:
	if _no_def_used.is_empty():
		return
	var at := _anim_time()
	var anim := str(at[0])
	if anim == "" and player:
		anim = player.autoplay
	for id in _no_def_used.keys():
		var sid := str(id)
		if mesh_defs.has(sid) and _no_deform_now(sid) != bool(_no_def_used[id]):
			_skin_slot(sid, anim, float(at[1]))

func _sample_deform(anim: String, t: float, slot: String) -> Dictionary:
	var out := {}
	if not _no_deform_list(slot).is_empty():
		var skip := _no_deform_now(slot)
		_no_def_used[slot] = skip
		if skip:
			return out
	if not deform_keys.has(anim):
		return out
	var slots: Dictionary = deform_keys[anim]
	if not slots.has(slot):
		return out
	var vis: Dictionary = slots[slot]
	for vi in vis:
		out[str(vi)] = _lerp_xy(vis[vi], t)
	return out

func _lerp_xy(keys, t: float) -> Vector2:
	if typeof(keys) != TYPE_ARRAY or keys.is_empty():
		return Vector2.ZERO
	if keys.size() == 1:
		return Vector2(float(keys[0][1]), float(keys[0][2]))
	if t <= float(keys[0][0]):
		return Vector2(float(keys[0][1]), float(keys[0][2]))
	var last = keys[keys.size() - 1]
	if t >= float(last[0]):
		return Vector2(float(last[1]), float(last[2]))
	for i in range(keys.size() - 1):
		var a = keys[i]
		var b = keys[i + 1]
		if t >= float(a[0]) and t <= float(b[0]):
			var span := maxf(1e-5, float(b[0]) - float(a[0]))
			var u := 1.0 if t >= float(b[0]) - 0.0000005 else _ease_u((t - float(a[0])) / span, _key_ease(a))
			return Vector2(float(a[1]), float(a[2])).lerp(Vector2(float(b[1]), float(b[2])), u)
	return Vector2(float(last[1]), float(last[2]))

func _skinned_world(id: String, anim: String, t: float) -> PackedVector2Array:
	var mesh: Dictionary = mesh_defs.get(id, {})
	var verts: Array = mesh.get("verts", [])
	var out := PackedVector2Array()
	if typeof(verts) != TYPE_ARRAY or verts.is_empty():
		return out
	var pose := _pose if not _pose.is_empty() else _rest_pose()
	var rest := _rest_pose()
	var rest_cache := {}
	var pose_cache := {}
	var home := str(mesh.get("bone", "root"))
	var home_pose: Dictionary = _world_of(home, pose, pose_cache)
	var sx := sqrt(float(home_pose.a) * float(home_pose.a) + float(home_pose.b) * float(home_pose.b))
	var det := float(home_pose.a) * float(home_pose.d) - float(home_pose.b) * float(home_pose.c)
	var sy := det / sx if sx > 1e-6 else 0.0
	var co := float(home_pose.a) / sx if sx > 1e-6 else 1.0
	var si := float(home_pose.b) / sx if sx > 1e-6 else 0.0
	var def := _add_param_deform(_sample_deform(anim, t, id), id)
	out.resize(verts.size())
	for i in range(verts.size()):
		var v: Dictionary = verts[i]
		var hp := _aff_point(_world_of(home, rest, rest_cache), float(v.get("x", 0.0)), float(v.get("y", 0.0)))
		var acc := Vector2.ZERO
		var wsum := 0.0
		var stored = v.get("binds", {})
		for wt in v.get("weights", []):
			var bn := str(wt.get("bone", home))
			var ww := float(wt.get("w", 0.0))
			if ww <= 0.0 or bn == "":
				continue
			var bind := Vector2.ZERO
			var used := false
			if typeof(stored) == TYPE_DICTIONARY and stored.has(bn):
				var sb = stored[bn]
				if typeof(sb) == TYPE_DICTIONARY:
					bind = Vector2(float(sb.get("x", 0.0)), float(sb.get("y", 0.0)))
					used = true
				elif typeof(sb) == TYPE_VECTOR2:
					bind = sb
					used = true
			if not used:
				var rest_m: Dictionary = _world_of(bn, rest, rest_cache)
				var rdet := float(rest_m.a) * float(rest_m.d) - float(rest_m.b) * float(rest_m.c)
				if absf(rdet) < 1e-8 and bn == home:
					bind = Vector2(float(v.get("x", 0.0)), float(v.get("y", 0.0)))
				else:
					bind = _inv_point(rest_m, hp.x, hp.y)
			var pw := _aff_point(_world_of(bn, pose, pose_cache), bind.x, bind.y)
			acc += pw * ww
			wsum += ww
		if wsum > 1e-6:
			acc /= wsum
		var dkey := str(i)
		if def.has(dkey):
			var d := Vector2(def[dkey])
			var ox := d.x * sx
			var oy := d.y * sy
			acc += Vector2(ox * co - oy * si, ox * si + oy * co)
		out[i] = acc
	return out

func _skinned_locals(id: String, anim: String, t: float) -> PackedVector2Array:
	var world := _skinned_world(id, anim, t)
	var mesh: Dictionary = mesh_defs.get(id, {})
	var pose := _pose if not _pose.is_empty() else _rest_pose()
	var home := str(mesh.get("bone", "root"))
	var home_pose: Dictionary = _world_of(home, pose, {})
	var out := PackedVector2Array()
	out.resize(world.size())
	for i in range(world.size()):
		out[i] = _inv_point(home_pose, world[i].x, world[i].y)
	return out

func _park_mesh(node: Node2D, parent: Node) -> void:
	if node.get_parent() != parent:
		node.reparent(parent, false)
	node.position = Vector2.ZERO
	node.rotation = 0.0
	node.scale = Vector2.ONE

# Where a mesh slot's skinned points are drawn (runtimex meshPlace, the
# editor's meshWorldPts): moved by the slot's offset through its bone (no
# translation), then scaled about the slot's point by its scale along the
# world axes. Offset and scale are the slot's as the layout last set them
# (_place_slot_box writes them on s); the shown attachment's own scale
# replaces an axis it sets.
func _mesh_place(id: String, pts: PackedVector2Array, pose: Dictionary) -> PackedVector2Array:
	var s: Dictionary = {}
	for row in data.get("slots", []):
		if typeof(row) == TYPE_DICTIONARY and str(row.get("id", "")) == id:
			s = row
			break
	if s.is_empty():
		return pts
	var want = _layout_want(id)
	var w: Dictionary = want if want != null else {}
	var ax := float(w.get("ax", s.get("ax", 0.0)))
	var ay := float(w.get("ay", s.get("ay", 0.0)))
	var sx := float(w.get("asx", s.get("asx", 1.0)))
	var sy := float(w.get("asy", s.get("asy", 1.0)))
	var own := _att_scale(id, str(_slot_attach.get(id, _base_attach.get(id, id))))
	if own[0] != null:
		sx = float(own[0])
	if own[1] != null:
		sy = float(own[1])
	var ex := _expr_place(id, ax, ay, sx, sy)
	ax = ex[0]
	ay = ex[1]
	sx = maxf(0.05, ex[2])
	sy = maxf(0.05, ex[3])
	var m: Dictionary = _world_of(str(s.get("bone", "root")), pose, {})
	var o := Vector2(float(m.a) * ax + float(m.c) * -ay, float(m.b) * ax + float(m.d) * -ay)
	var c := _aff_point(m, ax, -ay)
	var scaled := absf(sx - 1.0) > 0.001 or absf(sy - 1.0) > 0.001
	if absf(o.x) < 0.001 and absf(o.y) < 0.001 and not scaled:
		return pts
	var out := PackedVector2Array()
	out.resize(pts.size())
	for i in range(pts.size()):
		var p := pts[i] + o
		if scaled:
			p = Vector2(c.x + (p.x - c.x) * sx, c.y + (p.y - c.y) * sy)
		out[i] = p
	return out

func _skin_slot(id: String, anim: String, t: float) -> void:
	var mesh: Dictionary = mesh_defs[id]
	var node := _find_poly(id)
	if node == null:
		return
	if not node.has_meta("chibi_mesh_parent"):
		node.set_meta("chibi_mesh_parent", node.get_parent())
		node.set_meta("chibi_mesh_pos", node.position)
		node.set_meta("chibi_mesh_rot", node.rotation)
		node.set_meta("chibi_mesh_scale", node.scale)
	var pose := _pose if not _pose.is_empty() else _rest_pose()
	var world_pts := _mesh_place(id, _skinned_world(id, anim, t), pose)
	var home := str(mesh.get("bone", "root"))
	var home_pose: Dictionary = _world_of(home, pose, {})
	var det := float(home_pose.a) * float(home_pose.d) - float(home_pose.b) * float(home_pose.c)
	if absf(det) < 1e-8:
		_park_mesh(node, self)
		node.polygon = world_pts
	else:
		# The points are placed already (_mesh_place): the node sits on its
		# bone with no offset or scale of its own.
		var home_parent: Node = node.get_meta("chibi_mesh_parent")
		if home_parent != null:
			_park_mesh(node, home_parent)
		var locals := PackedVector2Array()
		locals.resize(world_pts.size())
		for i in range(world_pts.size()):
			locals[i] = _inv_point(home_pose, world_pts[i].x, world_pts[i].y)
		node.polygon = locals
	var polys := _source_mesh_polys(mesh)
	if not polys.is_empty():
		node.polygons = polys
	var attach := id
	if _slot_attach.has(id):
		attach = str(_slot_attach[id])
	var mapped := _mapped_mesh_uv(id, attach)
	if mapped.size() == node.polygon.size():
		node.uv = mapped

func _tick_own(dt: float) -> void:
	if not _playing:
		return
	var from_t := _ev_from
	var wrapped := false
	var dur := _anim_duration(_anim)
	if _playing:
		if not _sm_mix.is_empty():
			_sm_mix["t"] = float(_sm_mix.get("t", 0.0)) + dt
			if float(_sm_mix["t"]) >= float(_sm_mix.get("dur", 0.0)):
				_sm_mix = {}
		_time += dt
		if _loop and dur > 0.0 and _time >= dur:
			_time = fposmod(_time, dur)
			wrapped = true
		elif _time >= dur:
			_time = dur
			_playing = false
			_on_anim_finished(StringName(_anim))
	_spring_advance()
	_advance_blink(dt)
	_update_drive(dt)
	var pose := _solve_pose(dt)
	_write_pose(pose)
	_apply_clips()
	_note_events(from_t, _time, wrapped)
	_ev_from = _time
	if fx_on:
		_step_fx(pose, dt)
		queue_redraw()

func _anim_duration(name: String) -> float:
	var clip = data.get("animations", {}).get(name, {})
	if typeof(clip) == TYPE_DICTIONARY and float(clip.get("duration", 0.0)) > 0.0:
		return float(clip.get("duration", 0.0))
	var fps := maxf(1.0, float(data.get("fps", 30)))
	var frames := maxf(1.0, float(data.get("frames", 16)) - 1.0)
	return frames / fps

func _rest_pose() -> Dictionary:
	var pose := {}
	for b in data.get("bones", []):
		if typeof(b) != TYPE_DICTIONARY:
			continue
		pose[str(b.get("name", ""))] = {
			"x": float(b.get("x", 0.0)),
			"y": float(b.get("y", 0.0)),
			"rot": float(b.get("rot", 0.0)),
			"sx": float(b.get("sx", 1.0)),
			"sy": float(b.get("sy", 1.0)),
			"shear": float(b.get("shear", 0.0))
		}
	return pose

func _bezier_ease(t: float, p1x: float, p1y: float, p2x: float, p2y: float) -> float:
	t = clampf(t, 0.0, 1.0)
	var u := t
	for _i in range(6):
		var om := 1.0 - u
		var x := 3.0 * om * om * u * p1x + 3.0 * om * u * u * p2x + u * u * u
		var dx := 3.0 * om * om * p1x + 6.0 * om * u * (p2x - p1x) + 3.0 * u * u * (1.0 - p2x)
		if absf(dx) < 1e-6:
			break
		u = clampf(u - (x - t) / dx, 0.0, 1.0)
	var om2 := 1.0 - u
	return 3.0 * om2 * om2 * u * p1y + 3.0 * om2 * u * u * p2y + u * u * u

func _key_ease(row: Array):
	if row.size() >= 4 and (typeof(row[3]) == TYPE_ARRAY or str(row[3]) == "stepped"):
		return row[3]
	if row.size() >= 3 and (typeof(row[2]) == TYPE_ARRAY or str(row[2]) == "stepped"):
		return row[2]
	return null

func _ease_u(u: float, ease) -> float:
	if ease == null or str(ease) == "linear":
		return u
	if str(ease) == "stepped":
		return 0.0
	if typeof(ease) == TYPE_ARRAY and ease.size() >= 4:
		return _bezier_ease(u, float(ease[0]), float(ease[1]), float(ease[2]), float(ease[3]))
	return u

func _lerp1(keys, t: float, fb: float) -> float:
	if typeof(keys) != TYPE_ARRAY or keys.is_empty():
		return fb
	# Bone times use toFixed(6). 8/30 is about 3.3e-7 before 0.266667. Slot tracks keep 1e-6.
	if t + 0.0000005 < float(keys[0][0]):
		return fb
	if t <= float(keys[0][0]):
		return float(keys[0][1])
	var last = keys[keys.size() - 1]
	if t >= float(last[0]):
		return float(last[1])
	for i in range(keys.size() - 1):
		var a = keys[i]
		var b = keys[i + 1]
		if t >= float(a[0]) and t <= float(b[0]):
			var span := maxf(1e-6, float(b[0]) - float(a[0]))
			var landed := t >= float(b[0]) - 0.0000005
			var u := 1.0 if landed else _ease_u((t - float(a[0])) / span, _key_ease(a))
			return lerpf(float(a[1]), float(b[1]), u)
	return float(last[1])

func _lerp2(keys, t: float, fb: Vector2) -> Vector2:
	if typeof(keys) != TYPE_ARRAY or keys.is_empty():
		return fb
	if t + 0.0000005 < float(keys[0][0]):
		return fb
	if t <= float(keys[0][0]):
		return Vector2(float(keys[0][1]), float(keys[0][2]))
	var last = keys[keys.size() - 1]
	if t >= float(last[0]):
		return Vector2(float(last[1]), float(last[2]))
	for i in range(keys.size() - 1):
		var a = keys[i]
		var b = keys[i + 1]
		if t >= float(a[0]) and t <= float(b[0]):
			var span2 := maxf(1e-6, float(b[0]) - float(a[0]))
			var landed2 := t >= float(b[0]) - 0.0000005
			var u2 := 1.0 if landed2 else _ease_u((t - float(a[0])) / span2, _key_ease(a))
			return Vector2(float(a[1]), float(a[2])).lerp(Vector2(float(b[1]), float(b[2])), u2)
	return Vector2(float(last[1]), float(last[2]))

func _sample_anim(name: String, t: float) -> Dictionary:
	var pose := _rest_pose()
	var clip = data.get("animations", {}).get(name, {})
	if typeof(clip) != TYPE_DICTIONARY:
		return pose
	var bones = clip.get("bones", {})
	if typeof(bones) != TYPE_DICTIONARY:
		return pose
	for id in bones:
		var tr: Dictionary = bones[id]
		if not pose.has(id):
			pose[id] = {"x": 0.0, "y": 0.0, "rot": 0.0, "sx": 1.0, "sy": 1.0}
		var p: Dictionary = pose[id]
		if tr.has("rotate"):
			p["rot"] = _lerp1(tr.get("rotate"), t, float(p["rot"]))
		if tr.has("translate"):
			var xy := _lerp2(tr.get("translate"), t, Vector2(float(p["x"]), float(p["y"])))
			p["x"] = xy.x
			p["y"] = xy.y
		if tr.has("scale"):
			var sc := _lerp2(tr.get("scale"), t, Vector2(float(p["sx"]), float(p["sy"])))
			p["sx"] = sc.x
			p["sy"] = sc.y
		if tr.has("shear"):
			p["shear"] = _lerp1(tr.get("shear"), t, float(p.get("shear", 0.0)))
		pose[id] = p
	return pose

func _blend_pose(a: Dictionary, b: Dictionary, amt: float, mask: Array) -> Dictionary:
	var out := {}
	var ids := {}
	for k in a.keys():
		ids[k] = true
	for k in b.keys():
		ids[k] = true
	var allow := {}
	for m in mask:
		allow[str(m)] = true
	for id in ids.keys():
		var A: Dictionary = a.get(id, {"x": 0.0, "y": 0.0, "rot": 0.0, "sx": 1.0, "sy": 1.0})
		if not allow.is_empty() and not allow.has(id):
			out[id] = A.duplicate()
			continue
		var B: Dictionary = b.get(id, A)
		var ar := float(A.get("rot", 0.0))
		var br := float(B.get("rot", 0.0))
		var d := br - ar
		while d > 180.0:
			d -= 360.0
		while d < -180.0:
			d += 360.0
		out[id] = {
			"x": lerpf(float(A.get("x", 0.0)), float(B.get("x", 0.0)), amt),
			"y": lerpf(float(A.get("y", 0.0)), float(B.get("y", 0.0)), amt),
			"rot": ar + d * amt,
			"sx": lerpf(float(A.get("sx", 1.0)), float(B.get("sx", 1.0)), amt),
			"sy": lerpf(float(A.get("sy", 1.0)), float(B.get("sy", 1.0)), amt)
		}
	return out

func _mix_layers(anim: String) -> Array:
	var out := []
	var chibi: Dictionary = data.get("chibi", {})
	var live = _sample_keyed(chibi.get("mixClips", {}).get(anim, {}), _time, "")
	for field in ["mix", "mix2", "mix3", "mix4"]:
		var row = chibi.get(field, {})
		if typeof(row) != TYPE_DICTIONARY:
			continue
		var name := str(row.get("name", ""))
		if name == "" or name == anim:
			continue
		var amt := float(row.get("amount", row.get("mix", 0.5)))
		if typeof(live) == TYPE_DICTIONARY and live.has(field):
			amt = float(live[field])
		if amt <= 0.001:
			continue
		out.append({"name": name, "amount": amt, "bones": row.get("bones", [])})
	return out

func _bone_def(id: String) -> Dictionary:
	for b in data.get("bones", []):
		if typeof(b) == TYPE_DICTIONARY and str(b.get("name", "")) == id:
			return b
	return {}

func _aff(a: float, b: float, c: float, d: float, tx: float, ty: float) -> Dictionary:
	return {"a": a, "b": b, "c": c, "d": d, "tx": tx, "ty": ty}

func _from_trss(x: float, y: float, rot: float, sx: float, sy: float, shear: float) -> Dictionary:
	var r := deg_to_rad(rot)
	var sh := tan(deg_to_rad(shear))
	var co := cos(r)
	var si := sin(r)
	return _aff(co * sx, si * sx, (co * sh - si) * sy, (si * sh + co) * sy, x, y)

func _mul_aff(p: Dictionary, q: Dictionary) -> Dictionary:
	return _aff(
		float(p.a) * float(q.a) + float(p.c) * float(q.b),
		float(p.b) * float(q.a) + float(p.d) * float(q.b),
		float(p.a) * float(q.c) + float(p.c) * float(q.d),
		float(p.b) * float(q.c) + float(p.d) * float(q.d),
		float(p.a) * float(q.tx) + float(p.c) * float(q.ty) + float(p.tx),
		float(p.b) * float(q.tx) + float(p.d) * float(q.ty) + float(p.ty))

func _aff_det(m: Dictionary) -> float:
	return float(m.a) * float(m.d) - float(m.b) * float(m.c)

func _aff_point(m: Dictionary, x: float, y: float) -> Vector2:
	return Vector2(float(m.a) * x + float(m.c) * y + float(m.tx), float(m.b) * x + float(m.d) * y + float(m.ty))

func _inv_point(m: Dictionary, x: float, y: float) -> Vector2:
	var det := float(m.a) * float(m.d) - float(m.b) * float(m.c)
	var dx := x - float(m.tx)
	var dy := y - float(m.ty)
	if absf(det) < 1e-8:
		return Vector2.ZERO
	return Vector2((float(m.d) * dx - float(m.c) * dy) / det, (-float(m.b) * dx + float(m.a) * dy) / det)

func _rot_scale(m: Dictionary) -> Dictionary:
	var sx := sqrt(float(m.a) * float(m.a) + float(m.b) * float(m.b))
	var rot := rad_to_deg(atan2(float(m.b), float(m.a))) if sx > 1e-8 else 0.0
	var sy := _aff_det(m) / sx if sx > 1e-8 else 0.0
	return {"rot": rot, "sx": sx, "sy": sy}

func _without_scale(m: Dictionary) -> Dictionary:
	var d := _rot_scale(m)
	return _from_trss(float(m.tx), float(m.ty), float(d.rot), 1.0, -1.0 if float(d.sy) < 0.0 else 1.0, 0.0)

func _scale_only(m: Dictionary) -> Dictionary:
	var d := _rot_scale(m)
	return _from_trss(0.0, 0.0, 0.0, float(d.sx), float(d.sy), 0.0)

func _world_pack(m: Dictionary) -> Dictionary:
	var d := _rot_scale(m)
	m["x"] = float(m.tx)
	m["y"] = float(m.ty)
	m["rot"] = float(d.rot)
	m["sx"] = float(d.sx)
	m["sy"] = float(d.sy)
	return m

func _world_of(id: String, pose: Dictionary, cache: Dictionary) -> Dictionary:
	if cache.has(id):
		return cache[id]
	var b := _bone_def(id)
	var p: Dictionary = pose.get(id, {})
	var x := float(p.get("x", b.get("x", 0.0)))
	var y := float(p.get("y", b.get("y", 0.0)))
	var rot := float(p.get("rot", b.get("rot", 0.0)))
	var sx := float(p.get("sx", b.get("sx", 1.0)))
	var sy := float(p.get("sy", b.get("sy", 1.0)))
	var shear := float(p.get("shear", b.get("shear", 0.0)))
	var own := _from_trss(0.0, 0.0, rot, sx, sy, shear)
	var parent := str(b.get("parent", ""))
	if parent == "" or parent == "<null>":
		own.tx = x
		own.ty = y
		cache[id] = _world_pack(own)
		return cache[id]
	var pm: Dictionary = _world_of(parent, pose, cache)
	var inherit_rot := bool(b.get("inheritRot", true))
	var inherit_scale := bool(b.get("inheritScale", true))
	var tf_mode := str(b.get("transform", ""))
	var no_pos_scale := (not inherit_scale) or tf_mode == "noScale" or tf_mode == "noScaleOrReflection"
	var pos_m := _without_scale(pm) if no_pos_scale else pm
	var at := _aff_point(pos_m, x, y)
	var basis := _aff(1.0, 0.0, 0.0, 1.0, 0.0, 0.0)
	if tf_mode == "onlyTranslation":
		basis = _aff(1.0, 0.0, 0.0, 1.0, 0.0, 0.0)
	elif tf_mode == "noScale":
		var bare := _without_scale(pm)
		basis = _aff(float(bare.a), float(bare.b), float(bare.c), float(bare.d), 0.0, 0.0)
	elif tf_mode == "noScaleOrReflection":
		var pc := float(pm.c)
		var pd := float(pm.d)
		var len_y := sqrt(pc * pc + pd * pd)
		if len_y > 1e-8:
			var uyx := pc / len_y
			var uyy := pd / len_y
			basis = _aff(uyy, -uyx, uyx, uyy, 0.0, 0.0)
	elif tf_mode == "noRotationOrReflection":
		var pa := float(pm.a)
		var pb := float(pm.b)
		var sx_abs := maxf(1e-8, sqrt(pa * pa + pb * pb))
		var det_abs := absf(pa * float(pm.d) - pb * float(pm.c))
		basis = _from_trss(0.0, 0.0, 0.0, sx_abs, det_abs / sx_abs, 0.0)
	elif inherit_rot and inherit_scale:
		basis = _aff(float(pm.a), float(pm.b), float(pm.c), float(pm.d), 0.0, 0.0)
	elif inherit_rot:
		var bare := _without_scale(pm)
		basis = _aff(float(bare.a), float(bare.b), float(bare.c), float(bare.d), 0.0, 0.0)
	elif inherit_scale:
		basis = _scale_only(pm)
	var out := _mul_aff(basis, own)
	out.tx = at.x
	out.ty = at.y
	cache[id] = _world_pack(out)
	return cache[id]

func _set_world_rot(id: String, pose: Dictionary, world_rot: float) -> void:
	var b := _bone_def(id)
	var parent := str(b.get("parent", ""))
	var pr := 0.0
	if parent != "" and parent != "<null>":
		pr = float(_world_of(parent, pose, {}).get("rot", 0.0))
	if not pose.has(id):
		pose[id] = {"x": 0.0, "y": 0.0, "rot": 0.0, "sx": 1.0, "sy": 1.0}
	pose[id]["rot"] = world_rot - pr

func _set_world_pos(id: String, pose: Dictionary, wx: float, wy: float) -> void:
	var b := _bone_def(id)
	var parent := str(b.get("parent", ""))
	if not pose.has(id):
		pose[id] = {"x": 0.0, "y": 0.0, "rot": 0.0, "sx": 1.0, "sy": 1.0}
	if parent == "" or parent == "<null>":
		pose[id]["x"] = wx
		pose[id]["y"] = wy
		return
	var pw := _world_of(parent, pose, {})
	var r := -deg_to_rad(float(pw.get("rot", 0.0)))
	var dx := wx - float(pw.get("x", 0.0))
	var dy := wy - float(pw.get("y", 0.0))
	var sx := maxf(1e-5, float(pw.get("sx", 1.0)))
	var sy := maxf(1e-5, float(pw.get("sy", 1.0)))
	pose[id]["x"] = (dx * cos(r) - dy * sin(r)) / sx
	pose[id]["y"] = (dx * sin(r) + dy * cos(r)) / sy

func _bone_tip(id: String, pose: Dictionary) -> Vector2:
	var w := _world_of(id, pose, {})
	var b := _bone_def(id)
	var ln := maxf(1.0, float(b.get("len", 40.0)))
	var r := deg_to_rad(float(w.get("rot", 0.0)))
	var sy := float(w.get("sy", 1.0))
	return Vector2(float(w.get("x", 0.0)) + sin(r) * ln * sy, float(w.get("y", 0.0)) - cos(r) * ln * sy)

func _shortest(from_deg: float, to_deg: float) -> float:
	var d := to_deg - from_deg
	while d > 180.0:
		d -= 360.0
	while d < -180.0:
		d += 360.0
	return d

func _solve_two(l1: float, l2: float, x: float, y: float, bend: float) -> Vector2:
	l1 = maxf(0.001, absf(l1))
	l2 = maxf(0.001, absf(l2))
	var d := Vector2(x, y).length()
	if d < 1e-6:
		return Vector2.ZERO
	d = clampf(d, absf(l1 - l2) + 1e-6, l1 + l2 - 1e-6)
	var cos_a := clampf((l1 * l1 + d * d - l2 * l2) / (2.0 * l1 * d), -1.0, 1.0)
	var signv := -1.0 if bend < 0.0 else 1.0
	var target := atan2(y, x)
	var shoulder := target - acos(cos_a) * signv
	var ex := cos(shoulder) * l1
	var ey := sin(shoulder) * l1
	var elbow := atan2(y - ey, x - ex)
	return Vector2(shoulder, elbow)

func _frame_row(frames: Dictionary, f: float):
	if frames.has(str(int(f))):
		return frames[str(int(f))]
	for k in frames.keys():
		if is_equal_approx(float(k), f):
			return frames[k]
	return {}

func _lerp_dict(a: Dictionary, b: Dictionary, u: float) -> Dictionary:
	var out := {}
	var seen := {}
	for k in a.keys():
		seen[k] = true
	for k in b.keys():
		seen[k] = true
	for k in seen.keys():
		var av = a.get(k)
		var bv = b.get(k, av)
		if typeof(av) in [TYPE_INT, TYPE_FLOAT] and typeof(bv) in [TYPE_INT, TYPE_FLOAT]:
			out[k] = lerpf(float(av), float(bv), u)
		else:
			out[k] = bv if u > 0.5 else av
	return out

func _sample_keyed(frames, t: float, id: String):
	if typeof(frames) != TYPE_DICTIONARY or frames.is_empty():
		return null
	var fps := maxf(1.0, float(data.get("fps", 30)))
	var clock := t * fps
	var keys: Array = []
	for k in frames.keys():
		if not str(k).is_valid_float():
			continue
		var row = frames[k]
		if typeof(row) != TYPE_DICTIONARY:
			continue
		if id != "" and not row.has(id):
			continue
		keys.append(float(k))
	if keys.is_empty():
		return null
	keys.sort()
	var a: float = keys[0]
	var b: float = keys[keys.size() - 1]
	for f in keys:
		if f <= clock:
			a = f
		if f >= clock and f < b:
			b = f
	var A = _frame_row(frames, a)
	var B = _frame_row(frames, b)
	if id != "":
		A = A.get(id, {}) if typeof(A) == TYPE_DICTIONARY else {}
		B = B.get(id, {}) if typeof(B) == TYPE_DICTIONARY else {}
	if typeof(A) != TYPE_DICTIONARY:
		return B
	if typeof(B) != TYPE_DICTIONARY or is_equal_approx(a, b) or clock <= a:
		return A
	return _lerp_dict(A, B, (clock - a) / maxf(1e-6, b - a))

func _path_pt(p) -> Vector2:
	if typeof(p) == TYPE_ARRAY and p.size() >= 2:
		return Vector2(float(p[0]), float(p[1]))
	if typeof(p) == TYPE_DICTIONARY:
		return Vector2(float(p.get("x", 0.0)), float(p.get("y", 0.0)))
	return Vector2.ZERO

func _cubic_pt(p0: Vector2, p1: Vector2, p2: Vector2, p3: Vector2, t: float) -> Vector2:
	var u := 1.0 - t
	return p0 * (u * u * u) + p1 * (3.0 * u * u * t) + p2 * (3.0 * u * t * t) + p3 * (t * t * t)

func _cubic_dv(p0: Vector2, p1: Vector2, p2: Vector2, p3: Vector2, t: float) -> Vector2:
	var u := 1.0 - t
	return (p1 - p0) * (3.0 * u * u) + (p2 - p1) * (6.0 * u * t) + (p3 - p2) * (3.0 * t * t)

func _cubic_len(p0: Vector2, p1: Vector2, p2: Vector2, p3: Vector2) -> float:
	var prev := p0
	var n := 0.0
	for i in range(1, 17):
		var cur := _cubic_pt(p0, p1, p2, p3, float(i) / 16.0)
		n += prev.distance_to(cur)
		prev = cur
	return n

func _path_sample(c: Dictionary, u: float) -> Dictionary:
	var pts: Array = []
	for p in c.get("points", []):
		pts.append(_path_pt(p))
	if pts.is_empty():
		return {"x": 0.0, "y": 0.0, "ang": 0.0}
	if pts.size() == 1:
		return {"x": pts[0].x, "y": pts[0].y, "ang": 0.0}
	var t := clampf(u, 0.0, 1.0)
	var bezier := str(c.get("curve", "linear")) == "bezier"
	if not bezier:
		var total := 0.0
		for i in range(1, pts.size()):
			total += pts[i - 1].distance_to(pts[i])
		var walk := t * maxf(total, 1.0)
		for i in range(1, pts.size()):
			var d: Vector2 = pts[i] - pts[i - 1]
			var seg := maxf(d.length(), 1e-6)
			if walk <= seg or i == pts.size() - 1:
				var f := clampf(walk / seg, 0.0, 1.0)
				var p: Vector2 = pts[i - 1] + d * f
				return {"x": p.x, "y": p.y, "ang": rad_to_deg(atan2(d.y, d.x))}
			walk -= seg
	var segs: Array = []
	for i in range(pts.size() - 1):
		var p0: Vector2 = pts[i]
		var p3: Vector2 = pts[i + 1]
		var prev: Vector2 = pts[i - 1] if i > 0 else p0
		var nxt: Vector2 = pts[i + 2] if i + 2 < pts.size() else p3
		segs.append({"p0": p0, "p3": p3, "p1": p0 + (p3 - prev) / 6.0, "p2": p3 - (nxt - p0) / 6.0})
	var lens: Array = []
	var totalb := 0.0
	for s in segs:
		var ln := _cubic_len(s.p0, s.p1, s.p2, s.p3)
		lens.append(ln)
		totalb += ln
	var walkb := t * maxf(totalb, 1.0)
	for i in range(segs.size()):
		var sl: float = maxf(float(lens[i]), 1e-6)
		if walkb <= sl or i == segs.size() - 1:
			var uu := clampf(walkb / sl, 0.0, 1.0)
			var s = segs[i]
			var p: Vector2 = _cubic_pt(s.p0, s.p1, s.p2, s.p3, uu)
			var d: Vector2 = _cubic_dv(s.p0, s.p1, s.p2, s.p3, uu)
			return {"x": p.x, "y": p.y, "ang": rad_to_deg(atan2(d.y, d.x))}
		walkb -= sl
	return {"x": pts[pts.size() - 1].x, "y": pts[pts.size() - 1].y, "ang": 0.0}

func _path_live_raw(c: Dictionary, index: int, anim: String) -> Dictionary:
	var live := {"pos": float(c.get("pos", 0.0)), "mix": float(c.get("mix", 1.0))}
	var id := str(c.get("ref", c.get("name", "path" + str(index))))
	var row = _sample_keyed(data.get("chibi", {}).get("pathClips", {}).get(anim, {}), _time, id)
	if typeof(row) == TYPE_DICTIONARY:
		if row.has("pos"):
			live["pos"] = float(row["pos"])
		if row.has("mix"):
			live["mix"] = float(row["mix"])
	return live

func _path_live(c: Dictionary, index: int, anim: String) -> Dictionary:
	var live := _path_live_raw(c, index, anim)
	for layer in _mix_layers(anim):
		var other := _path_live_raw(c, index, str(layer.get("name", "")))
		var amt := float(layer.get("amount", 0.0))
		live["pos"] = lerpf(float(live["pos"]), float(other["pos"]), amt)
		live["mix"] = lerpf(float(live["mix"]), float(other["mix"]), amt)
	return live

func _apply_path_one(pose: Dictionary, c: Dictionary, index: int) -> void:
	if bool(c.get("enabled", true)) == false:
		return
	var bones: Array = c.get("bones", [])
	var pts: Array = c.get("points", [])
	if bones.is_empty() or pts.size() < 2:
		return
	var live := _path_live(c, index, _anim)
	if float(live["mix"]) <= 0.0:
		return
	var n := bones.size()
	var span := float(c.get("span", 1.0))
	var pos := float(live["pos"])
	var rotate_mode := str(c.get("rotateMode", "tangent" if bool(c.get("rotate", true)) else "none"))
	var spacing_mode := str(c.get("spacingMode", "length" if float(c.get("spacing", 0.0)) > 0.0 else "percent"))
	var spacing := float(c.get("spacing", 0.0))
	var placed: Array = []
	for i in range(n):
		var u := pos
		if spacing_mode == "length" and spacing > 0.0:
			u = clampf(pos + (float(i) * spacing) / 400.0, 0.0, 1.0)
		elif n > 1:
			u = pos + (float(i) / float(n - 1)) * span
		var s := _path_sample(c, u)
		placed.append({"id": str(bones[i]), "x": float(s.x), "y": float(s.y), "ang": float(s.ang)})
	if rotate_mode == "none":
		for p in placed:
			p["ang"] = null
	elif (rotate_mode == "chain" or rotate_mode == "chainScale") and placed.size() > 1:
		for i in range(placed.size() - 1):
			var a = placed[i]
			var b = placed[i + 1]
			a["ang"] = rad_to_deg(atan2(float(b.y) - float(a.y), float(b.x) - float(a.x)))
		placed[placed.size() - 1]["ang"] = placed[placed.size() - 2]["ang"]
	var mix := float(live["mix"])
	for s in placed:
		var id := str(s.get("id", ""))
		if id == "" or not pose.has(id):
			continue
		var cur := _world_of(id, pose, {})
		_set_world_pos(id, pose, float(cur.x) + (float(s.x) - float(cur.x)) * mix, float(cur.y) + (float(s.y) - float(cur.y)) * mix)
		if s.get("ang") != null:
			var now := _world_of(id, pose, {})
			_set_world_rot(id, pose, float(now.rot) + _shortest(float(now.rot), float(s.ang) + 90.0) * mix)

func _tf_live_raw(c: Dictionary, index: int, anim: String) -> Dictionary:
	var mix := float(c.get("mix", 1.0))
	var live := {
		"mixRotate": float(c.get("mixRotate", 0.0 if bool(c.get("copyRotate", true)) == false else mix)),
		"mixX": float(c.get("mixX", mix if bool(c.get("copyPos", false)) or bool(c.get("copyX", false)) else 0.0)),
		"mixY": float(c.get("mixY", mix if bool(c.get("copyPos", false)) or bool(c.get("copyY", false)) else 0.0)),
		"mixScale": float(c.get("mixScale", 0.0 if bool(c.get("copyScale", true)) == false else mix))
	}
	var id := str(c.get("ref", c.get("name", "tf" + str(index))))
	var row = _sample_keyed(data.get("chibi", {}).get("transformClips", {}).get(anim, {}), _time, id)
	if typeof(row) == TYPE_DICTIONARY:
		for k in live.keys():
			if row.has(k):
				live[k] = float(row[k])
	return live

func _tf_live(c: Dictionary, index: int, anim: String) -> Dictionary:
	var live := _tf_live_raw(c, index, anim)
	for layer in _mix_layers(anim):
		var other := _tf_live_raw(c, index, str(layer.get("name", "")))
		var amt := float(layer.get("amount", 0.0))
		for k in live.keys():
			live[k] = lerpf(float(live[k]), float(other.get(k, live[k])), amt)
	return live

func _apply_transform_one(pose: Dictionary, c: Dictionary, index: int) -> void:
	if bool(c.get("enabled", true)) == false:
		return
	var bone := str(c.get("bone", ""))
	var target := str(c.get("target", ""))
	if bone == "" or target == "" or not pose.has(bone) or not pose.has(target):
		return
	var live := _tf_live(c, index, _anim)
	var src := _world_of(target, pose, {})
	if float(live["mixRotate"]) > 0.001:
		var dst := _world_of(bone, pose, {})
		_set_world_rot(bone, pose, float(dst.rot) + _shortest(float(dst.rot), float(src.rot)) * float(live["mixRotate"]))
	var mix_scale := float(live["mixScale"])
	if mix_scale > 0.001:
		# The target's local scale, mixed in (the editor's transform).
		var tp: Dictionary = pose.get(target, {})
		var tb := _bone_def(target)
		var bp: Dictionary = pose[bone]
		var db := _bone_def(bone)
		var cur_sx := float(bp.get("sx", db.get("sx", 1.0)))
		var cur_sy := float(bp.get("sy", db.get("sy", 1.0)))
		bp["sx"] = cur_sx + (float(tp.get("sx", tb.get("sx", 1.0))) - cur_sx) * mix_scale
		bp["sy"] = cur_sy + (float(tp.get("sy", tb.get("sy", 1.0))) - cur_sy) * mix_scale
	if float(live["mixX"]) > 0.001 or float(live["mixY"]) > 0.001:
		var now := _world_of(bone, pose, {})
		_set_world_pos(bone, pose, float(now.x) + (float(src.x) - float(now.x)) * float(live["mixX"]), float(now.y) + (float(src.y) - float(now.y)) * float(live["mixY"]))

func _constraint_steps() -> Array:
	var chibi: Dictionary = data.get("chibi", {})
	var iks: Array = data.get("ik", [])
	var tfs: Array = chibi.get("transformCs", [])
	var paths: Array = chibi.get("pathCs", [])
	var phys: Array = chibi.get("physics", [])
	var order = chibi.get("constraintOrder", [])
	var steps := []
	if typeof(order) != TYPE_ARRAY or order.is_empty():
		for c in iks:
			steps.append({"type": "IK", "ik": c})
		for i in range(tfs.size()):
			steps.append({"type": "Transform", "tf": tfs[i], "index": i})
		for i in range(paths.size()):
			steps.append({"type": "Path", "path": paths[i], "index": i})
		for i in range(phys.size()):
			steps.append({"type": "Physics", "phys": phys[i], "index": i})
		return steps
	var exts: Array = chibi.get("ikExtensions", [])
	for ref in order:
		var r := str(ref)
		var hit := false
		for c in iks:
			if typeof(c) != TYPE_DICTIONARY:
				continue
			if str(c.get("name", "")) == r or str(c.get("ref", "")) == r:
				steps.append({"type": "IK", "ik": c})
				hit = true
				break
		if not hit:
			for x in exts:
				if typeof(x) == TYPE_DICTIONARY and str(x.get("ref", "")) == r:
					for c in iks:
						if typeof(c) == TYPE_DICTIONARY and str(c.get("name", "")) == str(x.get("name", "")):
							steps.append({"type": "IK", "ik": c})
							hit = true
							break
				if hit:
					break
		if hit:
			continue
		for i in range(tfs.size()):
			var tf = tfs[i]
			if typeof(tf) == TYPE_DICTIONARY and (str(tf.get("ref", "")) == r or str(tf.get("name", "")) == r):
				steps.append({"type": "Transform", "tf": tf, "index": i})
				hit = true
				break
		if hit:
			continue
		for i in range(paths.size()):
			var pathc = paths[i]
			if typeof(pathc) == TYPE_DICTIONARY and (str(pathc.get("ref", "")) == r or str(pathc.get("name", "")) == r):
				steps.append({"type": "Path", "path": pathc, "index": i})
				hit = true
				break
		if hit:
			continue
		for i in range(phys.size()):
			var ph = phys[i]
			if typeof(ph) == TYPE_DICTIONARY and (str(ph.get("ref", "")) == r or str(ph.get("name", "")) == r):
				steps.append({"type": "Physics", "phys": ph, "index": i})
				break
	return steps

func _apply_constraints(pose: Dictionary, dt: float) -> void:
	var steps := _constraint_steps()
	var has_phys := false
	for step in steps:
		if typeof(step) != TYPE_DICTIONARY:
			continue
		var typ := str(step.get("type", ""))
		if typ == "IK" and ik_on:
			_apply_ik_one(pose, step.get("ik", {}))
		elif typ == "Transform":
			_apply_transform_one(pose, step.get("tf", {}), int(step.get("index", 0)))
		elif typ == "Path":
			_apply_path_one(pose, step.get("path", {}), int(step.get("index", 0)))
		elif typ == "Physics" and physics_on:
			has_phys = true
			_apply_physics_one(pose, dt, step.get("phys", {}), int(step.get("index", 0)))
	if not has_phys:
		_apply_physics(pose, dt)

func _ik_mix(c: Dictionary) -> float:
	var mix := float(c.get("mix", 1.0))
	var id := str(c.get("ref", c.get("name", "")))
	var row = _sample_keyed(data.get("chibi", {}).get("ikClips", {}).get(_anim, {}), _time, id)
	if typeof(row) == TYPE_DICTIONARY and row.has("mix"):
		mix = float(row["mix"])
	return mix

func _apply_ik_one(pose: Dictionary, c) -> void:
	if not ik_on or typeof(c) != TYPE_DICTIONARY:
		return
	var mix := _ik_mix(c)
	if mix <= 0.001:
		return
	var bone := str(c.get("bone", ""))
	var target := str(c.get("target", ""))
	if bone == "" or target == "":
		return
	var tw := _world_of(target, pose, {})
	if int(c.get("chain", 0)) >= 1:
		var bdef := _bone_def(bone)
		var upper := str(bdef.get("parent", ""))
		if upper == "":
			return
		var wu := _world_of(upper, pose, {})
		var wl := _world_of(bone, pose, {})
		var tip := _bone_tip(bone, pose)
		var l1 := Vector2(float(wl.get("x", 0.0)) - float(wu.get("x", 0.0)), float(wl.get("y", 0.0)) - float(wu.get("y", 0.0))).length()
		var l2 := tip.distance_to(Vector2(float(wl.get("x", 0.0)), float(wl.get("y", 0.0))))
		var solved := _solve_two(maxf(1.0, l1), maxf(1.0, l2), float(tw.get("x", 0.0)) - float(wu.get("x", 0.0)), float(tw.get("y", 0.0)) - float(wu.get("y", 0.0)), float(c.get("bend", 1.0)))
		if solved == Vector2.ZERO:
			return
		var want_u := rad_to_deg(solved.x) + 90.0
		var want_l := rad_to_deg(solved.y) + 90.0
		var cur_u := float(_world_of(upper, pose, {}).get("rot", 0.0))
		_set_world_rot(upper, pose, cur_u + _shortest(cur_u, want_u) * mix)
		var cur_l := float(_world_of(bone, pose, {}).get("rot", 0.0))
		_set_world_rot(bone, pose, cur_l + _shortest(cur_l, want_l) * mix)
	else:
		var w := _world_of(bone, pose, {})
		var want := rad_to_deg(atan2(float(tw.get("y", 0.0)) - float(w.get("y", 0.0)), float(tw.get("x", 0.0)) - float(w.get("x", 0.0)))) + 90.0
		_set_world_rot(bone, pose, float(w.get("rot", 0.0)) + _shortest(float(w.get("rot", 0.0)), want) * mix)

func _path_by_ref(ref: String) -> Dictionary:
	for c in data.get("chibi", {}).get("pathCs", []):
		if typeof(c) == TYPE_DICTIONARY and (str(c.get("ref", "")) == ref or str(c.get("name", "")) == ref):
			return c
	return {}

func _em_origin(em: Dictionary, pose: Dictionary) -> Vector2:
	var ox := float(em.get("ox", 0.0))
	var oy := float(em.get("oy", 0.0))
	if str(em.get("space", "bone")) == "world":
		var root := _world_of("root", pose, {})
		return Vector2(float(root.get("x", 0.0)) + ox, float(root.get("y", 0.0)) + oy)
	var w := _world_of(str(em.get("bone", "root")), pose, {})
	var r := deg_to_rad(float(w.get("rot", 0.0)))
	return Vector2(float(w.get("x", 0.0)), float(w.get("y", 0.0))) + Vector2(cos(r) * ox - sin(r) * oy, sin(r) * ox + cos(r) * oy)

var _fx_a := 0

func set_fx_seed(seed: int) -> void:
	_fx_a = seed
	_fx.clear()
	_fx_acc.clear()
	_fx_was.clear()

func _fx_rand() -> float:
	_fx_a = (_fx_a + 0x6D2B79F5) & 0xFFFFFFFF
	var t := ((_fx_a ^ (_fx_a >> 15)) * (1 | _fx_a)) & 0xFFFFFFFF
	var mixed := ((t ^ (t >> 7)) * (61 | t)) & 0xFFFFFFFF
	t = ((t + mixed) ^ t) & 0xFFFFFFFF
	return float(t ^ (t >> 14)) / 4294967296.0

func report_fx() -> Array:
	var out: Array = []
	for p in _fx:
		if typeof(p) != TYPE_DICTIONARY:
			continue
		out.append({"x": float(p.get("x", 0.0)), "y": float(p.get("y", 0.0)), "life": float(p.get("life", 0.0))})
	return out

func _fx_live(em: Dictionary) -> Dictionary:
	var id := str(em.get("id", em.get("name", "")))
	var on := bool(em.get("enabled", true))
	var rate := float(em.get("rate", 0.0))
	var row = _sample_keyed(data.get("chibi", {}).get("fxClips", {}).get(_anim, {}), _time, id)
	if typeof(row) == TYPE_DICTIONARY:
		if row.has("enabled"):
			on = bool(row["enabled"])
		if row.has("rate"):
			rate = float(row["rate"])
	return {"enabled": on, "rate": rate}

func _fx_spawn(em: Dictionary, pose: Dictionary) -> void:
	if _fx.size() >= 400:
		return
	var origin := _em_origin(em, pose)
	var mode := str(em.get("pathMode", ""))
	var from_u := float(em.get("pathFrom", 0.0))
	var to_u := float(em.get("pathTo", 1.0))
	var path_u := from_u
	if mode == "emit":
		path_u = from_u + _fx_rand() * (to_u - from_u)
	if mode != "":
		var path := _path_by_ref(str(em.get("pathRef", "")))
		if not path.is_empty():
			var at := _path_sample(path, path_u)
			origin = Vector2(float(at.x), float(at.y))
	var bone_rot := 0.0
	if str(em.get("space", "bone")) != "world":
		bone_rot = float(_world_of(str(em.get("bone", "root")), pose, {}).get("rot", 0.0))
	var aw := maxf(0.0, float(em.get("aw", 0.0)))
	var ah := maxf(0.0, float(em.get("ah", 0.0)))
	origin.x += (_fx_rand() - 0.5) * aw
	origin.y += (_fx_rand() - 0.5) * ah
	var ang := bone_rot + float(em.get("angle", -90.0)) + (_fx_rand() - 0.5) * float(em.get("spread", 0.0))
	var rad := deg_to_rad(ang)
	var speed := maxf(0.0, float(em.get("speed", 0.0)) + (_fx_rand() - 0.5) * 2.0 * float(em.get("speedJitter", 0.0)))
	var life := maxf(0.05, float(em.get("life", 0.6)) + (_fx_rand() - 0.5) * 2.0 * float(em.get("lifeJitter", 0.0)))
	_fx_rand()
	_fx_rand()
	_fx_rand()
	_fx.append({
		"x": origin.x, "y": origin.y,
		"vx": cos(rad) * speed, "vy": sin(rad) * speed,
		"life": life, "max": life,
		"size": float(em.get("size", 4.0)), "size1": float(em.get("sizeEnd", 0.0)),
		"color": str(em.get("color", "#ffffff")),
		"a0": float(em.get("alpha", 1.0)), "a1": float(em.get("alphaEnd", 0.0)),
		"g": float(em.get("gravity", 0.0)), "drag": float(em.get("drag", 0.0)),
		"pathMode": mode if mode == "follow" else "",
		"pathRef": str(em.get("pathRef", "")),
		"pathFrom": from_u, "pathTo": to_u
	})

func _fx_burst_event(ev_name: String) -> void:
	if not fx_on or ev_name == "":
		return
	var pose := _solve_pose(0.0)
	for em in data.get("chibi", {}).get("particles", []):
		if typeof(em) != TYPE_DICTIONARY:
			continue
		if str(em.get("event", "")) != ev_name:
			continue
		var n := int(em.get("burst", 8))
		for _i in range(n):
			_fx_spawn(em, pose)

func _step_fx(pose: Dictionary, dt: float) -> void:
	if not fx_on:
		return
	dt = minf(0.2, maxf(0.0, dt))
	var born := _fx.size()
	if _playing:
		for em in data.get("chibi", {}).get("particles", []):
			if typeof(em) != TYPE_DICTIONARY:
				continue
			var live := _fx_live(em)
			var id := str(em.get("id", em.get("name", "")))
			var was := bool(_fx_was.get(id, false))
			_fx_was[id] = bool(live["enabled"])
			if bool(live["enabled"]) and not was and str(em.get("mode", "")) == "burst":
				var n := int(em.get("burst", 8))
				for _i in range(n):
					_fx_spawn(em, pose)
			if not bool(live["enabled"]):
				continue
			if str(em.get("mode", "continuous")) == "burst":
				continue
			var acc := float(_fx_acc.get(id, 0.0)) + float(live["rate"]) * dt
			while acc >= 1.0:
				_fx_spawn(em, pose)
				acc -= 1.0
			_fx_acc[id] = acc
	var keep: Array = []
	for i in range(born):
		var p = _fx[i]
		if typeof(p) != TYPE_DICTIONARY:
			continue
		if str(p.get("pathMode", "")) == "follow":
			p["life"] = float(p["life"]) - dt
			var u := 1.0
			if float(p["max"]) > 0.0:
				u = clampf(1.0 - float(p["life"]) / float(p["max"]), 0.0, 1.0)
			var path := _path_by_ref(str(p.get("pathRef", "")))
			if not path.is_empty():
				var at := _path_sample(path, lerpf(float(p.get("pathFrom", 0.0)), float(p.get("pathTo", 1.0)), u))
				p["x"] = float(at.x)
				p["y"] = float(at.y)
		else:
			p["vy"] = float(p["vy"]) + float(p.get("g", 0.0)) * dt
			var damp := maxf(0.0, 1.0 - float(p.get("drag", 0.0)) * dt)
			p["vx"] = float(p["vx"]) * damp
			p["vy"] = float(p["vy"]) * damp
			p["x"] = float(p["x"]) + float(p["vx"]) * dt
			p["y"] = float(p["y"]) + float(p["vy"]) * dt
			p["life"] = float(p["life"]) - dt
		if float(p["life"]) > 0.0:
			keep.append(p)
	for i in range(born, _fx.size()):
		keep.append(_fx[i])
	_fx = keep

func _html_color(s: String, a: float) -> Color:
	var hex := s.replace("#", "")
	var c := Color.WHITE
	if hex.length() >= 6:
		c = Color8(hex.substr(0, 2).hex_to_int(), hex.substr(2, 2).hex_to_int(), hex.substr(4, 2).hex_to_int())
	c.a = a
	return c

func _draw() -> void:
	if not fx_on:
		return
	for p in _fx:
		if typeof(p) != TYPE_DICTIONARY:
			continue
		var u := 0.0
		if float(p.get("max", 1.0)) > 0.0:
			u = clampf(1.0 - float(p["life"]) / float(p["max"]), 0.0, 1.0)
		var size := lerpf(float(p.get("size", 3.0)), float(p.get("size1", 0.0)), u)
		var a := lerpf(float(p.get("a0", 1.0)), float(p.get("a1", 0.0)), u)
		draw_circle(Vector2(float(p.get("x", 0.0)), float(p.get("y", 0.0))), maxf(0.8, size), _html_color(str(p.get("color", "#ffffff")), a))

func _apply_ik(pose: Dictionary) -> void:
	if not ik_on:
		return
	for c in data.get("ik", []):
		_apply_ik_one(pose, c)

func _apply_physics(pose: Dictionary, dt: float) -> void:
	if not physics_on:
		return
	var list: Array = data.get("chibi", {}).get("physics", [])
	for i in range(list.size()):
		_apply_physics_one(pose, dt, list[i], i)

func _apply_physics_one(pose: Dictionary, dt: float, src, i: int) -> void:
	if not physics_on or typeof(src) != TYPE_DICTIONARY:
		return
	var list: Array = data.get("chibi", {}).get("physics", [])
	var g = data.get("chibi", {}).get("physGlobal", {})
	while _phys.size() < list.size():
		_phys.append({})
	if i < 0 or i >= _phys.size():
		return
	var bone := str(src.get("bone", ""))
	if bone == "":
		return
	var p: Dictionary = _phys[i]
	var fk := _world_of(bone, pose, {})
	if not p.get("init", false):
		p["ux"] = float(fk.get("x", 0.0))
		p["uy"] = float(fk.get("y", 0.0))
		p["xOffset"] = 0.0
		p["yOffset"] = 0.0
		p["rotateOffset"] = 0.0
		p["xVelocity"] = 0.0
		p["yVelocity"] = 0.0
		p["rotateVelocity"] = 0.0
		p["remaining"] = 0.0
		p["init"] = true
	var mix := float(src.get("mix", 1.0))
	if bool(src.get("mixGlobal", false)) and typeof(g) == TYPE_DICTIONARY:
		mix = float(g.get("mix", mix))
	var inertia := float(src.get("inertia", 0.5))
	var strength := float(src.get("strength", 20.0))
	var damping := clampf(float(src.get("damping", 0.5)), 0.0, 0.98)
	var mass := maxf(0.05, float(src.get("mass", 1.0)))
	var wind := float(src.get("wind", 0.0))
	var gravity := -float(src.get("gravity", 0.0))
	dt = maxf(0.0, dt)
	var step := 1.0 / maxf(1.0, float(src.get("fps", 60)))
	var lim := maxf(0.0, float(src.get("limit", 5000.0))) * dt
	if float(src.get("x", 1.0)) > 0.0:
		p["xOffset"] = float(p["xOffset"]) + clampf((float(p["ux"]) - float(fk.get("x", 0.0))) * inertia, -lim, lim)
		p["ux"] = float(fk.get("x", 0.0))
	if float(src.get("y", 1.0)) > 0.0:
		p["yOffset"] = float(p["yOffset"]) + clampf((float(p["uy"]) - float(fk.get("y", 0.0))) * inertia, -lim, lim)
		p["uy"] = float(fk.get("y", 0.0))
	p["remaining"] = float(p.get("remaining", 0.0)) + dt
	var damp := pow(damping, 60.0 * step)
	var m := (1.0 / mass) * step
	while float(p["remaining"]) >= step:
		if float(src.get("x", 1.0)) > 0.0:
			p["xVelocity"] = float(p["xVelocity"]) + (wind - float(p["xOffset"]) * strength) * m
			p["xOffset"] = float(p["xOffset"]) + float(p["xVelocity"]) * step
			p["xVelocity"] = float(p["xVelocity"]) * damp
		if float(src.get("y", 1.0)) > 0.0:
			p["yVelocity"] = float(p["yVelocity"]) + (gravity - float(p["yOffset"]) * strength) * m
			p["yOffset"] = float(p["yOffset"]) + float(p["yVelocity"]) * step
			p["yVelocity"] = float(p["yVelocity"]) * damp
		if float(src.get("rotate", 1.0)) > 0.0:
			p["rotateVelocity"] = float(p["rotateVelocity"]) - float(p["rotateOffset"]) * strength * m
			p["rotateOffset"] = float(p["rotateOffset"]) + float(p["rotateVelocity"]) * step
			p["rotateVelocity"] = float(p["rotateVelocity"]) * damp
		p["remaining"] = float(p["remaining"]) - step
	_phys[i] = p
	_set_world_pos(bone, pose, float(fk.get("x", 0.0)) + float(p["xOffset"]) * mix * float(src.get("x", 1.0)), float(fk.get("y", 0.0)) + float(p["yOffset"]) * mix * float(src.get("y", 1.0)))
	_set_world_rot(bone, pose, float(fk.get("rot", 0.0)) + float(p["rotateOffset"]) * mix * float(src.get("rotate", 1.0)))

func _state_visual() -> Dictionary:
	var pose := _sample_anim(_anim, _time)
	if not _sm_mix.is_empty() and float(_sm_mix.get("dur", 0.0)) > 0.0:
		var from_pose: Dictionary = _sm_mix.get("from_pose", {})
		if from_pose.is_empty():
			from_pose = _sample_anim(str(_sm_mix.get("from_anim", "")), float(_sm_mix.get("from_time", 0.0)))
		var u := clampf(float(_sm_mix.get("t", 0.0)) / float(_sm_mix["dur"]), 0.0, 1.0)
		pose = _blend_pose(from_pose, pose, u, [])
	return pose

func _solve_pose(dt: float) -> Dictionary:
	var pose := _sample_anim(_anim, _time)
	if not _sm_mix.is_empty() and float(_sm_mix.get("dur", 0.0)) > 0.0:
		var from_pose: Dictionary = _sm_mix.get("from_pose", {})
		if from_pose.is_empty():
			from_pose = _sample_anim(str(_sm_mix.get("from_anim", "")), float(_sm_mix.get("from_time", 0.0)))
		var u := clampf(float(_sm_mix.get("t", 0.0)) / float(_sm_mix["dur"]), 0.0, 1.0)
		pose = _blend_pose(from_pose, pose, u, [])
	for layer in _mix_layers(_anim):
		var other := _sample_anim(str(layer.get("name", "")), _time)
		pose = _blend_pose(pose, other, float(layer.get("amount", 0.5)), layer.get("bones", []))
	_add_param_pose(pose)
	_apply_constraints(pose, dt)
	return pose

# Parameters (chibi.params, docs/params.md). A form is an animation read at
# time 0; its change from rest is added with the weight for the value.
# set_parameter overrides the animation's parameter keys until cleared.
var _param_set := {}
var _param_dirty := false

func set_parameter(id: String, value: float) -> void:
	_param_set[id] = value
	_param_dirty = true

func clear_parameter(id: String = "") -> void:
	if id == "":
		_param_set.clear()
	else:
		_param_set.erase(id)
	_param_dirty = true

# Auto drive (chibi.paramDrive, animx.driveValues): a look target, a lip
# level and blinking feed parameters, like the web player. Order: set_parameter
# > drive > spring > keys. Look and eye axes ease at gaze.driveRate per second.
var _look_target = null
var _lip_level := -1.0
var _blink_force := -1.0
var _blink_t := -1.0
var _blink_wait := -1.0
var _blink_m := 0.0
var _blink_rng := RandomNumberGenerator.new()
var _drive := {}

## Look at a point in this node's local coordinates (like hit_names).
func set_look_target(local_pos: Vector2) -> void:
	_look_target = local_pos
	if not _playing:
		_param_dirty = true

func clear_look_target() -> void:
	_look_target = null
	if not _playing:
		_param_dirty = true

## Mouth level 0..1 for the lip parameter; a negative value clears it.
func set_lip_level(level: float) -> void:
	_lip_level = level
	if not _playing:
		_param_dirty = true

## Blink amount 0 (open)..1 (closed) instead of the idle blink; negative clears it.
func set_blink_level(level: float) -> void:
	_blink_force = level
	if not _playing:
		_param_dirty = true

func driven_parameters() -> Dictionary:
	return _drive.duplicate()

func _drive_map() -> Dictionary:
	var raw = data.get("chibi", {}).get("paramDrive", {})
	var out := {}
	if typeof(raw) != TYPE_DICTIONARY:
		return out
	for k in ["lookX", "lookY", "eyeX", "eyeY", "mouth", "blink"]:
		var id := str(raw.get(k, "")).strip_edges()
		if id != "" and not _param_raw(id).is_empty():
			out[k] = id
	return out

# Idle blink (chibi.idle.blink): wait minGap..maxGap s, close and open over
# blinkDur s (animx.blinkCurve), sometimes blink twice.
func _advance_blink(dt: float) -> void:
	var idle = data.get("chibi", {}).get("idle", {})
	_blink_m = 0.0
	if typeof(idle) != TYPE_DICTIONARY or not idle.get("blink", false):
		return
	var lo := float(idle.get("minGap", 2.2))
	var hi := float(idle.get("maxGap", 5.6))
	if _blink_wait < 0.0 and _blink_t < 0.0:
		_blink_wait = lo + _blink_rng.randf() * maxf(0.2, hi - lo)
	if _blink_t >= 0.0:
		_blink_t += dt
		var u := _blink_t / maxf(0.06, float(idle.get("blinkDur", 0.14)))
		if u >= 1.0:
			_blink_t = -1.0
			_blink_wait = 0.16 if _blink_rng.randf() < 0.14 else lo + _blink_rng.randf() * maxf(0.2, hi - lo)
		elif u < 0.28:
			_blink_m = u / 0.28
		elif u < 0.72:
			_blink_m = 1.0
		else:
			_blink_m = 1.0 - (u - 0.72) / 0.28
	else:
		_blink_wait -= dt
		if _blink_wait <= 0.0:
			_blink_t = 0.0

func _drive_axis(out: Dictionary, id: String, u: float) -> void:
	var p := _param_raw(id)
	if p.is_empty():
		return
	var lo := float(p.get("min", -1.0))
	var hi := float(p.get("max", 1.0))
	var def := float(p.get("def", 0.0))
	var v := def + u * (hi - def) if u >= 0.0 else def + u * (def - lo)
	out[id] = clampf(v, minf(lo, hi), maxf(lo, hi))

func _update_drive(dt: float) -> void:
	var drive := _drive_map()
	if drive.is_empty():
		_drive = {}
		return
	var g = data.get("chibi", {}).get("gaze", {})
	if typeof(g) != TYPE_DICTIONARY:
		g = {}
	var target := {}
	if _look_target != null:
		var head := str(g.get("head", "head"))
		if _bone_def(head).is_empty():
			head = "head"
		var pose := _pose if not _pose.is_empty() else _rest_pose()
		var w: Dictionary = _world_of(head, pose, {})
		var r := float(g.get("range", 300.0))
		if r <= 0.0:
			r = 300.0
		# Node coordinates are y-down; the data is y-up (up is positive, like AngleY).
		var ax := clampf((float(_look_target.x) - float(w.tx)) / r, -1.0, 1.0)
		var ay := clampf((-float(_look_target.y) - float(w.ty)) / r, -1.0, 1.0)
		for pair in [["lookX", ax], ["lookY", ay], ["eyeX", ax], ["eyeY", ay]]:
			if drive.has(pair[0]):
				_drive_axis(target, str(drive[pair[0]]), float(pair[1]))
	if drive.has("mouth") and _lip_level >= 0.0:
		var p := _param_raw(str(drive["mouth"]))
		var def := float(p.get("def", 0.0))
		target[str(drive["mouth"])] = def + clampf(_lip_level, 0.0, 1.0) * (float(p.get("max", 1.0)) - def)
	var blink := _blink_force if _blink_force >= 0.0 else _blink_m
	var idle = data.get("chibi", {}).get("idle", {})
	if drive.has("blink") and (_blink_force >= 0.0 or (typeof(idle) == TYPE_DICTIONARY and idle.get("blink", false))):
		var p := _param_raw(str(drive["blink"]))
		var def := float(p.get("def", 0.0))
		target[str(drive["blink"])] = def - clampf(blink, 0.0, 1.0) * (def - float(p.get("min", -1.0)))
	var slow := {}
	for k in ["lookX", "lookY", "eyeX", "eyeY"]:
		if drive.has(k):
			slow[str(drive[k])] = true
	var rate := float(g.get("driveRate", 12.0))
	if rate <= 0.0:
		rate = 12.0
	var next := {}
	for id in target:
		var v := float(target[id])
		if slow.has(id) and dt > 0.0 and _drive.has(id):
			var prev := float(_drive[id])
			v = prev + (v - prev) * (1.0 - exp(-rate * dt))
		next[id] = v
	_drive = next

func parameter_ids() -> Array:
	var out: Array = []
	for raw in data.get("chibi", {}).get("params", []):
		if typeof(raw) == TYPE_DICTIONARY:
			out.append(str(raw.get("id", "")))
	return out

func get_parameter(id: String) -> float:
	for raw in data.get("chibi", {}).get("params", []):
		if typeof(raw) == TYPE_DICTIONARY and str(raw.get("id", "")) == id:
			return _param_value(raw)
	return 0.0

func _param_value(raw: Dictionary) -> float:
	var id := str(raw.get("id", ""))
	if not _param_set.has(id) and _drive.has(id):
		return float(_drive[id])
	if not _param_set.has(id) and _springs_on():
		if _springs.is_empty():
			_spring_reset()
		if _springs.has(id):
			var st: Dictionary = _springs[id]
			var x := 0.0
			if st.has("u"):
				x = float(raw.get("def", 0.0)) + float(st["cfg"].get("scale", 1.0)) * (float(st["y"]) - float(st["u"]))
			else:
				x = float(st["x"])
			return clampf(x, minf(float(raw.get("min", -1.0)), float(raw.get("max", 1.0))), maxf(float(raw.get("min", -1.0)), float(raw.get("max", 1.0))))
	return _param_base(raw, _time)

# Parameter springs (chibi.paramSprings): 60 Hz steps on the animation
# clock; play_anim and seek simulate again from time 0, like the editor.
var _springs := {}

func _springs_on() -> bool:
	var list = data.get("chibi", {}).get("paramSprings", [])
	return typeof(list) == TYPE_ARRAY and not list.is_empty()

func _param_raw(id: String) -> Dictionary:
	for raw in data.get("chibi", {}).get("params", []):
		if typeof(raw) == TYPE_DICTIONARY and str(raw.get("id", "")) == id:
			return raw
	return {}

# Bone springs (animx.boneSpringStep): a point y chases the bone's world
# x, y or angle from the animation's own keys; the output is
# def + scale * (y - u), so it swings when the bone moves and settles.
func _spring_bone_at(cfg: Dictionary, seconds: float) -> float:
	var src := _spring_pose_at(seconds) if str(cfg.get("source", "")) == "pose" else _sample_anim(_anim, seconds)
	var w: Dictionary = _world_of(str(cfg.get("bone", "")), src, {})
	var ch := str(cfg.get("channel", "rot"))
	if ch == "x":
		return float(w.get("tx", 0.0))
	if ch == "y":
		return float(w.get("ty", 0.0))
	return rad_to_deg(atan2(float(w.get("b", 0.0)), float(w.get("a", 1.0))))

func _spring_bone_step(st: Dictionary, u: float, cfg: Dictionary) -> void:
	if str(cfg.get("channel", "rot")) == "rot":
		u = float(st["u"]) + fposmod(u - float(st["u"]) + 180.0, 360.0) - 180.0
	var h := 1.0 / 60.0
	var a := float(cfg.get("stiffness", 60.0)) * (u - float(st["y"])) - float(cfg.get("damping", 8.0)) * float(st["v"])
	st["v"] = float(st["v"]) + a * h
	st["y"] = float(st["y"]) + float(st["v"]) * h
	st["u"] = u

func _spring_target(cfg: Dictionary, seconds: float) -> float:
	var inp := _param_raw(str(cfg.get("input", "")))
	var outp := _param_raw(str(cfg.get("output", "")))
	return float(outp.get("def", 0.0)) + float(cfg.get("scale", 1.0)) * (_param_base(inp, seconds) - float(inp.get("def", 0.0)))

func _spring_step(st: Dictionary, target: float, cfg: Dictionary) -> void:
	var h := 1.0 / 60.0
	var a := float(cfg.get("stiffness", 60.0)) * (target - float(st["x"])) - float(cfg.get("damping", 8.0)) * float(st["v"])
	st["v"] = float(st["v"]) + a * h
	st["x"] = float(st["x"]) + float(st["v"]) * h

# Every spring steps together (animx.springSystem): all inputs are read with
# the current outputs, then all states advance. While the start states are
# made the outputs read as their defaults (placeholder states).
func _spring_reset() -> void:
	_springs = {}
	var want := int(floor(maxf(0.0, _time) * 60.0 + 0.000001))
	var rows: Array = []
	for cfg in data.get("chibi", {}).get("paramSprings", []):
		if typeof(cfg) != TYPE_DICTIONARY:
			continue
		var out_raw := _param_raw(str(cfg.get("output", "")))
		if out_raw.is_empty():
			continue
		var st := {}
		if str(cfg.get("bone", "")) != "":
			if not _rest_pose().has(str(cfg.get("bone", ""))):
				continue
			st = {"y": 0.0, "u": 0.0, "v": 0.0, "n": 0, "cfg": cfg}
		else:
			if _param_raw(str(cfg.get("input", ""))).is_empty():
				continue
			st = {"x": float(out_raw.get("def", 0.0)), "v": 0.0, "n": 0, "cfg": cfg}
		_springs[str(cfg.get("output", ""))] = st
		rows.append(st)
	var starts: Array = []
	for st in rows:
		starts.append(_spring_bone_at(st["cfg"], 0.0) if st.has("u") else _spring_target(st["cfg"], 0.0))
	for i in range(rows.size()):
		var st: Dictionary = rows[i]
		if st.has("u"):
			st["y"] = float(starts[i])
			st["u"] = float(starts[i])
		else:
			st["x"] = float(starts[i])
	_spring_step_to(want)

func _spring_advance() -> void:
	if not _springs_on():
		return
	if _springs.is_empty():
		_spring_reset()
		return
	_spring_step_to(int(floor(maxf(0.0, _time) * 60.0 + 0.000001)))

func _spring_step_to(want: int) -> void:
	var list: Array = _springs.values()
	if list.is_empty():
		return
	var n := want
	for st in list:
		if want < int(st["n"]):
			st["n"] = want
		n = mini(n, int(st["n"]))
	while n < want:
		n += 1
		var ins: Array = []
		for st in list:
			if int(st["n"]) >= n:
				ins.append(0.0)
			elif st.has("u"):
				ins.append(_spring_bone_at(st["cfg"], float(n) / 60.0))
			else:
				ins.append(_spring_target(st["cfg"], float(n) / 60.0))
		for i in range(list.size()):
			var st: Dictionary = list[i]
			if int(st["n"]) >= n:
				continue
			if st.has("u"):
				_spring_bone_step(st, float(ins[i]), st["cfg"])
			else:
				_spring_step(st, float(ins[i]), st["cfg"])
			st["n"] = n

# A "pose" bone spring's input pose at seconds on the animation clock: keys,
# mix layers, parameter forms (spring outputs are their states, one step
# behind) and constraints without physics.
func _spring_pose_at(seconds: float) -> Dictionary:
	var keep := _time
	_time = seconds
	var pose := _sample_anim(_anim, seconds)
	for layer in _mix_layers(_anim):
		pose = _blend_pose(pose, _sample_anim(str(layer.get("name", "")), seconds), float(layer.get("amount", 0.5)), layer.get("bones", []))
	_add_param_pose(pose)
	for step in _constraint_steps():
		if typeof(step) != TYPE_DICTIONARY:
			continue
		var typ := str(step.get("type", ""))
		if typ == "IK" and ik_on:
			_apply_ik_one(pose, step.get("ik", {}))
		elif typ == "Transform":
			_apply_transform_one(pose, step.get("tf", {}), int(step.get("index", 0)))
		elif typ == "Path":
			_apply_path_one(pose, step.get("path", {}), int(step.get("index", 0)))
	_time = keep
	return pose

func _param_base(raw: Dictionary, seconds: float) -> float:
	var id := str(raw.get("id", ""))
	var lo := float(raw.get("min", -1.0))
	var hi := float(raw.get("max", 1.0))
	var v := float(raw.get("def", 0.0))
	if _param_set.has(id):
		v = float(_param_set[id])
	else:
		var rows = data.get("chibi", {}).get("paramClips", {}).get(_anim, {})
		if typeof(rows) == TYPE_DICTIONARY and not rows.is_empty():
			var frame := seconds * maxf(1.0, float(data.get("fps", 30)))
			var keys: Array = []
			for f in rows:
				if typeof(rows[f]) == TYPE_DICTIONARY and rows[f].has(id):
					keys.append(float(f))
			keys.sort()
			if not keys.is_empty():
				var at := func(k: float) -> float:
					for f in rows:
						if is_equal_approx(float(f), k):
							return float(rows[f][id])
					return 0.0
				if frame <= keys[0]:
					v = at.call(keys[0])
				elif frame >= keys[keys.size() - 1]:
					v = at.call(keys[keys.size() - 1])
				else:
					for i in range(keys.size() - 1):
						if frame >= keys[i] and frame <= keys[i + 1]:
							var u := (frame - float(keys[i])) / maxf(1e-6, float(keys[i + 1]) - float(keys[i]))
							v = lerpf(at.call(keys[i]), at.call(keys[i + 1]), u)
							break
		var chibi: Dictionary = data.get("chibi", {})
		var active := str(chibi.get("exprActive", ""))
		if active != "":
			for e in chibi.get("expressions", []):
				if typeof(e) == TYPE_DICTIONARY and str(e.get("name", "")) == active:
					var ps = e.get("params", {})
					if typeof(ps) == TYPE_DICTIONARY and ps.has(id):
						v += (float(ps[id]) - v) * float(chibi.get("exprMix", 1.0))
	return clampf(v, minf(lo, hi), maxf(lo, hi))

func _param_weights(raw: Dictionary, v: float) -> Array:
	var forms: Array = []
	var def := float(raw.get("def", 0.0))
	var has_def := false
	for f in raw.get("forms", []):
		if typeof(f) != TYPE_DICTIONARY:
			continue
		forms.append([float(f.get("value", 0.0)), str(f.get("anim", ""))])
		if is_equal_approx(float(f.get("value", 0.0)), def):
			has_def = true
	if forms.is_empty():
		return []
	if not has_def:
		forms.append([def, ""])
	forms.sort_custom(func(a, b): return float(a[0]) < float(b[0]))
	var x := clampf(v, float(forms[0][0]), float(forms[forms.size() - 1][0]))
	for i in range(forms.size() - 1):
		var a = forms[i]
		var b = forms[i + 1]
		if x >= float(a[0]) and x <= float(b[0]):
			var u := (x - float(a[0])) / maxf(1e-9, float(b[0]) - float(a[0]))
			var out: Array = []
			if str(a[1]) != "" and 1.0 - u > 1e-6:
				out.append([str(a[1]), 1.0 - u])
			if str(b[1]) != "" and u > 1e-6:
				out.append([str(b[1]), u])
			return out
	return [[str(forms[0][1]), 1.0]] if str(forms[0][1]) != "" else []

func _param_forms() -> Array:
	var out: Array = []
	var anims: Dictionary = data.get("animations", {})
	for raw in data.get("chibi", {}).get("params", []):
		if typeof(raw) != TYPE_DICTIONARY:
			continue
		for row in _param_weights(raw, _param_value(raw)):
			if anims.has(str(row[0])):
				out.append(row)
	for g in data.get("chibi", {}).get("paramGrids", []):
		if typeof(g) != TYPE_DICTIONARY:
			continue
		var axes := _grid_axes(g)
		var vals: Array = []
		for a in axes:
			var raw := _param_raw(str(a[0]))
			if raw.is_empty():
				vals = []
				break
			vals.append(_param_value(raw))
		if vals.size() < 2:
			continue
		for row in _grid_weights(g, vals):
			if anims.has(str(row[0])):
				out.append(row)
	return out

# Parameter grids (animx.gridWeights): the 2^n corners of the cell around
# the values blend multilinearly; an empty crossing adds nothing. Two-axis
# grids are saved as x / y / xs / ys, three or more as axes [{ p, vs }].
func _grid_axes(g: Dictionary) -> Array:
	var out: Array = []
	var axes = g.get("axes", null)
	if typeof(axes) == TYPE_ARRAY:
		for a in axes:
			if typeof(a) == TYPE_DICTIONARY:
				out.append([str(a.get("p", "")), a.get("vs", [])])
	else:
		out.append([str(g.get("x", "")), g.get("xs", [])])
		out.append([str(g.get("y", "")), g.get("ys", [])])
	return out

func _grid_bracket(list: Array, v: float) -> Array:
	var x := clampf(v, float(list[0]), float(list[list.size() - 1]))
	for i in range(list.size() - 1):
		if x <= float(list[i + 1]):
			var span := float(list[i + 1]) - float(list[i])
			return [i, (x - float(list[i])) / span if span != 0.0 else 0.0]
	return [list.size() - 2, 1.0]

func _grid_weights(g: Dictionary, vals: Array) -> Array:
	var axes := _grid_axes(g)
	if axes.size() < 2 or axes.size() != vals.size():
		return []
	var br: Array = []
	for k in range(axes.size()):
		var vs = axes[k][1]
		if typeof(vs) != TYPE_ARRAY or vs.size() < 2:
			return []
		br.append(_grid_bracket(vs, float(vals[k])))
	var cells = g.get("cells", {})
	var out: Array = []
	for mask in range(1 << br.size()):
		var w := 1.0
		var parts: PackedStringArray = []
		for k in range(br.size()):
			var hi := (mask >> k) & 1
			var u := float(br[k][1])
			w *= u if hi == 1 else 1.0 - u
			parts.append(str(int(br[k][0]) + hi))
		var key := ",".join(parts)
		if typeof(cells) == TYPE_DICTIONARY and cells.has(key) and w > 1e-9:
			out.append([str(cells[key]), w])
	return out

func _add_param_pose(pose: Dictionary) -> void:
	var forms := _param_forms()
	if forms.is_empty():
		return
	var rest := _rest_pose()
	for row in forms:
		var w := float(row[1])
		var fp := _sample_anim(str(row[0]), 0.0)
		for id in fp:
			if not rest.has(id) or not pose.has(id):
				continue
			var g: Dictionary = fp[id]
			var r: Dictionary = rest[id]
			var p: Dictionary = pose[id]
			for k in ["x", "y", "rot", "sx", "sy", "shear"]:
				p[k] = float(p.get(k, 0.0)) + w * (float(g.get(k, 0.0)) - float(r.get(k, 0.0)))

func _add_param_deform(def: Dictionary, slot: String) -> Dictionary:
	for row in _param_forms():
		var d := _sample_deform(str(row[0]), 0.0, slot)
		for vi in d:
			def[vi] = (def.get(vi, Vector2.ZERO) as Vector2) + (d[vi] as Vector2) * float(row[1])
	return def

# Parameter forms on slots (animx.addFormSlot): alpha, colour and the dark
# colour add w * (form - setup); the heaviest form keying an attachment or
# visibility switches to it when its weight is at least 0.5.
var _form_attached := {}
var _form_shown := {}

func _apply_param_slots() -> void:
	var best := {}
	var best_vis := {}
	var darks := {}
	for row in _param_forms():
		var w := float(row[1])
		var slots = slot_keys.get(str(row[0]), {})
		if typeof(slots) != TYPE_DICTIONARY:
			continue
		for id in slots:
			var sk = slots[id]
			if typeof(sk) != TYPE_DICTIONARY:
				continue
			var keys = sk.get("color", [])
			if typeof(keys) == TYPE_ARRAY and not keys.is_empty():
				var c: Array = _sample_rgba(keys, 0.0)
				var item := _slot_visual(str(id))
				if item != null:
					var base: Color = _base_modulate.get(str(id), Color.WHITE)
					var col := item.modulate
					col.r = clampf(col.r + w * (float(c[0]) - base.r), 0.0, 1.0)
					col.g = clampf(col.g + w * (float(c[1]) - base.g), 0.0, 1.0)
					col.b = clampf(col.b + w * (float(c[2]) - base.b), 0.0, 1.0)
					col.a = clampf(col.a + w * (float(c[3]) - base.a), 0.0, 1.0)
					_set_slot_modulate(str(id), col)
			var dk = sk.get("dark", [])
			if typeof(dk) == TYPE_ARRAY and not dk.is_empty() and _dark_base.has(str(id)):
				var d: Array = _sample_rgb(dk, 0.0)
				var d0: Color = _dark_base[str(id)]
				var dc: Color = darks.get(str(id), _dark_now.get(str(id), d0))
				dc.r = clampf(dc.r + w * (float(d[0]) - d0.r), 0.0, 1.0)
				dc.g = clampf(dc.g + w * (float(d[1]) - d0.g), 0.0, 1.0)
				dc.b = clampf(dc.b + w * (float(d[2]) - d0.b), 0.0, 1.0)
				darks[str(id)] = dc
			var vk = sk.get("vis", [])
			if typeof(vk) == TYPE_ARRAY and not vk.is_empty() and typeof(vk[0]) == TYPE_ARRAY and vk[0].size() >= 2 and float(vk[0][0]) <= 0.000001:
				if not best_vis.has(id) or w > float(best_vis[id][0]):
					best_vis[id] = [w, float(vk[0][1]) > 0.5]
			var ak = sk.get("attach", [])
			if typeof(ak) == TYPE_ARRAY and not ak.is_empty() and typeof(ak[0]) == TYPE_ARRAY and ak[0].size() >= 2 and float(ak[0][0]) <= 0.000001:
				if not best.has(id) or w > float(best[id][0]):
					best[id] = [w, str(ak[0][1])]
	var now := {}
	for id in best:
		if float(best[id][0]) >= 0.5 - 0.000000001:
			_apply_attach(str(id), str(best[id][1]))
			now[str(id)] = true
	# A slot a form switched last time goes back when no form holds it now
	# (the animation's own attachment keys were applied this frame already).
	var keyed = slot_keys.get(_anim, {})
	for id in _form_attached:
		if now.has(id):
			continue
		var row = keyed.get(id, {}) if typeof(keyed) == TYPE_DICTIONARY else {}
		if typeof(row) == TYPE_DICTIONARY and row.has("attach"):
			continue
		_apply_attach(str(id), str(_base_attach.get(str(id), str(id))))
	_form_attached = now
	for id in darks:
		_set_slot_dark(str(id), darks[id])
	var shown := {}
	for id in best_vis:
		if float(best_vis[id][0]) >= 0.5 - 0.000000001:
			var n := find_child(str(id), true, false)
			if n is CanvasItem:
				n.visible = bool(best_vis[id][1])
				_sync_view(n)
			shown[str(id)] = true
	for id in _form_shown:
		if shown.has(id):
			continue
		var row = keyed.get(id, {}) if typeof(keyed) == TYPE_DICTIONARY else {}
		if typeof(row) == TYPE_DICTIONARY and row.has("vis"):
			continue
		var n := find_child(str(id), true, false)
		if n is CanvasItem:
			n.visible = bool(_base_visible.get(str(id), true))
			_sync_view(n)
	_form_shown = shown

func _write_pose(pose: Dictionary) -> void:
	_pose = pose
	var cache := {}
	var base := global_transform
	for b in data.get("bones", []):
		if typeof(b) != TYPE_DICTIONARY:
			continue
		var id := str(b.get("name", ""))
		var n: Node2D = bone_nodes.get(id)
		if n == null:
			continue
		var w: Dictionary = _world_of(id, pose, cache)
		var local := Transform2D(
			Vector2(float(w.get("a", 1.0)), float(w.get("b", 0.0))),
			Vector2(float(w.get("c", 0.0)), float(w.get("d", 1.0))),
			Vector2(float(w.get("tx", 0.0)), float(w.get("ty", 0.0))))
		n.global_transform = base * local
	_place_own_angle()

# Image slots with inheritRot false (eyes by default) keep their own angle:
# placed through the bone, they take only the bone's world scale, as in the
# editor. The baked quad is o + R(ar) v in the bone; it becomes
# B o + R(ar) S v, S the bone's scale (sign in y).
var _own_base := {}

func _place_own_angle() -> void:
	var meshes: Dictionary = data.get("meshes", {})
	var inv := global_transform.affine_inverse()
	for s in data.get("slots", []):
		if typeof(s) != TYPE_DICTIONARY or bool(s.get("inheritRot", true)):
			continue
		var id := str(s.get("id", ""))
		if meshes.has(id):
			continue
		var bone: Node2D = bone_nodes.get(str(s.get("bone", "")))
		if bone == null:
			continue
		var poly := bone.get_node_or_null(NodePath(id)) as Node2D
		var view := bone.get_node_or_null(NodePath(id + "_view")) as Node2D
		if poly == null and view == null:
			continue
		if not _own_base.has(id):
			_own_base[id] = [poly.transform if poly else Transform2D.IDENTITY, view.transform if view else Transform2D.IDENTITY]
		var b := inv * bone.global_transform
		var bsx := b.x.length()
		var bsy := b.determinant() / bsx if bsx > 0.00000001 else 1.0
		# Its point is where _place_slot_box put it: the expression's offset on top.
		var ex := _expr_place(id, float(s.get("ax", 0.0)), float(s.get("ay", 0.0)), 1.0, 1.0)
		var o := Vector2(float(ex[0]), -float(ex[1]))
		var ar := -deg_to_rad(float(s.get("arot", 0.0)))
		var want := Transform2D(0.0, b * o) * Transform2D(ar, Vector2.ZERO) 			* Transform2D(Vector2(bsx, 0.0), Vector2(0.0, bsy), Vector2.ZERO) 			* Transform2D(-ar, Vector2.ZERO) * Transform2D(0.0, -o)
		var fix := b.affine_inverse() * want
		if poly:
			poly.transform = fix * _own_base[id][0]
		if view:
			view.transform = fix * _own_base[id][1]
