extends RefCounted
## #1444: a aba Pedidos: um cartão por pedido, com quem pede, o que falta, o prazo num anel e as respostas. O que pede resposta vem primeiro, o que já acabou vem
## embaixo e menor. Nada nasce aqui: os textos, o prazo e o que dá para responder são do motor (`favors` da resposta de metas).

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Cards := preload("res://Scenes/objective_cards.gd")
const Ring := preload("res://Scenes/objective_ring.gd")
const ASK := Color("ffd27a")
const DOING := Color("7cc4ff")
const OVER_SHOWN := 4 ## quantos já encerrados ficam à vista


static func _of(view: Dictionary, mine: bool, live: bool) -> Array:
	return (view.get("cards", []) as Array).filter(func(card: Dictionary) -> bool: return bool(card.get("mine", false)) == mine and (String(card.get("state", "")) in ["open", "promised"]) == live)


## Quantos pedidos esperam uma resposta do jogador (o número na aba).
static func waiting(view: Dictionary) -> int:
	return _of(view, false, true).filter(func(card: Dictionary) -> bool: return String(card.get("state", "")) == "open").size()


## `answer(id, verbo)` responde a um pedido; `pin(where, objetivo)` põe o botão que o fixa na tela.
static func build(parent: Control, view: Dictionary, answer: Callable, pin: Callable) -> void:
	var asked := _of(view, false, true)
	Cards.heading(parent, "O que pedem a você")
	if asked.is_empty():
		Cards.text(Cards.card(parent, Cards.OK), "Ninguém espera nada de você agora.", 15)
	for card: Dictionary in asked:
		_live(parent, card, answer, pin)
	var needs: Array = view.get("needs", [])
	var mine := _of(view, true, true)
	if not needs.is_empty() or not mine.is_empty():
		Cards.heading(parent, "O que você precisa")
	for card: Dictionary in mine:
		_live(parent, card, answer, pin)
	for need: Dictionary in needs:
		var box := Cards.card(parent, ASK)
		Cards.text(box, String(need.get("name", "")), 16)
		Cards.text(box, String(need.get("text", "")), 14, Cards.SOFT)
	if String(view.get("hint", "")) != "":
		Cards.text(parent, String(view.hint), 14, Cards.SOFT)
	var over := _of(view, false, false) + _of(view, true, false)
	if over.is_empty():
		return
	Cards.heading(parent, "No que deu")
	var cells := Cards.grid(parent)
	for card: Dictionary in over.slice(0, OVER_SHOWN):
		var state := String(card.get("state", ""))
		var box := Cards.card(cells, {"done": Cards.OK, "failed": Cards.BAD}.get(state, Color.TRANSPARENT))
		Cards.text(box, "%s: %s" % [String(card.get("who", "")), String(card.get("name", "")).to_lower()], 14)
		Cards.text(box, String(card.get("status", "")), 13, {"done": Cards.OK, "failed": Cards.BAD}.get(state, Cards.SOFT))
		if String(card.get("reward", "")) != "":
			Cards.text(box, String(card.reward), 13, Cards.GOLD)


static func _live(parent: Control, card: Dictionary, answer: Callable, pin: Callable) -> void:
	var open := String(card.get("state", "")) == "open"
	var color := ASK if open else DOING
	var box := Cards.card(parent, color)
	var top := Cards.row(box)
	top.add_child(Ring.new(float(card.get("left", 0.0)), "", false, 46.0, color))
	var words := Cards.column(top, 2)
	Cards.text(words, "%s · %s" % [String(card.get("who", "")), String(card.get("name", ""))], 17)
	Cards.text(words, String(card.get("text", "")), 15, Color(1, 1, 1, 0.9))
	Cards.text(words, " · ".join([card.get("status", ""), card.get("deadline", ""), card.get("reward", "")].filter(func(part: String) -> bool: return part != "")), 13, color)
	if card.get("goal") != null:
		pin.call(top, String(card.goal))
	for person: String in card.get("people", []):
		Cards.text(box, "• " + person, 14, Cards.SOFT)
	var choices: Array = card.get("choices", [])
	if choices.is_empty():
		return
	var line := HFlowContainer.new()
	line.add_theme_constant_override("h_separation", 6)
	line.add_theme_constant_override("v_separation", 6)
	box.add_child(line)
	for choice: Dictionary in choices:
		var button := Kit.button(String(choice.get("text", "")), line, answer.bind(int(card.get("id", 0)), String(choice.get("verb", ""))))
		button.name = "pin_favor_%d_%s" % [int(card.get("id", 0)), String(choice.get("verb", ""))] # o foco volta para ele quando a tela se refaz
		button.add_theme_font_size_override("font_size", 14)
