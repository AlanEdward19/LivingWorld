extends Node2D
## #1447: o chão do minimapa de quem joga, em células do mundo. Desenha uma vez por mudança (rua, prédio, rio); quem o move é o `minimap_play.gd`.

const Roads := preload("res://Store/road_book.gd")
const LAND := Color("5f7350")
const WATER := Color("4a86b8")
const ROAD := Color("b9b19c")
const HOUSE := Color("6d6257")
const PLACE := Color("8d7b52")
const RIM := Color(0.1, 0.09, 0.08, 0.8)

var store
var draws := 0 ## quantas vezes o chão foi refeito (o teste lê)


func _draw() -> void:
	draws += 1
	if store == null or store.kind != "City":
		return
	draw_rect(Rect2(Vector2(-2000, -2000), Vector2(6000, 6000)), LAND)
	for cell in store.roads:
		if not Roads.is_reserve(store.roads[cell]):
			draw_rect(Rect2(Vector2(cell), Vector2.ONE), ROAD)
	for cell in store.rivers:
		draw_rect(Rect2(Vector2(cell), Vector2.ONE), WATER)
	for id in store.buildings:
		var box := box_of(store.buildings[id])
		draw_rect(box.grow(0.35), RIM)
		draw_rect(box, PLACE if store.building_states.get(id, {}).get("workplace_id") != null else HOUSE)


## O retângulo do prédio, em células.
static func box_of(building: Dictionary) -> Rect2:
	var at := Vector2(building.cell)
	var box := Rect2(at, Vector2.ONE)
	for entry in building.get("footprint", []):
		box = box.merge(Rect2(at + Vector2(entry.cell), Vector2.ONE))
	return box


static func middle(building: Dictionary) -> Vector2:
	return box_of(building).get_center()
