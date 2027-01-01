extends RefCounted
## #1462: a suspeita de possessão à vista. O motor diz tudo (`suspicion` das metas: nível, quem estranhou, por quê, o que a pessoa diria e o que vem depois);
## aqui se percebe o que é novo desde a última leitura e se monta o texto. Vazio no personagem próprio: dele ninguém suspeita.

const SHOW_MS := 7000 ## por quanto tempo a fala de quem estranhou fica sobre a cabeça
const NEW_BY := 0.5 ## menos que isto não é estranhamento novo
const AMBER := Color("f0c069")

var view: Dictionary = {}
var _seen := {} ## observador -> o quanto já tinha estranhado
var _body := -1
var _said := {} ## observador -> {text, until_ms}
static var _explained := {} ## corpo -> true: a explicação aparece uma vez por pessoa possuída


## A leitura nova: devolve os avisos a mostrar, do mais desconfiado para o menos. A primeira leitura do corpo só explica: o que já havia não é novidade.
func update(body: int, value: Variant, now_ms: int) -> Array:
	var notices: Array = []
	if body != _body:
		_body = body
		_seen = {}
		_said = {}
		view = {}
	var first := view.is_empty()
	view = value if value is Dictionary else {}
	if view.is_empty():
		return notices
	if first and not _explained.has(body):
		_explained[body] = true
		notices.append("%s." % String(view.get("explain", "")))
	for who in view.get("who", []):
		var id := int(who.id)
		var amount := float(who.get("value", 0.0))
		if not first and amount - float(_seen.get(id, 0.0)) >= NEW_BY:
			var why := String(who.get("why", "")) if who.get("why") != null else ""
			notices.append("%s estranhou%s." % [String(who.label), ": " + why if why != "" else ""])
			if who.get("say") != null:
				_said[id] = {"text": String(who.say), "until": now_ms + SHOW_MS}
		_seen[id] = amount
	return notices


## O que `id` diz agora por ter estranhado; "" se nada.
func said(id: int, now_ms: int) -> String:
	if not _said.has(id):
		return ""
	if now_ms >= int(_said[id].until):
		_said.erase(id)
		return ""
	return String(_said[id].text)


func speakers(now_ms: int) -> Array:
	return _said.keys().filter(func(id): return said(int(id), now_ms) != "")


## Para a ficha: o nível, quem e por quê, o que acontece a seguir e o que a pessoa costuma fazer agora.
static func sheet_text(from: Dictionary) -> String:
	if from.is_empty():
		return ""
	var lines: Array = ["Suspeita: %s." % String(from.get("name", ""))]
	for who in (from.get("who", []) as Array).slice(0, 3):
		var why := String(who.get("why", "")) if who.get("why") != null else ""
		lines.append("· %s%s" % [String(who.label), ": " + why if why != "" else ""])
	for key in ["next", "usual"]:
		if from.get(key) != null and String(from[key]) != "":
			lines.append("%s." % String(from[key]))
	return "\n".join(lines)


## A escolha com o aviso de que foge do jeito da pessoa, quando o motor o dá.
static func marked(text: String, odd: Variant) -> String:
	return text if odd == null or String(odd) == "" else "%s\n     %s" % [text, String(odd)]
