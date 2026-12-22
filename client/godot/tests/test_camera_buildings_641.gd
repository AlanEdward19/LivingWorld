extends "res://tests/test_base.gd"
## #641/#655: a câmera de seguir (3ª pessoa do observador e de quem joga, e a chegada animada) nunca entra em prédio do mundo (paredes
## nem volume do telhado); a peça que tapa o corpo é recortada com a janela e a porta presas nela (nada de quadro de luz no ar).

const CameraRig := preload("res://Scenes/camera_rig.gd")
const WallProbe := preload("res://Scenes/dev/camera_wall_probe.gd")
const Grid := preload("res://Scenes/grid.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const WorldStore := preload("res://Store/world_store.gd")


func _camera_world(rig) -> Transform3D:
	return rig.transform * rig._pivot.transform * rig.camera.transform


## [id, caixa, casca, paredes] como o app passa um prédio do mundo (`camera_blockers`): a casca leva o beiral e a cumeeira.
func _building(id: int, box: AABB) -> Array:
	var shell := AABB(box.position - Vector3(0.3, 0, 0.3), box.size + Vector3(0.6, 1.2, 0.6))
	return [id, box, shell, []]


## Os sólidos do verificador da gravação para estes prédios: a caixa e o volume do telhado.
func _solids(boxes: Array) -> Array:
	var out: Array = []
	for entry in boxes:
		out.append(["prédio %s" % entry[0], entry[1]])
		out.append(["telhado %s" % entry[0], WallProbe.roof_solid(entry[1], entry[2])])
	return out


func _touch(rig, solids: Array) -> String:
	return WallProbe.hit(WallProbe.near_points(_camera_world(rig), rig.camera.near, rig.camera.fov, 16.0 / 9.0), solids)


func _rig(boxes: Array, body_at: Vector3) -> Array:
	var rig := CameraRig.new()
	var body := Node3D.new()
	rig.add_child(body)
	body.position = body_at
	rig.blockers = func() -> Array: return boxes
	return [rig, body]


## #655 (trecho `pular -> trabalho`): o observador seguia alguém na isométrica (o alvo dela vem devagar até o corpo) e passa à 3ª pessoa.
## A câmera nasce atrás do corpo, não no alvo velho da isométrica: antes a mola que segue o corpo voava a rua na altura da cabeça,
## por dentro do prédio no meio do caminho (o 1º quadro do relatório: câmera a 31 m do corpo, a 3 m do chão).
func test_iso_to_third_person_starts_behind_the_body_not_at_the_old_iso_target_655() -> void:
	var boxes := [_building(1, AABB(Vector3(8, 0, -8), Vector3(4, 6, 16)))] # entre o alvo velho (perto de 0) e o corpo (x = 20)
	var solids := _solids(boxes)
	var made := _rig(boxes, Vector3(20, 0, 0))
	var rig = made[0]
	rig.target = Vector3.ZERO
	rig.follow(made[1]) # isométrica: o alvo vem devagar
	rig._process(1.0 / 60.0)
	rig.pitch = deg_to_rad(-15.0)
	rig.set_mode(rig.THIRD)
	var far := 0.0
	var inside := 0
	var first := ""
	for frame in 90:
		rig._process(1.0 / 60.0)
		var spot := _camera_world(rig).origin
		far = maxf(far, Vector2(spot.x - 20.0, spot.z).length())
		var touched := _touch(rig, solids)
		if touched != "":
			inside += 1
			if first == "":
				first = "quadro %d: %s em %s" % [frame, touched, spot]
	check(far < rig.third_distance() * 1.5, "a câmera nunca sai de perto do corpo (%.1f unidades; braço %.1f)" % [far, rig.third_distance()])
	eq(inside, 0, "nenhum quadro dentro do prédio no caminho (%s)" % first)
	rig.free()


## #655 (cena `trabalho`) e #641: o corpo encostado na parede de um prédio do mundo e o olhar girando em volta dele, em todas as inclinações,
## quadro a quadro (as molas do braço, da subida e do ombro misturam enquadramentos): o plano perto nunca entra na caixa nem no telhado.
func test_third_person_turning_around_a_body_against_a_building_never_enters_it_641() -> void:
	var boxes := [_building(12, AABB(Vector3(-3, 0, 0.12), Vector3(6, 3, 5))), _building(13, AABB(Vector3(-9, 0, -4), Vector3(4, 7, 5)))]
	var solids := _solids(boxes)
	var made := _rig(boxes, Vector3(0, 0, 0))
	var rig = made[0]
	rig.set_mode(rig.THIRD)
	rig.follow(made[1])
	var bad := 0
	var frames := 0
	var first := ""
	for pitch_deg in [-60.0, -35.0, -15.0, 0.0, 25.0]:
		rig.pitch = deg_to_rad(pitch_deg)
		for frame in 240: # uma volta inteira em 4 s
			rig.yaw = wrapf(frame * TAU / 240.0, -PI, PI)
			rig._process(1.0 / 60.0)
			frames += 1
			var touched := _touch(rig, solids)
			if touched != "":
				bad += 1
				if first == "":
					first = "inclinação %d°, giro %d°: %s, câmera %s" % [pitch_deg, frame * 360 / 240, touched, _camera_world(rig).origin]
	eq(bad, 0, "nenhum de %d quadros com a câmera no prédio (%s)" % [frames, first])
	rig.free()


## #641: rede de segurança: o caminho da cabeça à câmera para antes da parede ou do beiral (com folga); o ar sob o beiral é livre; a casa
## em foco e o prédio em que o corpo está não encurtam.
func test_reach_stops_before_the_first_wall_or_eave_and_ignores_the_house_in_focus_641() -> void:
	var head := Vector3(0, 1.5, 0)
	var wall := _building(1, AABB(Vector3(-3, 0, 2), Vector3(6, 4, 1)))
	var k := CameraRig.reach(head, head + Vector3(0, 0, 4), [wall], 0.1)
	check(absf(k - (2.0 - 0.1) / 4.0) < 0.01, "para 0,1 antes da parede (z = 2): %s" % k)
	var eave := CameraRig.roof_of(wall)
	var under := Vector3(0, 1.5, 1.85) # rente à parede, sob o beiral (fora da caixa, dentro da casca)
	eq(CameraRig.reach(under, under + Vector3(0, 0, -3), [wall], 0.1), 1.0, "sob o beiral, para longe da parede: livre")
	var up := CameraRig.reach(under, under + Vector3(0, 4, 0), [wall], 0.1)
	check(absf(up - (eave.position.y - 0.1 - under.y) / 4.0) < 0.01, "subindo rente à parede, para antes do beiral (y = %s): %s" % [eave.position.y, up])
	eq(CameraRig.reach(head, head + Vector3(0, 0, 1), [wall], 0.1), 1.0, "antes da parede não encurta")
	var house := [-1, AABB(Vector3(-5, 0, -5), Vector3(10, 3, 10)), AABB(Vector3(-5, 0, -5), Vector3(10, 3, 10)), [], true]
	eq(CameraRig.reach(head, head + Vector3(0, 0, 4), [house], 0.1), 1.0, "a casa em foco (painéis) não é casca")
	var around := _building(2, AABB(Vector3(-2, 0, -2), Vector3(4, 3, 4)))
	eq(CameraRig.reach(head, head + Vector3(0, 4, 4), [around], 0.1), 1.0, "o prédio em que o corpo está não encurta")


## #641: a câmera que encurta contra o prédio vai e volta sem tremer: entre dois quadros seguidos nunca anda mais que o próprio corpo
## anda mais o que o olhar gira (sem saltos), girando devagar rente à quina de um prédio.
func test_clamped_camera_moves_smoothly_along_a_corner_641() -> void:
	var boxes := [_building(3, AABB(Vector3(1.2, 0, 1.0), Vector3(5, 6, 5)))]
	var made := _rig(boxes, Vector3(0, 0, 0))
	var rig = made[0]
	rig.set_mode(rig.THIRD)
	rig.pitch = deg_to_rad(-20.0)
	rig.follow(made[1])
	var last := _camera_world(rig).origin
	var worst := 0.0
	for frame in 360:
		rig.yaw = wrapf(frame * TAU / 360.0, -PI, PI)
		rig._process(1.0 / 60.0)
		var spot := _camera_world(rig).origin
		worst = maxf(worst, spot.distance_to(last))
		last = spot
	check(worst < Grid.units(0.6), "o maior passo da câmera num quadro é pequeno (%.3f unidades)" % worst)
	rig.free()


## Uma casa 3x3 de dois andares com as janelas acesas (como a da praça às 18 h), desenhada pelo renderizador da cidade.
func _lit_house() -> Node3D:
	var store := WorldStore.new()
	store.kind = "City"
	var footprint: Array = []
	for y in 3:
		for x in 3:
			footprint.append({"cell": Vector2i(x, y), "material": 2 if Vector2i(x, y) == Vector2i(1, 2) else 1})
	store.buildings[1] = {"id": 1, "type": -1, "cell": Vector2i(0, 0), "floors": 2, "orientation": 0, "footprint": footprint}
	store.building_states[1] = {"function": "dwelling", "lit": true, "residents": [1]}
	FrameCost.unbounded_slices = true
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	renderer.rebuild(store)
	renderer.batches.flush()
	return renderer


## #641: a peça de parede que tapa a linha da câmera ao corpo é recortada de todo (nenhum véu azul entre a câmera e o corpo) e a janela e
## a porta presas nela vão junto: nenhuma fica mais opaca que a parede em que está (antes: quadros de luz bege no ar, um por cima do corpo).
func test_the_cut_wall_takes_its_windows_along_and_leaves_no_veil_641() -> void:
	var renderer := _lit_house()
	var box: AABB = renderer.nodes[1].get_meta("box")
	var body := Vector3(box.get_center().x, 0.15, box.get_center().z) # abaixo do peitoril: a linha corta a parede, não as janelas
	renderer.set_faded({1: true}) # o prédio inteiro esmaece primeiro (as malhas mescladas dele são feitas e ficam escondidas depois)
	renderer.set_cover_segment(body + Vector3(8.0, 0, 0), body) # câmera a leste, olhando o corpo dentro da casa
	var pieces := (renderer.nodes[1].get_node("Detail") as Node3D).find_children("*", "GeometryInstance3D", true, false)
	var cut := pieces.filter(func(p): return (p as GeometryInstance3D).transparency > 0.001)
	check(not cut.is_empty(), "a parede do lado da câmera sai do caminho")
	var veils := cut.filter(func(p): return (p as GeometryInstance3D).transparency < 0.999).map(func(p): return "%s=%.2f" % [p.name, p.transparency])
	eq(veils, [], "o que tapa é recortado de todo, sem véu translúcido")
	var walls := pieces.filter(func(p): return p is MeshInstance3D and not BuildingRenderer.mounted(p) and not String(p.name).begins_with("Roof"))
	var loose: Array = []
	var holes: Array = []
	var carried := 0
	for mount: GeometryInstance3D in pieces.filter(func(p): return BuildingRenderer.mounted(p)):
		var at: AABB = mount.global_transform * mount.get_aabb()
		var on_cut := false
		for wall: GeometryInstance3D in walls:
			if (wall.global_transform * wall.get_aabb()).grow(BuildingRenderer.MOUNT_GROW).intersects(at) and wall.transparency > 0.5:
				on_cut = true
		if on_cut and mount.transparency < 0.999:
			loose.append("%s em %s" % [mount.name, at.get_center()])
		elif on_cut:
			carried += 1
		elif mount.transparency > 0.001:
			holes.append("%s em %s" % [mount.name, at.get_center()])
	eq(loose, [], "nenhuma janela ou porta solta no ar")
	check(carried > 0, "as janelas da parede recortada vão junto (%d)" % carried)
	eq(holes, [], "e só elas: nenhuma janela de parede inteira some (sem buraco)")
	renderer.queue_free()
