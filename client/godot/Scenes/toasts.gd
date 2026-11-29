extends VBoxContainer
## Avisos de eventos notáveis do mundo (texto vem do servidor em `events[].label`), com histórico.

const MAX_VISIBLE := 3 ## #222: no máximo três avisos; a lista completa fica em Acontecimentos
const LIFETIME := 7.0
## AD-197p: no modo jogador os avisos são discretos: menores, no máximo três, centralizados acima do rodapé.
var compact := false

var history: Array[String] = []
var _items: Array = [] ## [{label: Label, born: float}]
var _clock := 0.0


func _init() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	alignment = BoxContainer.ALIGNMENT_END


## #222: acontecimento do mundo só entra no histórico (a lista "Acontecimentos" mostra e avisa quantos chegaram); a tela fica livre.
func record(text: String) -> void:
	history.append(text)


## `event` marca aviso de acontecimento do mundo (o modo jogador limpa esses; os avisos do motor ao jogador ficam).
func push(text: String, event: bool = false, hold: float = 0.0) -> void:
	for item in _items: # #222: o mesmo aviso ainda na tela não se repete; só renova. #271: nem entra de novo no histórico ("Contratado" aparecia duas vezes: o aviso e o aviso segurado)
		if is_instance_valid(item.label) and item.label.text == "• " + text:
			item.born = _clock
			item.life = maxf(float(item.get("life", LIFETIME)), LIFETIME + hold)
			return
	history.append(text)
	var label := Label.new()
	label.text = "• " + text
	label.add_theme_color_override("font_color", Color("ffe9a6") if not compact else Color(1, 1, 1, 0.9))
	label.add_theme_font_size_override("font_size", 16 if not compact else 14)
	label.add_theme_constant_override("outline_size", 0 if not compact else 4)
	label.add_theme_color_override("font_outline_color", Color(0, 0, 0, 0.6))
	if compact:
		label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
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
	_items.append({"label": label, "born": _clock, "event": event, "life": LIFETIME + hold}) # #270: `hold` segundos a mais para o que o jogador precisa ler (desfecho da entrevista, falta ao turno)
	while _items.size() > (MAX_VISIBLE if not compact else 2):
		_items.pop_front().label.queue_free()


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
