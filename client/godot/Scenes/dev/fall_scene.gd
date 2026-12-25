extends RefCounted
## #1192: a cena de quem é derrubado, sem motor: bonecos num terreiro com um muro, e o `thrown` que o motor projetaria (contrato do #1191). Serve ao
## teste (`test_loose_body_1192.gd`) e às fotos (`fall_shots.gd`).

const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const People := preload("res://Scenes/loose/loose_people.gd")
const Path := preload("res://Scenes/loose/loose_path.gd")
const G := 9.81

var people
var holder: Node3D
var actors: Dictionary = {}
var walls: Array[AABB] = []
var clock := 1000.0
var cost: Array[int] = []


func build(tree: SceneTree) -> void:
	holder = Node3D.new()
	tree.root.add_child(holder)
	people = People.new()
	people.layer = holder
	people.eye = func() -> Vector3: return Vector3.ZERO
	people.ground_of = func(_at: Vector3) -> float: return 0.0
	people.solids_of = func(at: Vector3, reach: float) -> Array: return walls.filter(func(box: AABB) -> bool: return box.grow(reach).has_point(at))


func add(id: int, at: Vector2, height_cm := 175, look := {}, yaw := 0.0) -> Node3D:
	var actor := NpcActor.new()
	holder.add_child(actor)
	actor.setup(id, Vector2i(at.floor()), 0, ActionLabels.new(), look)
	actor.apply_observable({"stage": "Child" if height_cm < 140 else "Adult", "age": 9 if height_cm < 140 else 30, "sex": "Female" if id % 2 == 0 else "Male", "height_cm": height_cm})
	actor.place(Vector3(at.x * Grid.CELL, 0, at.y * Grid.CELL))
	actor.rotation.y = yaw
	actor.set_detail(true)
	for i in 10:
		actor.advance(1.0 / 60.0)
	actors[id] = actor
	return actor


## O trajeto de um lançamento como o motor o faz: arco, deslize; `wall_at` (células) = bate ali e cai.
static func thrown(at: Vector2, way: Vector2, mps: float, start: float, opts := {}) -> Dictionary:
	way = way.normalized()
	var legs: Array = []
	var cell: float = Grid.cell_meters
	var h: float = opts.get("height", 0.0)
	var here := at
	var ms := start
	var how: String = opts.get("how", "throw")
	var slide := mps
	if how == "throw" or h > 0.0:
		var vz := mps * 0.41 if how == "throw" else 0.0
		var vh := mps * 0.91
		var t := (vz + sqrt(vz * vz + 2.0 * G * h)) / G
		var far := vh * t / cell
		var stop: float = opts.get("wall_at", INF)
		if far > stop:
			var tw := stop * cell / vh
			var hw := h + vz * tw - G * tw * tw / 2.0
			here = at + way * stop
			ms += tw * 1000.0
			legs.append({"kind": "air", "endMs": ms, "x": here.x, "y": here.y, "h": hw, "apex": G * tw * tw / 8.0, "wall": true})
			var td := sqrt(2.0 * hw / G)
			ms += td * 1000.0
			legs.append({"kind": "air", "endMs": ms, "x": here.x, "y": here.y, "h": 0.0, "apex": G * td * td / 8.0})
			slide = 0.0
		else:
			here = at + way * far
			ms += t * 1000.0
			legs.append({"kind": "air", "endMs": ms, "x": here.x, "y": here.y, "h": 0.0, "apex": G * t * t / 8.0})
			slide = vh * 0.7
	if slide > 0.0:
		var brake := G * (0.15 if how == "step" else 0.6)
		here += way * slide * slide / (2.0 * brake) / cell
		ms += slide / brake * 1000.0
		legs.append({"kind": "slide", "endMs": ms, "x": here.x, "y": here.y, "h": 0.0})
	if how == "stagger":
		legs = []
		ms = start
	return {"how": how, "cause": opts.get("cause", "golpe"), "startMs": start, "landMs": ms, "upMs": ms + float(opts.get("down", 0.0 if how == "step" else (400.0 if how == "stagger" else 2600.0))),
		"wayX": way.x, "wayY": way.y, "speed": mps, "x": at.x, "y": at.y, "h": h, "legs": legs, "out": opts.get("out", false)}


func hit(id: int, way: Vector2, mps: float, opts := {}) -> Dictionary:
	var a = actors[id]
	var path := Path.parse(thrown(Vector2(a.position.x, a.position.z) / Grid.CELL, way, mps, clock, opts))
	a.position.y += Grid.units(float(opts.get("height", 0.0))) # quem cai de cima já estava lá
	people.observe(id, a, path, clock)
	a.move_to(Vector2i(Path.ending(path).floor()), 0.5) # o delta do motor traz a célula onde ele para
	return path


func frame(dt := 1.0 / 60.0) -> void:
	clock += dt * 1000.0
	people.step(dt, clock)
	cost.append(people.cost_us)
	for actor in actors.values():
		actor.advance(dt)


func free_all() -> void:
	people.clear()
	holder.queue_free()
