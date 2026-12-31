extends RefCounted
## #1369: a lista de andares do elevador, a partir da oferta do motor (um recurso por andar). Prédio alto vai em páginas; o térreo e o último ficam sempre à mão.

const PAGE := 7


static func floor_name(level: int, last: int) -> String:
	if level == 0:
		return "Térreo"
	return "%dº andar (último)" % level if level == last and last > 1 else "%dº andar" % level


## As linhas de uma página; `from` é o primeiro da lista. O corpo está em `at`.
static func entries(entry: Dictionary, at: int, from: int = -1) -> Array:
	var floors: Array = (entry.get("floors", []) as Array).duplicate()
	floors.sort()
	var ride := func(level: int, last: int) -> Dictionary:
		return {"text": floor_name(level, last), "kind": String(entry.kind), "id": int(entry.id), "verb": "ride", "resource": level}
	var list: Array = []
	if floors.is_empty():
		return list
	var last := maxi(int(floors[-1]), at)
	if floors.size() <= PAGE + 2:
		for level: int in floors:
			list.append(ride.call(level, last))
	else:
		var middle := floors.filter(func(level: int) -> bool: return level != 0 and level != last)
		if from < 0: # a primeira página começa perto de onde o corpo está
			from = clampi(middle.filter(func(level: int) -> bool: return level < at).size() - PAGE / 2, 0, maxi(middle.size() - PAGE, 0))
		if floors.has(0):
			list.append(ride.call(0, last))
		for level: int in middle.slice(from, from + PAGE):
			list.append(ride.call(level, last))
		if floors.has(last):
			list.append(ride.call(last, last))
		if from + PAGE < middle.size():
			list.append(_page(entry, "Mais altos ▸", from + PAGE))
		if from > 0:
			list.append(_page(entry, "Mais baixos ▸", maxi(from - PAGE, 0)))
	list.append({"text": "◂ Voltar", "kind": String(entry.kind), "id": int(entry.id), "verb": "errands_root", "resource": -1})
	return list


static func _page(entry: Dictionary, text: String, from: int) -> Dictionary:
	return {"text": text, "kind": String(entry.kind), "id": int(entry.id), "verb": "lift_menu", "resource": -1, "floors": entry.floors, "from": from}
