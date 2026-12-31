extends RefCounted
## #1465: a lista de acontecimentos como quem conta: junta os iguais numa frase, põe o importante em cima e diz a hora em palavras. Só contas
## sobre o que a API mandou (`told`), sem nó de tela; servidor antigo, sem `told`, cai no rótulo do acontecimento.

const DAY_COST := 12 ## peso que uma notícia perde por dia: a de hoje passa a de anteontem um pouco mais importante
const OLD_DAYS := 5 ## daí em diante a notícia é velha e só o peso conta: a morte de um conhecido não afunda para sempre
const PERIODS := ["de madrugada", "de manhã", "à tarde", "à noite"]


static func told(event: Dictionary) -> Dictionary:
	var value = event.get("told")
	return value if value is Dictionary else {}


## A frase de um acontecimento sozinho. Registro de crime sem frase da API segue pelo registro estruturado (`event_title`).
static func text_of(registry, event: Dictionary) -> String:
	var text := String(told(event).get("text", ""))
	return text if text != "" else String(registry.event_title(event))


static func topic_of(event: Dictionary) -> String:
	return String(told(event).get("topic", ""))


static func is_small(event: Dictionary) -> bool:
	return bool(told(event).get("small", false))


## Quantos acontecimentos a linha da API já reúne (miudeza igual da mesma hora vem numa só).
static func count_of(event: Dictionary) -> int:
	return maxi(int(told(event).get("count", 1)), 1)


static func _day(tick: int, hours_per_day: float) -> int:
	return floori(float(tick) / hours_per_day)


## 0 madrugada, 1 manhã, 2 tarde, 3 noite.
static func _period(tick: int, hours_per_day: float) -> int:
	return clampi(int(fposmod(float(tick), hours_per_day) / hours_per_day * 4.0), 0, 3)


## "há pouco", "hoje de manhã", "ontem à noite", "há 3 dias", "há 2 meses".
static func when_text(now: int, tick: int, hours_per_day: float, days_per_month: int = 30, months_per_year: int = 12) -> String:
	var ago := maxi(now - tick, 0)
	if ago <= 1:
		return "há pouco"
	var days := _day(now, hours_per_day) - _day(tick, hours_per_day)
	var period := _period(tick, hours_per_day)
	if days <= 0:
		return ["nesta madrugada", "hoje de manhã", "hoje à tarde", "nesta noite"][period]
	if days == 1:
		return "ontem " + PERIODS[period]
	if days < 7:
		return "há %d dias" % days
	if days < days_per_month:
		return _plural(days / 7, "há uma semana", "há %d semanas")
	var year := days_per_month * months_per_year
	if days < year:
		return _plural(days / days_per_month, "há um mês", "há %d meses")
	return _plural(days / year, "há um ano", "há %d anos")


## Em que momento a linha cai: o dia e o período; da semana passada para trás, a semana ou o mês, como as palavras da hora.
static func _moment(day: int, today: int, period: int, small: bool) -> String:
	var ago := maxi(today - day, 0)
	if ago >= 30:
		return "m%d" % (ago / 30)
	if ago >= 7:
		return "s%d" % (ago / 7)
	return "d%d" % day if small or ago >= 2 else "d%d-%d" % [day, period]


static func _plural(count: int, one: String, many: String) -> String:
	return one if count <= 1 else many % count


## As linhas da lista: [{key, text, ids, count, tick, topic, small, weight}], o importante em cima e, no empate, o mais novo. Junta os do mesmo
## `told.group` que caem no mesmo momento (`_moment`). `topic` "" = todos os assuntos.
static func lines(registry, events: Dictionary, order: Array, now: int, hours_per_day: float, topic: String = "") -> Array:
	var groups: Array = []
	var index := {}
	var today := _day(now, hours_per_day)
	for i in range(order.size() - 1, -1, -1):
		var id := int(order[i])
		var event: Dictionary = events.get(id, {})
		if event.is_empty() or (topic != "" and topic_of(event) != topic):
			continue
		var said := told(event)
		var tick := int(event.get("tick", 0))
		var day := _day(tick, hours_per_day)
		var small := is_small(event)
		var kind := String(said.get("group", ""))
		var key := "%s/%s" % [kind if kind != "" else "=" + text_of(registry, event), _moment(day, today, _period(tick, hours_per_day), small)]
		if index.has(key):
			var group: Dictionary = index[key]
			group.ids.append(id)
			group.count += count_of(event)
			group.tick = maxi(group.tick, tick)
			group.weight = maxi(group.weight, int(said.get("weight", 0)))
			group.small = group.small and small
		else:
			var group := {"key": key, "ids": [id], "count": count_of(event), "tick": tick, "day": day, "topic": topic_of(event),
				"small": small, "weight": int(said.get("weight", 0)), "at": groups.size()}
			index[key] = group
			groups.append(group)
	for group in groups:
		group.rank = group.weight - DAY_COST * clampi(today - int(group.day), 0, OLD_DAYS)
		group.text = _group_text(registry, events, group)
	groups.sort_custom(func(a, b): return a.rank > b.rank if a.rank != b.rank else a.tick > b.tick if a.tick != b.tick else a.at < b.at)
	return groups


static func _group_text(registry, events: Dictionary, group: Dictionary) -> String:
	var event: Dictionary = events[group.ids[0]]
	return text_of(registry, event) if int(group.count) == 1 else many_text(registry, event, int(group.count))


## "Nasceram 3 crianças"; servidor antigo, sem a frase de vários: "Nasceu uma criança, 3 vezes".
static func many_text(registry, event: Dictionary, count: int) -> String:
	var many := String(told(event).get("many", ""))
	return many.replace("{n}", str(count)) if "{n}" in many else "%s, %d vezes" % [text_of(registry, event), count]
