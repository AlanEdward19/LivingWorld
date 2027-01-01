extends Control
## #1361: o quanto falta para o teto de quem corre e para o corpo dele se esgotar. Os números são do motor (`runCeiling`, `runLeftS` da pose); aqui só se desenham.
## Nasce com a corrida por poder e some com ela.

const WIDE := 220.0
const WORDS := 560.0 ## o texto passa da barra: "260 m/s · segure para acelerar" não cabe nela
const NEAR := 0.9 ## dali para cima o gasto dispara: a barra muda de cor
const SOON_S := 6.0

var near := 0.0 ## 0..1 do próprio teto
var left_s := INF ## segundos de quem joga até o fôlego faltar ou a fome derrubar
var breath := -1.0 ## 0..1 do fôlego; -1 = não gasta fôlego
var pace := 100 ## o ritmo que a roda segura (%)
var hungry := false ## é a fome, não o fôlego, que vai derrubá-lo primeiro
var slow := 1.0 ## #1456: quanto do tempo de todos o mundo anda
var gains := 0.0 ## s: ainda ganha velocidade
var mps := 0.0
var _shown := 0.0
var _drawn := Vector4i(-1, -1, -1, -1)


func _init() -> void:
	set_anchors_preset(Control.PRESET_CENTER_BOTTOM)
	offset_left = -WIDE / 2.0
	offset_right = WIDE / 2.0
	offset_top = -190.0 # acima dos avisos compactos do jogo (`app.gd`, até 150 da base)
	offset_bottom = -154.0
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func show_run(speed: float, share: float, seconds: float, delta: float, air: float = -1.0, held: int = 100, empty: bool = false) -> void:
	visible = true
	gains = move_toward(gains, 1.0 if speed > mps + 0.05 else 0.0, delta * (30.0 if speed > mps + 0.05 else 2.0))
	mps = speed
	near = clampf(share, 0.0, 1.0)
	left_s = seconds
	breath = air
	hungry = empty
	pace = held
	_shown = lerpf(_shown, near, 1.0 - exp(-8.0 * delta))
	var now := Vector4i(roundi(mps), floori(minf(left_s, 999.0)), int(gains > 0.0) + 2 * int(near >= NEAR) + 4 * pace, roundi(_shown * WIDE) + 1000 * roundi(breath * WIDE) + 1000000 * mini(slower_of(slow), 400))
	if now != _drawn: # escrever o texto custa: só quando algo do que se vê mudou
		_drawn = now
		queue_redraw()


## Quantas vezes mais devagar o mundo anda.
static func slower_of(scale: float) -> int:
	return roundi(1.0 / maxf(scale, 0.001))


## Enquanto acelera, diz como: "28 m/s · segure para acelerar". Depois, "28 m/s", com o fôlego quando ele já conta: "260 m/s · 7 s de fôlego".
static func text_of(speed: float, seconds: float, faster := false, empty := false) -> String:
	var said := "%d m/s" % roundi(speed)
	if faster and seconds > SOON_S:
		return said + " · segure para acelerar"
	return said if seconds > 120.0 else "%s · %d s %s" % [said, maxi(0, floori(seconds)), "até desmaiar de fome" if empty else "de fôlego"]


func _draw() -> void:
	var font := get_theme_default_font()
	var forced := pace > 100
	var tint := Color("ff5a4a") if forced else Color("ff8a6b") if left_s < SOON_S else Color("ffd27a") if near >= NEAR else Color("e8f4ff")
	var words := "%d m/s · além do limite: uma batida agora mata" % roundi(mps) if forced else text_of(mps, left_s, gains > 0.0, hungry) + (" · ritmo %d%%" % pace if pace < 100 else "")
	if slower_of(slow) > 1:
		words += " · mundo %d× mais lento" % slower_of(slow)
	draw_string_outline(font, Vector2((WIDE - WORDS) / 2.0, 12), tr(words), HORIZONTAL_ALIGNMENT_CENTER, WORDS, 15, 5, Color(0, 0, 0, 0.8))
	draw_string(font, Vector2((WIDE - WORDS) / 2.0, 12), tr(words), HORIZONTAL_ALIGNMENT_CENTER, WORDS, 15, tint)
	draw_rect(Rect2(0, 19, WIDE, 6), Color(0, 0, 0, 0.55))
	draw_rect(Rect2(1, 20, (WIDE - 2.0) * _shown, 4), tint)
	draw_rect(Rect2(WIDE * NEAR, 18, 1, 8), Color(1, 1, 1, 0.7)) # onde o esforço começa a pesar
	if breath >= 0.0: # o fôlego, embaixo da velocidade
		draw_rect(Rect2(0, 27, WIDE, 6), Color(0, 0, 0, 0.55))
		draw_rect(Rect2(1, 28, (WIDE - 2.0) * breath, 4), Color("ff8a6b") if breath < 0.2 else Color("8fe0c0"))
