extends "res://tests/test_base.gd"
## #1505: os terrenos sem prédio (`Presentation.plots`): cada tipo se desenha em qualquer tamanho, e o que não serve fica de fora.

const Plots := preload("res://Scenes/render/plot_layer.gd")


func test_every_kind_draws_small_and_large() -> void:
	var layer := Plots.new()
	for kind in ["plaza", "garden", "parking", "court", "playground", "allotment", "yard", "works", "sundial"]:
		for size: Vector2i in [Vector2i(4, 4), Vector2i(6, 14), Vector2i(26, 20)]:
			var before := layer.get_child_count()
			layer.draw([{"kind": kind, "rect": Rect2i(Vector2i(10, 10), size), "name": "Praça"}])
			eq(layer.get_child_count(), before + 1)
			check(layer.get_child(before).get_child_count() > 1, kind)
	layer.free()


func test_plots_of_one_neighbourhood_share_the_repeated_pieces() -> void:
	var layer := Plots.new()
	layer.take(Plots.parse({"plots": [{"kind": "plaza", "x": 0, "y": 0, "width": 12, "depth": 12}, {"kind": "plaza", "x": 20, "y": 0, "width": 12, "depth": 12}, {"kind": "yard", "x": 200, "y": 0, "width": 9, "depth": 9}, 7]}))
	eq(layer._todo.size(), 2)
	layer.free()
