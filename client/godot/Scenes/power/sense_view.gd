extends Node3D
## #1369: ver através da parede (`perception.see-through:<m>`). Quem tem esse poder para e se concentra: em um instante aparece o contorno de quem está
## dentro das casas, até a distância do dado; andar desfaz. O alcance e a fraqueza são do motor; aqui só se desenha quem já está na cena.
## Um desenho só para todos, e nada roda enquanto ninguém com poder está à vista.

const Grid := preload("res://Scenes/grid.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const SKIN := preload("res://shaders/power/seen_through.gdshader")

const KEY := "perception.see-through:"
const STILL_S := 0.9 ## parado isto, concentra
const STILL_U := 0.02 ## u num quadro: mais que isto é andar
const FADE_IN := 1.6 ## 1/s
const FADE_OUT := 4.0
const LOOK_S := 0.1 ## quem está atrás de quê se olha dez vezes por segundo
const ASK_S := 6.0 ## o motor é perguntado no máximo a cada tanto
const MOST := 32

var app
var reach_u := 0.0 ## 0 = não vê através de nada
var shown := 0.0 ## 0..1
var crowd: MultiMeshInstance3D
var _still := 0.0
var _last := Vector3.INF
var _look := 0.0
var _asked := -INF ## s
var _clock := 0.0
var _whose := "" ## de quem é o alcance lido: a pessoa e a forma
var _asking := false


static func attach(owner, power_layer) -> Node3D:
	var made := new()
	made.name = "SenseView"
	made.app = owner
	power_layer.add_child(made)
	made.set_process(false)
	return made


func wake(on: bool) -> void:
	if not on:
		_hide()
	set_process(on)


## O maior alcance entre os poderes que valem agora, em metros. Um poder calado pelo que enfraquece cala todos: o motor só o diz nos de uso,
## que os passivos não se usam.
static func reach_of(view: Dictionary) -> float:
	var most := 0.0
	for power in view.get("powers", []):
		if power.get("refusal") is String and String(power.refusal).contains("enfraquece"):
			return 0.0
		for effect in power.get("effects", []):
			if String(effect).begins_with(KEY):
				most = maxf(most, float(String(effect).trim_prefix(KEY)))
	return most


func _process(delta: float) -> void:
	var started := Time.get_ticks_usec()
	step(delta)
	FrameCost.add("sense_view", started)


func step(delta: float) -> void:
	_clock += delta
	var hud = app.player_hud
	var actor = app.world_view.npc_nodes.get(hud.npc_id) if hud != null and hud.is_active else null
	if actor == null or actor.power == null:
		_hide()
		return
	var at: Vector3 = actor.power.drawn_at()
	_still = _still + delta if _last != Vector3.INF and _last.distance_to(at) < STILL_U else 0.0
	_last = at
	var focused := _still >= STILL_S
	if focused:
		_ask(hud)
	var goal := 1.0 if focused and reach_u > 0.0 else 0.0
	if goal == 0.0 and shown == 0.0:
		return
	shown = move_toward(shown, goal, (FADE_IN if goal > shown else FADE_OUT) * delta)
	if crowd == null:
		_build()
	crowd.visible = shown > 0.0
	(crowd.material_override as ShaderMaterial).set_shader_parameter("strength", shown)
	_look -= delta
	if _look <= 0.0 and shown > 0.0:
		_look = LOOK_S
		_place(at, int(hud.npc_id))


func _ask(hud) -> void:
	var form: String = app.store.npcs.get(hud.npc_id, {}).get("power", {}).get("form", "") if app.store != null else ""
	var whose := "%d|%s" % [hud.npc_id, form]
	if _asking or whose == _whose and _clock - _asked < ASK_S or _still - STILL_S > ASK_S and reach_u <= 0.0 and whose == _whose:
		return
	_asking = true
	_asked = _clock
	var response: Dictionary = await app.api.player_powers(hud.player_id)
	if not is_inside_tree():
		return
	_asking = false
	_whose = whose
	if response.ok and response.body is Dictionary:
		reach_u = Grid.units(reach_of(response.body))


## Quem está dentro de uma casa e perto; quem está à vista na rua (ou na casa aberta) já se vê.
func _place(at: Vector3, mine: int) -> void:
	var walls: Dictionary = app.world_view.npcs.room.walls
	var here := int(walls.get(Grid.to_cell(at), -1))
	var found: Array = []
	for id in app.world_view.npc_nodes:
		var other = app.world_view.npc_nodes[id]
		if id == mine or not is_instance_valid(other) or app.world_view.npcs.interior_hidden.has(id):
			continue
		var house := int(walls.get(Grid.to_cell(other.position), -1))
		var away := at.distance_to(other.position)
		if away <= reach_u and house >= 0 and house != here:
			found.append([away, other])
	found.sort_custom(func(a: Array, b: Array) -> bool: return a[0] < b[0])
	var many: MultiMesh = crowd.multimesh
	many.visible_instance_count = mini(found.size(), MOST)
	for i in many.visible_instance_count:
		var other = found[i][1]
		many.set_instance_transform(i, Transform3D(other.basis, other.position))
		many.set_instance_color(i, Color(1, 1, 1, 1.0 - 0.6 * float(found[i][0]) / reach_u))


func _build() -> void:
	crowd = MultiMeshInstance3D.new()
	var many := MultiMesh.new()
	many.transform_format = MultiMesh.TRANSFORM_3D
	many.use_colors = true
	many.mesh = _figure()
	many.instance_count = MOST
	many.visible_instance_count = 0
	crowd.multimesh = many
	crowd.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	crowd.top_level = true
	crowd.custom_aabb = AABB(Vector3.ONE * -4096.0, Vector3.ONE * 8192.0)
	var skin := ShaderMaterial.new()
	skin.shader = SKIN
	crowd.material_override = skin
	add_child(crowd)


## Um corpo simples: cabeça, tronco e pernas, na altura do boneco (1,15 u).
static func _figure() -> ArrayMesh:
	var made := SurfaceTool.new()
	made.begin(Mesh.PRIMITIVE_TRIANGLES)
	var head := SphereMesh.new()
	head.radius = 0.12
	head.height = 0.26
	made.append_from(_plain(head), 0, Transform3D(Basis(), Vector3(0, 1.02, 0)))
	var trunk := CapsuleMesh.new()
	trunk.radius = 0.16
	trunk.height = 0.52
	made.append_from(_plain(trunk), 0, Transform3D(Basis(), Vector3(0, 0.66, 0)))
	var leg := CapsuleMesh.new()
	leg.radius = 0.07
	leg.height = 0.5
	for x: float in [-0.08, 0.08]:
		made.append_from(_plain(leg), 0, Transform3D(Basis(), Vector3(x, 0.25, 0)))
	return made.commit()


static func _plain(shape: PrimitiveMesh) -> ArrayMesh:
	var out := ArrayMesh.new()
	out.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, shape.get_mesh_arrays())
	return out


func _hide() -> void:
	shown = 0.0
	_still = 0.0
	_last = Vector3.INF
	if crowd != null:
		crowd.visible = false
