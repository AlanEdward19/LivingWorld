extends RefCounted
## #955, #1065: a vida do personagem na roda do E e no menu dele: as propostas que o motor fez (quem propõe, o que muda, até quando) e o que o
## jogador pode pedir. Só monta linhas a partir das ofertas `proposal` e `life`; quem decide, valida e aplica é o motor.

const PROPOSAL := "proposal"
const LIFE := "life"
const HERE := "rail:" ## #1505: o que só se pede no lugar onde o corpo está (o trem, na plataforma) vem direto na roda, não dentro de "Sua vida"
const SELF := -1 ## o alvo de quem decide por si (há pessoa com id 0)
const MENU_VERBS := ["life_menu", "life_person", "life_proposal"]


static func is_life(kind: String) -> bool:
	return kind in [PROPOSAL, LIFE]


static func opens(entry: Dictionary) -> bool:
	return String(entry.get("verb", "")) in MENU_VERBS


## As linhas da primeira roda, sempre no fim (nunca a ação principal do E): uma por pessoa a quem dá para pedir algo e uma para a própria vida.
static func root_entries(offers: Array) -> Array:
	var out: Array = []
	var own: Array = []
	var asked: Array = []
	for offer in offers:
		var kind := String(offer.get("kind", ""))
		if kind == PROPOSAL:
			asked.append(offer)
		elif kind == LIFE and int(offer.id) == SELF:
			own = offer.get("uses", []).filter(func(use): return not String(use.get("id", "")).begins_with(HERE))
		elif kind == LIFE:
			out.append({"text": "%s: pedir ▸" % String(offer.get("label", "")), "kind": LIFE, "id": int(offer.id), "verb": "life_person", "resource": -1, "uses": offer.get("uses", [])})
	if not own.is_empty() or not asked.is_empty():
		out.append({"text": "Sua vida%s ▸" % count_text(asked.size()), "kind": LIFE, "id": SELF, "verb": "life_menu", "resource": -1, "uses": own, "proposals": asked})
	return out


## As linhas do lugar, na frente da roda: um toque no E já marca o trem.
static func here_entries(offers: Array) -> Array:
	var out: Array = []
	for offer in offers:
		if String(offer.get("kind", "")) == LIFE and int(offer.id) == SELF:
			for use in offer.get("uses", []):
				if String(use.get("id", "")).begins_with(HERE):
					out.append({"text": String(use.get("name", "")), "kind": LIFE, "id": SELF, "verb": String(use.id), "resource": -1})
	return out


static func count_text(count: int) -> String:
	return "" if count == 0 else (" (1 proposta)" if count == 1 else " (%d propostas)" % count)


## O que abre ao escolher uma linha de menu. A proposta mostra primeiro o que muda e o prazo, e só depois as respostas.
static func entries(entry: Dictionary) -> Array:
	var out: Array = []
	if String(entry.verb) == "life_proposal":
		var view: Dictionary = entry.get("proposal", {})
		out.append(_line("%s %s" % [String(view.get("text", "")), String(view.get("change", ""))]))
		out.append(_line(String(view.get("deadline", ""))))
	for offer in entry.get("proposals", []):
		out.append({"text": "%s ▸" % String(offer.get("label", "")), "kind": PROPOSAL, "id": int(offer.id), "verb": "life_proposal", "resource": -1,
			"uses": offer.get("uses", []), "proposal": offer.get("proposal", {})})
	var kind := PROPOSAL if String(entry.verb) == "life_proposal" else LIFE
	for use in entry.get("uses", []):
		out.append({"text": String(use.get("name", "")), "kind": kind, "id": int(entry.id), "verb": String(use.get("id", "")), "resource": -1})
	return out


static func _line(text: String) -> Dictionary:
	return {"text": text, "kind": "info", "id": 0, "verb": "info", "resource": -1, "disabled": true, "reason": text}


## Os avisos de proposta nova: {id: texto}, da lista que vem com o tempo do jogador.
static func notices(list: Variant, key: String) -> Dictionary:
	var out := {}
	if list is Array:
		for item in list:
			if not bool(item.get("later", false)):
				out[int(item.id)] = "%s  ·  %s: responder. %s" % [String(item.get("text", "")), key, String(item.get("deadline", ""))]
	return out
