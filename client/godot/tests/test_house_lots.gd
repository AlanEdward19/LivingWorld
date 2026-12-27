extends "res://tests/test_base.gd"
## #251 (AD-368): a casa de família do mundo criado pelo menu, com a planta que o motor manda (`fixtures/menu_family_house.json`, gravado
## e conferido pelo `HouseLotsTests` do motor): sobrado de uma família só, com sala, cozinha e quarto do tamanho de jogar no térreo e o
## quarto de cima. Por dentro: os cômodos e a mobília onde o motor diz, e em cada cômodo a câmera de dentro enquadra o corpo e o chão do
## cômodo sem parede opaca no caminho (o corte de parede); em cima, o andar de cima aparece sobre o térreo.

const InteriorView := preload("res://Scenes/interior_view.gd")
const InteriorCamera := preload("res://Scenes/interior_camera.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const WorldStore := preload("res://Store/world_store.gd")
const Grid := preload("res://Scenes/grid.gd")

## O chão do cômodo do corpo que a câmera vê sem parede opaca no caminho (o resto é o vão da escada lá em cima) e, como no
## `test_indoor_cutaway` (um cômodo sozinho), a parede opaca em menos de 30% da tela (#517: a parede do vizinho também baixa).
const MAX_COVER := 0.30
const MIN_FLOOR_SEEN := 85
const ASPECT := 16.0 / 9.0
const DT := 0.016


## O interior como o app o guarda (`WorldStore.interior`), lido do que o motor mandou.
func _interior(fixture: String = "menu_family_house") -> Dictionary:
	var payload: Variant = JSON.parse_string(FileAccess.get_file_as_string("res://tests/fixtures/%s.json" % fixture))
	check(payload is Dictionary, "a planta do motor existe e é JSON")
	var store := WorldStore.new()
	store._load_interior(payload)
	return store.interior


func _view(info: Dictionary) -> InteriorView:
	var view := InteriorView.new()
	tree.root.add_child(view)
	view.immersive = true
	view.show_interior(info, Vector2i.ZERO, ActionLabels.new(), int(info.get("buildingTypeId", -1)))
	return view


## Os cômodos do andar, pelo tipo, como o motor os manda (células locais).
func _rooms(info: Dictionary, level: int) -> Dictionary:
	var out := {}
	var floors: Array = info.rooms if info.rooms is Array else []
	if level < floors.size():
		for room in floors[level].rooms:
			var cells: Array = []
			for c in room.cells:
				cells.append(Vector2i(int(c.x), int(c.y)))
			out[String(room.kind)] = cells
	return out


func test_the_menu_house_is_a_family_house_with_three_playable_rooms_downstairs_and_the_bedroom_upstairs() -> void:
	var kept := Grid.floor_meters
	Grid.floor_meters = 3.0
	var info := _interior()
	eq(int(info.floors), 2, "sobrado")
	var below := _rooms(info, 0)
	for kind in ["sala", "cozinha", "quarto"]:
		check(below.has(kind), "o térreo tem %s" % kind)
		check(below.get(kind, []).size() >= 4, "%s com 2 × 2 células ou mais (%d)" % [kind, below.get(kind, []).size()])
	check(_rooms(info, 1).has("quarto"), "o andar de cima é quarto")
	var view := _view(info)
	eq(view.floor_count, 2, "o cliente monta os dois andares")
	view.set_floor(0)
	eq(view.room_boxes().size(), 3, "três cômodos no térreo")
	for box: AABB in view.room_boxes():
		check(box.size.x >= 2.0 * Grid.CELL - 0.001 and box.size.z >= 2.0 * Grid.CELL - 0.001, "cômodo de 3 × 3 m ou mais, não uma faixa (%s)" % box.size)
	# a mobília do motor: a cama no quarto, a mesa na cozinha, o banco na sala
	var pieces: Array = info.objects.furniture if info.objects is Dictionary and info.objects.get("furniture") is Array else []
	var where := {}
	for piece in pieces:
		if piece.get("cell") is Dictionary:
			var cell := Vector2i(int(piece.cell.x), int(piece.cell.y))
			for kind in below:
				if int(piece.get("floor", 0)) == 0 and cell in below[kind]:
					where[String(piece.id)] = kind
	for piece in pieces:
		check(piece.get("cell") is Dictionary or String(piece.id) == "straw-bed", "a peça %s tem lugar na casa" % piece.id) # #516: a enxerga que ninguém pediu ainda não está na casa
	eq(where.get("couple-bed", ""), "quarto", "a cama do casal")
	check(pieces.any(func(piece): return String(piece.id) == "straw-bed" and piece.get("cell") is Dictionary), "a enxerga do filho")
	check(pieces.any(func(piece): return int(piece.get("floor", 0)) == 1 and piece.get("cell") is Dictionary), "o quarto de cima tem móvel")
	eq(where.get("table", ""), "cozinha", "a mesa")
	eq(where.get("bench", ""), "sala", "o banco")
	view.set_floor(1)
	eq(view.room_boxes().size(), 1, "em cima, o quarto")
	check(view.floor_nodes[1].visible and view.floor_nodes[0].visible, "o andar de cima aparece sobre o térreo")
	view.queue_free()
	Grid.floor_meters = kept


## Em cada cômodo do térreo e no quarto de cima, com o corpo no meio e encostado nos cantos, em qualquer giro: nenhuma parede opaca entre a
## câmera e o corpo, a parede opaca cobre menos de 30% da tela e o corpo fica em quadro (o corte de parede e a câmera de dentro).
func test_in_every_room_the_inside_camera_frames_the_body_through_the_cut_walls() -> void:
	_frames_the_body_everywhere("menu_family_house")


## #1147 pôs no andar de cima a peça que não cabe no térreo: nas duas casas do menu em que isso acontece primeiro (a de três andares do
## Altos do Varal e a pequena da vila), a mesma régua, com o corpo também ao lado da peça que subiu.
func test_the_house_with_a_piece_sent_upstairs_keeps_the_same_framing() -> void:
	_frames_the_body_everywhere("upstairs_house_altos")
	_frames_the_body_everywhere("upstairs_house_vila")


func _frames_the_body_everywhere(fixture: String) -> void:
	var kept := Grid.floor_meters
	Grid.floor_meters = 3.0
	var info := _interior(fixture)
	var worst := 0.0
	var worst_floor := 1.0
	for level in int(info.floors):
		for kind in _rooms(info, level):
			var cells: Array = _rooms(info, level)[kind]
			var lo := Vector2(INF, INF)
			var hi := Vector2(-INF, -INF)
			for c: Vector2i in cells:
				lo = Vector2(minf(lo.x, c.x), minf(lo.y, c.y))
				hi = Vector2(maxf(hi.x, c.x + 1), maxf(hi.y, c.y + 1))
			var mid := (lo + hi) / 2.0
			var spots: Array = [mid]
			for c: Vector2i in cells: # o canto mais perto de cada lado (encostado na parede)
				var at := Vector2(c.x + 0.5, c.y + 0.5)
				if at.distance_to(lo) < 1.0 or at.distance_to(hi) < 1.0:
					spots.append(at)
				elif level > 0 and info.objects.furniture.any(func(piece): return piece.get("cell") is Dictionary and int(piece.get("floor", 0)) == level and absi(int(piece.cell.x) - c.x) + absi(int(piece.cell.y) - c.y) == 1):
					spots.append(at)
			for at: Vector2 in spots:
				for yaw_deg in [0.0, 90.0, 180.0, 270.0, 45.0]:
					var view := _view(info)
					view.set_floor(level)
					var actor := NpcActor.new()
					actor.setup(1, Vector2i(int(at.x), int(at.y)), -1, ActionLabels.new())
					tree.root.add_child(actor)
					actor.position = Vector3(at.x, 0, at.y) * Grid.CELL
					view.guide_body(1, actor, level)
					var rig := CameraRig.new()
					rig.add_child(Node3D.new())
					tree.root.add_child(rig)
					rig.blockers = func() -> Array: return [[-1, view.floor_box(), view.floor_box(), view.wall_boxes(), true, view.room_boxes()]]
					rig.set_mode(rig.THIRD)
					rig.yaw = deg_to_rad(yaw_deg)
					rig.pitch = deg_to_rad(-15.0)
					rig.follow(actor)
					for i in 200:
						rig._process(DT)
						view.set_view_direction(rig.camera.global_transform.basis.z)
						view.update_near(rig.camera.global_position)
					var cam: Transform3D = rig.camera.global_transform
					var chest := actor.global_position + Vector3(0, view.wall_height() * 0.55, 0)
					var tag := "%s, andar %d, %s, corpo em %s, giro %s" % [fixture, level, kind, at, yaw_deg]
					check(not view.opaque_between(cam.origin, chest), "nenhuma parede opaca entre a câmera e o corpo: %s" % tag)
					var cover := view.opaque_cover(cam, rig.camera.fov, ASPECT)
					worst = maxf(worst, cover)
					check(cover < MAX_COVER, "parede opaca cobre %d%% da tela (menos de %d%%): %s" % [roundi(cover * 100.0), roundi(MAX_COVER * 100.0), tag])
					var seen := 0
					for c: Vector2i in cells:
						if not view.opaque_between(cam.origin, Vector3(c.x + 0.5, 0.05, c.y + 0.5) + Vector3(0, level * Grid.floor_height(), 0)):
							seen += 1
					worst_floor = minf(worst_floor, float(seen) / cells.size())
					check(seen * 100 >= cells.size() * MIN_FLOOR_SEEN, "o chão do cômodo à vista (%d de %d células): %s" % [seen, cells.size(), tag])
					check((-cam.basis.z).dot((chest - cam.origin).normalized()) > cos(deg_to_rad(rig.camera.fov * 0.5)), "o corpo em quadro: %s" % tag)
					view.release_guided()
					for node in [view, actor, rig]:
						node.queue_free()
	print("  %s: pior chão do cômodo à vista %d%%, pior parede opaca na tela %.1f%%" % [fixture, roundi(worst_floor * 100.0), worst * 100.0])
	Grid.floor_meters = kept
