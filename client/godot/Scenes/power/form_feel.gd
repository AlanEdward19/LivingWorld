extends Node3D
## #1370: o relógio das formas na mão de quem joga. Com a roda aberta, um mostrador acende no pulso e gira até a forma apontada, e a figura dela se ergue
## ao lado do corpo, no tamanho que terá (a roda cobre o corpo), com um clique por casa; a troca se confirma com uma batida dupla; no fim do tempo o pulso bate cada vez mais depressa e a borda da tela avisa.
## Só lê a roda e o que o motor já disse da forma (`power_hud.gd`), e vale para qualquer poder com formas no dado. Nasce com o painel dos poderes e
## morre com ele; quem não tem forma nenhuma não paga nada.

const FormMesh := preload("res://Scenes/power/form_mesh.gd")
const CreatureMesh := preload("res://Scenes/power/creature_mesh.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")

const WARN_S := 12.0 ## s de quem joga: daqui para baixo o corpo avisa
const HURRY_S := 4.0
const TURN := 14.0 ## 1/s: a pressa do mostrador
const DIAL_R := 0.115 ## u
const TALL := 0.98 ## u: a altura da silhueta de um corpo de tamanho 1
const METRE := 1.0 / 1.5 ## u por metro (PersonSkin.UNIT)
const BESIDE_U := 1.0 ## u: a que distância do corpo, para a esquerda da tela
const GHOST := 0.42 ## alfa
const RISE_S := 0.16
const BEAT_S := 0.5
const RATE := 11025
const EDGE := 0.75 ## alfa da borda no auge do aviso
## A pessoa em poucas peças: [forma, tamanho, ponto], numa altura de 1.
const FIGURE: Array[Array] = [["sphere", Vector3(0.15, 0.17, 0.15), Vector3(0, 0.88, 0)], ["box", Vector3(0.24, 0.32, 0.13), Vector3(0, 0.62, 0)],
	["box", Vector3(0.09, 0.45, 0.1), Vector3(0.07, 0.23, 0)], ["box", Vector3(0.09, 0.45, 0.1), Vector3(-0.07, 0.23, 0)],
	["box", Vector3(0.07, 0.38, 0.08), Vector3(0.17, 0.59, 0)], ["box", Vector3(0.07, 0.38, 0.08), Vector3(-0.17, 0.59, 0)]]
## Onde cada âncora do dado cai nesse corpo.
const PLACE := {"head": Vector3(0, 0.88, 0), "torso": Vector3(0, 0.62, 0), "back": Vector3(0, 0.72, -0.08), "waist": Vector3(0, 0.44, 0),
	"handL": Vector3(0.17, 0.38, 0), "handR": Vector3(-0.17, 0.38, 0), "footL": Vector3(0.07, 0.03, 0), "footR": Vector3(-0.07, 0.03, 0)}

var app
var view ## power_hud.gd
var _marks: MultiMesh
var dial: Node3D
var ghost: Node3D
var edge: TextureRect
var player: AudioStreamPlayer
var shown_form := "" ## de quem é a silhueta
var clicks := 0
var beats := 0
var warns := 0
var left_s := INF ## s de quem joga até o corpo voltar
var _worn: Variant = null ## a forma do quadro anterior; nulo = ainda não se leu
var _body := -1 ## de quem é a forma lida
var _pick := -1
var _angle := 0.0
var _rise := 0.0
var _beat := 0.0
var _until := 0.0 ## s até a próxima batida do aviso
var _pulse := 0.0
var _said := false
var _seen_ms := -1.0
var _fresh := true ## o tempo lido já é o da forma vestida
var _skin: StandardMaterial3D
var _light: StandardMaterial3D ## a pele da silhueta
static var _click: AudioStreamWAV
static var _knock: AudioStreamWAV


static func attach(owner, play) -> Node3D:
	var made := new()
	made.name = "FormFeel"
	made.app = owner
	made.view = play.view
	play.add_child(made)
	return made


func _process(delta: float) -> void:
	if view == null or view.forms.size() < 2: # o corpo de sempre não conta
		if _worn != null: # perdeu as formas e o painel ficou
			_worn = null
			_hide()
		return
	var started := Time.get_ticks_usec()
	step(delta)
	FrameCost.add("form_feel", started)


func step(delta: float) -> void:
	var actor = app.world_view.npc_nodes.get(app.player_hud.npc_id)
	if actor == null or not is_instance_valid(actor):
		_worn = null
		_hide()
		return
	if _body != app.player_hud.npc_id: # outra pessoa: o que ela veste não é uma troca
		_body = app.player_hud.npc_id
		_worn = null
		_hide()
	if _worn != null and view.form_id != _worn:
		_changed()
	_worn = view.form_id
	_fresh = _fresh or view.form_left_ms > _seen_ms
	_seen_ms = view.form_left_ms
	_time()
	_dial(actor, delta)
	_warn(delta)


## O corpo trocou: batida dupla (a volta ao corpo de sempre é uma só, mais grave).
func _changed() -> void:
	_fresh = view.form_id == "" or view.form_left_ms < 0.0 or view.form_left_ms > _seen_ms # a forma chega antes do tempo dela: o resto da anterior não vale
	beats += 1
	_beat = BEAT_S
	_said = false
	_until = 0.0
	_play(_knocks(), 1.0 if view.form_id != "" else 0.72, 0.0)


## O relógio do mundo corre a `rate`; o aviso é no tempo de quem joga, e com o mundo parado nada acaba.
func _time() -> void:
	left_s = view.form_left_ms / 1000.0 / maxf(float(view.rate), 0.001) if view.form_id != "" and view.form_left_ms >= 0.0 and _fresh and not NpcActor.frozen else INF


func _picked() -> Dictionary:
	if not view.wheel_open or view.wheel_pick < 0:
		return {}
	var shown: Array = view.wheel_entries()
	return shown[view.wheel_pick].get("form", {}) if view.wheel_pick < shown.size() else {}


## --- o mostrador ---------------------------------------------------------------------------------------------------------------

func _dial(actor, delta: float) -> void:
	var open: bool = view.wheel_open and view.wheel_entries().any(func(e: Dictionary) -> bool: return e.has("form"))
	_beat = maxf(0.0, _beat - delta)
	_pulse = maxf(0.0, _pulse - delta * 3.5)
	_rise = move_toward(_rise, 1.0 if open else 0.0, delta / RISE_S)
	var lit := maxf(maxf(_rise, _beat / BEAT_S), 0.0 if _calm() else _pulse)
	if lit <= 0.0:
		if dial != null:
			dial.visible = false
			ghost.visible = false
		return
	if dial == null:
		_build_dial()
	dial.visible = true
	dial.global_position = wrist(actor) + Vector3(0, 0.05, 0)
	var many := maxi(1, view.wheel_entries().size())
	if open:
		_mark(many)
	if open and view.wheel_pick != _pick:
		_pick = view.wheel_pick
		if _pick >= 0:
			clicks += 1
			_play(_clicks(), 0.9 + 0.03 * (_pick % 12), -8.0)
	elif not open:
		_pick = -1
	if _pick >= 0:
		_angle = lerp_angle(_angle, TAU * _pick / many, 1.0 - exp(-TURN * delta))
	(dial.get_child(0) as Node3D).rotation.y = -_angle
	dial.scale = Vector3.ONE * (0.6 + 0.4 * lit + 0.5 * sin(PI * _beat / BEAT_S))
	var form := _picked()
	var color: Color = (form.color if form.get("known", true) else Color("8a8f99")) if not form.is_empty() else view._current_form().color
	_skin.albedo_color = Color(color.lightened(0.25), (0.55 if form.get("usable", true) else 0.25) * lit)
	_silhouette(actor, form if open and form.get("known", true) else {}, color) # a que ainda não se sabe segue segredo, como na roda


## O pulso esquerdo, no corpo que estiver à vista.
static func wrist(a) -> Vector3:
	if a.power != null and a.power.get("creature") != null:
		var paw: Variant = a.power.creature.point("handL")
		if paw != null:
			return paw
	if a.skin != null and a.skin.stands():
		return a.skin.holder("handL").global_position
	if a._rig != null and a._rig.active:
		return a._rig._hands[0].global_position
	return a._arms[0].global_transform * Vector3(0, -0.29, 0)


## Uma casa por forma da página aberta.
func _mark(many: int) -> void:
	if _marks.instance_count == many:
		return
	_marks.instance_count = many
	for i in many:
		var turn := Basis(Vector3.UP, TAU * i / many)
		_marks.set_instance_transform(i, Transform3D(turn.scaled(Vector3.ONE * (1.9 if i == 0 else 1.0)), turn * Vector3(0, 0, DIAL_R * 0.72)))


func _build_dial() -> void:
	_skin = StandardMaterial3D.new()
	_skin.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	_skin.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	_skin.cull_mode = BaseMaterial3D.CULL_DISABLED
	dial = Node3D.new()
	dial.top_level = true
	add_child(dial)
	var face := Node3D.new()
	dial.add_child(face)
	var ring := TorusMesh.new()
	ring.inner_radius = DIAL_R * 0.86
	ring.outer_radius = DIAL_R
	ring.rings = 32
	ring.ring_segments = 5
	_piece(face, ring, Vector3.ZERO)
	var marks := MultiMeshInstance3D.new() # uma casa por forma, num desenho só
	marks.multimesh = MultiMesh.new()
	marks.multimesh.transform_format = MultiMesh.TRANSFORM_3D
	marks.multimesh.mesh = BoxMesh.new()
	marks.multimesh.mesh.size = Vector3(0.008, 0.006, 0.024)
	_marks = marks.multimesh
	marks.material_override = _skin
	marks.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	face.add_child(marks)
	_light = _skin.duplicate()
	ghost = Node3D.new()
	ghost.top_level = true
	add_child(ghost)


func _piece(parent: Node3D, mesh: Mesh, at: Vector3, skin: Material = _skin) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	node.mesh = mesh
	node.position = at
	node.material_override = skin
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	parent.add_child(node)
	return node


## A figura da forma em luz, no tamanho dela ao lado das outras, com as peças do dado (asas, casco, lâminas).
func _silhouette(actor, form: Dictionary, color: Color) -> void:
	var id := String(form.get("id", "")) if not form.is_empty() else "-"
	ghost.visible = not form.is_empty()
	if not ghost.visible:
		return
	var size := clampf(float(_look(id).get("scale", 1.0)), 0.4, 2.2)
	var cam := get_viewport().get_camera_3d()
	var side := -cam.global_basis.x if cam != null else Vector3.LEFT
	side.y = 0.0
	ghost.global_position = actor.global_position + side.normalized() * (BESIDE_U + 0.2 * size)
	ghost.rotation.y = actor.global_rotation.y
	_light.albedo_color = Color(color.lightened(0.5), GHOST * _rise * (1.0 if form.get("usable", true) else 0.5))
	if id == shown_form and ghost.get_child_count() > 0:
		return
	var look := _look(id)
	var other: Dictionary = look.get("creature", {})
	var body: Dictionary = CreatureMesh.of(other) if not other.is_empty() else {}
	for child in ghost.get_children():
		ghost.remove_child(child)
		child.queue_free()
	if not other.is_empty():
		if body.is_empty(): # a malha ainda se faz na linha de trabalho: tenta no quadro que vem
			return
		shown_form = id
		_piece(ghost, body.mesh, Vector3.ZERO, _light)
		ghost.scale = Vector3.ONE * METRE * size
		return
	shown_form = id
	for piece in FIGURE:
		_piece(ghost, FormMesh.part(piece[0], piece[1]), piece[2], _light)
	for data: Dictionary in look.get("parts", []):
		for way: float in ([1.0, -1.0] if data.mirror else [1.0]):
			var at: Vector3 = PLACE[data.anchor] + data.at
			var node := _piece(ghost, FormMesh.part(data.shape, data.size), Vector3(at.x * way, at.y, at.z), _light)
			var turned: Vector3 = data.rot * (PI / 180.0)
			node.rotation = Vector3(turned.x, turned.y * way, turned.z * way)
	ghost.scale = Vector3.ONE * TALL * size


func _look(id: String) -> Dictionary:
	return view.catalog.forms.get(id, {}) if view.catalog != null else {}


## --- o fim do tempo ------------------------------------------------------------------------------------------------------------

func _warn(delta: float) -> void:
	var near := left_s <= WARN_S and left_s > 0.0
	if not near:
		if edge != null:
			edge.visible = false
		return
	if not _said:
		_said = true
		view.say("O corpo vai voltar ao de sempre.")
	_until -= delta
	if _until <= 0.0:
		_until = 0.32 if left_s <= HURRY_S else 1.0
		warns += 1
		_pulse = 1.0
		_play(_knocks(), 1.25 if left_s <= HURRY_S else 1.0, -5.0)
	if edge == null:
		_build_edge()
	edge.visible = true
	edge.modulate = Color((view._current_form().color as Color).lightened(0.35), EDGE * (0.5 if _calm() else 0.25 + 0.75 * _pulse) * (1.0 - 0.5 * left_s / WARN_S))


func _calm() -> bool:
	return app.settings != null and app.settings.reduce_flash


func _build_edge() -> void:
	var canvas := CanvasLayer.new()
	canvas.layer = 1 # por baixo da interface
	add_child(canvas)
	var fade := Gradient.new()
	fade.set_color(0, Color(1, 1, 1, 0))
	fade.set_color(1, Color.WHITE)
	fade.set_offset(0, 0.45)
	var round_fade := GradientTexture2D.new()
	round_fade.gradient = fade
	round_fade.fill = GradientTexture2D.FILL_RADIAL
	round_fade.fill_from = Vector2(0.5, 0.5)
	round_fade.fill_to = Vector2(1.0, 1.0)
	edge = TextureRect.new()
	edge.texture = round_fade
	edge.stretch_mode = TextureRect.STRETCH_SCALE
	edge.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	edge.set_anchors_preset(Control.PRESET_FULL_RECT)
	edge.mouse_filter = Control.MOUSE_FILTER_IGNORE
	canvas.add_child(edge)


func _hide() -> void:
	left_s = INF
	if dial != null:
		dial.visible = false
		ghost.visible = false
	if edge != null:
		edge.visible = false


## --- som (feito aqui, sempre o mesmo, sem sorteio) ---------------------------------------------------------------------------------

func _play(sound: AudioStream, pitch: float, db: float) -> void:
	if player == null:
		player = AudioStreamPlayer.new()
		player.bus = "SFX" if AudioServer.get_bus_index("SFX") >= 0 else "Master"
		player.max_polyphony = 3
		add_child(player)
	player.stream = sound
	player.pitch_scale = pitch
	player.volume_db = db
	if player.is_inside_tree():
		player.play()


static func _clicks() -> AudioStreamWAV:
	if _click == null:
		_click = _wav(0.05, func(t: float) -> float: return 0.6 * sin(TAU * 2100.0 * t) * exp(-t * 130.0) + 0.3 * sin(TAU * 640.0 * t) * exp(-t * 90.0))
	return _click


static func _knocks() -> AudioStreamWAV:
	if _knock == null:
		var hit := func(t: float) -> float: return sin(TAU * (62.0 * t + 1.6 * (1.0 - exp(-t * 26.0)))) * exp(-t * 17.0) if t >= 0.0 else 0.0
		_knock = _wav(0.42, func(t: float) -> float: return 0.9 * hit.call(t) + 0.65 * hit.call(t - 0.16))
	return _knock


static func _wav(length: float, wave: Callable) -> AudioStreamWAV:
	var count := int(RATE * length)
	var data := PackedByteArray()
	data.resize(count * 2)
	for i in count:
		data.encode_s16(i * 2, int(clampf(wave.call(float(i) / RATE), -1.0, 1.0) * 30000.0))
	var made := AudioStreamWAV.new()
	made.format = AudioStreamWAV.FORMAT_16_BITS
	made.mix_rate = RATE
	made.data = data
	return made
