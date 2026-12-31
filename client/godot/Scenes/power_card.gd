extends RefCounted
## #1444: "Meu poder" em Minha história: em que nível está (a trilha), o que fazer agora, os marcos em anéis e o que o próximo nível traz. Todo número e
## todo texto de regra vêm do motor (`power` da resposta de metas); aqui só se escolhe a ordem e o desenho.

const Num := preload("res://Scenes/num_text.gd")
const Cards := preload("res://Scenes/objective_cards.gd")
const Trail := preload("res://Scenes/level_trail.gd")
const PIN := "power.next" ## o que se fixa na tela


## "faltam 28 pontos e 1 marco"; vazio no topo.
static func missing_text(next: Variant) -> String:
	if not next is Dictionary:
		return ""
	var parts: Array[String] = []
	var points := float(next.get("pointsLeft", 0.0))
	if points > 0.0:
		parts.append("1 ponto" if points == 1.0 else "%s pontos" % Num.decimal(points))
	var marks := int(next.get("marksLeft", 0))
	if marks > 0:
		parts.append(Num.count(marks, "marco", "marcos"))
	return "" if parts.is_empty() else ("falta " if parts.size() == 1 and parts[0].begins_with("1 ") else "faltam ") + " e ".join(parts)


## A linha discreta da tela, quando o jogador a fixa.
static func top_line(power: Dictionary) -> String:
	var next: Variant = power.get("next")
	return "" if not next is Dictionary else "Poder: %s → %s, %s" % [String(power.get("name", "")), String(next.get("name", "")), missing_text(next)]


## O que fazer agora, como [título, explicação]: com pontos a ganhar, o primeiro treino que o motor diz; só com marco a viver, o primeiro que falta.
static func now(power: Dictionary) -> Array:
	var next: Variant = power.get("next")
	if next is Dictionary and float(next.get("pointsLeft", 0.0)) <= 0.0:
		for mark: Dictionary in power.get("marks", []):
			if not bool(mark.get("done", false)) and String(mark.get("id", "")) != "scare": # o susto não se procura
				return [String(mark.get("name", "")), String(mark.get("how", ""))]
	var ways: Array = power.get("training", [])
	if ways.is_empty():
		return []
	var way := String(ways[0])
	var cut := way.find(": ")
	return [way, ""] if cut < 0 else [way.substr(0, cut), way.substr(cut + 2)]


## Monta os cartões em `box`; `pin_into` recebe onde cabe o botão de mostrar na tela.
static func build(box: Control, power: Dictionary, pin_into: Callable) -> void:
	var next: Variant = power.get("next")
	var rising := next is Dictionary
	var top := Cards.card(box, Color("ffd27a"))
	var head := Cards.row(top)
	var words := Cards.column(head, 0)
	Cards.text(words, "Meu poder", 14, Cards.SOFT)
	Cards.text(words, String(power.get("name", "")), 26, Cards.GOLD)
	if rising:
		pin_into.call(head)
	Cards.text(top, String(power.get("text", "")), 15)
	var levels: Array = power.get("levels", [])
	if not levels.is_empty():
		top.add_child(Trail.new(levels, int(power.get("at", 0)), float(power.get("fraction", 0.0))))
	if rising:
		var missing := missing_text(next)
		Cards.text(top, "Para chegar a %s%s" % [String(next.get("name", "")), ", " + missing if missing != "" else ""], 15).horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	var slip := float(power.get("slipPercent", 0.0))
	if slip > 0.0:
		Cards.text(top, "⚠ Agora ele escapa em cerca de %d%% das vezes." % maxi(1, roundi(slip)), 15, Cards.BAD)
	if bool(power.get("knew", false)):
		Cards.text(top, "Você já convivia com ele antes desta história.", 14, Cards.SOFT)

	var act := now(power)
	if not act.is_empty():
		var box_now := Cards.card(box, Color("7cc4ff"))
		Cards.text(box_now, "Faça isto agora" if rising else "Para manter a mão", 14, Color("9ad0ff"))
		Cards.text(box_now, act[0], 19)
		if act[1] != "":
			Cards.text(box_now, act[1], 14, Cards.SOFT)
		for way in power.get("training", []):
			if not String(way).begins_with(act[0]):
				Cards.text(box_now, "• " + String(way), 14, Cards.SOFT)

	var marks: Array = power.get("marks", [])
	if rising and not marks.is_empty():
		var left := int(next.get("marksLeft", 0))
		Cards.heading(box, "Marcos" if left <= 0 else "Marcos: viva mais %d destes" % left if left > 1 else "Marcos: viva mais um destes")
		var cells := Cards.grid(box)
		for mark: Dictionary in marks:
			var done := bool(mark.get("done", false))
			var count := int(mark.get("count", 0))
			var times := maxi(1, int(mark.get("times", 1)))
			var side := Cards.ringed(Cards.card(cells), float(count) / times, "%d/%d" % [count, times], done, 50.0)
			Cards.text(side, String(mark.get("name", "")), 15, Cards.OK if done else Color.WHITE)
			Cards.text(side, "Feito" if done else String(mark.get("how", "")), 13, Cards.SOFT)

	var have: Array = power.get("gains", [])
	var coming: Array = next.get("gains", []) if rising else []
	if have.is_empty() and coming.is_empty():
		return
	var pair := Cards.grid(box, 2 if not have.is_empty() and not coming.is_empty() else 1)
	for part: Array in [["Você já tem", have, Cards.OK], ["%s vai trazer" % String(next.get("name", "")) if rising else "", coming, Cards.GOLD]]:
		if part[1].is_empty():
			continue
		var gains := Cards.card(pair)
		Cards.text(gains, part[0], 15, part[2])
		for gain in part[1]:
			Cards.text(gains, String(gain), 14)
