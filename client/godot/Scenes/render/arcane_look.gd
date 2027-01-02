extends RefCounted
## #1371: o mundo mágico no jogo: quais tipos de prédio são castelo, loja torta, cofre... (`Presentation.places`) e a casca de cada um (`arcane_halls.gd`), feita fora do fio
## principal e guardada. O prédio comum fica de pé até a casca chegar. Duas malhas por prédio de perto (pedra e vidro aceso) e duas, bem mais leves, de longe.

const Halls := preload("res://Scenes/render/arcane_halls.gd")
const Forms := preload("res://Scenes/render/arcane_forms.gd")
const Water := preload("res://Scenes/render/arcane_water.gd")
const Solid := preload("res://Scenes/render/solid_material.gd")
const Merge := preload("res://Scenes/render/building_mesh.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")
const Grid := preload("res://Scenes/grid.gd")
const Cost := preload("res://Contract/frame_cost.gd")

const NEAR := 70.0 ## unidades: daqui em diante, a malha de longe
const KEPT := 64 ## cascas guardadas: o prédio redesenhado (dono novo, placa) não a refaz
const NAME := "RoofArcane" ## começa por "Roof": some com o telhado quando o corpo entra, e a câmera o recorta como telhado

static var places: Dictionary = {} ## tipo do prédio -> {kind, sign, fall}
static var _made: Dictionary = {} ## chave do desenho -> [perto, longe] (malhas) e os volumes
static var _waiting: Dictionary = {} ## chave -> prédios que a esperam
static var _tasks: Dictionary = {} ## chave -> tarefa em curso
static var _glass: StandardMaterial3D


## O que o mundo diz dos lugares. Devolve verdadeiro se mudou (os prédios já de pé se redesenham).
static func learn(raw: Variant) -> bool:
	var block: Variant = raw.get("presentation", raw) if raw is Dictionary else null
	var found := {}
	var list: Variant = block.get("places") if block is Dictionary else null
	for place: Variant in (list if list is Array else []):
		if place is Dictionary and place.get("kind") is String:
			var fall: Variant = place.get("fall")
			found[int(place.get("type", 0))] = {"kind": String(place.kind), "sign": str(place.get("sign", "")), "fall": Vector2i(int(fall[0]), int(fall[1])) if fall is Array and fall.size() == 2 else null}
	if found == places:
		return false
	places = found
	return true


static func has(info: Dictionary) -> bool:
	return places.has(int(info.get("type", -1))) and not info.footprint.is_empty()


static func _seed_of(info: Dictionary) -> int:
	return absi(hash([int(info.id), info.cell])) % 100003


## O prédio recém-montado perde o telhado, a chaminé e os enfeites de sempre, e a parede ganha a pedra da casca. Antes de as peças se juntarem.
static func strip(root: Node3D, info: Dictionary) -> Node3D:
	if not has(info):
		return root
	var kind: String = places[int(info.type)].kind
	var skin := Solid.of(Halls.wall_of(kind, _seed_of(info)), Detail.ROCK if kind == "prison" else Detail.STONE if kind in ["castle", "council", "station"] else Detail.PLASTER)
	for child in root.get_children():
		var part := String(child.get_meta("part", child.name))
		if part.begins_with("Roof") or part == "Chimney" or child.name == &"Dress":
			root.remove_child(child)
			child.free()
		elif child is MeshInstance3D and child.mesh is BoxMesh and part != "Door" and not part.begins_with("Window") and part != "Trim" and child.mesh.size.y > 0.5:
			child.material_override = skin
	root.set_meta("props", [])
	root.set_meta("chimneys", PackedVector3Array())
	return root


## A casca que este prédio pede (`Halls.fit`) e onde ela fica: a planta em células, o meio da porta e o lado para onde ela abre. #1600: a cidade vista de longe pede a mesma.
static func want_of(info: Dictionary, plan: Rect2, door: Vector3, out: Vector3, level := 0.0) -> Dictionary:
	var place: Dictionary = places[int(info.type)]
	var turn := Basis(Vector3.UP, atan2(out.x, out.z)) # a fachada da casca olha para onde a porta abre
	var middle := Vector3(plan.get_center().x, level, plan.get_center().y)
	var across := absf(out.x) > 0.5
	var at := door if door.is_finite() else middle
	var fall := 0.0
	if place.fall != null:
		fall = signf((turn.inverse() * (Grid.flat(place.fall) - middle)).x)
	return {"home": Transform3D(turn.scaled(Vector3.ONE / Grid.cell_meters), middle), "fit": {"kind": place.kind, "sign": place.sign, "seed": _seed_of(info),
		"wide": (plan.size.y if across else plan.size.x) * Grid.cell_meters, "deep": (plan.size.x if across else plan.size.y) * Grid.cell_meters,
		"high": int(info.floors) * Grid.floor_meters, "door": (turn.inverse() * (at - middle)).x * Grid.cell_meters, "fall": fall}}


## Pede a casca deste prédio; ela entra quando estiver pronta.
static func dress(node: Node3D, info: Dictionary) -> void:
	if not has(info):
		return
	var box: AABB = node.get_meta("box")
	var asked := want_of(info, Rect2(box.position.x, box.position.z, box.size.x, box.size.z), node.get_meta("door_at", Vector3.INF), node.get_meta("door_out", Vector3(0, 0, 1)), float(node.get_meta("level", 0.0)))
	var want: Dictionary = asked.fit
	var home: Transform3D = asked.home
	var key := want.hash()
	if _made.has(key):
		_put(node, home, _made[key])
		return
	var line: Array = _waiting.get_or_add(key, [])
	line.append([weakref(node), home])
	if line.size() > 1:
		return
	if Cost.unbounded_slices:
		_finish(key, [Halls.fit(want), Halls.fit(want, true)])
	else:
		_tasks[key] = WorkerThreadPool.add_task(func() -> void: _finish.call_deferred(key, [Halls.fit(want), Halls.fit(want, true)]), false, "casca arcana")


static func _finish(key: int, drawn: Array) -> void:
	if _tasks.has(key):
		WorkerThreadPool.wait_for_task_completion(_tasks[key])
		_tasks.erase(key)
	if _made.size() >= KEPT:
		_made.clear() # quem está de pé segura as próprias malhas
	var made := {"solids": drawn[0].solids, "spout": drawn[0].spout}
	for far in 2:
		for part: String in ["body", "glow"]:
			made["%s%d" % [part, far]] = Forms._mesh(drawn[far][part][0], drawn[far][part][1], drawn[far][part][2])
	_made[key] = made
	for wait: Array in _waiting.get(key, []):
		var node: Node3D = wait[0].get_ref()
		if node != null and not node.is_queued_for_deletion():
			_put(node, wait[1], made)
	_waiting.erase(key)


static func glass() -> StandardMaterial3D:
	if _glass == null:
		_glass = StandardMaterial3D.new()
		_glass.vertex_color_use_as_albedo = true
		_glass.vertex_color_is_srgb = true
		_glass.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	return _glass


static func _put(node: Node3D, home: Transform3D, made: Dictionary) -> void:
	var clear := float(node.find_children(NAME + "*", "", false, false).size())
	if clear > 0.0:
		return
	for far in 2:
		for part: String in ["body", "glow"]:
			var mesh: ArrayMesh = made["%s%d" % [part, far]]
			if mesh.get_surface_count() == 0:
				continue
			var piece := MeshInstance3D.new()
			piece.name = "%s%s%d" % [NAME, part.capitalize(), far]
			piece.mesh = mesh
			piece.transform = home
			piece.material_override = Merge.body_material() if part == "body" else glass()
			piece.visibility_range_end = NEAR if far == 0 else 0.0
			piece.visibility_range_begin = NEAR if far == 1 else 0.0
			var casts := part == "body"
			piece.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if casts else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			piece.set_meta("casts", casts)
			node.add_child(piece)
	if node.has_meta("roof"): # quem voa ou anda no telhado dá a volta nas torres
		var roof: Dictionary = (node.get_meta("roof") as Dictionary).duplicate()
		var flat := Transform3D(home.basis, Vector3(home.origin.x, 0, home.origin.z))
		roof.tiles = []
		roof.stacks = made.solids.map(func(box: AABB) -> AABB: return flat * box)
		node.set_meta("roof", roof)
		node.remove_meta("climb_skin")
	if made.spout != Vector3.INF:
		var fall := Water.fall(made.spout)
		fall.name = NAME + "Fall"
		fall.transform = home * fall.transform
		node.add_child(fall)
