extends "res://tests/test_base.gd"
## #641/#655: a câmera de seguir (3ª pessoa do observador e de quem joga, e a chegada animada) nunca entra em prédio do mundo (paredes
## nem volume do telhado); a peça que tapa o corpo é recortada com a janela e a porta presas nela (nada de quadro de luz no ar).

const Towns := preload("res://tests/test_party_walls_845.gd")
const T := preload("res://tests/test_inspector.gd")
const O := preload("res://tests/observable_fixtures.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")
const WallProbe := preload("res://Scenes/dev/camera_wall_probe.gd")
const Grid := preload("res://Scenes/grid.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const WorldStore := preload("res://Store/world_store.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const ActionLabels := preload("res://Store/action_labels.gd")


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


## A cabeça (1,65 m) e o peito (1,1 m) do corpo no quadro 16:9? O maior afastamento do centro (1 = a borda); INF atrás da câmera.
func _off_center(rig, body: Vector3) -> float:
	var worst := 0.0
	var half := tan(deg_to_rad(rig.camera.fov * 0.5))
	for height in [1.65, 1.1]:
		var p: Vector3 = _camera_world(rig).affine_inverse() * (body + Vector3(0, Grid.units(height), 0))
		if p.z > -0.01:
			return INF
		worst = maxf(worst, maxf(absf(p.x / (-p.z * half * 16.0 / 9.0)), absf(p.y / (-p.z * half))))
	return worst


## Quantos graus a vista girou no chão entre dois quadros.
func _view_turn(before: Vector3, now: Vector3) -> float:
	return absf(rad_to_deg(Vector2(before.x, before.z).angle_to(Vector2(now.x, now.z))))


## Um prédio largo de verdade (4 m, beiral de 0,3 m) com a parede a `gap_m` atrás do corpo que olha para -z.
func _wall_behind(gap_m: float) -> Array:
	var eave := Grid.units(BuildingRenderer.ROOF_EAVE_M)
	var box := AABB(Vector3(-Grid.units(8.0), 0, Grid.units(gap_m)), Vector3(Grid.units(16.0), Grid.units(4.0), Grid.units(6.0)))
	return [[7, box, AABB(box.position - Vector3(eave, 0, eave), box.size + Vector3(eave * 2.0, Grid.units(1.5), eave * 2.0)), []]]


## #655 (cena `trabalho`): com a parede logo atrás do corpo a câmera não cola na cabeça: o braço gira para o lado aberto, e quem é seguido
## fica no quadro (antes: a 0,18 m a câmera parava a 0,5 m do olho e a cabeça saía por baixo).
func test_a_wall_right_behind_keeps_the_body_framed_and_the_camera_away_655() -> void:
	for gap in [0.18, 0.30, 0.50, 0.75, 1.0, 1.5]:
		var boxes := _wall_behind(gap)
		for pitch_deg in [-50.0, -15.0, 0.0, 25.0]:
			var made := _rig(boxes, Vector3.ZERO)
			var rig = made[0]
			rig.set_mode(rig.THIRD)
			rig.follow(made[1])
			rig.yaw = 0.0
			rig.pitch = deg_to_rad(pitch_deg)
			for frame in 240:
				rig._process(1.0 / 60.0)
			var what := "parede a %.2f m, inclinação %d°" % [gap, pitch_deg]
			var far: float = _camera_world(rig).origin.distance_to(Vector3(0, rig.eye_height(), 0)) / Grid.units(1.0)
			check(far > 1.8, "%s: a câmera a mais de 1,8 m do olho (%.2f)" % [what, far])
			var off := _off_center(rig, Vector3.ZERO)
			check(off < 0.9, "%s: cabeça e peito no quadro (%.2f da borda)" % [what, off])
			eq(_touch(rig, _solids(boxes)), "", "%s: fora do prédio" % what)
			rig.free()


## #655: e girando o olhar em volta do corpo encostado na parede (o braço troca de lado no meio), ele não sai do quadro nem a câmera salta.
func test_turning_against_a_wall_never_loses_the_body_655() -> void:
	for gap in [0.18, 0.30, 0.75]:
		var boxes := _wall_behind(gap)
		var made := _rig(boxes, Vector3.ZERO)
		var rig = made[0]
		rig.set_mode(rig.THIRD)
		rig.follow(made[1])
		for turn in [[-40.0, 480], [-15.0, 480], [10.0, 480], [-40.0, 160], [-15.0, 160], [10.0, 160]]: # uma volta em 8 s e em 2,7 s (o mouse de quem joga)
			var pitch_deg: float = turn[0]
			var frames: int = turn[1]
			rig.pitch = deg_to_rad(pitch_deg)
			rig.yaw = PI
			for frame in 60:
				rig._process(1.0 / 60.0)
			var last := _camera_world(rig).origin
			var facing := _camera_world(rig).basis.z
			var whip := 0.0
			var lost := 0
			var worst := 0.0
			var inside := 0
			for frame in frames:
				rig.yaw = wrapf(PI + frame * TAU / frames, -PI, PI)
				rig._process(1.0 / 60.0)
				lost += 1 if _off_center(rig, Vector3.ZERO) > 1.0 else 0
				inside += 1 if _touch(rig, _solids(boxes)) != "" else 0
				var spot := _camera_world(rig).origin
				worst = maxf(worst, spot.distance_to(last))
				last = spot
				whip = maxf(whip, _view_turn(facing, _camera_world(rig).basis.z))
				facing = _camera_world(rig).basis.z
			var what := "parede a %.2f m, inclinação %d°, volta em %.1f s" % [gap, pitch_deg, frames / 60.0]
			eq(lost, 0, "%s: cabeça e peito em todos os quadros" % what)
			eq(inside, 0, "%s: fora do prédio" % what)
			check(worst < Grid.units(0.7), "%s: sem salto (maior passo %.2f m)" % [what, worst / Grid.units(1.0)])
			check(whip < (8.0 if frames == 480 else 11.0), "%s: a vista não chicoteia na troca de lado (%.1f graus num quadro)" % [what, whip]) # espremida contra a parede girava até 86
		rig.free()


## #655: parado depois de um giro rápido, a câmera assenta: no beco, onde os dois lados apertam, ela não pode ficar indo e voltando.
func test_after_a_quick_turn_the_camera_settles_655() -> void:
	var half := Grid.units(0.75)
	var alley: Array = []
	for row in [[21, -half - Grid.units(6.0)], [22, half]]:
		alley.append(_building(row[0], AABB(Vector3(row[1], 0, -20.0), Vector3(Grid.units(6.0), Grid.units(4.0), 40.0))))
	for scene in [["beco", alley], ["parede", _wall_behind(0.18)]]:
		var restless := 0
		var lost := 0
		for k in 12:
			for flick in [-2.5, 1.2]:
				var made := _rig(scene[1], Vector3.ZERO)
				var rig = made[0]
				rig.set_mode(rig.THIRD)
				rig.follow(made[1])
				rig.pitch = deg_to_rad(-20.0)
				for frame in 220: # gira em 20 quadros e para
					rig.yaw = wrapf(k * TAU / 12.0 + flick * maxf(0.0, 1.0 - frame / 20.0), -PI, PI)
					rig._process(1.0 / 60.0)
				var rest := _camera_world(rig).origin
				var moved := 0.0
				for frame in 90:
					rig._process(1.0 / 60.0)
					moved = maxf(moved, _camera_world(rig).origin.distance_to(rest))
				restless += 1 if moved > Grid.units(0.2) else 0
				lost += 1 if _off_center(rig, Vector3.ZERO) > 1.0 else 0
				rig.free()
		eq([restless, lost], [0, 0], "%s: parada e com o corpo no quadro nos 24 giros" % scene[0])


## Olhando para cima o braço desce: a câmera para antes do chão (descia 2,6 m a partir de 2,1 m: ficava sob a rua).
func test_looking_up_never_puts_the_camera_under_the_ground_655() -> void:
	for pitch_deg in [10.0, 20.0, 35.0]:
		var made := _rig([], Vector3(3, 0.5, -2))
		var rig = made[0]
		rig.set_mode(rig.THIRD)
		rig.follow(made[1])
		rig.pitch = deg_to_rad(pitch_deg)
		var lowest := INF
		for frame in 120:
			rig._process(1.0 / 60.0)
			lowest = minf(lowest, _camera_world(rig).origin.y - 0.5)
		check(lowest > Grid.units(0.2), "olhando %d° para cima: a câmera a %.2f m do chão" % [pitch_deg, lowest / Grid.units(1.0)])
		check(_off_center(rig, Vector3(3, 0.5, -2)) < 1.0, "e o corpo no quadro (%.2f)" % _off_center(rig, Vector3(3, 0.5, -2)))
		rig.free()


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
	rig.yaw = 0.0
	rig.follow(made[1])
	for frame in 60: # o olhar assenta antes de medir
		rig._process(1.0 / 60.0)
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


## #641 com a vila em fileiras (#659): o corpo num beco de 1,5 m entre duas fileiras de casas. Girando o olhar em volta dele, em todas as
## inclinações, a câmera nunca entra numa casa: atravessando o beco o braço gira ao longo dele, com o corpo no quadro, e ao longo dele
## volta à distância cheia; sem tremor (vai e volta) nem salto.
func test_in_a_tight_alley_the_camera_turns_along_it_instead_of_entering_the_walls_641() -> void:
	var half := Grid.units(0.75)
	var long := Grid.units(30.0)
	var eave := Grid.units(BuildingRenderer.ROOF_EAVE_M) # o beiral de verdade: sobra 0,9 m de céu entre os dois
	var boxes: Array = []
	for row in [[21, -half - Grid.units(6.0)], [22, half]]:
		var box := AABB(Vector3(row[1], 0, -long), Vector3(Grid.units(6.0), Grid.units(4.0), long * 2.0))
		boxes.append([row[0], box, AABB(box.position - Vector3(eave, 0, eave), box.size + Vector3(eave * 2.0, Grid.units(1.5), eave * 2.0)), []])
	var solids := _solids(boxes)
	var made := _rig(boxes, Vector3.ZERO)
	var rig = made[0]
	rig.set_mode(rig.THIRD)
	rig.follow(made[1])
	var bad := 0
	var frames := 0
	var first := ""
	var worst_step := 0.0
	var lost := 0
	var along := 0.0
	var whip := 0.0
	var shakes := 0
	for pitch_deg in [-45.0, -20.0, 0.0, 20.0]:
		rig.pitch = deg_to_rad(pitch_deg)
		rig.yaw = 0.0
		for frame in 60: # o olhar assenta antes de medir
			rig._process(1.0 / 60.0)
		var last := _camera_world(rig).origin
		var head: Vector3 = rig.target + Vector3(0, rig.eye_height() + rig.shoulder_height(), 0)
		var last_d := last.distance_to(head)
		var facing := _camera_world(rig).basis.z
		var last_step := 0.0
		for frame in 480: # uma volta inteira em 8 s
			rig.yaw = wrapf(frame * TAU / 480.0, -PI, PI)
			rig._process(1.0 / 60.0)
			frames += 1
			var spot := _camera_world(rig).origin
			if frame > 0:
				worst_step = maxf(worst_step, spot.distance_to(last))
			var step := spot.distance_to(head) - last_d # encurta (<0) ou volta (>0)
			if frame > 10 and minf(absf(step), absf(last_step)) > Grid.units(0.04) and signf(step) != signf(last_step):
				shakes += 1 # vai e volta (mais de 4 cm) de um quadro para o seguinte: tremor
			last_d = spot.distance_to(head)
			last_step = step
			last = spot
			lost += 1 if _off_center(rig, Vector3.ZERO) > 1.0 else 0
			whip = maxf(whip, _view_turn(facing, _camera_world(rig).basis.z))
			facing = _camera_world(rig).basis.z
			var touched := _touch(rig, solids)
			if touched != "":
				bad += 1
				if first == "":
					first = "inclinação %d°, giro %d°: %s, câmera %s" % [pitch_deg, frame * 360 / 480, touched, spot]
		if pitch_deg == -20.0: # parado olhando ao longo do beco: o braço volta à distância
			rig.yaw = 0.0
			for frame in 240:
				rig._process(1.0 / 60.0)
				if _touch(rig, solids) != "":
					bad += 1
			var spot := _camera_world(rig).origin
			along = Vector2(spot.x, spot.z).length()
	eq(bad, 0, "nenhum de %d quadros com a câmera numa casa do beco (%s)" % [frames, first])
	eq(lost, 0, "cabeça e peito do corpo em todos os %d quadros" % frames)
	check(along > rig.third_distance() * 0.6, "ao longo do beco volta à distância (%.2f de %.2f)" % [along, rig.third_distance()])
	check(whip < 8.0, "a troca de lado no beco não chicoteia a vista (%.1f graus num quadro)" % whip)
	eq(shakes, 0, "sem tremor: a distância da câmera nunca vai e volta entre quadros seguidos")
	check(worst_step < Grid.units(1.0), "sem salto: encurtar rente à parede é rápido, mas contínuo (maior passo %.3f unidades)" % worst_step)
	rig.free()


## #655: a chegada animada com um prédio atrás do corpo, de vários tamanhos e distâncias: não entra nele e não salta. O encurtar à linha
## da cabeça, sozinho, saltava até 3,5 m num quadro quando ela passava pela quina do telhado.
func test_the_animated_arrival_neither_enters_a_building_nor_jumps_655() -> void:
	var worst := 0.0
	var bad := 0
	var where := ""
	for gap in [0.6, 1.0, 1.6, 2.2, 3.0]:
		for side in [-3.0, 0.0, 3.0]:
			for height in [2.0, 3.5, 6.0]:
				var boxes := [_building(1, AABB(Vector3(side - 2.0, 0, gap), Vector3(4, height, 3)))]
				var solids := _solids(boxes)
				var made := _rig(boxes, Vector3.ZERO)
				var rig = made[0]
				rig.set_mode(rig.THIRD)
				rig.follow(made[1])
				rig.pitch = deg_to_rad(-15.0)
				for frame in 90:
					rig._process(1.0 / 60.0)
				rig.begin_blend(rig.REVEAL_S, true)
				var last := Vector3.INF
				for frame in 70: # a chegada (54 quadros) e o quadro em que ela acaba
					rig._process(1.0 / 60.0)
					var spot := _camera_world(rig).origin
					var step := spot.distance_to(last) * Grid.cell_meters if last != Vector3.INF else 0.0
					if step > worst:
						worst = step
						where = "prédio a %s, lado %s, altura %s, quadro %d" % [gap, side, height, frame]
					last = spot
					if _touch(rig, solids) != "":
						bad += 1
				rig.free()
	eq(bad, 0, "nenhum quadro da chegada dentro do prédio")
	check(worst < 0.7, "a câmera desce sem salto: o maior passo é de %.2f m (%s)" % [worst, where])


## #641: andando a 1,4 m/s por ruas de casas desencontradas com vãos (a câmera abre no vão e fecha na casa): nunca dentro de uma, e a
## distância ao corpo não inverte (mais de 30 cm) em menos de 0,6 s.
func test_walking_past_houses_and_gaps_never_pumps_the_camera_641() -> void:
	var bad := 0
	var pumps := 0
	for half_m in [0.75, 1.2, 2.0]:
		for yaw_deg in [0.0, 60.0, 90.0, 135.0]:
			var boxes: Array = []
			for i in 6:
				for side in 2:
					var x := Grid.units(half_m) if side == 0 else -Grid.units(half_m) - 4.0
					boxes.append(_building(i * 2 + side + 1, AABB(Vector3(x, 0, i * 4.0 + side * 1.3 - 4.0), Vector3(4.0, Grid.units(3.5 + (i % 2) * 2.5), 3.0))))
			var solids := _solids(boxes)
			var made := _rig(boxes, Vector3.ZERO)
			var rig = made[0]
			rig.set_mode(rig.THIRD)
			rig.follow(made[1])
			rig.pitch = deg_to_rad(-20.0)
			rig.yaw = deg_to_rad(yaw_deg)
			for frame in 60:
				rig._process(1.0 / 60.0)
			var peak: float = _camera_world(rig).origin.distance_to(rig.view_target) * Grid.cell_meters
			var way := 0
			var since := 1000
			for frame in 600:
				made[1].position.z += Grid.units(1.4) / 60.0
				rig._process(1.0 / 60.0)
				var far: float = _camera_world(rig).origin.distance_to(rig.view_target) * Grid.cell_meters
				since += 1
				if way >= 0 and far > peak or way <= 0 and far < peak:
					peak = far
				if absf(far - peak) > 0.3:
					way = 1 if far > peak else -1
					if since < 36:
						pumps += 1
					since = 0
					peak = far
				if _touch(rig, solids) != "":
					bad += 1
			rig.free()
	eq(bad, 0, "nenhum quadro dentro de uma casa")
	eq(pumps, 0, "a câmera não vai e volta entre uma casa e o vão")


## Uma casa 3x3 de dois andares com as janelas acesas (como a da praça às 18 h), desenhada pelo renderizador da cidade, com as paredes
## nas arestas do motor (`edged`) ou nas células de material. A porta abre para +z, embaixo da célula (1, 2).
func _lit_house(edged := false, state := {"function": "dwelling", "type_name": "Casa", "lit": true, "residents": [1]}, id := 1) -> Node3D:
	var store := WorldStore.new()
	store.kind = "City"
	var footprint: Array = []
	var walls: Array = []
	var doors: Array = []
	for y in 3:
		for x in 3:
			var cell := Vector2i(x, y)
			footprint.append({"cell": cell, "material": 2 if cell == Vector2i(1, 2) else (3 if edged else 1)})
			for d in [Vector2i(0, -1), Vector2i(-1, 0), Vector2i(1, 0), Vector2i(0, 1)]:
				if not Rect2i(0, 0, 3, 3).has_point(cell + d):
					var door := cell == Vector2i(1, 2)
					(doors if door else walls).append({"a": cell.min(cell + d), "b": cell.max(cell + d), "material": 2 if door else 1})
	store.buildings[id] = {"id": id, "type": -1, "cell": Vector2i(0, 0), "floors": 2, "orientation": 0, "footprint": footprint}
	if edged:
		store.buildings[id].walls = walls
		store.buildings[id].doors = doors
	store.building_states[id] = state
	FrameCost.unbounded_slices = true
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	renderer.rebuild(store)
	renderer.batches.flush()
	return renderer


func _at(piece: GeometryInstance3D) -> AABB:
	return piece.global_transform * piece.get_aabb()


## As peças do desenho peça a peça que estão recortadas agora.
func _gone(renderer: Node3D) -> Array:
	return (renderer.nodes[1].get_node("Detail") as Node3D).find_children("*", "GeometryInstance3D", true, false).filter(func(p): return p.transparency > 0.999)


## #641: a peça de parede que tapa a linha da câmera ao corpo é recortada de todo (nenhum véu azul entre a câmera e o corpo) e o que está
## preso nela (janela, porta, rodapé, friso) vai junto: nada fica no ar (antes: quadros de luz bege, um por cima do corpo). E só isso:
## a parede que não tapa fica inteira, com as janelas dela.
func test_the_cut_wall_takes_its_windows_along_and_leaves_no_veil_641() -> void:
	for edged in [false, true]:
		var tag := "arestas" if edged else "células"
		var renderer := _lit_house(edged)
		var box: AABB = renderer.nodes[1].get_meta("box")
		var body := Vector3(box.get_center().x, 0.15, box.get_center().z) # abaixo do peitoril: a linha corta a parede, não as janelas
		renderer.set_faded({1: true}) # o prédio inteiro esmaece primeiro (as malhas mescladas dele são feitas e ficam escondidas depois)
		var carried := 0
		var trims := 0
		for to_camera: Vector3 in [Vector3(8, 0, 0), Vector3(-8, 0, 0), Vector3(0, 0, -8), Vector3(0, 0, 8), Vector3(6, 0, 5)]:
			renderer.set_cover_segment(body + to_camera, body)
			var pieces := (renderer.nodes[1].get_node("Detail") as Node3D).find_children("*", "MeshInstance3D", true, false)
			var veils := pieces.filter(func(p): return p.transparency > 0.001 and p.transparency < 0.999).map(func(p): return "%s=%.2f" % [p.name, p.transparency])
			eq(veils, [], "%s: o que tapa é recortado de todo, sem véu translúcido" % tag)
			var walls := pieces.filter(func(p): return not BuildingRenderer.mounted(p) and not BuildingRenderer.part_name(p).begins_with("Lamp"))
			check(walls.any(func(w): return w.transparency > 0.999), "%s: a parede do lado da câmera sai do caminho (%s)" % [tag, to_camera])
			for mount: MeshInstance3D in pieces.filter(func(p): return BuildingRenderer.mounted(p)):
				var name := BuildingRenderer.part_name(mount)
				if name in ["Chimney", "Door"] or mount.get_parent().name == "Dress":
					continue # a chaminé é do telhado; a porta, da verga (testada abaixo)
				var own := walls.filter(func(w): return _at(w).grow(BuildingRenderer.MOUNT_GROW).has_point(_at(mount).get_center()))
				check(not own.is_empty(), "%s: %s tem parede" % [tag, mount.name])
				var gone: bool = own.any(func(w): return w.transparency > 0.999)
				if gone:
					carried += 1
					trims += 1 if name == "Trim" else 0
					check(mount.transparency > 0.999, "%s: %s solta no ar em %s" % [tag, mount.name, _at(mount).get_center()])
				elif name == "Window":
					check(mount.transparency < 0.001, "%s: buraco: %s sumiu de uma parede inteira em %s" % [tag, mount.name, _at(mount).get_center()])
		check(trims > 0, "%s: o rodapé e o friso vão junto (%d)" % [tag, trims])
		check(carried > 0, "%s: o que está na parede recortada vai junto (%d)" % [tag, carried])
		renderer.queue_free()


## #641: a verga recortada leva a folha da porta, e o telhado recortado leva a chaminé.
func test_the_lintel_takes_the_door_and_the_roof_takes_the_chimney_641() -> void:
	var renderer := _lit_house(true)
	renderer.set_faded({1: true})
	var detail: Node3D = renderer.pieces(1)
	var lintel := _at(detail.find_child("Lintel", true, false))
	var roof := _at(detail.find_child("Roof", true, false))
	var leaf := _at(detail.find_child("Door", true, false))
	check(roof.position.y - leaf.end.y > BuildingRenderer.COVER_GROW * 2.0, "há verga à vista entre a folha e o beiral (#540)")
	var up := Vector3(lintel.get_center().x, (leaf.end.y + roof.position.y) * 0.5, lintel.get_center().z) # a linha só cruza a verga
	renderer.set_cover_segment(up + Vector3(0, 0, 2), up - Vector3(0, 0, 0.5))
	check(detail.find_child("Lintel", true, false).transparency > 0.999, "a verga tapa")
	check(detail.find_child("Door", true, false).transparency > 0.999, "a porta não fica no ar")
	check(detail.find_child("Roof", true, false).transparency < 0.001, "o telhado não tapa: fica inteiro")
	var chimney: MeshInstance3D = detail.find_children("*", "MeshInstance3D", true, false).filter(func(p): return BuildingRenderer.part_name(p) == "Chimney")[0]
	check(chimney.transparency < 0.001, "o telhado inteiro tem a chaminé")
	var far := Vector3(roof.end.x - 0.2, roof.get_center().y, roof.end.z - 0.2) # a quina do telhado longe da chaminé
	renderer.set_cover_segment(far + Vector3(3, 0, 3), far)
	check(detail.find_child("Roof", true, false).transparency > 0.999, "o telhado tapa")
	check(chimney.transparency > 0.999, "a chaminé não fica no ar")
	renderer.queue_free()


## #641 com a #540: as casas variadas têm viga, esteio, veneziana, friso e tirante na empena: cada peça sabe em que parede ou telhado está e
## some com ela. Sem isso ficava no ar quando a parede é recortada.
func test_every_beam_and_shutter_of_the_varied_houses_goes_with_its_wall_641() -> void:
	var seen := {}
	for id in range(1, 25):
		var renderer := _lit_house(true, {"function": "dwelling", "type_name": "Casa", "lit": true, "residents": [1]}, id)
		renderer.set_faded({id: true})
		var box: AABB = renderer.nodes[id].get_meta("box")
		renderer.set_cover_segment(box.get_center() + Vector3(0, 0, 8), box.get_center())
		var known: Dictionary = renderer._piece_cache[id]
		for i in known.pieces.size():
			var part := BuildingRenderer.part_name(known.pieces[i])
			if not part in ["Trim", "RoofBeam", "Chimney"] or known.roles[i] != BuildingRenderer.PART_MOUNT:
				continue
			seen[part] = int(seen.get(part, 0)) + 1
			var hosts: PackedInt32Array = known.hosts[i]
			check(not hosts.is_empty(), "casa %d: %s em %s está preso a uma parede ou ao telhado" % [id, part, known.boxes[i].get_center()])
			for w in hosts:
				if known.cut[w] == 1:
					eq(int(known.cut[i]), 1, "casa %d: %s some com a parede dele" % [id, part])
		renderer.queue_free()
	for part in ["Trim", "RoofBeam", "Chimney"]:
		check(int(seen.get(part, 0)) > 0, "as 24 casas têm %s" % part)


## #641 com a #669: todo enfeite da fachada (placa com o nome, toldo, lanterna, tábuas de fechado, tonel, cerca, forno) sabe em que
## parede está e some com ela: com a fachada recortada nada dele fica no ar, em nenhum tipo de prédio; com ela inteira, ele fica.
func test_the_cut_facade_takes_its_props_along_641() -> void:
	var kinds := {"farm": "Fazenda", "smithy": "Ferraria", "bakery": "Padaria", "market": "Mercado", "tavern": "Taverna", "quarry": "Pedreira",
		"temple": "Templo", "shop": "Oficina de couro"}
	var states: Array = [{"function": "lodging", "type_name": "Hospedaria", "lit": true}, {"function": "dwelling", "type_name": "Casa", "lit": true}]
	for kind in kinds:
		states.append({"function": "workplace", "location_type_name": kinds[kind], "lit": true, "closed": kind in ["market", "tavern"]})
	for edged in [true, false]:
		for state: Dictionary in states:
			var renderer := _lit_house(edged, state)
			var tag := "%s (%s)" % [state.get("location_type_name", state.get("type_name")), "arestas" if edged else "células"]
			renderer.set_faded({1: true})
			var box: AABB = renderer.nodes[1].get_meta("box")
			var body := Vector3(box.get_center().x, 0.3, box.get_center().z)
			renderer.set_cover_segment(body + Vector3(0, 0, -8), body) # pelos fundos: a fachada fica
			var node: Node3D = renderer.nodes[1]
			var props := node.find_children("*", "GeometryInstance3D", true, false).filter(func(p): return p.get_parent().name == "Dress")
			var top: float = box.end.y - Grid.units(0.9 * 1.5)
			var front := props.filter(func(p): return p.global_position.y < top and p.global_position.z > box.end.z - 0.1) # o resto é do telhado
			check(state.function == "dwelling" or not front.is_empty(), "%s tem enfeite na fachada" % tag)
			for prop: GeometryInstance3D in front:
				check(prop.transparency < 0.001, "%s: %s some com a fachada inteira" % [tag, prop.name])
			for x in [-1.0, -0.5, 0.0, 0.5, 1.0]: # a fachada toda, um trecho por vez
				var at := Vector3(body.x + x, 1.0, body.z)
				renderer.set_cover_segment(at + Vector3(0, 0, 8), at)
				var walls := (node.get_node("Detail") as Node3D).find_children("*", "MeshInstance3D", true, false).filter(
					func(p): return not BuildingRenderer.mounted(p) and not BuildingRenderer.part_name(p).begins_with("Lamp"))
				check(walls.any(func(w): return w.transparency > 0.999), "%s: a fachada some em x = %s" % [tag, x])
				for prop: GeometryInstance3D in front:
					if not (prop is MeshInstance3D):
						continue
					var own := walls.filter(func(w): return _at(w).grow(BuildingRenderer.MOUNT_GROW).has_point(_at(prop).get_center()))
					if own.is_empty(): # o forno sai da parede dele, inteira, e passa um palmo da do lado: não está no ar
						own = walls.filter(func(w): return _at(w).grow(BuildingRenderer.MOUNT_GROW).intersects(_at(prop)))
					if own.any(func(w): return w.transparency > 0.999):
						check(prop.transparency > 0.999, "%s: %s fica no ar em %s" % [tag, prop.name, _at(prop).get_center()])
				var board := node.find_child("Sign", true, false) as GeometryInstance3D
				var label := node.find_child("SignText", true, false) as GeometryInstance3D
				if board != null and label != null:
					eq(label.transparency > 0.999, board.transparency > 0.999, "%s: o nome da placa anda com a tábua" % tag)
			renderer.queue_free()


## #641 à noite: o observador que segue alguém na rua. As janelas acesas da casa da frente eram quadros amarelos no ar: a casa esmaecia
## inteira, e o vidro aceso, com a mesma translucidez da parede, seguia brilhando. A luz acesa só pode estar numa parede que se vê inteira.
func test_at_night_no_lit_window_floats_in_front_of_the_followed_body_641() -> void:
	var app = await T.make_app(tree, O.transport())
	await app.enter_scope("City", "city-a")
	app.set_process(false)
	var renderer = app.world_view.buildings
	renderer.set_lit(4, true)
	check(renderer.lit_count(4) > 0, "a casa tem janelas acesas")
	var ana: Node3D = app.world_view.npc_nodes[7]
	var box: AABB = app.world_view.building_nodes[4].get_meta("box")
	var cut := 0
	for out: Vector3 in [Vector3(1, 0, 0), Vector3(-1, 0, 0), Vector3(0, 0, 1), Vector3(0, 0, -1)]:
		ana.position = Vector3(box.get_center().x, 0.0, box.get_center().z) + out * (box.size * 0.5 + Vector3(0.6, 0, 0.6))
		app.rig.set_mode(app.rig.THIRD)
		app.rig.follow(ana)
		app.rig.camera.global_position = ana.position - out * (box.size + Vector3(2, 0, 2)) + Vector3(0, 1.4, 0) # a casa entre a câmera e o corpo
		renderer.set_faded({4: true})
		app._cover_followed()
		var pieces: Array = renderer.pieces(4).find_children("*", "MeshInstance3D", true, false)
		cut += pieces.filter(func(p): return p.transparency > 0.999 and BuildingRenderer.part_name(p).begins_with("Window")).size()
		var floating := pieces.filter(func(p): return p.material_override == renderer.window_material and p.transparency > 0.001 and p.transparency < 0.999)
		eq(floating.size(), 0, "do lado %s nenhuma janela acesa fica meio transparente no ar" % out)
		var walls := pieces.filter(func(p): return not BuildingRenderer.mounted(p) and not BuildingRenderer.part_name(p).begins_with("Lamp") and p.transparency > 0.999)
		for window: MeshInstance3D in pieces.filter(func(p): return p.material_override == renderer.window_material and p.transparency < 0.999):
			check(not walls.any(func(w): return _at(w).grow(BuildingRenderer.MOUNT_GROW).has_point(_at(window).get_center())), "do lado %s a janela acesa tem parede" % out)
		check(pieces.any(func(p): return p.transparency > 0.999 and p.cast_shadow != GeometryInstance3D.SHADOW_CASTING_SETTING_OFF) == false, "o que some não deixa sombra")
	check(cut > 0, "alguma janela some com a parede (%d)" % cut)
	app.queue_free()


## #308/#953: o morador da casa aberta é filho dela, e ela fica no patamar do lote: o recorte mira onde ele está no mundo, voando ou não.
func test_the_cut_aims_at_the_followed_body_of_a_house_on_a_high_lot() -> void:
	var app = await T.make_app(tree, O.transport())
	await app.enter_scope("City", "city-a")
	app.set_process(false)
	var lot := Node3D.new()
	lot.position.y = 7.0
	app.add_child(lot)
	var body = NpcActor.new()
	lot.add_child(body)
	body.position = Vector3(3.0, 0.0, 4.0)
	app.rig.set_mode(app.rig.THIRD)
	app.rig.follow(body)
	var chest := Vector3(0, app.rig.eye_height() * 0.55, 0)
	app._cover_followed()
	check((app.world_view.buildings._cover[1] as Vector3).distance_to(Vector3(3.0, 7.0, 4.0) + chest) < 0.001, "no patamar: %s" % app.world_view.buildings._cover[1])
	body.power = PowerBody.new(body)
	body.power.lift = 2.0
	app._cover_followed()
	check((app.world_view.buildings._cover[1] as Vector3).distance_to(Vector3(3.0, 7.0 + 2.0 * body.scale.y, 4.0) + chest) < 0.001, "voando: %s" % app.world_view.buildings._cover[1])
	app.queue_free()


## #641: para quem joga e para quem observa o recorte leva o tempo do quadro: a câmera passa por uma quina num quadro e a fachada não volta.
func test_the_cut_facade_holds_for_the_player_and_the_observer_641() -> void:
	for playing in [false, true]:
		var app = await T.make_app(tree, O.transport())
		await app.enter_scope("City", "city-a")
		app.set_process(false)
		var renderer = app.world_view.buildings
		var ana: Node3D = app.world_view.npc_nodes[7]
		var box: AABB = app.world_view.building_nodes[4].get_meta("box")
		ana.position = Vector3(box.get_center().x, 0.0, box.end.z + 0.6)
		app.rig.set_mode(app.rig.THIRD)
		app.rig.follow(ana)
		if playing:
			app.player_hud.npc_id = 7
			app.player_hud.is_active = true
		var look := func(at: Vector3) -> int:
			app.rig.camera.global_position = at
			if playing:
				app._player_view_effects()
			else:
				app._cover_followed()
			return renderer.pieces(4).find_children("*", "MeshInstance3D", true, false).filter(func(p): return p.transparency > 0.999).size()
		renderer.set_faded({4: true})
		var cut: int = look.call(ana.position + Vector3(0, 1.4, -box.size.z - 2.0))
		check(cut > 0, "%s: a casa entre a câmera e o corpo é recortada" % ("jogando" if playing else "observando"))
		var free: Vector3 = ana.position + Vector3(0, 1.4, 3.0)
		check(look.call(free) >= cut, "%s: no quadro seguinte ela ainda não voltou" % ("jogando" if playing else "observando"))
		renderer._cover_s += BuildingRenderer.CUT_HOLD_S # passou o tempo mínimo
		eq(look.call(free), 0, "%s: depois do tempo mínimo ela volta" % ("jogando" if playing else "observando"))
		var checks: int = renderer.cut_checks
		for i in 60:
			look.call(free)
		eq(renderer.cut_checks, checks, "%s: câmera e corpo parados não refazem recorte nenhum" % ("jogando" if playing else "observando"))
		app.queue_free()


## #641 com a #540: a casa em que o corpo está fica sem telhado e sem empena: a janela do sótão, a chaminé e o tirante saem com eles (as
## janelas acesas da empena ficavam no ar, por cima da parede). #965: também com uma casa mais baixa colada na empena.
func test_the_open_house_keeps_no_attic_window_in_the_air_641() -> void:
	var attic := 0
	var shared := 0 # as da empena colada à vizinha
	for turn in range(2, 50):
		var id := turn / 2
		var beside := turn % 2 == 1
		var home := {"function": "dwelling", "type_name": "Casa", "lit": true, "residents": [1]}
		var renderer := _lit_house(true, home, id)
		if beside: # de um andar, 2x3: o lado baixo do telhado dela é que dá para a empena
			renderer._store.buildings[100] = Towns._house(100, Vector2i(3, 0), Vector2i(2, 3), 1, Vector2i(1, 0), 1, 1, -1)
			renderer._store.building_states[100] = home
			renderer.rebuild(renderer._store)
			renderer.batches.flush()
		var box: AABB = renderer.nodes[id].get_meta("box")
		var body := Vector3(box.get_center().x, 0.3, box.get_center().z)
		renderer.set_faded({id: true})
		renderer.set_opened({id: true})
		renderer.set_cover_segment(body + Vector3(0.8, 0.6, 0.8), body) # câmera e corpo dentro da casa: a linha não corta parede nenhuma
		var pieces: Array = renderer.pieces(id).find_children("*", "MeshInstance3D", true, false)
		var standing := pieces.filter(func(p): return p.transparency < 0.999 and not BuildingRenderer.mounted(p) and not BuildingRenderer.part_name(p).begins_with("Lamp")).map(_at)
		for piece: MeshInstance3D in pieces.filter(func(p): return BuildingRenderer.mounted(p) and p.get_parent().name != "Dress"):
			var held: bool = standing.any(func(w): return w.grow(BuildingRenderer.MOUNT_GROW).intersects(_at(piece)))
			if piece.transparency < 0.999:
				check(held, "casa %d: %s no ar em %s" % [id, BuildingRenderer.part_name(piece), _at(piece).get_center()])
			elif BuildingRenderer.part_name(piece).begins_with("Window"):
				attic += 1
				shared += int(beside and absf(_at(piece).end.x - 3.0) < 0.05)
		renderer.set_opened({})
		check(not pieces.any(func(p): return p.transparency > 0.999), "casa %d: fechada, volta inteira" % id)
		renderer.queue_free()
	check(attic > 0, "alguma das 24 casas tem janela no sótão (%d)" % attic)
	check(shared > 0, "e alguma na empena da vizinha baixa (%d)" % shared)


## #641: no prédio que fica translúcido inteiro (vista de cima, raio-x), o vidro e o globo do lampião pesam um quarto da parede: acesos, com
## a mesma translucidez dela, sobravam como placas amarelas. Sem material novo: é a translucidez de cada peça.
func test_in_a_see_through_house_the_lit_glass_fades_more_than_the_wall_641() -> void:
	var renderer := _lit_house(true)
	for step in [["foco", 0.72], ["raio-x", 0.88]]:
		renderer.set_faded({1: true} if step[0] == "foco" else {})
		renderer.set_xray(step[0] == "raio-x")
		var house: Node3D = renderer.nodes[1]
		var glass := house.get_node("Windows") as MeshInstance3D
		var wall := house.get_node("Body") as MeshInstance3D
		check(absf(wall.transparency - float(step[1])) < 0.001, "%s: a parede como sempre (%.2f)" % [step[0], wall.transparency])
		eq(glass.material_override, renderer.window_material, "%s: o vidro aceso é o material da cidade" % step[0])
		for piece: MeshInstance3D in [glass, house.get_node("Lamps")]:
			check(1.0 - piece.transparency <= (1.0 - wall.transparency) * 0.26, "%s: %s pesa um quarto da parede (%.2f)" % [step[0], piece.name, piece.transparency])
	renderer.set_xray(false)
	renderer.set_faded({})
	eq((renderer.nodes[1].get_node("Windows") as MeshInstance3D).transparency, 0.0, "volta inteira")
	renderer.queue_free()


## #641 com a #636: o poste de lampião é da rua, não do prédio: a parede atrás dele (a dele encosta nela) some e ele fica inteiro, poste e
## globo; na linha da câmera ele também fica (fino, tapa pouco). Só some, inteiro, com a câmera em cima dele.
func test_the_lamp_post_is_not_part_of_the_building_641() -> void:
	var renderer := _lit_house(true)
	renderer.set_faded({1: true})
	var detail: Node3D = renderer.pieces(1)
	var post: MeshInstance3D = detail.find_child("LampPost", true, false)
	var bulb: MeshInstance3D = detail.find_child("Lamp", true, false)
	var inside := Vector3(post.global_position.x, 0.4, post.global_position.z - 1.0)
	renderer.set_cover_segment(inside + Vector3(0, 0, 4), inside) # a linha cruza o poste e a parede atrás dele
	check(not _gone(renderer).is_empty(), "a parede atrás do poste some")
	check(post.transparency < 0.001 and bulb.transparency < 0.001, "o poste e o globo ficam (%.2f, %.2f)" % [post.transparency, bulb.transparency])
	renderer.set_cover_segment(bulb.global_position, inside)
	check(post.transparency > 0.999 and bulb.transparency > 0.999, "com a câmera em cima dele, somem os dois juntos")
	renderer.queue_free()


## #641: na beira de uma parede, a câmera que respira 4 cm para lá e para cá não faz a parede piscar.
func test_a_wall_at_the_edge_of_the_line_does_not_blink_641() -> void:
	var renderer := _lit_house(true)
	renderer.set_faded({1: true})
	var box: AABB = renderer.nodes[1].get_meta("box")
	var edge := box.end.x + BuildingRenderer.COVER_GROW # onde a linha paralela à fachada leste começa a tocar a parede dela
	var changes := 0
	var before := -1
	for frame in 60:
		var x := edge + Grid.units(0.04) * (1.0 if frame % 2 == 0 else -1.0) + 0.02
		renderer.set_cover_segment(Vector3(x, 0.5, box.end.z + 3.0), Vector3(x, 0.5, box.get_center().z))
		var now := _gone(renderer).size()
		if before >= 0 and now != before:
			changes += 1
		before = now
	check(changes <= 1, "no máximo uma troca (sai e fica fora): %d trocas em 60 quadros" % changes)
	renderer.set_cover_segment(Vector3(edge + 1.0, 0.5, box.end.z + 3.0), Vector3(edge + 1.0, 0.5, box.get_center().z))
	eq(_gone(renderer).size(), 0, "longe dela, a parede volta")
	renderer.queue_free()


## #641: a câmera que gira passa por uma quina: a parede deixa de tapar por 0,2 s e volta a tapar. Ela fica recortada nesse vão, e volta
## sozinha depois, com a câmera parada.
func test_a_wall_that_stops_covering_for_a_moment_does_not_blink_641() -> void:
	var renderer := _lit_house(true)
	renderer.set_faded({1: true})
	var box: AABB = renderer.nodes[1].get_meta("box")
	var edge := box.end.x + BuildingRenderer.COVER_GROW
	var look := func(x: float) -> int:
		renderer.set_cover_segment(Vector3(x, 0.5, box.end.z + 3.0), Vector3(x, 0.5, box.get_center().z), 1.0 / 30.0)
		return _gone(renderer).size()
	var covered: int = look.call(edge - 0.1)
	check(covered > 0, "a parede tapa e some (%d peças)" % covered)
	for frame in 6:
		eq(look.call(edge + 1.0), covered, "no vão de 0,2 s nada volta (quadro %d)" % frame)
	eq(look.call(edge - 0.1), covered, "tapou de novo: nada mudou")
	var back := -1
	for frame in 30:
		if look.call(edge + 1.0) == 0 and back < 0:
			back = frame
	check(back >= 16 and back <= 20, "volta 0,6 s depois, com a câmera parada (quadro %d)" % back)
	renderer.queue_free()


## #641 (custo por quadro): repintar só quando o recorte muda dá o mesmo que repintar sempre, com a câmera dando a volta na casa.
func test_repainting_only_on_change_draws_the_same_cut_641() -> void:
	var quick := _lit_house(true)
	var full := _lit_house(true)
	quick.set_faded({1: true})
	full.set_faded({1: true})
	var center: Vector3 = (quick.nodes[1].get_meta("box") as AABB).get_center()
	var seen := {}
	var differ := 0
	for k in 240:
		var from := center + Basis(Vector3.UP, k * TAU / 80.0) * Vector3(0, 0.4 + (k % 7) * 0.25, 4.0)
		full._piece_cache[1].cut = PackedByteArray() # esquece: refaz e repinta tudo
		quick.set_cover_segment(from, center)
		full.set_cover_segment(from, center)
		var names := _gone(quick).size()
		var same: bool = quick._piece_cache[1].cut == full._piece_cache[1].cut and names == _gone(full).size()
		differ += 0 if same else 1
		seen[names] = true
	eq(differ, 0, "o mesmo recorte e as mesmas peças sumidas em toda a volta")
	check(seen.size() > 2, "e o recorte mudou no caminho: %d tamanhos" % seen.size())
	quick.queue_free()
	full.queue_free()


## #641 (custo por quadro): olhar só os prédios ao alcance do braço dá o mesmo enquadramento que olhar a rua inteira.
func test_only_the_buildings_within_the_arm_give_the_same_framing_641() -> void:
	var boxes: Array = []
	for i in 6:
		for k in 6:
			boxes.append(_building(i * 6 + k + 1, AABB(Vector3(i * 5.0 - 15.0, 0, k * 5.0 - 15.0), Vector3(3.5, 3.0, 3.5))))
	var differ := 0
	var fewest := boxes.size()
	var rig := CameraRig.new()
	var length: float = rig.third_distance()
	for n in 400:
		var body := Vector3(fmod(n * 0.37, 12.0) - 6.0, 0, fmod(n * 0.83, 12.0) - 6.0)
		var eye := body + Vector3(0, rig.eye_height() + rig.shoulder_height(), 0)
		var near: Array = CameraRig.within_arm(body, body, length + Grid.units(CameraRig.ARM_AROUND_M), boxes)
		fewest = mini(fewest, near.size())
		var yaw := n * 0.7
		if CameraRig.plan_third(eye, yaw, -0.3, length, boxes) != CameraRig.plan_third(eye, yaw, -0.3, length, near):
			differ += 1
	eq(differ, 0, "o mesmo plano com a lista curta")
	check(fewest < boxes.size() / 2, "e a lista encurta: %d de %d" % [fewest, boxes.size()])
	rig.free()


## #655: o verificador da gravação conta a caixa inteira de todo prédio em que o corpo seguido não está (a câmera entre as paredes dele
## também é entrada); só no prédio em que o corpo está o cômodo é ar.
class FakeApp extends Node:
	var stage = null
	var rig
	var world_view


func test_the_probe_counts_the_whole_box_unless_the_body_is_inside_655() -> void:
	var renderer := _lit_house(true)
	var box: AABB = renderer.nodes[1].get_meta("box")
	var center := Vector3(box.get_center().x, 0.6, box.get_center().z)
	var app := FakeApp.new()
	app.world_view = {"buildings": renderer}
	var outside := WallProbe.solids(app, center, 8.0, center + Vector3(9, 0, 0))
	check(WallProbe.hit([center], outside) != "", "corpo na rua: a câmera no meio da casa conta")
	eq(WallProbe.hit([center], WallProbe.solids(app, center, 8.0, center)), "", "corpo no cômodo: o ar dele não conta")
	app.free()
	renderer.queue_free()


## #655 (trecho `chegada->casa`): entrar em casa pela porta, com a câmera de qualquer lado e a casa entrando em foco alguns quadros depois do
## corpo. A própria casa não é obstáculo (a cabeça que a mola segue ainda está do lado de fora): a câmera não cola na cabeça, não passa por
## dentro da verga nem da parede e não salta.
func test_walking_in_through_the_door_neither_sticks_nor_jumps_nor_cuts_the_lintel_655() -> void:
	var kept := Grid.floor_meters
	Grid.floor_meters = 3.0
	var cells: Array = []
	var walls: Array = []
	for y in 5:
		for x in 5:
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
		walls.append({"a": {"x": y, "y": -1}, "b": {"x": y, "y": 0}, "material": 1})
		walls.append({"a": {"x": y, "y": 4}, "b": {"x": y, "y": 5}, "material": 1})
		walls.append({"a": {"x": 4, "y": y}, "b": {"x": 5, "y": y}, "material": 1})
		if y != 2:
			walls.append({"a": {"x": -1, "y": y}, "b": {"x": 0, "y": y}, "material": 1})
	var plan := {"building": 1, "floors": 1, "occupants": [],
		"layout": [{"level": 0, "cells": cells, "walls": walls, "doors": [{"a": {"x": -1, "y": 2}, "b": {"x": 0, "y": 2}}]}]}
	for pitch in [-35, -15, 0]:
		for side in range(0, 360, 30):
			for gap in [0.0, 3.0]: # o vizinho da frente, a estes metros das costas do corpo (0: nenhum)
				for focus_at in [0, 4, 12]:
					var got := _walk_in(plan, pitch, side, gap, focus_at)
					var what := "olhar a %d°, câmera a %d° da porta, vizinho a %s m, foco no quadro %d" % [pitch, side, gap, focus_at]
					eq(got.touched, "", "%s: fora da verga e das paredes" % what)
					check(got.closest > 0.6, "%s: a câmera não cola na cabeça (%.2f m)" % [what, got.closest])
					check(got.jump < 1.5, "%s: sem salto (%.2f m num quadro)" % [what, got.jump])
	Grid.floor_meters = kept


func _walk_in(plan: Dictionary, pitch: int, side: int, gap: float, focus_at: int) -> Dictionary:
	var view := InteriorView.new()
	tree.root.add_child(view)
	view.show_interior(plan, Vector2i.ZERO, ActionLabels.new())
	var body := NpcActor.new()
	body.setup(1, Vector2i(0, 2), -1, ActionLabels.new())
	tree.root.add_child(body)
	body.position = Vector3(-0.5, 0, 2.5)
	var floor_box: AABB = view.floor_box()
	var eave := Vector3(1, 0, 1) * Grid.units(BuildingRenderer.ROOF_EAVE_M)
	var house := AABB(floor_box.position, Vector3(floor_box.size.x, Grid.floor_height() * 2.0 + 0.6, floor_box.size.z))
	var near: Array = []
	if gap > 0.0:
		var other := AABB(Vector3(-6.5 - Grid.units(gap), 0, -6), Vector3(6, 4, 17))
		near.append([9, other, AABB(other.position - eave, other.size + eave * 2.0 + Vector3(0, Grid.units(1.5), 0)), []])
	var seen := {"boxes": near + [[5, house, AABB(house.position - eave, house.size + eave * 2.0 + Vector3(0, Grid.units(1.5), 0)), view.wall_boxes()]]}
	var rig := CameraRig.new()
	tree.root.add_child(rig)
	rig.blockers = func() -> Array: return seen.boxes
	rig.set_mode(rig.THIRD)
	rig.yaw = deg_to_rad(-90.0 + side)
	rig.pitch = deg_to_rad(pitch)
	rig.follow(body)
	for frame in 120:
		rig._process(1.0 / 30.0)
	var out := {"touched": "", "closest": INF, "jump": 0.0}
	var last := _camera_world(rig).origin
	for frame in 75:
		body.position.x = lerpf(-0.5, 0.5, minf((frame + 1) / 10.5, 1.0)) # uma célula em 0,35 s
		if frame == focus_at:
			seen.boxes = near + [[-1, floor_box, floor_box, view.wall_boxes(), true, view.room_boxes()]]
			view.immersive = true
			view.guide_body(1, body, 0)
			view.set_view_direction(Vector3.ZERO)
		rig._process(1.0 / 30.0)
		var at := _camera_world(rig).origin
		out.jump = maxf(out.jump, at.distance_to(last) * Grid.cell_meters)
		out.closest = minf(out.closest, at.distance_to(rig.target + Vector3(0, rig.eye_height(), 0)) * Grid.cell_meters)
		last = at
		var solids: Array = []
		if frame >= focus_at:
			view.update_near(at)
			for wall in view._walls:
				var node: MeshInstance3D = wall.node
				if node.visible:
					var size: Vector3 = (wall.mesh as BoxMesh).size
					solids.append(["verga" if wall.get("lintel", false) else "parede", AABB(node.position - size * 0.5, size)])
		elif house.has_point(rig.target): # já dentro, com a casa ainda fechada por fora
			for wall: AABB in view.wall_boxes():
				solids.append(["parede", wall])
		else:
			solids.append(["prédio", house])
		if out.touched == "" and _touch(rig, solids) != "":
			out.touched = "%s no quadro %d (câmera em %s)" % [_touch(rig, solids), frame, at]
	view.release_guided()
	view.free()
	body.free()
	rig.free()
	return out
