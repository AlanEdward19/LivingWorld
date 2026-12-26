extends RefCounted
## #695: as frases da colisão entre universos (#691), em português simples. Puro e testável.

const Span := preload("res://Scenes/multiverse/multiverse_text.gd")
const OUTCOMES := {"averted": "os dois se afastam, e fica só o susto", "scarred": "os dois se soltam, mas fica uma cicatriz que assusta por anos",
	"merged": "os dois viram um, e o povo todo passa para cá ou para lá", "destroyed": "um dos dois acaba, e só parte das famílias escapa",
	"annihilated": "acabam os dois"}
const ENDED := {"averted": "%s passou perto e se afastou", "scarred": "%s se soltou e deixou uma cicatriz", "merged": "%s e este mundo viraram um",
	"destroyed": "o choque com %s acabou com um dos dois", "annihilated": "este mundo e %s acabaram"}


static func deadline(incursion: Dictionary, calendar: Dictionary) -> String:
	if bool(incursion.get("waiting", false)):
		return "O prazo passou. O choque espera o outro mundo viver o tempo que deve: %s." % days(int(incursion.daysLeft))
	return "%s. O choque é no %s: %s." % [incursion.get("stageName", ""), Span.date(int(incursion.get("deadlineMs", 0)), calendar), days(int(incursion.get("daysLeft", 0)))]


static func days(count: int) -> String:
	return "é hoje" if count <= 0 else ("falta 1 dia" if count == 1 else "faltam %d dias" % count)


## Quem ou o que juntou os dois, o que quer e por onde se quebra.
static func cause(who: Dictionary) -> Array[String]:
	var lines: Array[String] = []
	lines.append("Quem causou: %s%s." % [who.name, " (%s)" % who.npcName if who.get("npcName") != null else ""])
	if bool(who.get("gone", false)):
		lines.append("Já não existe, e a força dele acabou.")
	for part in [["goal", "O que quer: %s"], ["means", "Como faz: %s"]]:
		if who.get(part[0]) != null:
			lines.append(_ended(part[1] % who[part[0]]))
	for clue in who.get("clues", []):
		lines.append(_ended("Pista: %s" % clue))
	return lines


static func _ended(text: String) -> String:
	return text if text.ends_with(".") else text + "."


static func likely(incursion: Dictionary, other: String) -> String:
	for outcome in incursion.outcomes:
		if bool(outcome.likely):
			return OUTCOMES.get(String(outcome.kind), String(outcome.name).to_lower()) + "."
	return "ninguém sabe como termina com %s." % other


## O nome do outro lado.
static func other(incursion: Dictionary, here: String, universes: Array) -> String:
	for id in incursion.universes:
		if String(id) != here:
			for universe in universes:
				if universe.id == id:
					return String(universe.get("name", "Outro universo"))
	return "Outro universo"


static func strength(incursion: Dictionary) -> String:
	var left := float(incursion.grip)
	var all := left + float(incursion.relief)
	if left <= 0.0:
		return "Nada mais junta os dois: eles vão se soltar."
	var share := clampi(int(round(left / all * 100.0)), 1, 100)
	return "A força que junta os dois está inteira." if share == 100 else "Resta %d%% da força que junta os dois." % share


## O que quem joga pode fazer. A fraqueza é a que a causa declara; sem causa viva, sobra remendar.
static func ways(incursion: Dictionary) -> Array[String]:
	var lines: Array[String] = []
	var weakness: Variant = incursion.cause.get("weakness")
	if weakness != null and String(incursion.cause.kind) != "order" and not bool(incursion.cause.get("gone", false)):
		lines.append(_ended("• " + String(weakness)))
	lines.append("• Remendar a fenda, com um poder ou um remédio que sirva para isso.")
	lines.append("• Estudar o que aparece no céu também tira um pouco da força.")
	return lines


static func ended(incursion: Dictionary, other: String, here: String) -> String:
	var kind := String(incursion.get("outcomeKind", ""))
	if kind == "destroyed" and incursion.get("lostUniverseId") != null:
		return "%s acabou no choque com %s." % (["Este mundo", other] if String(incursion.lostUniverseId) == here else [other, "este mundo"])
	return (ENDED[kind] % other if ENDED.has(kind) else "a colisão com %s acabou" % other) + "."
