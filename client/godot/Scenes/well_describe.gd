extends RefCounted
## Ficha do poço ou chafariz (#194): de quem é, quem pode tirar água, quanta tem e em que estado está. Tudo do motor: a projeção do
## escopo e, com a ficha do servidor (`GET /entities/well/{id}`), os números exatos. Só leitura.

const Registry := preload("res://Store/entity_registry.gd")
const Wells := preload("res://Store/well_book.gd")


static func describe(store, id: int, server_body: Variant, date_of: Callable) -> Dictionary:
	var state = server_body.get("state") if server_body is Dictionary else null
	var full: Dictionary = state if state is Dictionary and state.get("well") is Dictionary and int(state.well.get("id", -1)) == id else {}
	var well = store.wells.get(id)
	if well == null and not full.is_empty():
		well = Wells.parse(full.well)
	if well == null:
		return {"text": "Este poço não existe mais.", "links": []}
	var lines: Array[String] = ["%s · %d m de fundura" % [Wells.name_of(well), int(well.depth)] if int(well.depth) > 0 else Wells.name_of(well)]
	if bool(well.dry):
		lines.append("Está seco: a água só volta quando a chuva encher o chão")
	elif full.has("level"):
		lines.append("Água: %d de %d · mina %d por dia" % [int(full.level), int(full.capacity), int(full.inflowPerDay)])
	else:
		lines.append("Água: %d%% cheio" % roundi(float(well.fill) * 100.0))
	var use := String(Wells.ACCESS_TEXT.get(String(well.access), String(well.access)))
	lines.append("Uso: %s%s" % [use, (" (%d por viagem)" % int(well.price)) if String(well.access) == "pago" else ""])
	lines.append("Estado: %d%%%s" % [roundi(float(well.condition) * 100.0),
		" · gasto: dá menos água e, sem conserto, acaba abandonado" if float(well.condition) <= Wells.POOR else ""])
	if int(full.get("drawn", 0)) > 0:
		lines.append("Já deu %d de água%s" % [int(full.drawn), (" · rendeu %d ao dono" % int(full.income)) if int(full.get("income", 0)) > 0 else ""])
	if int(well.built) > 0:
		lines.append("Pronto em %s" % date_of.call(int(well.built)))
	var links: Array = []
	if int(well.household_id) >= 0:
		links.append(["Casa dona", Registry.ref(Registry.HOUSEHOLD, int(well.household_id))])
	if int(well.building_id) >= 0:
		links.append(["Casa do quintal", Registry.ref(Registry.BUILDING, int(well.building_id))])
	elif String(well.city) != "":
		links.append(["Cidade", Registry.ref(Registry.CITY, String(well.city))])
	return {"text": "\n".join(lines), "links": links}
