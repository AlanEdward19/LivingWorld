extends Node
## #1167: a passagem no corpo e no lugar. Existe só enquanto quem joga abre uma passagem, ou enquanto passa a tontura de quem acabou de chegar.
## A etapa, o risco, o custo, quem reage e o fim são do motor (`GET /multiverse/crossing`); aqui só se mostra. Soltar a tecla desiste, e o corpo
## volta na hora: o que isso custou é dito quando o motor responder.

signal cover_wanted() ## já não há volta: o mundo começa a se desfazer
signal over(why: String) ## acabou deste lado ("" = nada a dizer)

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const RiskBar := preload("res://Scenes/multiverse/risk_bar.gd")
const Sound := preload("res://Scenes/multiverse/passage_sound.gd")
const PortalDoor := preload("res://Scenes/multiverse/portal_door.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const Grid := preload("res://Scenes/grid.gd")
const AURA := {"id": "concentracao", "kind": "aura", "colors": ["#ffd27a", "#5b7fff", "#fff3d6"], "scale": 1.0, "intensity": 1.0, "noise": 0.4, "light": 1.2,
	"sound": {"wave": "sine", "baseHz": 110, "sweep": 0.2, "noise": 0.2, "gain": 0.3}}
const POLL_S := 0.25
const MUTE_MS := 10000
const AHEAD_M := 2.2
const FOV := 9.0 ## graus que a vista se fecha até a passagem se abrir
const SHAKE_EVERY_S := 0.22
const SHARE := {"prepare": 0.45, "open": 1.0} ## a força da cena no fim de cada etapa
const DAZE_S := 2.4 ## o corpo se levanta e a vista assenta ao menos por isto depois de o lugar aparecer
const EDGE := "shader_type canvas_item; uniform vec4 tint : source_color; uniform float force; void fragment() { vec2 p = (UV - 0.5) * 2.0; COLOR = vec4(tint.rgb, smoothstep(0.55, 1.55, length(p)) * force * tint.a); }"

var app
var data
var player := ""
var title := ""
var key := 0 ## a tecla que segura (0 = o botão do mouse)
var holding := Callable() ## () -> bool: ainda segura? (os testes trocam)
var state := {} ## a última resposta do motor
var arriving := false
var gone := false ## o corpo já foi devolvido, ou o mundo já se desfaz: nada mais prende a entrada
var force := 0.0 ## 0..1: quanto o corpo, a luz, a câmera e o som já cresceram
var panel: CanvasLayer
var step_label: Label
var bar: ProgressBar
var risk: RiskBar
var notes: Label
var edge: ColorRect
var sound: Sound
var _started := false ## o motor já aceitou o pedido
var _heard_ms := 0 ## quando a última resposta chegou (relógio da máquina)
var _asked := false
var _since := 0.0
var _shook := 0.0
var _age := 0.0
var _aura := 0
var _portal := 0


func setup(p_app, p_data, p_player: String) -> void:
	name = "CrossingStage"
	app = p_app
	data = p_data
	player = p_player


## Quem joga começou a segurar `p_key`; o pedido segue por quem chama, que diz `accepted` quando o motor aceitar.
func prepare(p_title: String, passage: Dictionary, p_key: int) -> void:
	title = p_title
	key = p_key
	if not holding.is_valid():
		holding = func() -> bool: return Input.is_key_pressed(key) if key != 0 else Input.is_mouse_button_pressed(MOUSE_BUTTON_LEFT)
	sound = Sound.new()
	sound.muted = app.ambience.muted
	add_child(sound)
	_build()
	step_label.text = title
	risk.show_chances(passage)
	notes.text = "\n".join(PackedStringArray(Words.price(passage)))


## Chegou: cai, se levanta e fica tonto enquanto o motor disser.
func arrive() -> void:
	arriving = true
	_started = true
	_build()
	step_label.text = "Você caiu em outro lugar."
	risk.visible = false
	bar.visible = false
	var actor = app.player_actor()
	if actor != null and PortalDoor.layer_of(app) != null:
		app.world_view.npcs.powers.fall(actor)


func accepted() -> void:
	_started = true
	_heard_ms = Time.get_ticks_msec()
	_since = POLL_S


func _build() -> void:
	panel = CanvasLayer.new()
	panel.layer = 40
	add_child(panel)
	edge = ColorRect.new()
	edge.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	edge.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var material := ShaderMaterial.new()
	material.shader = Shader.new()
	material.shader.code = EDGE
	material.set_shader_parameter("tint", Color(0.02, 0.02, 0.08, 0.9) if arriving else Color(0.05, 0.04, 0.16, 0.85))
	material.set_shader_parameter("force", 0.0)
	edge.material = material
	panel.add_child(edge)
	var frame := PanelContainer.new()
	frame.add_theme_stylebox_override("panel", Kit._panel_style())
	frame.mouse_filter = Control.MOUSE_FILTER_IGNORE
	frame.set_anchors_and_offsets_preset(Control.PRESET_CENTER_RIGHT) # de lado: o corpo fica no meio da vista, e é ele que se olha
	frame.grow_horizontal = Control.GROW_DIRECTION_BEGIN
	frame.grow_vertical = Control.GROW_DIRECTION_BOTH
	frame.offset_right = -20
	panel.add_child(frame)
	var box := VBoxContainer.new()
	box.custom_minimum_size.x = 260 if arriving else 400
	box.add_theme_constant_override("separation", 8)
	frame.add_child(box)
	step_label = Kit.text("", box, 20, Kit.GOLD)
	bar = ProgressBar.new()
	bar.show_percentage = false
	bar.custom_minimum_size.y = 10
	bar.max_value = 1.0
	box.add_child(bar)
	risk = RiskBar.new()
	box.add_child(risk)
	notes = Kit.text("", box, 15)


func _process(delta: float) -> void:
	_age += delta
	if not gone and not arriving and not (holding.call() and app.player_hud.is_active and not app.modal.active):
		let_go()
		return
	_since += delta
	if _started and not _asked and _since >= POLL_S:
		_listen()
	if arriving:
		_settle()
	elif not gone:
		_grow(delta)


func _notification(what: int) -> void:
	if (what == NOTIFICATION_APPLICATION_FOCUS_OUT or what == NOTIFICATION_WM_WINDOW_FOCUS_OUT) and not arriving and not gone and panel != null:
		let_go()


## Com a passagem em curso só o olhar é livre: nenhuma tecla é do corpo.
func _input(event: InputEvent) -> void:
	if arriving or gone or event is InputEventMouseMotion:
		return
	if event.is_action_pressed("ui_cancel"):
		let_go()
	get_viewport().set_input_as_handled()


func _listen() -> void:
	_asked = true
	_since = 0.0
	var response: Dictionary = await data.crossing(player)
	_asked = false
	if not is_inside_tree() or gone:
		return
	if response.ok:
		hear(response.body)
	elif Time.get_ticks_msec() - _heard_ms > MUTE_MS:
		_finish("" if arriving else "O mundo parou de responder, e a passagem se fechou.")


## O que o motor diz agora.
func hear(body: Dictionary) -> void:
	state = body
	_heard_ms = Time.get_ticks_msec()
	var mine: Variant = body.get("mine")
	if arriving:
		if _age >= DAZE_S and (mine == null or String(mine.step) != "arrive"):
			_finish("")
		return
	if bool(body.leaving) or mine is Dictionary and String(mine.step) == "pass" or mine is Dictionary and String(mine.step) == "arrive":
		_cover()
	elif mine == null:
		_finish(Words.ended(body.last) if body.get("last") is Dictionary else "A passagem se fechou.")
	else:
		if mine.get("risk") is Dictionary:
			risk.show_chances(mine.risk)
		var lines: Array[String] = [Words.letting_go(mine.breaks, bool(mine.get("paid", true)))]
		for stage in mine.steps:
			if String(stage.step) != "prepare" and String(stage.step) != String(mine.step) and not (stage.costs as Array).is_empty():
				lines.append_array(Words.stages([stage]))
		lines.append_array(Words.witnesses(mine.witnesses))
		notes.text = "\n".join(PackedStringArray(lines.filter(func(line): return line != "")))


## O quanto da etapa já passou, entre uma resposta e outra, no ritmo do mundo.
func share() -> float:
	var mine: Variant = state.get("mine")
	if not mine is Dictionary or int(mine.endsMs) <= int(mine.sinceMs):
		return 0.0
	var rate: float = app.player_hud.world_rate if app.player_hud.world_rate > 0.0 else 1.0
	var now := float(state.atMs) + (Time.get_ticks_msec() - _heard_ms) * rate
	return clampf((now - float(mine.sinceMs)) / (float(mine.endsMs) - float(mine.sinceMs)), 0.0, 1.0)


func _grow(delta: float) -> void:
	var mine: Variant = state.get("mine")
	var step := String(mine.step) if mine is Dictionary else "prepare"
	var part := share()
	if mine is Dictionary:
		step_label.text = "%s · %s · %s" % [title, Words.STEPS.get(step, step), Words.seconds((1.0 - part) * (float(mine.endsMs) - float(mine.sinceMs)))]
		bar.value = part
	var goal := lerpf(0.0 if step == "prepare" else SHARE.prepare, SHARE.get(step, 1.0), part)
	force = move_toward(force, goal, delta * 0.8)
	_dress(step)
	app.rig.fx_fov = -FOV * force
	(edge.material as ShaderMaterial).set_shader_parameter("force", force * (0.5 if _calm() else 1.0))
	sound.swell(force)
	_shook += delta
	if step == "open" and _shook >= SHAKE_EVERY_S:
		_shook = 0.0
		app.rig.shake_enabled = app.settings == null or app.settings.shake
		app.rig.add_shake(0.10 + 0.12 * force)


func _calm() -> bool:
	return app.settings != null and app.settings.reduce_flash


## O corpo se concentra com a luz em volta; ao se abrir, a passagem aparece à frente dele.
func _dress(step: String) -> void:
	var actor = app.player_actor()
	if actor == null or PortalDoor.layer_of(app) == null:
		return
	app.world_view.npcs.powers.brace(actor, maxf(force, 0.05))
	var layer = app.power_layer
	if _aura == 0:
		_aura = layer.play_data(Presentation.parse({"effects": [AURA]}).effects[AURA.id], {"actor": actor, "loop": true, "charge": 0.0})
	var live = layer.find(_aura)
	if live != null:
		live.charge = force
	if step == "open" and _portal == 0:
		var ahead := Vector3(sin(actor.rotation.y), 0, cos(actor.rotation.y)) * Grid.units(AHEAD_M) * Grid.CELL
		var at: Vector3 = actor.position + ahead
		_portal = layer.play_data(Presentation.parse({"effects": [PortalDoor.LOOK]}).effects[PortalDoor.LOOK.id], {"actor": actor, "to": at, "loop": true})


## Pensar em ir já mexe no ar em volta: um sopro da mesma luz atrás da régua. É também quando a placa de vídeo a conhece, com a tela parada, e não no
## primeiro quadro do preparo.
static func foretell(p_app) -> void:
	var actor = p_app.player_actor()
	if actor != null and PortalDoor.layer_of(p_app) != null:
		p_app.power_layer.play_data(Presentation.parse({"effects": [AURA]}).effects[AURA.id], {"actor": actor, "ms": 900.0})


## A vista balança e assenta; a tontura de verdade (não sair do lugar) é do motor.
func _settle() -> void:
	var left := clampf(1.0 - _age / DAZE_S, 0.0, 1.0)
	if state.get("mine") is Dictionary:
		left = maxf(left, 0.35 * (1.0 - share()))
	force = left
	(edge.material as ShaderMaterial).set_shader_parameter("force", left)
	if app.settings == null or app.settings.shake:
		app.rig.fx_fov = sin(_age * 2.6) * 5.0 * left


## Soltou: o corpo é devolvido já; o motor diz depois o que isso custou, ou que já não dava.
func let_go() -> void:
	if gone or arriving:
		return
	gone = true
	_undress()
	while not _started and is_inside_tree(): # o pedido ainda não voltou: só depois dele há do que desistir
		await get_tree().process_frame
	if not is_inside_tree():
		return
	var response: Dictionary = await data.give_up(player)
	if not is_inside_tree():
		return
	if response.status == 409:
		response = await data.crossing(player)
		response.status = 200 if response.ok else 0
	if response.status == 200 and response.body is Dictionary:
		var mine: Variant = response.body.get("mine")
		if bool(response.body.leaving) or mine is Dictionary:
			cover_wanted.emit()
			return
		over.emit(Words.ended(response.body.last) if response.body.get("last") is Dictionary else "Você soltou, e a passagem se fechou.")
		return
	over.emit("O mundo não respondeu.")


func _cover() -> void:
	gone = true
	panel.visible = false
	cover_wanted.emit()


func _finish(why: String) -> void:
	gone = true
	_undress()
	over.emit(why)


## Apaga o que esta cena acendeu.
func _undress() -> void:
	set_process(false)
	if panel != null:
		panel.visible = false
	if not is_instance_valid(app):
		return
	app.rig.fx_fov = 0.0
	if sound != null:
		sound.swell(0.0)
	if app.power_layer != null and is_instance_valid(app.power_layer):
		for id in [_aura, _portal]:
			if id != 0:
				app.power_layer.stop(id)
	_aura = 0
	_portal = 0
	var actor = app.player_actor() if app.is_inside_tree() else null
	if actor != null and app.world_view.npcs != null and app.world_view.npcs.powers != null:
		app.world_view.npcs.powers.brace(actor, 0.0)


func _exit_tree() -> void:
	_undress()
