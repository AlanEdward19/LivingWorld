extends CanvasLayer
## #1369: a câmera lenta na tela: a borda esfria, um anel de ar abre quando o tempo cede e dois tons graves dizem que ele cedeu ou voltou. Nasce no primeiro uso e, desligada, não roda.

const SKIN := preload("res://shaders/power/slow.gdshader")
const IN_S := 0.45
const OUT_S := 0.3
const WAVE_S := 0.7
const RATE := 22050

var on := false
var weight := 0.0
var calm := false ## menos movimento na tela: sem o anel
var pane: ColorRect
var voice: AudioStreamPlayer
var _wave := 1.0
var _t := 0.0
static var _tones: Dictionary = {}


func _init() -> void:
	name = "SlowView"
	layer = 0 # por baixo da interface
	pane = ColorRect.new()
	pane.set_anchors_preset(Control.PRESET_FULL_RECT)
	pane.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var skin := ShaderMaterial.new()
	skin.shader = SKIN
	pane.material = skin
	add_child(pane)
	voice = AudioStreamPlayer.new()
	voice.bus = "SFX" if AudioServer.get_bus_index("SFX") >= 0 else "Master"
	voice.volume_db = -9.0
	add_child(voice)
	visible = false
	set_process(false)


func tell(now: bool) -> void:
	if now == on:
		return
	on = now
	_wave = 1.0 if calm or not on else 0.0
	voice.stream = tone(on)
	if voice.is_inside_tree():
		voice.play()
	visible = true
	set_process(true)


func _process(delta: float) -> void:
	weight = move_toward(weight, 1.0 if on else 0.0, delta / (IN_S if on else OUT_S))
	_wave = minf(1.0, _wave + delta / WAVE_S)
	_t += delta
	if weight <= 0.0 and not on:
		visible = false
		set_process(false)
		return
	var skin: ShaderMaterial = pane.material
	var size := pane.get_viewport_rect().size
	skin.set_shader_parameter("strength", smoothstep(0.0, 1.0, weight))
	skin.set_shader_parameter("wave", _wave)
	skin.set_shader_parameter("t", 0.0 if calm else _t)
	skin.set_shader_parameter("aspect", size.x / maxf(size.y, 1.0))


## O tempo cede: um tom que desce; volta: um que sobe. Sintetizado.
static func tone(down: bool) -> AudioStreamWAV:
	if _tones.has(down):
		return _tones[down]
	var long := 0.8 if down else 0.45
	var bytes := PackedByteArray()
	bytes.resize(int(RATE * long) * 2)
	var phase := 0.0
	for i in int(RATE * long):
		var at := i / (RATE * long)
		phase += TAU * (lerpf(190.0, 48.0, sqrt(at)) if down else lerpf(55.0, 210.0, at * at)) / RATE
		var loud := minf(at * 18.0, 1.0) * pow(1.0 - at, 1.6)
		bytes.encode_s16(i * 2, int((sin(phase) * 0.7 + sin(phase * 2.01) * 0.22) * loud * 26000.0))
	var made := AudioStreamWAV.new()
	made.format = AudioStreamWAV.FORMAT_16_BITS
	made.mix_rate = RATE
	made.data = bytes
	_tones[down] = made
	return made
