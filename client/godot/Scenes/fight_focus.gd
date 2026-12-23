extends Node
## #929: na luta a interface do jogador se recolhe sozinha: ficam a saúde, os poderes, a mira, o relógio e os avisos; o resto do cartão, a faixa
## de teclas, a meta, a relação e os botões do turno saem aos poucos e voltam do mesmo jeito quando a luta acaba.
## Só lê o que o motor já disse, e só quando ele diz: golpe aceito ou recebido e guarda aceita (`pose.combat`), poder em uso (`power.casts`)
## e a forma que acaba (`formEndsInMs`; a que fica vestida como roupa não conta). Nada roda por quadro: um Timer e um Tween, só na mudança.
## A necessidade na linha vermelha e a dica do motor (`needHint`) seguem no cartão. A tecla `show_all` mostra tudo até a luta acabar.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")

const QUIET_S := 10.0 ## segundos sem golpe nem poder até a interface voltar (dois golpes seguidos não a fazem piscar)
const FADE_S := 0.25 ## o esmaecer; o cartão muda de altura noutro tanto

var frame ## player_frame.gd
var wanted: Callable = func() -> bool: return true ## a opção em Geral
var fighting := false
var in_form := false ## uma forma que gasta energia ou tem prazo
var showing_all := false ## o jogador pediu tudo de volta nesta luta
var on := false ## recolhida
var fade_s := FADE_S
var quiet: Timer
var _tween: Tween


func setup(p_frame) -> void:
	name = "FightFocus"
	frame = p_frame
	quiet = Timer.new()
	quiet.one_shot = true
	quiet.wait_time = QUIET_S
	quiet.timeout.connect(_calm)
	add_child(quiet)


## O motor disse que o corpo bateu, apanhou, se defendeu ou usou um poder.
func note() -> void:
	fighting = true
	if quiet.is_inside_tree():
		quiet.start()
	refresh()


func hold_form(active: bool) -> void:
	if active != in_form:
		in_form = active
		refresh()


## Com o mundo parado (janela aberta, pausa) a luta também está parada: a espera recomeça.
func _calm() -> void:
	if frame.blocked or frame.speed_now == 0:
		quiet.start()
		return
	fighting = false
	refresh()


## A tecla: mostra tudo até a luta acabar; de novo, recolhe. Falso = não há luta, a tecla não faz nada.
func toggle() -> bool:
	if not (on or showing_all):
		return false
	showing_all = not showing_all
	refresh()
	return true


## O corpo foi largado ou trocado: tudo de volta, sem animação.
func reset() -> void:
	fighting = false
	in_form = false
	showing_all = false
	quiet.stop()
	if on:
		on = false
		_settle()


func refresh() -> void:
	if not fighting and not in_form:
		showing_all = false
	var now: bool = (fighting or in_form) and not showing_all and wanted.call()
	if now == on:
		return
	on = now
	if on:
		_fold()
	else:
		_unfold()


## A ficha chegou no meio da luta: a necessidade que caiu na linha vermelha aparece, a que saiu dela se vai.
func sync() -> void:
	if on and (_tween == null or not _tween.is_running()):
		_place(true)


func _start() -> Tween:
	if _tween != null:
		_tween.kill()
	_tween = create_tween().set_parallel()
	return _tween


func _fold() -> void:
	if not is_inside_tree():
		_settle()
		return
	var tween := _start()
	for part: Control in frame.life_parts():
		tween.tween_property(part, "modulate:a", 0.0, fade_s)
	_sides(tween, 0.0)
	tween.chain().tween_callback(_resize.bind(true))


func _unfold() -> void:
	if not is_inside_tree():
		_settle()
		return
	_start().tween_callback(_resize.bind(false))


## O cartão vai da altura de agora à do novo conteúdo; ao abrir, as linhas só aparecem com ele já aberto.
func _resize(folded: bool) -> void:
	var card: Control = frame.card
	var from: float = card.size.y
	_place(folded)
	var to: float = card.get_child(0).get_combined_minimum_size().y + _padding(card)
	if not folded:
		for part: Control in frame.life_parts():
			part.visible = false
	card.custom_minimum_size.y = from
	var tween := _start()
	tween.tween_property(card, "custom_minimum_size:y", to, fade_s)
	tween.chain().tween_callback(func():
		_place(folded) # o que mudou durante a animação (a fila, uma necessidade crítica) entra aqui
		card.custom_minimum_size.y = 0.0)
	if folded:
		return
	for part: Control in frame.life_parts(true): # tudo, não só o que saiu: a fila pode ter esvaziado no meio da luta
		tween.tween_property(part, "modulate:a", 1.0, fade_s)
	_sides(tween, 1.0)


static func _padding(card: Control) -> float:
	var style := card.get_theme_stylebox("panel")
	return style.get_minimum_size().y if style != null else 0.0


func _sides(tween: Tween, to: float) -> void:
	for side: Array in frame.fight_sides():
		tween.tween_property(side[0], side[1], to, fade_s)


## O estado final, sem animação.
func _settle() -> void:
	if _tween != null:
		_tween.kill()
	frame.card.custom_minimum_size.y = 0.0
	_place(on)
	if not on:
		for part: Control in frame.life_parts(true):
			part.modulate.a = 1.0
	for side: Array in frame.fight_sides():
		side[0].set_indexed(side[1], 0.0 if on else 1.0)


func _place(folded: bool) -> void:
	frame.place_fight(folded)
