extends Node
## #1167: a passagem de OUTRA pessoa, vista por quem joga perto dela. Nasce quando o motor registra uma etapa e some quando não há mais nada a
## perceber: sem isso não há nó nem pedido. Quem percebe, e se viu, ouviu ou só sentiu o chão, é o motor que diz (`near` de `/multiverse/crossing`);
## de quem só se ouviu, nada se desenha.

signal over()

const Glow := preload("res://Scenes/multiverse/passage_glow.gd")
const Sound := preload("res://Scenes/multiverse/passage_sound.gd")
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const Grid := preload("res://Scenes/grid.gd")
const POLL_S := 0.25
const PATIENCE_S := 2.0 ## sem nada a perceber por tanto tempo: acabou
const SHAKE_EVERY_S := 0.22

var app
var data
var player := ""
var sound: Sound
var people := {} ## quem (ou onde, se ele não viu quem) -> {near, glow, force}
var _asked := false
var _since := POLL_S
var _quiet := 0.0
var _shook := 0.0
var _at_ms := 0.0
var _heard_ms := 0


func setup(p_app, p_data, p_player: String) -> void:
	name = "PassageWatch"
	app = p_app
	data = p_data
	player = p_player


## Outra etapa começou por perto: pergunta já.
func wake() -> void:
	_quiet = 0.0
	_since = POLL_S


func _process(delta: float) -> void:
	if not app.player_hud.is_active or app.player_hud.player_id != player:
		over.emit()
		return
	_since += delta
	_quiet = 0.0 if not people.is_empty() else _quiet + delta
	if _quiet >= PATIENCE_S:
		over.emit()
		return
	if not _asked and _since >= POLL_S:
		_listen()
	_grow(delta)


func _listen() -> void:
	_asked = true
	_since = 0.0
	var response: Dictionary = await data.crossing(player)
	_asked = false
	if is_inside_tree():
		hear(response.body if response.ok else {})


func hear(body: Dictionary) -> void:
	_at_ms = float(body.get("atMs", 0))
	_heard_ms = Time.get_ticks_msec()
	var seen := {}
	for near in body.get("near", []):
		var key: Variant = int(near.npcId) if near.get("npcId") != null else "%d,%d" % [int(near.x), int(near.y)]
		var one: Dictionary = people.get(key, {"glow": Glow.new(app), "force": 0.0, "near": {}})
		if one.near.is_empty():
			_first(near)
		one.near = near
		seen[key] = one
	for key in people:
		if not seen.has(key):
			people[key].glow.undress()
	people = seen


func _first(near: Dictionary) -> void:
	if near.get("npcId") == null:
		app.toasts.push(Words.UNSEEN.get(String(near.sense), Words.UNSEEN.sound))
	elif String(near.step) == "arrive" and _body(near) != null and Glow.PortalDoor.layer_of(app) != null:
		app.world_view.npcs.powers.fall(_body(near))


func _body(near: Dictionary) -> Node3D:
	var node = app.world_view.npc_nodes.get(int(near.npcId)) if near.get("npcId") != null else null
	return node if is_instance_valid(node) else null


func _grow(delta: float) -> void:
	if people.is_empty():
		if sound != null:
			sound.swell(0.0)
		return
	var rate: float = app.player_hud.world_rate if app.player_hud.world_rate > 0.0 else 1.0
	var now := _at_ms + (Time.get_ticks_msec() - _heard_ms) * rate
	var loud := 0.0
	var quake := 0.0
	for one in people.values():
		var near: Dictionary = one.near
		var step := String(near.step)
		var part := clampf((now - float(near.sinceMs)) / maxf(float(near.endsMs) - float(near.sinceMs), 1.0), 0.0, 1.0)
		one.force = move_toward(one.force, Glow.goal(step, part), delta * (0.8 if step != "arrive" else 4.0))
		one.glow.dress(_body(near), step, one.force)
		loud = maxf(loud, one.force * _close(near, float(near.soundM)))
		quake = maxf(quake, one.force * _close(near, float(near.tremorM)))
	if loud > 0.0 and sound == null:
		sound = Sound.new()
		sound.muted = app.ambience.muted
		add_child(sound)
	if sound != null:
		sound.swell(loud)
	_shook += delta
	if quake > 0.0 and _shook >= SHAKE_EVERY_S:
		_shook = 0.0
		app.rig.shake_enabled = app.settings == null or app.settings.shake
		app.rig.add_shake(0.18 * quake)


## 1 = ali; 0 = no limite do que alcança.
func _close(near: Dictionary, reach_m: float) -> float:
	var me = app.player_actor()
	if me == null or reach_m <= 0.0:
		return 0.0
	return clampf(1.0 - Vector2(me.position.x, me.position.z).distance_to((Vector2(float(near.x), float(near.y)) + Vector2(0.5, 0.5)) * Grid.CELL) / (Grid.units(reach_m) * Grid.CELL), 0.0, 1.0)


func _exit_tree() -> void:
	for one in people.values():
		one.glow.undress()
	people = {}
