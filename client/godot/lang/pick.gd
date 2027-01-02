extends CanvasLayer
## #1373: a escolha do idioma: a pergunta da primeira abertura (nos dois idiomas ao mesmo tempo) e a linha das Opções.

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Lang := preload("res://lang/lang.gd")
const ASK := "Escolha o idioma  ·  Choose your language"
const LATER := "Dá para trocar depois em Opções.  ·  You can change it later in Options."

var buttons := {} ## idioma -> Button


## Por cima de tudo em `parent`, se o jogador ainda não escolheu; nulo se já escolheu.
static func first(parent: Node, settings) -> CanvasLayer:
	if settings.language_chosen:
		return null
	var ask: CanvasLayer = load("res://lang/pick.gd").new()
	ask._build(settings)
	parent.add_child(ask)
	ask.buttons[settings.language].grab_focus.call_deferred()
	return ask


func _build(settings) -> void:
	layer = 90
	var root := ColorRect.new()
	root.color = Color(0.02, 0.03, 0.05, 0.72)
	root.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	root.auto_translate_mode = Node.AUTO_TRANSLATE_MODE_DISABLED
	add_child(root)
	var box := Kit.screen(root, 560)
	Kit.title(ASK, 24, box, Kit.GOLD)
	for choice in Lang.CHOICES:
		buttons[choice[0]] = Kit.big_button(choice[1], box, _chosen.bind(choice[0], settings))
	Kit.text(LATER, box, 14).horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER


func _chosen(id: String, settings) -> void:
	_keep(id, settings)
	queue_free()


static func _keep(id: String, settings) -> void:
	settings.language = id
	settings.language_chosen = true
	settings.save()
	Lang.use(id)


## Liga o seletor das Opções: os idiomas, cada um no próprio nome, valendo na hora.
static func wire(pick: OptionButton, note: Label, settings) -> void:
	pick.clear()
	for choice in Lang.CHOICES:
		pick.add_item(choice[1])
	mark(pick)
	pick.auto_translate_mode = Node.AUTO_TRANSLATE_MODE_DISABLED
	pick.disabled = false
	pick.tooltip_text = ""
	pick.visibility_changed.connect(func(): mark(pick)) # a tela se monta antes da pergunta da primeira abertura
	pick.item_selected.connect(func(i: int): _keep(Lang.CHOICES[i][0], settings))
	note.visible = false


## O idioma em uso marcado no seletor; quem escolhe é o jogador, isto só mostra.
static func mark(pick: OptionButton) -> void:
	for i in Lang.CHOICES.size():
		if Lang.CHOICES[i][0] == Lang.current:
			pick.select(i)
