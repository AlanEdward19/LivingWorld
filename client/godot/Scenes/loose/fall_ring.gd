extends Control
## #1441: quanto falta para o corpo de quem joga se levantar, num anel junto dele, com o motivo em uma ou duas palavras. O instante é do motor (`upMs` do `thrown`);
## aqui ele vira segundos de quem joga pelo ritmo do mundo agora. Nasce com a primeira queda; de pé, não desenha nem conta.

const Clock := preload("res://Scenes/speed/speed_clock.gd")

const RADIUS := 25.0
const THICK := 5.0
const SIDE := 62.0 ## px à direita do corpo: não cobre a cara de quem caiu
const LEAST_MS := 400.0 ## um tropeço mais curto que isto não pede anel
const WORDS := {"derrapagem": "Derrapou", "batida": "Bateu", "corda": "Tropeçou", "parede": "Caiu", "telhado": "Caiu", "voo": "Caiu", "agua": "Afundou", "freada": "Bateu", "golpe": "Levou um golpe",
	"gelo": "Preso no gelo: force andando", "disparo": "Foi atingido", "estouro": "Explosão", "corpo": "Trombou", "veiculo": "Atropelado", "vento": "Vendaval", "desabamento": "Desabamento", "solto": "Caiu"}

var actor = null
var path := {}
var now_ms := Callable() ## () -> o instante do mundo
var left_s := 0.0 ## segundos de quem joga
var said := ""
var share := 0.0 ## 0..1 do que já passou
var _drawn := Vector3i(-1, -1, -1)


func _init() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	visible = false
	set_process(false)


func follow(body, thrown: Dictionary) -> void:
	actor = body
	path = thrown
	visible = false
	set_process(true)


func clear() -> void:
	actor = null
	path = {}
	visible = false
	set_process(false)


## O que o anel diz neste instante: {left: segundos de quem joga, share: 0..1, said, paused}; vazio = de pé. `rate`: segundos de mundo por segundo de tela.
static func reading(thrown: Dictionary, now: float, rate: float, stopped: bool) -> Dictionary:
	if thrown.is_empty() or not thrown.how in ["fall", "throw", "hold"] or now >= thrown.up or thrown.up - thrown.start < LEAST_MS:
		return {}
	var left := (float(thrown.up) - now) / 1000.0 / maxf(rate, 0.001)
	return {"left": left, "share": clampf((now - thrown.start) / (thrown.up - thrown.start), 0.0, 1.0), "paused": stopped, "said": word_of(thrown)}


static func word_of(thrown: Dictionary) -> String:
	return "Desmaiou" if thrown.out else String(WORDS.get(thrown.cause, "Caiu")) if String(thrown.get("said", "")) == "" else String(thrown.said) # #1426: o que o atingiu, do dado


## "45", "3", "0,8": o fim se conta em décimos.
static func left_text(seconds: float) -> String:
	return str(ceili(seconds)) if seconds >= 1.0 else ("%.1f" % maxf(seconds, 0.1)).replace(".", ",")


func _process(_delta: float) -> void:
	if not is_instance_valid(actor) or not now_ms.is_valid() or actor.get("driven") == false or now_ms.call() >= path.get("up", 0.0): # outro corpo, ou já de pé
		clear()
		return
	var halted := Clock.stopped()
	var read := reading(path, now_ms.call(), Clock.rate() if not halted else 1.0, halted)
	var camera := get_viewport().get_camera_3d()
	visible = not read.is_empty() and camera != null and not camera.is_position_behind(actor.global_position)
	if not visible:
		return
	left_s = read.left
	share = read.share
	said = "%s · pausado" % read.said if halted else read.said
	var at := camera.unproject_position(actor.global_position + Vector3.UP * 0.3) + Vector2(SIDE, -SIDE * 0.4)
	var room := get_viewport_rect().size
	position = at.clamp(Vector2(RADIUS * 2.0, RADIUS * 2.0), room - Vector2(RADIUS * 6.0, RADIUS * 3.0)).round()
	var now := Vector3i(roundi(share * 360.0), ceili(left_s * 10.0), int(halted))
	if now != _drawn:
		_drawn = now
		queue_redraw()


func _draw() -> void:
	var font := get_theme_default_font()
	var tint := Color("ff8a6b") if bool(path.get("out", false)) else Color.from_string(String(path.get("color", "")), Color("ffd27a"))
	draw_circle(Vector2.ZERO, RADIUS + THICK, Color(0, 0, 0, 0.5))
	draw_arc(Vector2.ZERO, RADIUS, 0.0, TAU, 40, Color(1, 1, 1, 0.18), THICK, true)
	if share > 0.0:
		draw_arc(Vector2.ZERO, RADIUS, -PI / 2.0, -PI / 2.0 + TAU * share, 40, tint, THICK, true)
	if _drawn.z == 0:
		draw_string(font, Vector2(-RADIUS, 7), left_text(left_s), HORIZONTAL_ALIGNMENT_CENTER, RADIUS * 2.0, 19, Color.WHITE)
	else: # parado, o número não anda: duas barras no lugar dele
		draw_rect(Rect2(-7, -8, 5, 16), Color.WHITE)
		draw_rect(Rect2(2, -8, 5, 16), Color.WHITE)
	var from := Vector2(RADIUS + THICK + 6.0, 6)
	draw_string_outline(font, from, tr(said), HORIZONTAL_ALIGNMENT_LEFT, -1, 17, 5, Color(0, 0, 0, 0.8))
	draw_string(font, from, tr(said), HORIZONTAL_ALIGNMENT_LEFT, -1, 17, tint)
