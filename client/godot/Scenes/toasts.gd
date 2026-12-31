extends VBoxContainer
## Avisos de eventos notáveis do mundo (texto vem do servidor em `events[].label`), com histórico.

const MAX_VISIBLE := 3 ## #222: no máximo três avisos; a lista completa fica em Acontecimentos
const LIFETIME := 7.0
const COMPACT_LIFETIME := 4.0 ## #543: no modo jogador o aviso comum dura 4 s (o segurado, `hold`, fica mais)
const COMPACT_SIZE := 14
const PILL_PAD := Vector2(20, 8) ## px de margem do fundo do aviso (horizontal, vertical)
## AD-197p: no modo jogador os avisos são discretos: menores, no máximo três, centralizados acima do rodapé.
var compact := false
var max_width := 0.0 ## #543: px: o aviso mais largo que isto quebra em linhas (0 = sem limite); o HUD do jogador diz
var max_height := 0.0 ## #543: px da pilha: passando disso sai o aviso mais velho (0 = sem limite); a pilha nunca desce sobre a dica do E

var history: Array[String] = []
var _items: Array = [] ## [{label: Label, born: float}]
var _clock := 0.0


func _init() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	alignment = BoxContainer.ALIGNMENT_END


## #1369: até onde (px) a pilha de avisos do alto da tela desce agora; 0 sem aviso ou com a pilha no rodapé.
func bottom() -> float:
	var last := 0.0
	for item in _items:
		if is_instance_valid(item.label) and item.label.is_visible_in_tree():
			last = maxf(last, item.label.get_global_rect().end.y)
	return last if is_inside_tree() and last < get_viewport_rect().size.y * 0.4 else 0.0


## #222: acontecimento do mundo só entra no histórico (a lista "Acontecimentos" mostra e avisa quantos chegaram); a tela fica livre.
func record(text: String) -> void:
	history.append(text)


## `event` marca aviso de acontecimento do mundo (o modo jogador limpa esses; os avisos do motor ao jogador ficam).
func push(text: String, event: bool = false, hold: float = 0.0, tint: Color = Color.TRANSPARENT) -> void: # #207: `tint` = a cor própria do aviso
	for item in _items: # #222: o mesmo aviso ainda na tela não se repete; só renova. #271: nem entra de novo no histórico ("Contratado" aparecia duas vezes: o aviso e o aviso segurado)
		if is_instance_valid(item.label) and item.label.text == "• " + text:
			item.born = _clock
			item.life = maxf(float(item.get("life", LIFETIME)), (COMPACT_LIFETIME if compact else LIFETIME) + hold)
			return
	history.append(text)
	var label := Label.new()
	label.text = "• " + text
	label.add_theme_color_override("font_color", tint if tint.a > 0.0 else Color("ffe9a6") if not compact else Color(1, 1, 1, 0.9))
	label.add_theme_font_size_override("font_size", 16 if not compact else COMPACT_SIZE)
	label.add_theme_constant_override("outline_size", 0 if not compact else 4)
	label.add_theme_color_override("font_outline_color", Color(0, 0, 0, 0.6))
	if compact:
		label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		_fit(label)
	var pill := StyleBoxFlat.new() # #222: fundo escuro: o aviso não some sobre a cena nem se mistura com a ficha
	pill.bg_color = Color(0.05, 0.06, 0.09, 0.78)
	pill.set_corner_radius_all(8)
	pill.content_margin_left = 10
	pill.content_margin_right = 10
	pill.content_margin_top = 4
	pill.content_margin_bottom = 4
	label.add_theme_stylebox_override("normal", pill)
	label.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	alignment = BoxContainer.ALIGNMENT_END if compact else BoxContainer.ALIGNMENT_BEGIN
	add_child(label)
	_items.append({"label": label, "born": _clock, "event": event, "life": (COMPACT_LIFETIME if compact else LIFETIME) + hold}) # #270: `hold` segundos a mais para o que o jogador precisa ler (desfecho da entrevista, falta ao turno)
	while _items.size() > (MAX_VISIBLE if not compact else 2):
		_drop_oldest()
	while compact and max_height > 0.0 and _items.size() > 1 and stack_height() > max_height: # #543: a pilha não desce sobre a dica do E
		_drop_oldest()


func _drop_oldest() -> void:
	var item: Dictionary = _items.pop_front()
	remove_child(item.label)
	item.label.queue_free()


## #543: o aviso que passa de `max_width` quebra em linhas com essa largura; o curto fica do tamanho do texto.
func _fit(label: Label) -> void:
	if max_width <= 0.0:
		return
	var wide := _text_width(label.text) + PILL_PAD.x > max_width
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART if wide else TextServer.AUTOWRAP_OFF
	label.custom_minimum_size.x = max_width if wide else 0.0


func _notification(what: int) -> void:
	if what == NOTIFICATION_TRANSLATION_CHANGED and compact: # #1373
		for item in _items:
			_fit(item.label)


func _text_width(text: String) -> float:
	return get_theme_default_font().get_string_size(tr(text), HORIZONTAL_ALIGNMENT_LEFT, -1, COMPACT_SIZE).x


## #543: a altura da pilha de avisos (px), pelo texto e pela largura de cada um (sem esperar o layout do quadro).
func stack_height() -> float:
	var font := get_theme_default_font()
	var total := 0.0
	for item in _items:
		var label: Label = item.label
		var width := label.custom_minimum_size.x - PILL_PAD.x if label.autowrap_mode != TextServer.AUTOWRAP_OFF else -1.0
		total += font.get_multiline_string_size(tr(label.text), HORIZONTAL_ALIGNMENT_LEFT, width, COMPACT_SIZE).y + PILL_PAD.y
	return total + maxf(0.0, _items.size() - 1) * float(get_theme_constant("separation"))


## #543: a largura e a altura que a pilha tem agora (o HUD do jogador diz): os avisos se ajustam e o mais velho sai se não couber.
func set_limits(width: float, height: float) -> void:
	max_height = height
	if not is_equal_approx(width, max_width):
		max_width = width
		if compact:
			for item in _items:
				_fit(item.label)
	while compact and max_height > 0.0 and _items.size() > 1 and stack_height() > max_height:
		_drop_oldest()


## AD-197p: tira da tela os avisos de acontecimento (o modo jogador começa sem eles sobre a cena).
func clear_events() -> void:
	for item in _items.duplicate():
		if item.get("event", false):
			item.label.queue_free()
			_items.erase(item)


## #270: tira o aviso que acabou de perder o sentido ("Indo: Escritório…" some ao chegar).
func dismiss(prefix: String) -> void:
	for item in _items.duplicate():
		if is_instance_valid(item.label) and item.label.text.trim_prefix("• ").begins_with(prefix):
			item.label.queue_free()
			_items.erase(item)


func visible_texts() -> Array:
	return _items.map(func(item): return item.label.text.trim_prefix("• "))


func _process(delta: float) -> void:
	_clock += delta
	for item in _items.duplicate():
		var age: float = _clock - item.born
		var life: float = float(item.get("life", LIFETIME))
		item.label.modulate.a = clampf((life - age) / 1.5, 0.0, 1.0)
		if age >= life:
			item.label.queue_free()
			_items.erase(item)
