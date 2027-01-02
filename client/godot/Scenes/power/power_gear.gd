extends RefCounted
## #1504: o equipamento que só se vê em uso, sobre o que o motor diz que o corpo faz no ar (`power.air`): o cabo do gancho, da mão ao ponto preso, enquanto
## ele puxa; e a capa que abre no planar de quem está de roupa comum (o efeito do uso tem "capa" no nome). O `power_director` chama a cada quadro.

const Grid := preload("res://Scenes/grid.gd")

const CABLE_U := 0.016 ## meia grossura do cabo
const CABLE_COLOR := Color("b8c4d0")
const HOOK_U := 0.06
const CAPE_SIZE := Vector3(0.74, 1.05, 0.03)
const CAPE_AT := Vector3(0, -0.02, -0.1)

static var _cable_mesh: CylinderMesh
static var _hook_mesh: SphereMesh


static func step(director, state: Dictionary, now_ms: float) -> void:
	var air: Dictionary = state.power.air
	var on: bool = now_ms < float(air.get("end", 0.0))
	_cable(director, state, air if on and air.get("kind") == "tether" else {}, now_ms)
	_cape(director, state, air if on and air.get("kind") == "leap" else {})


static func drop(state: Dictionary) -> void:
	for key in ["cable", "cape_node"]:
		var node: Variant = state.get(key)
		if node != null and is_instance_valid(node):
			node.queue_free()
		state.erase(key)
	state.erase("cape_color")


static func _cable(director, state: Dictionary, air: Dictionary, now_ms: float) -> void:
	var line: Variant = state.get("cable")
	if air.is_empty():
		if line != null and is_instance_valid(line):
			line.visible = false
		state.erase("cable_air")
		return
	if state.get("cable_air") != air.start:
		state.cable_to = director._thread(state, {"actor": state.actor}, now_ms)
		state.cable_air = air.start
	if state.cable_to == null:
		return
	if line == null or not is_instance_valid(line):
		line = _make_cable(state.cable_to)
		director.layer.add_child(line)
		state.cable = line
	_stretch(line, state)
	_stretch.call_deferred(line, state) # o corpo e o esqueleto ainda andam neste quadro: sem refazer depois, o cabo fica um quadro atrás da mão


static func _stretch(line: Variant, state: Dictionary) -> void: # sem tipo: o nó pode ter sido solto até a chamada adiada
	if not is_instance_valid(line) or state.get("cable_to") == null or not is_instance_valid(state.actor):
		return
	var from := hand(state)
	var to: Vector3 = state.cable_to
	var way := to - from
	var long := way.length()
	line.visible = long > 0.05 and state.has("cable_air")
	if not line.visible:
		return
	var up := way / long
	var side := up.cross(Vector3.UP if absf(up.y) < 0.95 else Vector3.RIGHT).normalized()
	line.global_transform = Transform3D(Basis(side, up * long, side.cross(up)), from + way * 0.5)
	var hook: Node3D = line.get_child(0)
	hook.global_transform = Transform3D(Basis(), to)


## A mão que segura o cabo: a mais alta das duas.
static func hand(state: Dictionary) -> Vector3:
	var actor = state.actor
	var best := Vector3(0, -INF, 0)
	var body = state.body
	body.on_skin = actor.skin != null and actor.skin.stands()
	for name: String in ["handL", "handR"]:
		var holder: Array = body._holder(name)
		var at: Vector3 = (holder[0] as Node3D).global_transform * (holder[1] as Vector3)
		if at.y > best.y:
			best = at
	return best


static func _make_cable(_to: Vector3) -> MeshInstance3D:
	if _cable_mesh == null:
		var paint := StandardMaterial3D.new()
		paint.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		paint.albedo_color = CABLE_COLOR
		_cable_mesh = CylinderMesh.new()
		_cable_mesh.top_radius = CABLE_U
		_cable_mesh.bottom_radius = CABLE_U
		_cable_mesh.height = 1.0
		_cable_mesh.radial_segments = 6
		_cable_mesh.rings = 1
		_cable_mesh.material = paint
		_hook_mesh = SphereMesh.new()
		_hook_mesh.radius = HOOK_U
		_hook_mesh.height = HOOK_U * 2.0
		_hook_mesh.radial_segments = 8
		_hook_mesh.rings = 4
		_hook_mesh.material = paint
	var line := MeshInstance3D.new()
	line.name = "GearCable"
	line.mesh = _cable_mesh
	line.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var hook := MeshInstance3D.new()
	hook.name = "GearHook"
	hook.mesh = _hook_mesh
	line.add_child(hook)
	return line


static func _cape(director, state: Dictionary, air: Dictionary) -> void:
	var node: Variant = state.get("cape_node")
	var body = state.body
	if air.is_empty():
		if node != null:
			_take_off(state)
		state.erase("cape_color")
		return
	if not state.has("cape_color"):
		for cast: Dictionary in state.power.get("casts", []):
			if "capa" in String(cast.effect) and director.layer.catalog.effects.has(cast.effect):
				var colors: Array = director.layer.catalog.effects[cast.effect].colors
				state.cape_color = colors[0] if not colors.is_empty() else Color("14161c")
	if not state.has("cape_color"):
		return
	if body.form.get("parts", []).any(func(part: Dictionary) -> bool: return part.shape == "cape"):
		_take_off(state) # a fantasia já tem a dela
		return
	if node != null and is_instance_valid(node) and body._parts.any(func(entry: Array) -> bool: return entry[0] == node):
		return
	body.on_skin = state.actor.skin != null and state.actor.skin.stands()
	body._add_part({"shape": "cape", "anchor": "back", "size": CAPE_SIZE, "at": CAPE_AT, "color": state.cape_color, "glow": 0.0, "rot": Vector3.ZERO, "mirror": false}, false)
	state.cape_node = body._parts.back()[0]
	state.cape_node.name = "GlideCape"


static func _take_off(state: Dictionary) -> void:
	var node: Variant = state.get("cape_node")
	state.erase("cape_node")
	if node == null or not is_instance_valid(node):
		return
	state.body._parts = state.body._parts.filter(func(entry: Array) -> bool: return entry[0] != node)
	node.get_parent().remove_child(node)
	node.queue_free()
