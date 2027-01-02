extends Node3D
## #1369: a fraqueza sentida (`NpcVisual.power.weak`). Quem joga vê a borda da tela tomar a cor da pedra e ouve o coração; cada pedra tem o seu jeito (`feel`, no dado): a que dói, a que solta os
## freios, a que apaga, a que tira para sempre, a que assombra e a que põe o outro no comando. O corpo de quem está fraco e parado, jogador ou não, cede: joelhos, mão no peito.
## Quanto enfraquece é do motor. Sem ninguém fraco à vista, a conta é uma pergunta ao dicionário.

const Stones := preload("res://Scenes/render/stone_layer.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const SKIN := preload("res://shaders/power/weakened.gdshader")
const LOOK_S := 0.2
const IN := 1.4 ## 1/s: chega aos poucos
const OUT := 0.7 ## e larga devagar
const STILL_MPS := 0.4
## jeito -> veias, cinza (negativo = mais cor), balanço, escuro, imagem dobrada, batidas por segundo, força do coração
const FEELS := {
	"pain": [1.0, 0.75, 1.0, 0.65, 0.0, 1.7, 1.0],
	"euphoria": [0.0, -0.55, 0.5, 0.05, 0.0, 1.9, 0.45],
	"numb": [0.0, 0.45, 0.15, 0.25, 0.0, 0.8, 0.3],
	"hollow": [0.25, 0.95, 0.35, 0.45, 0.0, 0.7, 0.7],
	"dread": [0.35, 0.5, 1.6, 0.8, 0.5, 2.3, 0.8],
	"other": [0.8, 0.3, 0.6, 0.85, 1.0, 1.1, 0.7],
}

var app
var weight := 0.0 ## 0..1: quanto a tela sente agora
var kind := {} ## a pedra que se sente
var canvas: CanvasLayer
var pane: ColorRect
var heart: AudioStreamPlayer
var _goal := 0.0
var _look := 0.0
var _beat := 0.0


static func attach(owner, power_layer) -> Node3D:
	var made := new()
	made.name = "WeakView"
	made.app = owner
	power_layer.add_child(made)
	made.set_process(false)
	return made


func wake(on: bool) -> void:
	if not on:
		_rest()
	set_process(on)


func _process(delta: float) -> void:
	var started := Time.get_ticks_usec()
	step(delta)
	FrameCost.add("weak_view", started)


func step(delta: float) -> void:
	_look -= delta
	if _look <= 0.0:
		_look = LOOK_S
		_watch()
	if _goal == 0.0 and weight == 0.0:
		return
	weight = move_toward(weight, _goal, (IN if _goal > weight else OUT) * delta)
	_paint(delta)


## O quanto quem joga está fraco, do motor.
func _watch() -> void:
	var hud = app.player_hud
	var mine: int = hud.npc_id if hud != null and hud.is_active else -1
	var weak: Dictionary = app.store.npcs.get(mine, {}).get("power", {}).get("weak", {}) if app.store != null else {}
	_goal = clampf(float(weak.get("strength", 0)) / 100.0, 0.0, 1.0)
	if _goal > 0.0:
		kind = kind_of(weak)


## De que cor é a fraqueza: a da pedra ou, para o que não é pedra, a do elemento (#1426: o gelo é azul, não verde).
static func kind_of(weak: Dictionary) -> Dictionary:
	var stone: Dictionary = Stones.kinds.get(String(weak.get("type", "")), {})
	if not stone.is_empty() or weak.get("color") == null:
		return stone
	return {"light": Color.from_string(String(weak.color), Color("7dff5c"))}


## Quanto o corpo parado cede (0 = nada): só com a pedra que tira a força ou assombra. Vale para qualquer um, pelo diretor dos poderes.
static func slumps(weak: Dictionary) -> float:
	var share := clampf(float(weak.get("strength", 0)) / 100.0, 0.0, 1.0)
	return share if share >= 0.3 and String(Stones.kinds.get(String(weak.get("type", "")), {}).get("feel", "pain")) in ["pain", "hollow", "dread"] else 0.0


func _paint(delta: float) -> void:
	if pane == null:
		if weight <= 0.0:
			return
		_build()
	var on := weight > 0.004
	pane.visible = on
	var feel: Array = FEELS.get(String(kind.get("feel", "pain")), FEELS.pain)
	var much: float = float(app.settings.get("speed_view")) if app.settings != null else 1.0 # quem pediu menos movimento na tela sente menos balanço
	var calm: bool = app.settings != null and app.settings.reduce_flash
	var before := _beat
	_beat = fposmod(_beat + delta * feel[5] * (0.8 + 0.4 * weight), 1.0)
	var pulse := exp(-_beat * 7.0) + 0.6 * exp(-absf(_beat - 0.26) * 16.0) # tum-tum
	if _beat < before:
		_thump(feel[6])
	if not on:
		return
	var skin: ShaderMaterial = pane.material
	var size := pane.get_viewport_rect().size
	skin.set_shader_parameter("strength", weight)
	skin.set_shader_parameter("beat", clampf(pulse, 0.0, 1.0) * (0.25 if calm else 1.0))
	skin.set_shader_parameter("tint", kind.get("light", Color("7dff5c")))
	skin.set_shader_parameter("veins", feel[0])
	skin.set_shader_parameter("grey", feel[1])
	skin.set_shader_parameter("sway", feel[2] * much)
	skin.set_shader_parameter("dark", feel[3])
	skin.set_shader_parameter("split", feel[4] * much)
	skin.set_shader_parameter("aspect", size.x / maxf(size.y, 1.0))


func _build() -> void:
	canvas = CanvasLayer.new()
	canvas.layer = 0 # por baixo da interface: o texto segue legível
	pane = ColorRect.new()
	pane.set_anchors_preset(Control.PRESET_FULL_RECT)
	pane.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var skin := ShaderMaterial.new()
	skin.shader = SKIN
	pane.material = skin
	canvas.add_child(pane)
	add_child(canvas)
	heart = AudioStreamPlayer.new()
	heart.stream = heartbeat()
	heart.bus = "SFX" if AudioServer.get_bus_index("SFX") >= 0 else "Master"
	add_child(heart)


func _thump(loud: float) -> void:
	if heart != null and weight > 0.05:
		heart.volume_db = linear_to_db(maxf(loud * weight * 0.8, 0.0001))
		heart.play()


## Dois baques graves, sintetizados.
static func heartbeat() -> AudioStreamWAV:
	const RATE := 22050
	var bytes := PackedByteArray()
	bytes.resize(int(RATE * 0.5) * 2)
	for i in bytes.size() / 2:
		var t := float(i) / RATE
		var v := 0.0
		for hit in [[0.0, 1.0], [0.21, 0.65]]:
			var s: float = t - hit[0]
			if s >= 0.0:
				v += sin(TAU * (52.0 * s + 1.6 * (1.0 - exp(-s * 30.0)))) * exp(-s * 17.0) * minf(s * 220.0, 1.0) * hit[1]
		bytes.encode_s16(i * 2, int(clampf(v * 0.85, -1.0, 1.0) * 32767.0))
	var wav := AudioStreamWAV.new()
	wav.format = AudioStreamWAV.FORMAT_16_BITS
	wav.mix_rate = RATE
	wav.data = bytes
	return wav


func _rest() -> void:
	weight = 0.0
	_goal = 0.0
	if pane != null:
		pane.visible = false


func _exit_tree() -> void:
	_rest()
