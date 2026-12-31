extends RefCounted
## #695: as frases da tela do multiverso (tempo, custo e risco), em português simples. Puro e testável.

const PowerHud := preload("res://Scenes/power/power_hud.gd")
const COSTS := {"carrier.health": "%d de saúde", "carrier.sleep": "%d de sono", "carrier.hunger": "%d de fome", "carrier.thirst": "%d de sede",
	"energy.spend": "%d de energia"}
const OUTCOMES := [["success", "Dá certo", Color("9fe0a8")], ["partial", "Dá meio certo", Color("ffd27a")],
	["failure", "Não funciona", Color("e89a6a")], ["critical", "Dá muito errado", Color("ff6f61")]]

## A passagem de alguém que ele não viu.
const UNSEEN := {"sound": "Um estrondo veio de perto, e você não sabe explicar.", "tremor": "O chão tremeu, e você não sabe por quê."}


## #1463: a regra de morrer numa linha, dita onde se escolhe: a morte vale onde aconteceu; quem estava vivo antes dela segue vivo na linha aberta antes.
const DEAD_THEN_ALIVE := "Quem morreu depois daquele dia está vivo lá. Aqui, continua morto."


## Quem volta para casa é o de antes da morte: `line` é onde o outro morreu.
static func other_self(who: String, line: String, can_go: bool) -> String:
	return "%s morreu em %s, e lá isso não muda. Aqui segue com vida%s." % [who, line, ", e pode voltar para casa" if can_go else ""]


## #1463: onde está a marca de quem não tem mais com que voltar, a partir de onde ele está (em células), e quando ela se abre.
static func way_home(from: Vector2i, mark: Vector2i, cell_m: float, wait_ms: int, calendar: Dictionary) -> String:
	var gap := mark - from
	var meters := roundi(Vector2(gap).length() * cell_m)
	var where := "bem aqui"
	if meters > 3:
		var side: Array[String] = []
		if absi(gap.y) * 2 > absi(gap.x):
			side.append("norte" if gap.y < 0 else "sul")
		if absi(gap.x) * 2 > absi(gap.y):
			side.append("leste" if gap.x > 0 else "oeste")
		where = "a %d m daqui, para o %s" % [meters, " e o ".join(side)]
	var text := "Você não tem mais com que voltar para casa, mas o lugar onde chegou guarda a sua marca: %s. " % where
	return text + ("Pise nela, e o portal se abre." if wait_ms <= 0 else "Ela se abre daqui a %s, quando você pisar nela." % (span(wait_ms, calendar) if wait_ms >= int(calendar.hours) * 3600000 else plural(ceili(wait_ms / 3600000.0), "hora", "horas")))


static func upper(text: String) -> String:
	return text[0].to_upper() + text.substr(1) if text != "" else text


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


## "há 14 horas", "há 3 dias": quanto falta voltar, também dentro do mesmo dia.
static func ago(ms: int, calendar: Dictionary) -> String:
	if ms >= int(calendar.hours) * 3600000:
		return "há " + span(ms, calendar)
	return "há " + plural(ms / 3600000, "hora", "horas") if ms >= 3600000 else "há menos de uma hora"


## "às 8h" (o relógio de parede tem sempre 24 horas).
static func hour(ms: int, calendar: Dictionary) -> String:
	var day := int(calendar.hours) * 3600000
	return "às %dh" % int(float(ms % day) / day * 24.0)


## #1453: o outro eu, dito pela distância entre os dois na mesma vida.
static func other_me(view: Dictionary, calendar: Dictionary) -> String:
	if view.get("behindMs") == null:
		return "você, desta linha"
	var behind := int(view.behindMs)
	return "você, " + (ago(behind, calendar) if behind > 0 else "daqui a " + span(-behind, calendar) if -behind >= int(calendar.hours) * 3600000 else "daqui a pouco")


## #1173: o que ele percebe de mudado na história, com o que se sabe do lugar e de quem.
static func altered(view: Dictionary) -> String:
	var where := " em %s" % view.city if view.get("city") != null else ""
	var who := " O rastro é de %s." % view.who if view.get("who") != null else ""
	return "%s mudou na história%s, no ano %d.%s" % [["Algo pequeno", "Algo", "Algo grande"][clampi(int(view.size) - 1, 0, 2)], where, int(view.year), who]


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
		lines.append(("Custa ao todo %s." if not (passage.get("steps", []) as Array).is_empty() else "Custa %s.") % " e ".join(PackedStringArray(costs.keys())))
	var toll: Dictionary = PowerHud.price_of(passage.get("price")) # #1158: o que ela faz ao corpo, contadas todas as etapas
	if String(toll.get("text", "")) != "":
		lines.append("Para o seu corpo: %s." % toll.text)
	if bool(passage.get("consumed", false)):
		lines.append("O objeto se gasta na viagem.")
	if int(passage.injury) > 0:
		lines.append("Se não der certo, você se machuca: até %d de saúde, ou até %d se der muito errado." % [int(passage.injury), int(passage.injury) * 2])
	if int(passage.driftDays) > 0:
		lines.append("Se der meio certo, você também chega até %s fora da data." % plural(int(passage.driftDays), "dia", "dias"))
	if bool(passage.get("mayFizzle", false)):
		lines.append("O poder também pode falhar logo no começo.")
	if passage.get("portalMs") != null:
		lines.append("Você viaja ao atravessar o portal. Ele fica aberto por %s: se ninguém passar, fecha-se, e o que você pagou se perde." % seconds(float(passage.portalMs)))
	return lines


const STEPS := {"prepare": "Concentração", "open": "A passagem se abre", "pass": "Atravessando", "arrive": "Chegada"}
const BROKE := {"injury": "O golpe quebrou a sua concentração", "held": "Seguraram ou derrubaram você", "energy": "As forças acabaram", "giveUp": "Você desistiu"}
## O que o corpo faz agora, para quem joga.
const NOW := {"prepare": "Concentrando-se…", "open": "O caminho se abre…", "pass": "Atravessando…"}
const DOING := {"watch": ["%s está olhando", "%s estão olhando"], "flee": ["%s foge", "%s fogem"], "approach": ["%s vem na sua direção", "%s vêm na sua direção"]}


static func seconds(ms: float) -> String:
	return "%s s" % String.num(ceilf(ms / 100.0) / 10.0, 1).replace(".", ",").trim_suffix(",0")


## O tempo e o preço de cada etapa, uma frase por linha.
static func stages(steps: Array) -> Array[String]:
	var lines: Array[String] = []
	for step in steps:
		if int(step.ms) <= 0:
			continue
		var paid := {}
		for token in step.costs:
			paid[cost(String(token))] = true
		lines.append("%s: %s%s" % [STEPS.get(step.step, step.step), seconds(float(step.ms)), " · %s" % " e ".join(PackedStringArray(paid.keys())) if not paid.is_empty() else ""])
	return lines


## O que desistir agora faz, pelo que o motor declara para esta etapa ("" = já não adianta).
static func letting_go(breaks: Array, paid := true) -> String:
	for entry in breaks:
		if String(entry.cause) == "giveUp":
			var parts: Array[String] = []
			if int(entry.injury) > 0:
				parts.append("tira %d de saúde" % int(entry.injury))
			if int(entry.dazeMs) > 0:
				parts.append("deixa você tonto por %s" % seconds(float(entry.dazeMs)))
			if bool(entry.swept):
				parts.append("você vai assim mesmo, para o dia errado")
			elif paid:
				parts.append("devolve o que pagou" if bool(entry.refund) else "o que pagou se perde")
			elif parts.is_empty():
				parts.append("não custa nada")
			return "desistir (%s)" % " e ".join(PackedStringArray(parts))
	return ""


## Como acabou deste lado a última passagem aberta.
static func ended(last: Dictionary) -> String:
	var text: String = BROKE.get(last.get("cause"), "") if last.get("cause") != null else "Não funcionou desta vez: você continua no mesmo dia"
	if text == "":
		text = "A viagem não aconteceu"
	text += "."
	if int(last.injury) > 0:
		text += " Custou %d de saúde." % int(last.injury)
	if last.get("cause") != null:
		text += " O que pagou voltou." if bool(last.refund) and bool(last.get("paid", true)) else ""
	return text


## Quem reage à passagem, em frases; quem ele não conhece é só alguém.
static func witnesses(list: Array) -> Array[String]:
	var lines: Array[String] = []
	for doing in ["approach", "flee", "watch"]:
		var known: Array = []
		var strangers := 0
		for person in list:
			if String(person.doing) == doing:
				if person.get("name") != null:
					known.append(String(person.name))
				else:
					strangers += 1
		if strangers > 0:
			known.append("alguém" if strangers == 1 else "%d desconhecidos" % strangers)
		if known.is_empty():
			continue
		var line: String = DOING[doing][0 if known.size() == 1 and strangers < 2 else 1] % names(known, 3)
		lines.append(line[0].to_upper() + line.substr(1) + ".")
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


## O que mudou no mundo a que se chega, contado por quem ele conhece e pelo que ainda não foi construído.
static func changed(gone: Array, not_born: Array, unbuilt: int) -> String:
	var parts: Array[String] = []
	var alive: Array = gone.filter(func(p): return bool(p.get("known", false))).map(func(p): return String(p.name))
	var later: Array = not_born.filter(func(p): return bool(p.get("known", false))).map(func(p): return String(p.name))
	if not alive.is_empty():
		parts.append("%s ainda %s." % [names(alive, 3), "vive" if alive.size() == 1 else "vivem"])
	if not later.is_empty():
		parts.append("%s ainda não %s." % [names(later, 3), "nasceu" if later.size() == 1 else "nasceram"])
	if unbuilt > 0:
		parts.append("Um prédio ainda não existe." if unbuilt == 1 else "%d prédios ainda não existem." % unbuilt)
	return " ".join(parts.slice(0, 2)) if not parts.is_empty() else "O que você mudar aqui não muda o presente de onde veio."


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


const HOLDS := {"root": "é a linha de onde todas saíram", "traveler": "há um viajante nela", "homeOfTraveler": "é a casa de alguém que viaja",
	"livingBranch": "outra linha nasceu dela", "pinned": "foi marcada para ficar"}


## O que impede apagar a linha ("" = nada). Estar aberta agora é outra história: quem diz é `isCurrent`.
static func held(universe: Dictionary) -> String:
	var why := (universe.get("anchorKinds", []) as Array).filter(func(kind): return HOLDS.has(kind)).map(func(kind): return HOLDS[kind])
	return names(why) if not why.is_empty() else ""


## A marca de "para ficar" protege da limpeza, não de quem criou o mundo: sozinha, ela não impede apagar.
static func only_pinned(universe: Dictionary) -> bool:
	return (universe.get("anchorKinds", []) as Array).filter(func(kind): return HOLDS.has(kind)) == ["pinned"]


## Até quando a história foi uma só.
static func shared(diff: Dictionary, calendar: Dictionary) -> String:
	if diff.get("sharedUntilMs") == null:
		return "São mundos de origens diferentes: só dá para comparar os números."
	var text := "Foi uma história só até o %s. " % date(int(diff.sharedUntilMs), calendar)
	return text + ("Desde então, nada mudou." if alike(diff.inA, diff.inB) else "%s nas duas." % plural(int(diff.sameInBoth), "pessoa vive", "pessoas vivem"))


static func alike(a: Dictionary, b: Dictionary) -> bool:
	return ["deaths", "births", "wealth", "cities", "technologies"].all(func(figure): return int(a[figure]) == int(b[figure])) and int(a.onlyHereCount) == 0 and int(b.onlyHereCount) == 0 and a.get("firstDivergence") == null and b.get("firstDivergence") == null


## O que é só deste lado, em frases: quem não morreu, quem só nasceu aqui, quem está aqui vindo de fora, e os números que diferem.
## Sem `everyone`, só gente conhecida, e nada de quantos morreram nem de quem é mais rico: isso é da vida de estranhos.
static func differences(here: Dictionary, there: Dictionary, everyone: bool = true) -> Array[String]:
	var lines: Array[String] = []
	var groups := {"dead": [], "neverBorn": [], "away": []}
	for person in here.onlyHere:
		if groups.has(person.elsewhere) and (everyone or bool(person.get("known", false))):
			groups[person.elsewhere].append(String(person.name))
	if not groups.dead.is_empty():
		lines.append("Aqui %s não %s." % [names(groups.dead), "morreu" if groups.dead.size() == 1 else "morreram"])
	if not groups.neverBorn.is_empty():
		lines.append("Só aqui %s %s." % ["nasceu" if groups.neverBorn.size() == 1 else "nasceram", names(groups.neverBorn)])
	if not groups.away.is_empty():
		lines.append("%s %s aqui, e não na outra." % [names(groups.away), "está" if groups.away.size() == 1 else "estão"])
	if everyone and int(here.deaths) != int(there.deaths):
		lines.append("Desde a separação %s." % ("ninguém morreu" if int(here.deaths) == 0 else plural(int(here.deaths), "pessoa morreu", "pessoas morreram")))
	for figure in [["cities", "Há %s.", "cidade", "cidades"], ["technologies", "Conhecem %s.", "técnica", "técnicas"]]:
		if int(here[figure[0]]) != int(there[figure[0]]):
			lines.append(figure[1] % plural(int(here[figure[0]]), figure[2], figure[3]))
	if everyone and int(here.wealth) != int(there.wealth):
		lines.append("São mais ricos aqui." if int(here.wealth) > int(there.wealth) else "São mais pobres aqui.")
	return lines


## "Ana, Rui e mais 3"
static func names(list: Array, most: int = 4) -> String:
	if list.size() == 1:
		return list[0]
	if list.size() > most:
		return "%s e mais %d" % [", ".join(PackedStringArray(list.slice(0, most))), list.size() - most]
	return "%s e %s" % [", ".join(PackedStringArray(list.slice(0, -1))), list[-1]]
