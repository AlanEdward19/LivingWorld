extends "res://tests/test_base.gd"
## #1409: quatro células de rua em quadrado não deixam capim no canto comum (antes, fora o chão de terra, só o centro e os braços se
## desenhavam: a rua larga tinha um buraco quadrado por célula, em fileiras); a rua de uma célula segue estreita, com capim dos lados.

const Ground := preload("res://Scenes/render/ground_renderer.gd")
const Style := preload("res://Scenes/render/street_style.gd")


func _road(cell: Vector2i, surface: int) -> Dictionary:
	return {"cell": cell, "surface": surface, "use_band": 0, "users": 1, "wear": 0, "condition": 1000 if surface >= 2 else -1,
		"main": false, "square": false, "planned": false, "work": {}, "city": ""}


## Desenha as células e devolve as peças rentes ao chão.
func _draw(roads: Array) -> Array:
	var ground := Ground.new()
	for road in roads:
		ground.drawn_roads[road.cell] = road
	for cell in ground.drawn_roads:
		ground._road_cell(cell, ground._animated(cell, Style.style_of(ground.drawn_roads[cell])))
	var pieces: Array = ground._pieces.duplicate()
	ground.free()
	return pieces


func _paved(pieces: Array, at: Vector2) -> bool:
	for piece in pieces:
		var place: Transform3D = piece[0]
		var local := place.affine_inverse() * Vector3(at.x, place.origin.y, at.y)
		if absf(local.x) <= 0.5 and absf(local.z) <= 0.5:
			return true
	return false


func test_a_square_of_road_cells_leaves_no_hole_in_any_surface() -> void:
	for surfaces in [[3, 3, 3, 3], [2, 2, 2, 2], [3, 2, 3, 2], [3, 1, 0, 3]]:
		var roads: Array = []
		for k in 4:
			roads.append(_road(Vector2i(5 + k % 2, 5 + k / 2), surfaces[k]))
		var pieces := _draw(roads)
		var holes := 0
		for x in 20:
			for y in 20: # do meio de uma célula ao meio da vizinha: o miolo do cruzamento
				holes += 0 if _paved(pieces, Vector2(5.5 + (x + 0.5) / 20.0, 5.5 + (y + 0.5) / 20.0)) else 1
		eq(holes, 0, "capim no canto comum das superfícies %s (pontos de 400)" % str(surfaces))


func test_a_one_cell_street_stays_narrow_with_grass_on_both_sides() -> void:
	var pieces := _draw([_road(Vector2i(5, 5), 3), _road(Vector2i(5, 6), 3), _road(Vector2i(5, 7), 3), _road(Vector2i(6, 7), 3)])
	for z in [5.7, 6.0, 6.5]:
		check(_paved(pieces, Vector2(5.5, z)), "o meio da rua é calçado em z %.1f" % z)
		check(not _paved(pieces, Vector2(5.02, z)) and not _paved(pieces, Vector2(5.98, z)), "capim dos dois lados em z %.1f" % z)
