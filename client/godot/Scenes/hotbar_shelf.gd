extends VBoxContainer
## #1452: arrumar a barra de atalhos, na aba da mochila: a barra, os poderes e o que se leva, cada um numa ficha. Arrastar põe no espaço;
## apontar e apertar o número também; o clique (ou A no controle) põe no primeiro vazio, ou tira se já está nela.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const HotbarView := preload("res://Scenes/hotbar_view.gd")
const Hotbar := preload("res://Scenes/hotbar.gd")

var bar: Node
var view: Control
var help: Label
var chips: HFlowContainer
var _listed: Array[String] = []


## Uma ficha: o nome do que ela é; os botões do jogo já têm foco e mostram o que está apontado.
class Chip extends Button:
	var slot := ""

	func _get_drag_data(_at: Vector2) -> Variant:
		set_drag_preview(HotbarView.preview(text))
		return {"slot": slot}


func _init(p_bar: Node) -> void:
	bar = p_bar
	name = "HotbarShelf"
	add_theme_constant_override("separation", 6)
	_label("Barra de atalhos", 18, Color("ffe9a6"))
	view = HotbarView.new(bar, true)
	view.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	add_child(view)
	help = _label("", 13, Color(1, 1, 1, 0.75))
	help.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	chips = HFlowContainer.new()
	chips.add_theme_constant_override("h_separation", 6)
	chips.add_theme_constant_override("v_separation", 6)
	add_child(chips)
	bar.changed.connect(refresh)
	visibility_changed.connect(refresh)
	refresh()


func _label(text: String, font_size: int, color: Color) -> Label:
	var label := Label.new()
	label.text = text
	label.add_theme_font_size_override("font_size", font_size)
	label.add_theme_color_override("font_color", color)
	add_child(label)
	return label


## As fichas só se refazem quando a lista muda: refeitas a cada leitura, a que se arrasta sumiria.
func refresh() -> void:
	help.text = "A põe no primeiro espaço vazio, ou tira da barra." if PlayPrefs.on_pad \
		else "Arraste para um espaço, ou aponte e aperte o número dele. Clique põe no primeiro vazio ou tira."
	var list: Array[String] = bar.powers() + bar.forms() + bar.carried()
	if list != _listed:
		_listed = list
		for child in chips.get_children():
			chips.remove_child(child)
			child.queue_free()
		for slot in list:
			var chip := Chip.new()
			chip.slot = slot
			chip.pressed.connect(toggle.bind(slot))
			chips.add_child(chip)
	for chip: Chip in chips.get_children():
		var shown: Dictionary = bar.entry_of(chip.slot)
		var at: int = bar.slots.find(chip.slot)
		chip.text = "%s%s%s" % ["%d · " % (at + 1) if at >= 0 else "", shown.title, " (%d)" % shown.count if shown.count >= 0 else ""]


func toggle(slot: String) -> void:
	var at: int = bar.slots.find(slot)
	if at >= 0:
		bar.remove(at)
		return
	var free: int = bar.slots.find("")
	if free >= 0:
		bar.put(free, slot)
	else:
		help.text = "A barra está cheia: tire um, ou aperte o número do espaço que ele vai ocupar."


## O que está sob o ponteiro (ou com o foco, no controle): a ficha, ou o que já está num espaço da barra.
func pointed() -> String:
	var over := get_viewport().gui_get_hovered_control()
	if over is Chip and is_ancestor_of(over):
		return over.slot
	if over == view:
		var i: int = view.slot_at(view.get_local_mouse_position())
		return bar.slots[i] if i >= 0 else ""
	var focus := get_viewport().gui_get_focus_owner()
	return focus.slot if focus is Chip and is_ancestor_of(focus) else ""


func _input(event: InputEvent) -> void:
	if not is_visible_in_tree() or not event.is_pressed() or event.is_echo():
		return
	var i := Hotbar.slot_of(event)
	var slot := pointed() if i >= 0 else ""
	if slot == "":
		return
	place(i, slot)
	get_viewport().set_input_as_handled()


## O que se apontou vai para o espaço `i`; se já estava noutro, os dois trocam de lugar.
func place(i: int, slot: String) -> void:
	var at: int = bar.slots.find(slot)
	if at >= 0:
		bar.swap(at, i)
	else:
		bar.put(i, slot)
