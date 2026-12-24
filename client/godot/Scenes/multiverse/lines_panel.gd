extends VBoxContainer
## #695: "As linhas": a árvore em cima, as duas linhas lado a lado embaixo ("aqui fulano não morreu") e o que dá para fazer com a escolhida.

signal enter_asked(universe: Dictionary)
signal delete_asked(universe: Dictionary)

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const LineTree := preload("res://Scenes/multiverse/line_tree.gd")
const SETTLE_S := 0.15
const TREE_ROWS := 6 ## mais que isto rola

var data
var calendar := {}
var creator := false ## quem criou o mundo vê a história toda; quem só joga, a de quem ele conhece
var player_id := ""
var tree: LineTree
var base := {} ## com quem se compara: a linha aberta, ou a que o jogador fixou
var summary: Label
var sides: Array[VBoxContainer] = []
var pin_button: Button
var delete_button: Button
var enter_button: Button
var diff := {} ## a comparação à vista ({} = nenhuma ou ainda não chegou)
var _scroll: ScrollContainer
var _asks := 0


func _ready() -> void:
	add_theme_constant_override("separation", 12)
	_scroll = ScrollContainer.new()
	_scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	add_child(_scroll)
	tree = LineTree.new()
	tree.picked.connect(func(_u): _compare())
	_scroll.add_child(tree)
	summary = Kit.title("", 16, self, Kit.SOFT)
	var cards := Kit.row(self, 18)
	for _i in 2:
		var frame := PanelContainer.new()
		frame.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		frame.custom_minimum_size.y = 190
		cards.add_child(frame)
		var box := VBoxContainer.new()
		box.add_theme_constant_override("separation", 5)
		frame.add_child(box)
		sides.append(box)
	var buttons := Kit.row(self)
	buttons.alignment = BoxContainer.ALIGNMENT_CENTER
	pin_button = Kit.button("", buttons, _pin)
	delete_button = Kit.button("Apagar esta linha", buttons, func(): delete_asked.emit(tree.current()))
	enter_button = Kit.button("Ir para esta linha", buttons, func(): enter_asked.emit(tree.current()))
	enter_button.add_theme_color_override("font_color", Kit.GOLD)
	refresh()


## Relê a lista do `data` (depois de apagar uma linha, por exemplo).
func refresh() -> void:
	var keep := String(tree.current().get("id", ""))
	base = data.universe(String(base.get("id", "")))
	if base.is_empty():
		base = data.current()
	tree.base_id = String(base.get("id", ""))
	_scroll.custom_minimum_size.y = minf(data.universes.size(), TREE_ROWS) * LineTree.ROW + 8.0
	tree.show_lines(data.universes, keep if not data.universe(keep).is_empty() else "")


func _pin() -> void:
	base = tree.current() if String(tree.current().id) != String(base.id) else data.current()
	tree.base_id = String(base.id)
	tree.queue_redraw()
	_compare()


func _compare() -> void:
	_asks += 1
	var mine := _asks
	var chosen := tree.current()
	diff = {}
	_show_buttons(chosen)
	var same := String(chosen.id) == String(base.id)
	for i in 2:
		_clear(sides[i])
	Kit.text(String(base.name), sides[0], 20, Color.WHITE)
	if same:
		summary.text = "Escolha outra linha para ver o que mudou entre as duas." if data.universes.size() > 1 else "Só existe esta linha. Voltar no tempo abre outra."
		_describe(chosen, sides[0])
		return
	Kit.text(String(chosen.name), sides[1], 20, Color.WHITE)
	summary.text = "Comparando as duas histórias…"
	await get_tree().create_timer(SETTLE_S).timeout
	if mine != _asks:
		return
	var response: Dictionary = await data.compare(String(base.id), String(chosen.id), "" if creator else player_id)
	if mine != _asks or not is_inside_tree():
		return
	if not response.ok:
		summary.text = data.refusal(response)
		_describe(base, sides[0])
		_describe(chosen, sides[1])
		return
	diff = response.body
	summary.text = Words.shared(diff, calendar)
	_fill(sides[0], diff.inA, diff.inB)
	_fill(sides[1], diff.inB, diff.inA)


func _fill(box: VBoxContainer, here: Dictionary, there: Dictionary) -> void:
	Kit.text("No %s viviam %s." % [Words.date(int(here.atMs), calendar), Words.plural(int(here.population), "pessoa", "pessoas")], box, 15)
	var lines := Words.differences(here, there, creator)
	for line in lines:
		Kit.text(line, box, 16, Color.WHITE)
	if not creator and lines.is_empty():
		Kit.text("Nada de diferente com quem você conhece." if player_id != "" else "Conduza alguém para ver o que mudou para quem essa pessoa conhece.", box, 16)
	if here.get("firstDivergence") != null and (creator or bool(here.firstDivergence.get("known", false))):
		Kit.text("O primeiro fato só daqui: %s, %s." % [_lower(String(here.firstDivergence.label)), Words.date(int(here.firstDivergence.atMs), calendar)], box, 15, Kit.GOLD)


static func _lower(text: String) -> String:
	return text[0].to_lower() + text.substr(1) if text != "" else text


func _describe(universe: Dictionary, box: VBoxContainer) -> void:
	Kit.text("Lá é %s." % Words.date(int(universe.nowMs), calendar), box, 15)
	if universe.get("ended") != null:
		Kit.text("Este universo acabou no %s. Viviam %s; %s." % [Words.date(int(universe.ended.atMs), calendar), Words.plural(int(universe.ended.population), "pessoa", "pessoas"),
			Words.plural(int(universe.ended.refugees), "escapou", "escaparam") if int(universe.ended.refugees) > 0 else "ninguém escapou"], box, 16, Kit.ERROR)
	if universe.get("parentId") != null:
		Kit.text("Separou-se de %s no %s." % [data.universe(String(universe.parentId)).get("name", "outra linha"), Words.date(int(universe.divergeMs), calendar)], box, 15)
	var held := Words.held(universe)
	if held != "":
		Kit.text("Fica guardada porque %s." % held, box, 15)


func _show_buttons(chosen: Dictionary) -> void:
	var here := bool(chosen.get("isCurrent", false))
	var pinned := String(chosen.id) == String(base.id)
	var over: bool = chosen.get("ended") != null
	enter_button.disabled = here or over
	enter_button.tooltip_text = "Você já está nesta linha" if here else ("Este universo acabou: não há para onde ir" if over else "")
	pin_button.visible = not (pinned and here)
	pin_button.text = "Comparar com a minha" if pinned else "Fixar para comparar"
	var held := "" if Words.only_pinned(chosen) else Words.held(chosen)
	delete_button.visible = creator
	delete_button.disabled = held != "" or here
	delete_button.tooltip_text = "Você está nesta linha" if here else ("Não dá para apagar: %s" % held if held != "" else "")


static func _clear(box: Control) -> void:
	for child in box.get_children():
		box.remove_child(child)
		child.queue_free()
