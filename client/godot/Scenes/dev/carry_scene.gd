extends RefCounted
## #47: peças inventadas em cena, para medir o FPS (`stress_carry:500` e `stress_carry_before:500` do `--steps`; o jogo nunca chama). Só desenho: o
## motor não muda. Cada pessoa do `stress` leva uma peça (um terço na mão, um terço nas costas, um terço puxada) e há uma no chão para cada quatro.
## Todas ao alcance da vista de perto, com a câmera ali: de longe o cliente não desenha a peça levada, e a medida sairia vazia.
## `before` tira o ponto de uso das mesmas peças: é o cliente de antes, com a forma genérica, para comparar na mesma versão.

const Grid := preload("res://Scenes/grid.gd")
const WorldView := preload("res://Scenes/world_view.gd")
const Parse := preload("res://Store/observable_parse.gd")

const MIDDLE := Vector2i(15, 15)
const REACH := 5 ## células: cabe no raio em que o boneco tem detalhe
const FIRST_ID := 900047 ## ids que o motor não usa
const USES := [["hold", [0.0, 0.0, 0.3], 180.0], ["wear", [0.0, 0.2, 0.15], 0.0], ["pull", [0.65, 0.0, 0.0], 90.0]]


static func designs(before: bool) -> Dictionary:
	var made := {}
	for i in USES.size():
		var design := {"id": FIRST_ID + i, "materials": [{"id": 1, "color": "#8b5a2b"}, {"id": 2, "color": "#3366cc"}],
			"parts": [{"shape": "box", "size": [0.4, 0.3, 0.2], "offset": [0.0, 0.2, 0.0], "axis": "", "material": 1},
				{"shape": "cylinder", "size": [0.02, 0.3], "offset": [0.0, 0.37, 0.0], "axis": "x", "material": 2},
				{"shape": "cylinder", "size": [0.05, 0.4], "offset": [0.0, 0.05, 0.0], "axis": "x", "material": 1}]}
		if not before:
			design["usePoints"] = [{"name": USES[i][0], "offset": USES[i][1], "facing": USES[i][2], "action": "carry", "pose": "walk"}]
			design["measures"] = [{"target": "payload-kg", "magnitude": 12.0}]
		made[int(design.id)] = design
	return made


## As peças ficam ao alcance dos renderizadores, e as do chão entram no mundo desenhado.
static func set_up(app: Node, count: int, before: bool) -> void:
	var made := designs(before)
	for renderer in [app.world_view.npcs, app.world_view.items]:
		var real: Callable = renderer.design_of
		renderer.design_of = func(id: int) -> Variant: return made[id] if made.has(id) else real.call(id)
	for i in count / 4:
		app.store.objects[-FIRST_ID - i] = Parse.object({"id": -FIRST_ID - i, "designId": FIRST_ID + i % USES.size(), "rootShape": "box", "rootMaterial": 1,
			"location": {"x": MIDDLE.x - REACH + i * 7 % (2 * REACH + 1), "y": MIDDLE.y - REACH + i * 3 % (2 * REACH + 1)}})
	app.world_view.items.rebuild()
	app.rig.set_mode(app.rig.ISO)
	app.rig.follow(null)
	app.rig.focus(Grid.to_world(MIDDLE))
	app.rig.set_zoom(WorldView.NEAR_ZOOM)


## A célula de quem o `stress` sorteou no quadrado de 30 x 30, trazida para perto da câmera.
static func near(cell: Vector2i) -> Vector2i:
	return MIDDLE + Vector2i(cell.x % (2 * REACH + 1), cell.y % (2 * REACH + 1)) - Vector2i.ONE * REACH


## Quantas peças levadas estão à vista: sai na linha da medida, para que uma medida vazia não passe por boa.
static func shown(app: Node) -> int:
	return app.world_view.npc_nodes.values().filter(func(actor): return actor._held != null and actor._held.visible).size()


## O observável da i-ésima pessoa, como o motor o mandaria.
static func observable(i: int) -> Dictionary:
	return Parse.observable({"ageYears": 30, "lifeStage": "Adult", "sex": "Female" if i % 2 == 0 else "Male", "heightCm": 170,
		"held": {"itemId": i + 1, "designId": FIRST_ID + i % USES.size(), "pose": USES[i % USES.size()][0]}})
