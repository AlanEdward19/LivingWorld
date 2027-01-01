extends RefCounted
## #1369: as ruas asfaltadas que o motor manda em linhas (`livingState.avenues`): "a" é a pista, "c" a calçada. Cada célula vira uma rua da
## `WorldStore.roads` com `avenue` = a letra; a célula em obra vem também em `roads`, que vale por cima até a obra acabar.

const LANE := "a"
const WALK := "c"


static func lay(roads: Dictionary, avenues: Variant) -> void:
	if not avenues is Array:
		return
	for avenue in avenues:
		var city := String(avenue.city.value) if avenue.city is Dictionary else String(avenue.city)
		for y in avenue.rows.size():
			var x := int(avenue.x)
			var times := 0
			for letter in String(avenue.rows[y]).to_ascii_buffer():
				if letter >= 48 and letter < 58: # um algarismo
					times = times * 10 + letter - 48
					continue
				var to := x + maxi(times, 1)
				times = 0
				if letter == 97 or letter == 99:
					for at in range(x, to):
						_put(roads, Vector2i(at, int(avenue.y) + y), city, LANE if letter == 97 else WALK)
				x = to


## A obra acabou: a célula volta a ser a avenida que era. Falso se ela nunca foi avenida.
static func back(roads: Dictionary, cell: Vector2i) -> bool:
	var kind := String(roads[cell].get("avenue", ""))
	if kind != "":
		var city := String(roads[cell].city)
		roads.erase(cell)
		_put(roads, cell, city, kind)
	return kind != ""


static func keep(before: Dictionary, after: Dictionary) -> void:
	if before.has("avenue"):
		after.avenue = before.avenue


static func _put(roads: Dictionary, cell: Vector2i, city: String, kind: String) -> void:
	if roads.has(cell):
		roads[cell].avenue = kind
	else:
		roads[cell] = {"cell": cell, "city": city, "surface": 3, "users": 0, "avenue": kind, "planned": kind == LANE, "main": false, "square": false, "use_band": -1, "work": {}}
