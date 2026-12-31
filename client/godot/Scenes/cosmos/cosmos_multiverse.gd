extends "res://Scenes/cosmos/cosmos_layer.gd"
## #689: os universos como bolhas, no lugar que o servidor diz, com as linhas de parentesco e a incursão em curso.

const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const Scale := preload("res://Scenes/cosmos/cosmos_scale.gd")
const Model := preload("res://Scenes/cosmos/cosmos_model.gd")
const BUBBLE := preload("res://shaders/cosmos/bubble.gdshader")
const LINK := preload("res://shaders/cosmos/link.gdshader")
const BEND := 24 ## pontos por linha

var data
var seen := {} ## universo -> {at, px, depth, show}
var chosen := ""
var _bubbles: GeometryInstance3D
var _links: GeometryInstance3D
var _key := ""
var _disk: Texture2D


func build(p_data, disk: Texture2D) -> void:
	data = p_data
	_disk = disk


## Família de cor: o ramo herda a do pai, um passo ao lado; quem não tem pai abre uma família, no matiz mais longe das anteriores (volta
## repartida pela razão áurea, na ordem da rota): dois universos sem parentesco nunca saem da mesma cor.
func tint_of(id: String, depth := 0) -> Color:
	var known: Array = data.universes.map(func(u): return u.id)
	var roots := 0
	for u in data.universes:
		var root: bool = not known.has(u.parent) or depth >= 12
		if u.id == id:
			if root:
				return Color.from_hsv(fposmod(0.56 + roots * 0.381966, 1.0), 0.62, 1.0)
			var from := tint_of(u.parent, depth + 1)
			return Color.from_hsv(fposmod(from.h + lerpf(-0.055, 0.055, M.seed01(id)), 1.0), clampf(from.s * 0.92, 0.3, 0.8), 1.0)
		if root:
			roots += 1
	return Color(0.5, 0.7, 1.0)


func _build(model) -> void:
	for node in parts:
		node.queue_free()
	parts.clear()
	var ids: Array = model.universe_at.keys()
	var multi := crowd(quad(), ids.size(), true, true)
	for i in ids.size():
		multi.set_instance_transform(i, Transform3D(Basis.IDENTITY, M.to3(model.universe_at[ids[i]], 1.0 / Model.BUBBLE)))
		multi.set_instance_color(i, tint_of(ids[i]).srgb_to_linear())
	_bubbles = part(multi, BUBBLE, -40)
	put(_bubbles, {"disk_tex": _disk})
	var lines: Array = []
	for u in data.universes:
		if u.parent != "" and model.universe_at.has(u.parent):
			lines.append(_line(model, u.parent, u.id, 0.0, tint_of(u.id).lerp(Color.WHITE, 0.25)))
		elif u.id != data.universe.id:
			lines.append(_line(model, data.universe.id, u.id, 1.0, Color(0.55, 0.62, 0.85)))
	for i in data.incursions:
		if model.universe_at.has(i.a) and model.universe_at.has(i.b):
			lines.append(_line(model, i.a, i.b, 2.0, Color(1.0, 0.3, 0.6)))
	_links = part(ribbon(lines), LINK, -50) if not lines.is_empty() else null


## Arco de borda a borda, um pouco levantado: as linhas não passam por dentro das bolhas nem se confundem.
func _line(model, from: String, to: String, tag: float, color: Color) -> Dictionary:
	var a := M.to3(model.universe_at[from], 1.0 / Model.BUBBLE)
	var b := M.to3(model.universe_at[to], 1.0 / Model.BUBBLE)
	var way := (b - a).normalized()
	a += way * 1.02
	b -= way * 1.02
	var lift := way.cross(Vector3(0.3, 0.2, 1.0)).normalized() * a.distance_to(b) * (0.10 if tag < 1.5 else 0.0)
	var points := PackedVector3Array()
	for i in BEND + 1:
		var t := float(i) / BEND
		points.append(a.lerp(b, t) + lift * 4.0 * t * (1.0 - t))
	return {"points": points, "color": color.srgb_to_linear(), "tag": tag}


func update(model, camera, screen: Vector2, clock: float) -> void:
	seen.clear()
	var u: float = camera.level
	var here := smoothstep(3.14, 3.55, u)
	if here <= 0.003:
		for node in parts:
			node.visible = false
		return
	var key := "%d/%s/%.4f" % [data.revision, model.universe_id, model.mix]
	if key != _key or parts.is_empty():
		_key = key
		_build(model)
	var centre: Vector3 = camera.seen(model.multiverse_center())
	var unit: float = Model.BUBBLE * camera.unit
	if appear(_bubbles, here):
		put(_bubbles, {"centre_at": centre, "unit": unit, "clock": clock, "view_axes": camera.basis, "home_axes": model.galaxy_basis, "settled": Scale.settled(u),
			"home_disk": Scale.disk_in_bubble(u, data.universe.galaxy.radius / Model.BUBBLE), "home_inner": 1.0 - Scale.whole_galaxy(u) if u < 3.6 else 1.0})
		var ids: Array = model.universe_at.keys()
		for i in ids.size():
			var steady := 1.0
			var fight := 0.0
			for item in data.universes:
				if item.id == ids[i]:
					steady = item.stability
			for item in data.incursions:
				if item.a == ids[i] or item.b == ids[i]:
					fight = maxf(fight, 0.35 + 0.65 * item.progress)
			var mark := (2.0 if ids[i] == chosen else (1.0 if ids[i] == data.universe.id else 0.0)) + (4.0 if ids[i] == data.universe.id else 0.0)
			_bubbles.multimesh.set_instance_custom_data(i, Color(M.seed01(ids[i], 7), steady, mark, fight))
			var spot: Vector3 = centre + M.to3(model.universe_at[ids[i]], camera.unit)
			var local: Vector3 = spot * camera.basis
			if local.z < -1e-6:
				var k := screen.y * 0.5 / tan(deg_to_rad(camera.fov) * 0.5) / -local.z
				seen[ids[i]] = {"at": screen * 0.5 + Vector2(local.x, -local.y) * k, "px": unit * k, "depth": -local.z, "show": here}
	if _links != null and appear(_links, smoothstep(3.35, 3.75, u)):
		put(_links, {"centre_at": centre, "unit": unit, "clock": clock, "screen": screen})
