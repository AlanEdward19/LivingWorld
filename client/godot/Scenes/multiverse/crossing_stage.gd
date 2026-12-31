extends Node
## #1167: a passagem no corpo e no lugar. Existe só enquanto quem joga abre uma passagem, ou enquanto passa a tontura de quem acabou de chegar.
## A etapa, o risco, o custo, quem reage e o fim são do motor (`GET /multiverse/crossing`); aqui só se mostra. #1453: um toque começa e o corpo se concentra
## sozinho, com o anel enchendo em volta dele. Esc desiste a qualquer hora; andar também, enquanto ele só se concentra (depois já custa, e uma tecla
## esbarrada não pode cobrar). O corpo volta na hora: o que isso custou é dito quando o motor responder.

signal cover_wanted() ## já não há volta: o mundo começa a se desfazer
signal told(body: Dictionary) ## o que o motor contou a quem chegou
signal opened(body: Dictionary) ## o portal está aberto: quem o abriu tem de andar até ele
signal over(why: String) ## acabou deste lado ("" = nada a dizer)

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const Ring := preload("res://Scenes/multiverse/passage_ring.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const Sound := preload("res://Scenes/multiverse/passage_sound.gd")
const PortalDoor := preload("res://Scenes/multiverse/portal_door.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const Glow := preload("res://Scenes/multiverse/passage_glow.gd")
const POLL_S := 0.25
const MUTE_MS := 10000
const FOV := 9.0 ## graus que a vista se fecha até a passagem se abrir
const SHAKE_EVERY_S := 0.22
const LOST := "Você perdeu o corpo no meio do caminho, e a passagem se fechou."
const DAZE_S := 2.4 ## o corpo se levanta e a vista assenta ao menos por isto depois de o lugar aparecer
const EDGE := "shader_type canvas_item; uniform vec4 tint : source_color; uniform float force; void fragment() { vec2 p = (UV - 0.5) * 2.0; COLOR = vec4(tint.rgb, smoothstep(0.55, 1.55, length(p)) * force * tint.a); }"

var app
var data
var player := ""
var state := {} ## a última resposta do motor
var arriving := false
var gone := false ## o corpo já foi devolvido, ou o mundo já se desfaz: nada mais prende a entrada
var force := 0.0 ## 0..1: quanto o corpo, a luz, a câmera e o som já cresceram
var panel: CanvasLayer
var ring: Ring ## nulo na chegada
var edge: ColorRect
var sound: Sound
var _started := false ## o motor já aceitou o pedido
var _heard_ms := 0 ## quando a última resposta chegou (relógio da máquina)
var _asked := false
var _since := 0.0
var _shook := 0.0
var _may_walk_off := true ## andar ainda desiste (só na concentração)
var _age := 0.0
var glow: Glow


func setup(p_app, p_data, p_player: String) -> void:
	name = "CrossingStage"
	app = p_app
	data = p_data
	player = p_player
	glow = Glow.new(app)


## Quem joga começou; o pedido segue por quem chama, que diz `accepted` quando o motor aceitar.
func prepare(passage: Dictionary) -> void:
	sound = Sound.new()
	sound.muted = app.ambience.muted
	add_child(sound)
	glow.door = passage.get("portalMs") == null
	_build()
	_clear_view(true)
	ring = Ring.new(app)
	ring.set_steps(passage.get("steps", []))
	panel.add_child(ring)
	ring.step_label.text = Words.NOW.prepare
	ring.hint.text = "%s: desistir" % ("B" if PlayPrefs.on_pad else "Esc")
	_tell_risk(passage)


## A dica do E, a mira e a linha de teclas saem da frente: nada disso vale enquanto a passagem se abre, e caíam por cima do anel.
func _clear_view(on: bool) -> void:
	var frame = app.player_hud.frame
	for part in [frame.prompt, frame.hints, app.crosshair] if frame != null else [app.crosshair]:
		if is_instance_valid(part):
			part.self_modulate.a = 0.0 if on else 1.0


func _tell_risk(chances: Dictionary) -> void:
	ring.risk_label.text = "%d%% de chance de dar certo" % roundi(float(chances.success) * 100.0)


## Chegou: cai, se levanta e fica tonto enquanto o motor disser.
func arrive() -> void:
	arriving = true
	_started = true
	_build()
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


func _process(delta: float) -> void:
	_age += delta
	if not gone and not arriving and (not app.player_hud.is_active or app.modal.active):
		let_go()
		return
	_since += delta
	if _started and not _asked and _since >= POLL_S:
		_listen()
	if arriving:
		_settle()
	elif not gone:
		_grow(delta)


## Com a passagem em curso só o olhar é livre: nenhuma tecla é do corpo.
func _input(event: InputEvent) -> void:
	if arriving or gone or event is InputEventMouseMotion:
		return
	if event.is_action_pressed("ui_cancel") or _may_walk_off and _walks(event):
		let_go()
	get_viewport().set_input_as_handled()


static func _walks(event: InputEvent) -> bool:
	return event is InputEventKey and event.pressed and not event.echo and PlayPrefs.step_keys().has(PlayPrefs.code_of(event))


func _listen() -> void:
	_asked = true
	_since = 0.0
	var response: Dictionary = await data.crossing(player)
	_asked = false
	if not is_inside_tree() or gone:
		return
	if response.ok:
		hear(response.body)
	elif response.status == 404: # o motor respondeu: quem se conduzia já não está ali
		_finish("" if arriving else LOST)
	elif response.status != 0:
		_finish("" if arriving else data.refusal(response))
	elif Time.get_ticks_msec() - _heard_ms > MUTE_MS:
		_finish("" if arriving else "O mundo parou de responder, e a passagem se fechou.")


## O que o motor diz agora.
func hear(body: Dictionary) -> void:
	state = body
	_heard_ms = Time.get_ticks_msec()
	var mine: Variant = body.get("mine")
	if arriving:
		told.emit(body)
		if _age >= DAZE_S and (mine == null or String(mine.step) != "arrive"):
			_finish("")
		return
	if bool(body.leaving) or mine is Dictionary and String(mine.step) == "pass" or mine is Dictionary and String(mine.step) == "arrive":
		_cover()
	elif mine == null and _waits_outside(body):
		_open_out(body)
	elif mine == null:
		_finish(Words.ended(body.last) if body.get("last") is Dictionary else "A passagem se fechou.")
	else:
		_may_walk_off = String(mine.step) == "prepare"
		if mine.get("risk") is Dictionary:
			_tell_risk(mine.risk)
		if not (mine.get("steps", []) as Array).is_empty() and ring.spans.size() < 2:
			ring.set_steps(mine.steps)
		var seen := Words.witnesses(mine.witnesses)
		ring.notes.text = seen[0] if not seen.is_empty() else "" # uma coisa de cada vez: quem vem para cima, quem foge, quem olha
		var leaving := Words.letting_go(mine.breaks, bool(mine.get("paid", true)))
		ring.hint.text = "%s: %s" % ["B" if PlayPrefs.on_pad else "Esc", leaving] if leaving != "" else ""


static func _waits_outside(body: Dictionary) -> bool:
	return body.get("portals", []).any(func(portal): return bool(portal.mine) and not bool(portal.used))


## O portal está no mundo: o corpo é devolvido, e a cena sai da frente.
func _open_out(body: Dictionary) -> void:
	gone = true
	_undress()
	opened.emit(body)


## O quanto da etapa já passou, entre uma resposta e outra, no ritmo do mundo.
func share() -> float:
	var mine: Variant = state.get("mine")
	if not mine is Dictionary or int(mine.endsMs) <= int(mine.sinceMs):
		return 0.0
	var now := float(state.atMs) + (Time.get_ticks_msec() - _heard_ms) * Glow.rate(app)
	return clampf((now - float(mine.sinceMs)) / (float(mine.endsMs) - float(mine.sinceMs)), 0.0, 1.0)


func _grow(delta: float) -> void:
	var mine: Variant = state.get("mine")
	var step := String(mine.step) if mine is Dictionary else "prepare"
	var part := share()
	ring.step = step
	ring.part = part
	ring.step_label.text = "O tempo está parado, e a passagem espera" if mine is Dictionary and Glow.rate(app) == 0.0 else String(Words.NOW.get(step, ""))
	force = move_toward(force, Glow.goal(step, part), delta * 0.8)
	glow.dress(app.player_actor(), step, force)
	app.rig.fx_fov = -FOV * force if _moves() else 0.0
	(edge.material as ShaderMaterial).set_shader_parameter("force", force * (0.5 if _calm() else 1.0))
	sound.swell(force)
	_shook += delta
	if step == "open" and _shook >= SHAKE_EVERY_S:
		_shook = 0.0
		app.rig.shake_enabled = _moves()
		app.rig.add_shake(0.10 + 0.12 * force)


## A câmera pode se mexer sozinha? (Opções)
func _moves() -> bool:
	return app.settings == null or app.settings.shake


func _calm() -> bool:
	return app.settings != null and app.settings.reduce_flash


## Pensar em ir já mexe no ar em volta: um sopro da mesma luz atrás da régua. É também quando a placa de vídeo a conhece, com a tela parada, e não no
## primeiro quadro do preparo.
static func foretell(p_app) -> void:
	var actor = p_app.player_actor()
	if actor != null and PortalDoor.layer_of(p_app) != null:
		p_app.power_layer.play_data(Presentation.parse({"effects": [Glow.AURA]}).effects[Glow.AURA.id], {"actor": actor, "ms": 900.0})


## A vista balança e assenta; a tontura de verdade (não sair do lugar) é do motor.
func _settle() -> void:
	var left := clampf(1.0 - _age / DAZE_S, 0.0, 1.0)
	if state.get("mine") is Dictionary:
		left = maxf(left, 0.35 * (1.0 - share()))
	force = left
	(edge.material as ShaderMaterial).set_shader_parameter("force", left)
	if _moves():
		app.rig.fx_fov = sin(_age * 2.6) * 5.0 * left


## Desistiu: o corpo é devolvido já; o motor diz depois o que isso custou, ou que já não dava.
func let_go() -> void:
	if gone or arriving:
		return
	gone = true
	_shatter()
	_undress()
	while not _started and is_inside_tree(): # o pedido ainda não voltou: só depois dele há do que desistir
		await get_tree().process_frame
	if not is_inside_tree():
		return
	var response: Dictionary = await data.give_up(player)
	if not is_inside_tree():
		return
	if response.status == 409: # já não dava, ou já não há corpo: a pergunta seguinte diz qual
		response = await data.crossing(player)
		if not is_inside_tree():
			return
	if response.status == 200 and response.body is Dictionary:
		var mine: Variant = response.body.get("mine")
		if bool(response.body.leaving) or mine is Dictionary:
			cover_wanted.emit()
			return
		over.emit(Words.ended(response.body.last) if response.body.get("last") is Dictionary else "Você desistiu.")
		return
	over.emit(LOST if response.status == 404 else data.refusal(response))


func _cover() -> void:
	gone = true
	panel.visible = false
	cover_wanted.emit()


func _finish(why: String) -> void:
	gone = true
	_shatter()
	_undress()
	over.emit(why)


## O anel se parte à vista, e some sozinho: a cena já pode ir embora.
func _shatter() -> void:
	if ring == null or ring.broken() or not is_inside_tree():
		return
	var old := panel
	panel = null
	edge.visible = false
	old.reparent(app)
	ring.break_up()
	app.get_tree().create_timer(Ring.BREAK_S).timeout.connect(func(): if is_instance_valid(old): old.queue_free())


## Apaga o que esta cena acendeu.
func _undress() -> void:
	set_process(false)
	if panel != null:
		panel.visible = false
	if not is_instance_valid(app):
		return
	app.rig.fx_fov = 0.0
	_clear_view(false)
	if sound != null:
		sound.swell(0.0)
	glow.undress()


func _exit_tree() -> void:
	_undress()
