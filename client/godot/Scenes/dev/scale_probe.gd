extends RefCounted
## #214: `scale:<arquivo.json>`: as medidas do que está DESENHADO na cidade aberta, em metros: a caixa da malha com a escala aplicada, levada por
## `Grid.cell_meters`. Nenhuma constante entra na conta. `scale:<arquivo>,<cidade>` entra antes na cidade desse nome.

const Grid := preload("res://Scenes/grid.gd")
const ObjectFactory := preload("res://Scenes/object_factory.gd")
const VehicleModels := preload("res://Scenes/render/vehicle_models.gd")


static func run(app: Node, arg: String) -> void:
	var path := arg.get_slice(",", 0)
	if arg.contains(","): # a cidade pelo começo do nome
		for id in app.store.cities:
			if String(app.store.cities[id].get("name", "")).begins_with(arg.get_slice(",", 1)):
				await app.enter_scope("City", id)
		for i in 400:
			await app.get_tree().process_frame
	var out := {"people": [], "buildings": [], "street": {}, "roads": {}, "vehicles": [], "furniture": {}, "inside": []}
	var world = app.world_view
	var met := {}
	for turn in 10: # o corpo de verdade só existe perto da câmera: ela vai até dez moradores
		var ids: Array = world.npcs.nodes.keys()
		if ids.is_empty():
			break
		var to: Vector3 = world.npcs.nodes[ids[turn * ids.size() / 10]].position
		Nature._look(app, Grid.on_ground(to + Vector3(0, 0, 3), Grid.units(1.6)), 0.0, 0.0)
		for i in 45:
			await app.get_tree().process_frame
		_people(app, out.people, met)
	for id in world.buildings.nodes:
		out.buildings.append(building_m(app, id))
	for layer in world.ground.find_children("*", "MultiMeshInstance3D", true, false):
		var kind := String(layer.name).rstrip("0123456789@_")
		if not out.street.has(kind):
			out.street[kind] = []
		if out.street[kind].size() < 60:
			out.street[kind].append_array(instances_m(layer))
	out.roads = roads_m(world.ground)
	for car in world.cars.get_children():
		if car is MeshInstance3D and car.mesh != null:
			out.vehicles.append({"name": car.name, "size": _m(box_of(car, car.basis).size)})
	for id in VehicleModels.catalog:
		out.vehicles.append({"name": id, "size": _v(VehicleModels.merged(VehicleModels.catalog[id]).get_aabb().size)})
	var seen := {}
	for id in app.store.buildings:
		var type := int(app.store.buildings[id].type)
		if seen.get(type, 0) >= 2 or out.inside.size() > 40:
			continue
		seen[type] = int(seen.get(type, 0)) + 1
		var reply: Dictionary = await app.api.interior_snapshot(int(id))
		_inside(out, app, id, reply)
	var file := FileAccess.open(path, FileAccess.WRITE)
	file.store_string(JSON.stringify(out, " "))
	file.close()
	print("scale: ", path, " pessoas=", out.people.size(), " prédios=", out.buildings.size(), " móveis=", out.furniture.size())


static func _people(app: Node, out: Array, met: Dictionary) -> void:
	var nodes: Dictionary = app.world_view.npcs.nodes
	for id in nodes:
		var actor = nodes[id]
		if met.has(id) or actor.skin == null or actor.skin.fig == null:
			continue
		met[id] = true
		var body := person_m(actor.skin.fig)
		body.id = id
		var said: Dictionary = app.store.npcs.get(id, {}).get("obs", {})
		body.age = said.get("age", -1)
		body.female = String(said.get("sex", "Male")) == "Female"
		out.append(body)


static func _inside(out: Dictionary, app: Node, id: int, reply: Dictionary) -> void:
	var body: Variant = reply.get("body", reply)
	var text := JSON.stringify(body)
	if not body is Dictionary:
		return
	var catalog: Array = _find(body, "catalog", [])
	var factory := ObjectFactory.new(catalog)
	for piece in catalog:
		if out.furniture.has(piece.id):
			continue
		var node := factory.build(String(piece.id))
		if node == null:
			continue
		out.furniture[piece.id] = {"name": piece.get("name", ""), "kind": piece.get("model", {}).get("kind", "") if piece.get("model") is Dictionary else "", "size": _m(box_of(node, Transform3D.IDENTITY.basis).size)}
		node.free()
	out.inside.append({"id": id, "type": int(app.store.buildings[id].type), "bytes": text.length()})


static func _find(at: Variant, key: String, other: Variant) -> Variant:
	if at is Dictionary:
		if at.get(key) is Array:
			return at[key]
		for k in at:
			var got: Variant = _find(at[k], key, null)
			if got != null:
				return got
	return other


## A pessoa como está na placa agora: cada ponto da malha pelos ossos dela. {tall, shoulders, wide, deep}: `shoulders` = de fora a fora dos braços na
## altura dos ombros, `wide` = a caixa inteira (com os braços).
static func person_m(fig) -> Dictionary:
	var arrays: Array = fig.mesh_node.mesh.surface_get_arrays(0)
	var points: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var bones: PackedInt32Array = arrays[Mesh.ARRAY_BONES]
	var weights: PackedFloat32Array = arrays[Mesh.ARRAY_WEIGHTS]
	var used: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
	var each := bones.size() / points.size()
	var pose: Array[Transform3D] = []
	for i in fig.rig.COUNT:
		pose.append(RenderingServer.skeleton_bone_get_transform(fig.rig._skel, i))
	var out: PackedVector3Array = []
	var done := {}
	for i in used:
		if done.has(i):
			continue
		done[i] = true
		var p := Vector3.ZERO
		for k in each:
			var w := weights[i * each + k]
			if w > 0.0:
				p += pose[bones[i * each + k]] * points[i] * w
		out.append(p)
	var s: Vector3 = fig.global_basis.get_scale() * Grid.cell_meters
	var low := INF
	var high := -INF
	for p in out:
		low = minf(low, p.y)
		high = maxf(high, p.y)
	var line: float = fig.rig.at[fig.rig.ARM_L].y
	var side := Vector2(INF, -INF)
	var all := Vector2(INF, -INF)
	for p in out:
		all = Vector2(minf(all.x, p.x), maxf(all.y, p.x))
		if absf(p.y - line) < 0.06 * (high - low):
			side = Vector2(minf(side.x, p.x), maxf(side.y, p.x))
	return {"tall": snappedf((high - low) * s.y, 0.001), "shoulders": snappedf((side.y - side.x) * s.x, 0.001), "wide": snappedf((all.y - all.x) * s.x, 0.001), "scale": snappedf(s.y, 0.0001)}


static func building_box(app: Node, id: int) -> AABB:
	var root: Node3D = app.world_view.buildings.nodes[id]
	return root.get_meta("box", AABB())


static func building_m(app: Node, id: int) -> Dictionary:
	var info: Dictionary = app.store.buildings.get(id, {})
	var root: Node3D = app.world_view.buildings.pieces(id)
	var parts := {}
	var low_awning := INF
	for node in root.find_children("*", "MeshInstance3D", true, false):
		var part := String(node.get_meta("part", node.name)).rstrip("0123456789")
		var box := box_of(node, node.transform)
		if part == "Trim" and absf(node.rotation.x - 0.32) < 0.001: # o toldo
			part = "Awning"
			low_awning = minf(low_awning, box.position.y)
		if not parts.has(part) or parts[part].size() < 3:
			parts.get_or_add(part, []).append([_m(box.size), snappedf(box.position.y * Grid.cell_meters, 0.01)])
	var box := building_box(app, id)
	var said: Variant = app.registry.building_type_name(int(info.type)) if app.registry != null else ""
	return {"id": id, "type": info.get("type", -1), "name": str(said), "floors": info.get("floors", 0), "cells": info.get("footprint", []).size(), "plan": _m(Vector3(box.size.x, box.size.y, box.size.z)), "parts": parts}


## Cada célula de pista: as larguras de rua desenhadas (o trecho de asfalto ou de rua atravessado), a calçada e o vão entre fachadas.
static func roads_m(ground: Node) -> Dictionary:
	var lanes := {}
	var store = ground.get("store")
	var avenue := ground.get_node_or_null("Avenues")
	if avenue != null:
		for cell in avenue.plan:
			var wide := int(avenue.plan[cell].wide)
			lanes[wide] = int(lanes.get(wide, 0)) + 1
	var gaps := {}
	var walks := {}
	for cell: Vector2i in store.roads:
		for dir: Vector2i in [Vector2i.RIGHT, Vector2i.DOWN]:
			if ground.walls.has(cell - dir) or not store.roads.has(cell):
				continue
			var free := 1
			var ends := 0
			for way in [1, -1]:
				for far in range(1, 24):
					if ground.walls.has(cell + dir * way * far):
						ends += 1
						break
					free += 1
			if ends == 2:
				gaps[free] = int(gaps.get(free, 0)) + 1
	if avenue != null:
		for cell: Vector2i in avenue.kinds:
			if avenue.kinds[cell] != "c":
				continue
			var run := 0
			var dir: Vector2i = -avenue._curb_of(cell)
			if dir == Vector2i.ZERO:
				continue
			while avenue.kinds.get(cell + dir * run, "") in ["c", "+"] and run < 8:
				run += 1
			walks[run] = int(walks.get(run, 0)) + 1
	return {"lanes_cells": lanes, "gap_cells": gaps, "walk_cells": walks, "cell_m": Grid.cell_meters}


static func instances_m(layer: MultiMeshInstance3D) -> Array:
	var out := []
	var box := layer.multimesh.mesh.get_aabb()
	for i in mini(layer.multimesh.instance_count, 40):
		var at := layer.multimesh.get_instance_transform(i)
		var all := at * box
		out.append([_m(all.size), snappedf((all.position.y + layer.position.y - Grid.lift_at(all.get_center().x + layer.position.x, all.get_center().z + layer.position.z)) * Grid.cell_meters, 0.01)])
	return out


## A caixa das malhas do nó, na base dada (unidades).
static func box_of(node: Node3D, by: Variant) -> AABB:
	var out := AABB()
	var first := true
	var at: Transform3D = by if by is Transform3D else Transform3D(by, Vector3.ZERO)
	var todo := [[node, at]]
	while not todo.is_empty():
		var now: Array = todo.pop_back()
		if now[0] is MeshInstance3D and now[0].mesh != null:
			var box: AABB = now[1] * now[0].mesh.get_aabb()
			out = box if first else out.merge(box)
			first = false
		for child in now[0].get_children():
			if child is Node3D:
				todo.append([child, now[1] * child.transform])
	return out


static func _m(size: Vector3) -> Array:
	return _v(size * Grid.cell_meters)


static func _v(size: Vector3) -> Array:
	return [snappedf(size.x, 0.01), snappedf(size.y, 0.01), snappedf(size.z, 0.01)]


const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Nature := preload("res://Scenes/dev/nature_step.gd")


## `scaleshot:<foto.png>,<prédio>[,<modelo de veículo>[,<distância m>]]`: uma pessoa de 1,70 m (régua, só na foto) a um passo da porta do prédio e, na guia, o veículo.
## <prédio> é o id ou um pedaço do nome. A câmera fica na rua, na altura do olho, com a lente do jogo.
static func shot(app: Node, arg: String) -> void:
	var parts := arg.split(",")
	var world = app.world_view
	var id := -1
	for key in app.store.buildings:
		var said: String = app.registry.building_type_name(int(app.store.buildings[key].type)).to_lower()
		if parts[1] == str(key) or not parts[1].is_valid_int() and parts[1].to_lower() in said:
			id = int(key)
			break
	if id < 0:
		push_error("scaleshot: nenhum prédio " + parts[1])
		return
	var root: Node3D = world.buildings.pieces(id)
	var door: Vector3 = root.get_meta("door_at", Vector3.INF)
	var out: Vector3 = root.get_meta("door_out", Vector3(0, 0, 1))
	if not door.is_finite(): # prédio sem enfeite: a folha da porta diz
		var middle: Vector3 = building_box(app, id).get_center()
		for node in root.find_children("Door*", "MeshInstance3D", true, false):
			door = Vector3(node.position.x, 0, node.position.z)
			var thin: Vector3 = node.mesh.get_aabb().size
			out = Vector3(signf(door.x - middle.x), 0, 0) if thin.x < thin.z else Vector3(0, 0, signf(door.z - middle.z))
			break
	if not door.is_finite():
		push_error("scaleshot: prédio sem porta " + parts[1])
		return
	var side := Vector3(out.z, 0, -out.x)
	var who := NpcActor.new()
	world.add_child(who)
	who.setup(7, Vector2i.ZERO, -1, ActionLabels.new(), {"skin_tone": 45, "hair_tone": 70, "hair_curl": 30, "build": 50})
	who.set_detail(true)
	var car: MeshInstance3D = null
	if parts.size() > 2 and parts[2] != "":
		car = MeshInstance3D.new()
		car.mesh = VehicleModels.merged(VehicleModels.catalog[parts[2]])
		car.scale = Vector3.ONE * Grid.units(1.0)
		world.add_child(car)
		VehicleModels.VehicleShape.dress(car, String(VehicleModels.catalog[parts[2]].get("color", "3d5a80")), 0.0)
		car.position = Grid.on_ground(door + out * Grid.units(3.1) + side * Grid.units(4.2), 0.0)
		car.rotation.y = atan2(-side.z, side.x)
	var far := Nature._num(parts, 3, 8.5)
	var at := door + out * Grid.units(far) + side * Grid.units(1.2)
	Nature._look(app, Grid.on_ground(at, Grid.units(1.65)), atan2(out.x, out.z), deg_to_rad(6.0))
	var hold := preload("res://Scenes/dev/photo_steps.gd").Hold.new() # o olho fica parado no mesmo ponto em qualquer versão, e não no meio do voo até lá
	hold.rig = app.rig
	hold.process_priority = 1000
	hold.spot = Grid.on_ground(at, Grid.units(1.65))
	hold.aim = hold.spot - out * 4.0 + Vector3(0, 0.42, 0)
	app.add_child(hold)
	var until := Time.get_ticks_msec() + 2500
	while Time.get_ticks_msec() < until:
		who.position = Grid.on_ground(door + out * Grid.units(0.9) - side * Grid.units(1.3), 0.0)
		who.rotation.y = atan2(out.x, out.z)
		who.animate(0.05)
		await app.get_tree().process_frame
	await RenderingServer.frame_post_draw
	app.get_viewport().get_texture().get_image().save_png(parts[0])
	print("shot: ", parts[0], " prédio=", id, " régua(m)=", person_m(who.skin.fig) if who.skin != null and who.skin.fig != null else "sem corpo")
	hold.queue_free()
	who.queue_free()
	if car != null:
		car.queue_free()


## `lensshot:<prefixo>,<still|walk|run|fast>,<segundos>[,<giro em graus>]`: a câmera do jogo atrás de quem se joga: duas fotos no caminho, a lente, o braço e quanto
## da altura da tela o corpo ocupa. `still` só espera; `fast` são os dois toques da supervelocidade.
static func lens(app: Node, arg: String) -> void:
	var parts := arg.split(",")
	var rig = app.rig
	rig.set_mode(rig.THIRD)
	if parts.size() > 3:
		rig.yaw = deg_to_rad(float(parts[3]))
	var seconds := float(parts[2])
	if parts[1] != "still":
		load("res://Scenes/dev/camera_trail.gd").run(app, "go,%s,%s" % [parts[1], parts[2]])
	for take in 2:
		await app.get_tree().create_timer(maxf(0.1, seconds * 0.45) + (0.7 if take == 0 and parts[1] != "still" else 0.0)).timeout
		await RenderingServer.frame_post_draw
		app.get_viewport().get_texture().get_image().save_png("%s-%d.png" % [parts[0], take + 1])
		print("lens: %s-%d fov=%.1f %s" % [parts[0].get_file(), take + 1, rig.camera.fov, lens_of(rig)])
		if rig.get("_wide") != null:
			print("lens: recuo=%.2f braço=%.3f de %.3f alcance=%.3f deslize=%s giro=%.3f subida=%.3f inclinação=%.2f" % [rig._wide, rig.arm, rig.third_distance() * rig.arm_scale(), rig._reach, rig._slide, rig._swing_goal, rig.lift, rig.view_pitch])
	await app.get_tree().create_timer(seconds * 0.2 + 1.5).timeout


static func lens_of(rig) -> String:
	var body = rig.following
	if body == null or not is_instance_valid(body):
		return "sem corpo"
	var feet: Vector3 = body.global_position
	var head := feet + Vector3(0, Grid.units(1.7) * rig.body_scale(), 0)
	var eye: Vector3 = rig.camera.global_position
	var tall: float = rig.camera.get_viewport().get_visible_rect().size.y
	if rig.camera.is_position_behind(head) or not body.is_visible_in_tree() or body.get("blurred") == true:
		return "corpo fora da vista: atrás da câmera=%s visível=%s borrado=%s corpo=%s câmera=%s alvo=%s" % [rig.camera.is_position_behind(head), body.is_visible_in_tree(), body.get("blurred"), feet, eye, rig.view_target]
	return "braço=%.2f m corpo=%.1f%% da tela (cabeça a %.0f%%, pés a %.0f%%) dentro=%s" % [eye.distance_to(head) * Grid.cell_meters, (rig.camera.unproject_position(feet).y - rig.camera.unproject_position(head).y) / tall * 100.0,
		rig.camera.unproject_position(head).y / tall * 100.0, rig.camera.unproject_position(feet).y / tall * 100.0, rig._indoor]
