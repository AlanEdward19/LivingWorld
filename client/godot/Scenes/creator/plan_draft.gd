extends RefCounted
## #46: o desenho de uma planta, no mesmo formato do bloco `Plan` do cenário (PascalCase, células de 1,5 m). Só guarda e muda o desenho:
## o que serve e o que não serve quem diz é o servidor (`POST /creator/check`), com o motivo.

const OUTSIDE := "."
const LETTERS := "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ"
const MIN_SIDE := 3
const MAX_SIDE := 16
const MAX_FLOORS := 3
const NOWHERE := Vector2i(-1, -1)

var data: Dictionary = {}


## Uma sala só, com a porta no meio da frente: já é uma planta que serve.
static func blank(width: int = 6, depth: int = 5, kind: String = "") -> Dictionary:
	var rows: Array = []
	for _y in depth:
		rows.append("a".repeat(width))
	var floor_data := {"Rows": rows}
	if kind != "":
		floor_data["Rooms"] = {"a": kind}
	return {"Floors": [floor_data], "Door": [width / 2, depth - 1]}


func open(plan: Dictionary) -> void:
	data = _whole(plan)


## O bloco como vai no cenário: sem listas nem tabelas vazias.
func block() -> Dictionary:
	var out := {"Floors": [], "Door": data.Door.duplicate()}
	for floor_data in data.Floors:
		var clean := {"Rows": floor_data.Rows.duplicate()}
		for key in ["Rooms", "Walls", "Doors"]:
			if floor_data.has(key) and not floor_data[key].is_empty():
				clean[key] = floor_data[key].duplicate(true)
		out.Floors.append(clean)
	if data.has("Stair"):
		out["Stair"] = data.Stair.duplicate()
	if data.has("Furniture") and not data.Furniture.is_empty():
		out["Furniture"] = data.Furniture.duplicate(true)
	return out


func size() -> Vector2i:
	return Vector2i(String(data.Floors[0].Rows[0]).length(), data.Floors[0].Rows.size())


func floors() -> int:
	return data.Floors.size()


func letter(level: int, cell: Vector2i) -> String:
	var bounds := size()
	if cell.x < 0 or cell.y < 0 or cell.x >= bounds.x or cell.y >= bounds.y:
		return OUTSIDE
	return String(data.Floors[level].Rows[cell.y])[cell.x]


func inside(level: int, cell: Vector2i) -> bool:
	return letter(level, cell) != OUTSIDE


func rooms(level: int) -> Array[String]:
	var out: Array[String] = []
	for row in data.Floors[level].Rows:
		for mark in String(row):
			if mark != OUTSIDE and not (mark in out):
				out.append(mark)
	out.sort()
	return out


func kind_of(level: int, mark: String) -> String:
	return String(data.Floors[level].get("Rooms", {}).get(mark, ""))


func set_kind(level: int, mark: String, kind: String) -> void:
	var table: Dictionary = data.Floors[level].get("Rooms", {})
	if kind == "":
		table.erase(mark)
	else:
		table[mark] = kind
	data.Floors[level]["Rooms"] = table


## Uma letra que o andar ainda não usa ("" se acabaram).
func free_letter(level: int) -> String:
	var used := rooms(level)
	for mark in LETTERS:
		if not (mark in used):
			return mark
	return ""


## Pinta a célula com o cômodo (`OUTSIDE` apaga). O contorno é o mesmo em todos os andares: abrir ou fechar uma célula vale para todos.
func paint(level: int, cell: Vector2i, mark: String) -> void:
	var bounds := size()
	if cell.x < 0 or cell.y < 0 or cell.x >= bounds.x or cell.y >= bounds.y:
		return
	var was_outside := not inside(level, cell)
	for i in floors():
		if i == level:
			_put(i, cell, mark)
		elif mark == OUTSIDE or was_outside:
			_put(i, cell, OUTSIDE if mark == OUTSIDE else _neighbor_letter(i, cell))
	_prune()


func _neighbor_letter(level: int, cell: Vector2i) -> String:
	for step in [Vector2i.LEFT, Vector2i.RIGHT, Vector2i.UP, Vector2i.DOWN]:
		if inside(level, cell + step):
			return letter(level, cell + step)
	return "a"


func _put(level: int, cell: Vector2i, mark: String) -> void:
	var row := String(data.Floors[level].Rows[cell.y])
	data.Floors[level].Rows[cell.y] = row.substr(0, cell.x) + mark + row.substr(cell.x + 1)


func resize(width: int, depth: int) -> void:
	width = clampi(width, MIN_SIDE, MAX_SIDE)
	depth = clampi(depth, MIN_SIDE, MAX_SIDE)
	for floor_data in data.Floors:
		var rows: Array = []
		for y in depth:
			var source := String(floor_data.Rows[mini(y, floor_data.Rows.size() - 1)])
			while source.length() < width:
				source += source[source.length() - 1]
			rows.append(source.substr(0, width))
		floor_data.Rows = rows
	data.Door = [clampi(int(data.Door[0]), 0, width - 1), clampi(int(data.Door[1]), 0, depth - 1)]
	if data.Door[1] < depth - 1 and inside(0, Vector2i(data.Door[0], data.Door[1] + 1)):
		data.Door[1] = depth - 1 # a porta estava na frente e a frente andou
	_prune()


func add_floor() -> void:
	if floors() >= MAX_FLOORS:
		return
	var rows: Array = data.Floors[0].Rows.map(func(row): return _all_one(String(row)))
	data.Floors.append({"Rows": rows})
	if not data.has("Stair"):
		data["Stair"] = _corner_for_stair()


func remove_top_floor() -> void:
	if floors() == 1:
		return
	data.Floors.pop_back()
	if floors() == 1:
		data.erase("Stair")
	_prune()


static func _all_one(row: String) -> String:
	var out := ""
	for mark in row:
		out += OUTSIDE if mark == OUTSIDE else "a"
	return out


## Uma célula longe da porta e sem móvel em andar nenhum, para a escada nascer num lugar que serve.
func _corner_for_stair() -> Array:
	var door := door_cell()
	var best := NOWHERE
	for y in size().y:
		for x in size().x:
			var cell := Vector2i(x, y)
			if inside(0, cell) and cell != door and piece_at(0, cell) < 0 \
					and (best == NOWHERE or _steps(cell, door) > _steps(best, door)):
				best = cell
	return [best.x, best.y] if best != NOWHERE else [0, 0]


static func _steps(a: Vector2i, b: Vector2i) -> int:
	return absi(a.x - b.x) + absi(a.y - b.y)


func door_cell() -> Vector2i:
	return Vector2i(int(data.Door[0]), int(data.Door[1]))


func stair_cell() -> Vector2i:
	return Vector2i(int(data.Stair[0]), int(data.Stair[1])) if data.has("Stair") else NOWHERE


func set_door(cell: Vector2i) -> void:
	data.Door = [cell.x, cell.y]


func set_stair(cell: Vector2i) -> void:
	data["Stair"] = [cell.x, cell.y]


# --- paredes e portas de dentro ---------------------------------------------------

## O que há na aresta entre duas células vizinhas: "" (aberta), "wall" ou "door". Entre cômodos diferentes há parede sem precisar pô-la.
func edge(level: int, a: Vector2i, b: Vector2i) -> String:
	var floor_data: Dictionary = data.Floors[level]
	if _find_edge(floor_data.get("Doors", []), a, b) >= 0:
		return "door"
	if letter(level, a) != letter(level, b) or _find_edge(floor_data.get("Walls", []), a, b) >= 0:
		return "wall"
	return ""


## Põe parede, porta ou deixa aberto. Abrir a parede entre dois cômodos é impossível sem juntá-los: vira porta.
func set_edge(level: int, a: Vector2i, b: Vector2i, what: String) -> void:
	if not inside(level, a) or not inside(level, b):
		return
	var floor_data: Dictionary = data.Floors[level]
	for key in ["Walls", "Doors"]:
		var list: Array = floor_data.get(key, [])
		var at := _find_edge(list, a, b)
		if at >= 0:
			list.remove_at(at)
		floor_data[key] = list
	if what == "door":
		floor_data.Doors.append([a.x, a.y, b.x, b.y])
	elif what == "wall" and letter(level, a) == letter(level, b):
		floor_data.Walls.append([a.x, a.y, b.x, b.y])


static func _find_edge(list: Array, a: Vector2i, b: Vector2i) -> int:
	for i in list.size():
		var from := Vector2i(int(list[i][0]), int(list[i][1]))
		var to := Vector2i(int(list[i][2]), int(list[i][3]))
		if (from == a and to == b) or (from == b and to == a):
			return i
	return -1


# --- móveis -----------------------------------------------------------------------

func furniture() -> Array:
	return data.get("Furniture", [])


func add_piece(id: String, level: int, cell: Vector2i, facing: int) -> void:
	var list: Array = furniture()
	list.append({"Id": id, "Floor": level, "X": cell.x, "Y": cell.y, "Facing": facing})
	data["Furniture"] = list


## O móvel que está na célula de origem dada (-1 = nenhum).
func piece_at(level: int, cell: Vector2i) -> int:
	var list := furniture()
	for i in list.size():
		if int(list[i].Floor) == level and int(list[i].X) == cell.x and int(list[i].Y) == cell.y:
			return i
	return -1


func turn_piece(index: int) -> void:
	furniture()[index]["Facing"] = (int(furniture()[index].get("Facing", 0)) + 90) % 360


func remove_piece(index: int) -> void:
	furniture().remove_at(index)


## Tira o que ficou fora do desenho: tipo de cômodo sem letra, parede e porta sem piso dos dois lados, móvel sem chão.
func _prune() -> void:
	for level in floors():
		var floor_data: Dictionary = data.Floors[level]
		var used := rooms(level)
		for mark in (floor_data.get("Rooms", {}) as Dictionary).keys():
			if not (mark in used):
				floor_data.Rooms.erase(mark)
		for key in ["Walls", "Doors"]:
			floor_data[key] = (floor_data.get(key, []) as Array).filter(func(e): return inside(level, Vector2i(e[0], e[1])) and inside(level, Vector2i(e[2], e[3])))
	data["Furniture"] = furniture().filter(func(p): return int(p.Floor) < floors() and inside(int(p.Floor), Vector2i(int(p.X), int(p.Y))))


## O JSON do Godot lê todo número como real; aqui tudo é inteiro.
static func _whole(value: Variant) -> Variant:
	if value is Dictionary:
		var out := {}
		for key in value:
			out[key] = _whole(value[key])
		return out
	if value is Array:
		return value.map(func(item): return _whole(item))
	return int(value) if value is float else value
