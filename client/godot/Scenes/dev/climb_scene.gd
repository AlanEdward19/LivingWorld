extends RefCounted
## #953: a cena de quem escala, sem motor: a casa pedida (forma do telhado e andares) e o que o motor projetaria (`power.air` do contrato do #951: `climb`
## com o ponto da parede, `roof`) do chão ao telhado e de volta. Serve ao teste (`test_power_climb_953.gd`) e às fotos (`climb_shots.gd`).

const Grid := preload("res://Scenes/grid.gd")
const Buildings := preload("res://Scenes/render/building_renderer.gd")
const Forms := preload("res://Scenes/render/house_forms.gd")
const NpcLook := preload("res://Scenes/npc_look.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Parse := preload("res://Store/observable_parse.gd")
const PowerDirector := preload("res://Scenes/power/power_director.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const Hull := preload("res://Scenes/power/climb_skin.gd")
const Room := preload("res://Scenes/power/power_room.gd")
const CATALOG := "res://tests/fixtures/power_presentation.json"

const FPS := 60.0
var fps := FPS ## quadros por segundo desta cena
const EVERY := 6 ## quadros entre um retrato do motor e o outro
const BESIDE := 0.37 ## célula: onde o motor para o corpo diante da parede
const CLIMB_MPS := 3.0
const RUN_CELLS := 3.0 ## células/s no telhado
const INSIDE := 0.25 ## o motor pisa isto para dentro da beira
const ID := 5
const AT := Vector2i(10, 10)
## As medidas do motor (`WorldScale`), que o jogo recebe em `GET /world/info`. Sem elas a casa sai com andar de 1,5 m, mais baixa que a pessoa,
## ou com as medidas que outro teste deixou.
const ENGINE_SCALE := {"cellMeters": 1.5, "floorMeters": 3.0, "windowSillMeters": 1.0, "windowMeters": 1.0, "doorMeters": 2.0, "doorWidthMeters": 0.9}

var house: Node3D
var actor: Node3D
var director
var layer
var here := Vector2.ZERO ## a posição que o motor daria (células)
var clock := 0.0 ## ms
var cost: Array[int] = [] ## us de cada quadro (diretor e pose)
var _scale_before: Dictionary = {}
var doors: Array = [] ## #1067: as portas da planta, como o motor as manda ({a, b}); com porta há poste


## A casa na forma pedida (o id é o que a sorteia); `size` em células.
func build(tree: SceneTree, form: String, floors: int, size: Vector2i, legacy_state: Dictionary = {}) -> void:
	_scale_before = {"cellMeters": Grid.cell_meters, "floorMeters": Grid.floor_meters, "windowSillMeters": Grid.window_sill_meters,
		"windowMeters": Grid.window_meters, "doorMeters": Grid.door_meters, "doorWidthMeters": Grid.door_width_meters}
	Grid.use_scale(ENGINE_SCALE)
	var era := NpcLook.era
	NpcLook.era = "modern" if form in ["shed", "flat", "gable", "hipped"] else "medieval"
	var id := 0
	while Forms.pick(id, "", true, size.x * size.y, floors, NpcLook.era) != form and id < 4000:
		id += 1
	var made := Buildings.new()
	made.merged = false
	tree.root.add_child(made)
	var plan: Array = []
	var walls: Array = [] # as arestas da borda, como o motor as manda: a parede desenhada acaba no beiral, também na casa de sótão
	for y in size.y:
		for x in size.x:
			var cell := Vector2i(x, y)
			plan.append({"cell": cell, "material": 3})
			for step: Vector2i in [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]:
				if not Rect2i(Vector2i.ZERO, size).has_point(cell + step) and not doors.any(func(d: Dictionary) -> bool: return d.a == cell.min(cell + step) and d.b == cell.max(cell + step)):
					walls.append({"a": cell.min(cell + step), "b": cell.max(cell + step), "material": 1})
	house = made.make_building({"id": id, "cell": AT, "floors": floors, "type": -1, "footprint": plan, "walls": walls, "doors": doors}, legacy_state)
	made.add_child(house)
	NpcLook.era = era
	layer = PowerLayer.new()
	layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(CATALOG)))
	tree.root.add_child(layer)
	layer.process_mode = Node.PROCESS_MODE_DISABLED
	director = PowerDirector.new(layer)
	director.building_at = func(which: int) -> Variant: return house if which == ID else null
	director.roof_at = func(at: Vector3) -> float: return Hull.roof_under({ID: house}, at)
	director.solids_of = func(at: Vector3, reach: float) -> Array: return Room.around(at, reach, {ID: house})
	actor = NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(1, Vector2i(0, 0), 5, ActionLabels.new(), {})
	actor.apply_observable({"stage": "Adult", "age": 30, "sex": "Male", "height_cm": 185})
	actor.driven = true
	actor.set_detail(true)


func free_all() -> void:
	director.clear()
	actor.free()
	layer.free()
	house.get_parent().free()
	Grid.use_scale(_scale_before)


func top_m() -> float:
	return Hull.of(house).top * Grid.cell_meters


## Um quadro do jogo: o corpo na posição do motor, o diretor e a pose.
func frame(air: Dictionary, project: bool) -> void:
	clock += 1000.0 / fps
	actor.aloft = not air.is_empty()
	actor.set_fine(here)
	if project:
		var raw := {"manifested": true, "charge": 0.0, "energy": 40, "energyMax": 100, "casts": []}
		if not air.is_empty():
			raw["air"] = air
		director.observe(1, actor, Parse.power(raw), clock)
	var started := Time.get_ticks_usec()
	director.step(1.0 / fps, clock)
	actor.advance(1.0 / fps)
	cost.append(Time.get_ticks_usec() - started)


## O motor na parede: o ponto dela e a altura.
func on_wall(foot: Vector2, height_m: float) -> Dictionary:
	return {"kind": "climb", "height": height_m, "anchorBuildingId": ID, "anchor": {"x": foot.x, "y": foot.y, "height": height_m}}


func on_roof() -> Dictionary:
	return {"kind": "roof", "height": top_m(), "anchorBuildingId": ID}


## A subida inteira pela parede em `foot` (de fora para `out`): chão, sobe, agarra parado a meia altura, passa a beira, corre até `cross` e volta, desce.
## Chama `seen` (momento, quadro) depois de cada quadro desenhado; `seen` devolve true para parar ali.
func play(foot: Vector2, out: Vector2, cross: Vector2, seen: Callable) -> void:
	var top := top_m()
	var beside := foot + out * BESIDE
	var inside := foot - out * INSIDE
	var up := top / CLIMB_MPS
	var walk := inside.distance_to(cross) / RUN_CELLS
	var parts := [["chão", 0.4], ["subindo", up * 0.5], ["agarrado", 1.0], ["subindo", up * 0.5], ["beiral", 0.5], ["telhado", walk], ["em pé", 0.6], ["telhado", walk], ["voltando", 0.8], ["descendo", up],
		["chão", 0.6]]
	var n := 0
	var climbed := 0.0
	for k in parts.size():
		var name: String = parts[k][0]
		var frames := maxi(1, roundi(float(parts[k][1]) * fps))
		for i in frames:
			var t := float(i + 1) / frames
			var air: Dictionary
			match name:
				"chão":
					here = beside
					air = {}
				"subindo":
					here = beside
					climbed = lerpf(0.0 if k == 1 else 0.5, 0.5 if k == 1 else 1.0, t) * top
					air = on_wall(foot, climbed)
				"agarrado":
					air = on_wall(foot, climbed)
				"beiral":
					here = inside
					air = on_roof()
				"telhado":
					here = inside.lerp(cross, t if k == 5 else 1.0 - t)
					air = on_roof()
				"em pé":
					air = on_roof()
				"voltando": # o motor passa a beira de uma vez e o corpo encosta na parede
					here = beside if i > 6 * fps / FPS else foot + out * 0.01
					air = on_wall(foot, top)
				"descendo":
					climbed = (1.0 - t) * top
					air = on_wall(foot, climbed)
			frame(air, n % roundi(EVERY * fps / FPS) == 0 or i == 0)
			n += 1
			if seen.call(name, i, k):
				return
