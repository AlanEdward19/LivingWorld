extends Node3D
## #1451: a comida de quem não tem móvel de guardar nem planta (a família ao relento): o motor diz na oferta (`sack`) e o lugar; aqui se desenha o saco.
## Dentro de uma casa com planta o saco vem com a mobília, não por aqui.

const Grid := preload("res://Scenes/grid.gd")
const FurnitureModels := preload("res://Scenes/render/furniture_models.gd")
const LOOK := {"id": "food-sack", "model": {"kind": "sack", "sizeM": [0.4, 0.35, 0.5], "align": "center", "style": {"fabric": "b59a6a", "accent": "7d6640"}}}

var sacks := {} ## Vector2i -> Node3D


## Só mexe quando a lista de lugares muda; `ground` é a altura do chão sob o corpo.
func sync(offers: Array, ground: float) -> void:
	var wanted := {}
	for offer in offers:
		if offer is Dictionary and offer.get("sack", false):
			wanted[Vector2i(int(offer.x), int(offer.y))] = true
	for cell in sacks.keys():
		if not wanted.has(cell):
			sacks[cell].queue_free()
			sacks.erase(cell)
	for cell in wanted:
		if not sacks.has(cell):
			var sack := FurnitureModels.build(LOOK)
			sack.position = Vector3((cell.x + 0.5) * Grid.CELL, ground, (cell.y + 0.5) * Grid.CELL)
			add_child(sack)
			sacks[cell] = sack
