extends RefCounted
## #695: as frases da tela do multiverso (tempo, custo e risco), em português simples. Puro e testável.

const COSTS := {"carrier.health": "%d de saúde", "carrier.sleep": "%d de sono", "carrier.hunger": "%d de fome", "carrier.thirst": "%d de sede",
	"energy.spend": "%d de energia"}
const OUTCOMES := [["success", "Chega certo", Color("9fe0a8")], ["partial", "Chega torto", Color("ffd27a")],
	["failure", "Não abre", Color("e89a6a")], ["critical", "Dá muito errado", Color("ff6f61")]]


static func plural(count: int, one: String, many: String) -> String:
	return "%d %s" % [count, one if count == 1 else many]


## "2 anos e 3 meses", "5 dias", "menos de um dia" (só as duas maiores unidades).
static func span(ms: int, calendar: Dictionary) -> String:
	var days := int(ms / (3600000.0 * calendar.hours))
	var month: int = calendar.days
	var year: int = calendar.days * calendar.months
	var parts: Array[String] = []
	if days >= year:
		parts.append(plural(days / year, "ano", "anos"))
	if days % year >= month:
		parts.append(plural(days % year / month, "mês", "meses"))
	if days % month > 0 and days < year:
		parts.append(plural(days % month, "dia", "dias"))
	return "menos de um dia" if parts.is_empty() else " e ".join(parts)


## "dia 4 do mês 2, ano 3" (contados a partir de 1, como o relógio do jogo).
static func date(ms: int, calendar: Dictionary) -> String:
	var p := parts(ms, calendar)
	return "dia %d do mês %d, ano %d" % [p.day, p.month, p.year]


static func short_date(ms: int, calendar: Dictionary) -> String:
	var p := parts(ms, calendar)
	return "%d/%d · ano %d" % [p.day, p.month, p.year]


static func parts(ms: int, calendar: Dictionary) -> Dictionary:
	var day := int(ms / (3600000.0 * calendar.hours))
	var year: int = calendar.days * calendar.months
	return {"year": day / year + 1, "month": day % year / int(calendar.days) + 1, "day": day % int(calendar.days) + 1}


## O id de um poder como se lê ("fio-das-horas" → "fio das horas").
static func power_name(id: String) -> String:
	return "" if "." in id else id.replace("-", " ").replace("_", " ")


static func cost(token: String) -> String:
	var cut := token.rfind(":")
	var key := token.substr(0, cut) if cut > 0 else token
	var amount := token.substr(cut + 1) if cut > 0 else ""
	return COSTS[key] % absi(int(amount)) if COSTS.has(key) and amount.is_valid_int() else "o preço do próprio poder"


## O que a passagem cobra, uma frase por linha.
static func price(passage: Dictionary) -> Array[String]:
	var lines: Array[String] = []
	var costs := {}
	for token in passage.get("costs", []):
		costs[cost(String(token))] = true
	if not costs.is_empty():
		lines.append("Custa %s." % " e ".join(PackedStringArray(costs.keys())))
	if bool(passage.get("consumed", false)):
		lines.append("O objeto se gasta na passagem.")
	if int(passage.injury) > 0:
		lines.append("Se sair torto ou não abrir, tira até %d de saúde; se der muito errado, até %d." % [int(passage.injury), int(passage.injury) * 2])
	if int(passage.driftDays) > 0:
		lines.append("Se chegar torto, erra a data em até %s." % plural(int(passage.driftDays), "dia", "dias"))
	if bool(passage.get("mayFizzle", false)):
		lines.append("O poder também pode falhar antes de a passagem se abrir.")
	return lines


## "Ana (32 anos), Rui (menos de 1 ano) e mais 4"
static func people(list: Array, total: int, shown: int = 5) -> String:
	var names: Array[String] = []
	for person in list.slice(0, shown):
		var age := int(person.ageYears)
		names.append("%s (%s)" % [person.name, plural(age, "ano", "anos") if age > 0 else "menos de 1 ano"])
	var rest := total - names.size()
	if names.is_empty():
		return ""
	if rest > 0:
		return ", ".join(names) + " e mais %d" % rest
	return names[0] if names.size() == 1 else ", ".join(names.slice(0, -1)) + " e " + names[-1]


## O fato em poucas palavras, com o nome de quem importa: é o que cabe na régua. O que não está aqui usa a frase do motor.
const SHORT := {"Birth": "Nasceu %s", "Death": "Morreu %s", "OldAge": "Morreu %s", "Starvation": "Morreu %s, de fome", "MaternalDeath": "Morreu %s, no parto",
	"Marriage": "Casaram %s", "PlayerDisappeared": "Sumiu %s", "TravelerDeparted": "Partiu %s",
	"TravelerArrived": "Chegou %s"}


static func short_fact(entry: Dictionary) -> String:
	var names: Array = entry.get("names", [])
	var kind := String(entry.get("kind", ""))
	if names.is_empty() or not SHORT.has(kind):
		return fact(entry)
	if kind == "Marriage":
		return SHORT[kind] % " e ".join(PackedStringArray(names.slice(0, 2)))
	var who := 0
	var ids: Array = entry.get("participants", [])
	if kind == "Birth" and ids.size() == names.size():
		who = ids.find(ids.max()) # entre os pais e o filho, o filho é o mais novo no mundo
	return SHORT[kind] % String(names[who])


static func fact(entry: Dictionary) -> String:
	var names: Array = entry.get("names", [])
	return String(entry.label) + (": " + ", ".join(PackedStringArray(names.slice(0, 3))) if not names.is_empty() else "")
