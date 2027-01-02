extends "res://tests/test_base.gd"
## #540: nada de vazio em volta do mapa (céu e chão até o horizonte num fundo de tela cheia), chuva que se vê em qualquer zoom quando o
## relógio diz chuva, e casas de formas diferentes pelo que o motor manda.

const O := preload("res://tests/observable_fixtures.gd")
const S := preload("res://tests/test_street_life.gd")
const W := preload("res://tests/test_weather.gd")
const Backdrop := preload("res://Scenes/render/sky_backdrop.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const Dress := preload("res://Scenes/render/building_dress.gd")
const Forms := preload("res://Scenes/render/house_forms.gd")
const Look := preload("res://Scenes/render/weather_look.gd")
const DayCycle := preload("res://Scenes/day_cycle.gd")
const Grid := preload("res://Scenes/grid.gd")
const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")
const NpcLook := preload("res://Scenes/npc_look.gd")


static func _inside(p: Vector2, a: Vector2, b: Vector2, c: Vector2) -> bool:
	return Geometry2D.point_is_inside_triangle(p, a, b, c)


## A casa do motor (tipo -1, dois andares) com paredes nas arestas e a porta na fachada de baixo.
static func house(id: int, w: int, d: int, floors := 2, material := 1) -> Dictionary:
	var foot: Array = []
	var walls: Array = []
	for y in d:
		for x in w:
			foot.append({"cell": Vector2i(x, y), "material": 3})
	for x in w:
		walls.append({"a": Vector2i(x, -1), "b": Vector2i(x, 0), "material": material})
		if x != 1:
			walls.append({"a": Vector2i(x, d - 1), "b": Vector2i(x, d), "material": material})
	for y in d:
		walls.append({"a": Vector2i(-1, y), "b": Vector2i(0, y), "material": material})
		walls.append({"a": Vector2i(w - 1, y), "b": Vector2i(w, y), "material": material})
	return {"id": id, "type": -1, "cell": Vector2i(10, 10), "floors": floors, "orientation": 0, "footprint": foot, "value": 0,
		"walls": walls, "doors": [{"a": Vector2i(1, d - 1), "b": Vector2i(1, d)}]}


const HOME := {"function": "dwelling", "lit": false, "residents": [1, 2]}


func test_the_backdrop_covers_every_pixel_of_every_view() -> void:
	var app = await S.city_app(tree)
	var backdrop: MeshInstance3D = app.day_cycle.backdrop
	check(backdrop != null and backdrop.is_inside_tree(), "o fundo de céu e horizonte está na cena")
	if backdrop == null:
		return
	var v: PackedVector3Array = backdrop.mesh.surface_get_arrays(0)[Mesh.ARRAY_VERTEX]
	for corner in [Vector2(-1, -1), Vector2(1, -1), Vector2(-1, 1), Vector2(1, 1), Vector2.ZERO]:
		check(_inside(corner, Vector2(v[0].x, v[0].y), Vector2(v[1].x, v[1].y), Vector2(v[2].x, v[2].y)), "o canto %s da tela tem fundo" % corner)
	# #893: `0` é o infinito só no Forward+; no OpenGL ficava à frente da cidade na câmera do jogador, e a tela saía preta
	check("POSITION = vec4(VERTEX.xy, CLIP_SPACE_FAR, 1.0)" in Backdrop.SHADER, "desenhado na tela inteira, atrás de tudo, no infinito do renderizador em uso")
	for mode in [app.rig.ISO, app.rig.THIRD, app.rig.FIRST]:
		app.rig.mode = mode
		await tree.process_frame
		var camera: Camera3D = app.get_viewport().get_camera_3d()
		check(backdrop.is_visible_in_tree() and (camera.cull_mask & backdrop.layers) != 0, "visível na câmera de modo %s" % mode)
		var view := camera.global_transform.affine_inverse() * backdrop.custom_aabb
		check(view.has_point(Vector3(0, 0, -1)), "nunca sai do enquadramento (caixa em volta da câmera) no modo %s" % mode)
	app.queue_free()


func test_the_land_goes_on_past_the_edge_with_the_colors_of_the_map() -> void:
	var app = await S.city_app(tree)
	var backdrop = app.day_cycle.backdrop
	var land := {}
	for y in 9:
		for x in 14:
			land[Vector2i(x, y)] = 1 if x + y < 11 else 6
	app.world_view.terrain.rebuild({"terrain": land, "rivers": {}, "cities": {}, "terrain_rev": 900, "map_size": Vector2i(14, 9), "climate": {"season_key": "autumn"}})
	var surface: Dictionary = app.world_view.terrain._surface
	check(surface.has("lo"), "o chão foi montado")
	eq(backdrop.map_rect, Rect2(Vector2(surface.lo), Vector2(surface.nx - 1, surface.ny - 1)), "a borda do fundo é a borda do mapa")
	var edge: Image = (backdrop.material.get_shader_parameter("edge_colors") as Texture2D).get_image()
	eq(edge.get_size(), Vector2i(surface.nx, surface.ny), "uma cor por canto de célula")
	for i in [0, surface.nx - 1, surface.nx * (surface.ny - 1)]:
		var want: Color = surface.colors[i]
		var got := edge.get_pixel(i % int(surface.nx), i / int(surface.nx))
		check(absf(got.r - want.r) + absf(got.g - want.g) + absf(got.b - want.b) < 0.02, "a cor segue sem emenda no canto %d: %s x %s" % [i, got, want])
	var ground: ShaderMaterial = app.world_view.terrain.ground_material
	for uniform in ["tint_scale", "tint_offset"]:
		eq(backdrop.material.get_shader_parameter(uniform), ground.get_shader_parameter(uniform), "a estação do chão vale além da borda (%s)" % uniform)
	# a faixa de chão além da borda é da mesma malha: a sombra das árvores da borda cai nela em vez de ser cortada
	var mesh: ArrayMesh = app.world_view.terrain.ground_mesh.mesh
	eq(mesh.get_surface_count(), 1, "a faixa não é um desenho a mais")
	var span := mesh.get_aabb()
	var map: Rect2 = backdrop.map_rect.grow(9.0)
	check(span.position.x <= map.position.x and span.position.z <= map.position.y and span.end.x >= map.end.x and span.end.z >= map.end.y,
		"o chão que recebe sombra passa 9 unidades de cada lado: %s x %s" % [span, map])
	app.queue_free()


func test_the_sky_follows_the_hour_and_the_weather_of_the_engine() -> void:
	var app = await S.city_app(tree)
	var backdrop = app.day_cycle.backdrop
	app.day_cycle.hold(12.0)
	eq([backdrop.material.get_shader_parameter("stars"), backdrop.material.get_shader_parameter("moon")], [0.0, 0.0], "meio-dia sem estrela nem lua")
	var clear: float = backdrop.material.get_shader_parameter("cover")
	eq(backdrop.material.get_shader_parameter("horizon"), app._environment.background_color, "o horizonte é a cor da hora")
	app.day_cycle.hold(0.0)
	eq([backdrop.material.get_shader_parameter("stars"), backdrop.material.get_shader_parameter("moon")], [1.0, 1.0], "meia-noite com lua e estrelas")
	app.stream.delta_applied.emit(O.delta({"climate": W.climate()}))
	check(backdrop.material.get_shader_parameter("cover") > clear, "tempestade cobre o céu: %s > %s" % [backdrop.material.get_shader_parameter("cover"), clear])
	app.queue_free()


func test_rain_on_the_clock_is_drawn_at_every_zoom() -> void:
	var app = await S.city_app(tree)
	app.stream.delta_applied.emit(O.delta({"climate": W.climate({"storm": false, "intensity": "light"})}))
	check("chuva" in app.weather_label.text, "o relógio diz chuva: " + app.weather_label.text)
	var weather = app.world_view.weather
	for zoom: float in [3.0, 6.0, 16.0, 40.0, 120.0]:
		for lod: Array in [["city", false, false], ["city", true, false], ["world", true, false], ["world", true, true]]:
			weather.follow(Vector3(15, 0, 15), zoom * 1.5, Look.lod_ratio(lod[0], lod[1], lod[2]))
			check(weather.rain.emitting and weather.rain.visible, "cai em %s com vista de %s" % [lod, zoom])
			check(weather.rain.amount * weather.rain.amount_ratio >= 40.0, "gotas na tela: %s" % (weather.rain.amount * weather.rain.amount_ratio))
		# a gota tem de ter pixels: a largura na tela de 900 linhas (era 0,5 px na vista da cidade)
		var drop: Vector3 = (weather.rain.draw_pass_1 as BoxMesh).size
		check(drop.x / zoom * 900.0 >= 1.0, "gota com pelo menos 1 px na vista de %s: %.2f" % [zoom, drop.x / zoom * 900.0])
		check(drop.y / zoom * 900.0 >= 15.0, "risco com pelo menos 15 px na vista de %s" % zoom)
		var half: Vector3 = (weather.rain.process_material as ParticleProcessMaterial).emission_box_extents
		check(weather.position.y >= 11.0, "nasce acima de qualquer telhado na vista de %s: %.1f" % [zoom, weather.position.y])
		check(half.x * 2.0 >= zoom * 16.0 / 9.0, "a caixa de chuva cobre a largura da tela na vista de %s" % zoom)
	app.stream.delta_applied.emit(O.delta({"climate": W.climate({"precipitation": "none", "storm": false})}))
	check(not weather.rain.emitting, "parou no relógio, parou na tela")
	app.queue_free()


func test_it_does_not_rain_inside_the_open_house() -> void:
	var app = await S.city_app(tree)
	app.stream.delta_applied.emit(O.delta({"climate": W.climate()}))
	var weather = app.world_view.weather
	weather.follow(Vector3(15, 0, 15), 20.0, 1.0)
	var box := AABB(Vector3(3, 0, 4), Vector3(5, 4, 6))
	weather.shelter(box)
	check(weather.roof.visible and weather.roof.size == box.size and weather.roof.global_position == box.get_center(), "a casa aberta tem telhado para a gota")
	weather.shelter(AABB())
	check(not weather.roof.visible, "sem casa aberta, nada segura a chuva")
	app.queue_free()


func test_a_small_village_has_at_least_three_house_forms_in_every_era() -> void:
	var before: String = NpcLook.era
	for era in ["medieval", "modern"]:
		NpcLook.set_era(era)
		var renderer := BuildingRenderer.new()
		renderer.merged = false
		tree.root.add_child(renderer)
		for first in [1, 2, 7, 40]: # quatro casas seguidas de uma vila pequena, comece ela onde começar
			var outlines := {}
			for id in range(first, first + 8):
				var node: Node3D = renderer.make_building(house(id, 4, 6), HOME)
				var roof := node.get_node("Roof") as MeshInstance3D
				var size := roof.mesh.get_aabb().size
				outlines["%.2f|%.2f|%d" % [size.y, roof.position.y, (roof.mesh as ArrayMesh).surface_get_arrays(0)[Mesh.ARRAY_VERTEX].size()]] = true
				node.free()
			check(outlines.size() >= 3, "%s: 8 casas da mesma planta a partir da %d têm %d formas" % [era, first, outlines.size()])
		renderer.free()
	NpcLook.set_era(before)


func test_the_same_house_keeps_its_form_when_its_people_change() -> void:
	var renderer := BuildingRenderer.new()
	renderer.merged = false
	tree.root.add_child(renderer)
	for id in range(1, 6):
		var a: Node3D = renderer.make_building(house(id, 4, 6), HOME)
		var b: Node3D = renderer.make_building(house(id, 4, 6), {"function": "dwelling", "lit": true, "residents": [1, 2, 3, 4, 5]})
		var roof_a := a.get_node("Roof") as MeshInstance3D
		var roof_b := b.get_node("Roof") as MeshInstance3D
		eq([roof_a.mesh, roof_a.position, roof_a.material_override], [roof_b.mesh, roof_b.position, roof_b.material_override], "casa %d igual" % id)
		a.free()
		b.free()
	renderer.free()


func test_the_form_never_contradicts_the_engine() -> void:
	# andares do motor: o corpo e a câmera colidem com a altura inteira; o telhado cobre o último andar; a janela nunca fica fora da casa
	var renderer := BuildingRenderer.new()
	renderer.merged = false
	tree.root.add_child(renderer)
	for era in ["medieval", "modern"]:
		NpcLook.set_era(era)
		for floors in [1, 2, 3]:
			for id in range(1, 9):
				for plan: Array in [[4, 6], [7, 4], [8, 5]]:
					var node: Node3D = renderer.make_building(house(id, plan[0], plan[1], floors), HOME)
					var height: float = floors * Grid.floor_height()
					var label := "%s id %d %s %d andares" % [era, id, plan, floors]
					for wall: AABB in node.get_meta("solid"):
						if not is_equal_approx(wall.size.y, height):
							check(false, "%s: a parede que segura o corpo tem a altura do motor" % label)
					var roof := node.get_node("Roof") as MeshInstance3D
					var top := roof.position.y + roof.mesh.get_aabb().end.y
					check(top >= height - 0.01, "%s: a cumeeira (%.2f) passa do teto do último andar (%.2f)" % [label, top, height])
					var shell: AABB = node.get_meta("shell")
					check(shell.end.y >= top - 0.01, "%s: a câmera não entra no telhado (casca %.2f, cumeeira %.2f)" % [label, shell.end.y, top])
					for window in node.get_meta("windows"):
						var pane: AABB = (window as MeshInstance3D).mesh.get_aabb()
						var over: float = window.position.y + pane.end.y
						if over > roof.position.y: # janela do sótão: na empena, sob o telhado
							var made := Forms.shape(Forms.pick(id, "dwelling", true, plan[0] * plan[1], floors, era), Vector2i(plan[0], plan[1]), floors, Grid.floor_height(), 0.0, Grid.units(1.0), id)
							var local := Vector2(window.position.x - 10.0 - plan[0] / 2.0, window.position.z - 10.0 - plan[1] / 2.0)
							var v: float = local.y if made.axis_x else -local.x
							check(over <= roof.position.y + Forms.roof_at(made, 0.0, v), "%s: a janela do sótão cabe sob o telhado" % label)
					node.free()
	NpcLook.set_era("medieval")
	renderer.free()


func test_house_variety_adds_no_draw_call() -> void:
	# #527: as peças novas (empena, enxaimel, venezianas) entram nos mesmos grupos do lote: corpo, telhado, janelas, lâmpadas
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	for id in range(1, 9):
		renderer.upsert(house(id, 4, 6), HOME)
		var names := {}
		for child in renderer.nodes[id].find_children("*", "MeshInstance3D", true, false):
			names[String(child.name)] = true
		check(names.size() <= 4, "casa %d: %s" % [id, names.keys()])
	renderer.free()


## O nome e o balão têm tamanho fixo na tela; de cima (ortográfica) saem em `fonte × pixel_size × meia altura da tela`.
func test_the_label_over_the_head_is_readable_from_above() -> void:
	const Actor := preload("res://Scenes/npc_actor.gd")
	const HALF_SCREEN := 450.0 # 1600×900
	for font: int in [Actor.NAME_FONT, Actor.THOUGHT_FONT]:
		var tall := font * Actor.NAME_PIXEL_SIZE * HALF_SCREEN
		check(tall >= 13.0, "texto sobre a cabeça com %.1f px, do tamanho do texto do HUD" % tall)


## As faces tiradas das peças da fachada (`building_renderer._box`) são as que ninguém vê; sem isso a casa de madeira tinha 34% mais vértices
## que a de antes da #540 e 57% mais na sombra. O teto é a casa de antes (parede, rodapé e friso de 36 vértices por painel, telhado de 24).
func test_house_variety_stays_within_a_fifth_of_the_old_house_vertices() -> void:
	const OLD := {Vector2i(4, 6): [2472, 3948], Vector2i(5, 5): [2472, 3912], Vector2i(7, 6): [3120, 4812]} # medido na `main` sem a #540: [na sombra, total]
	for era in ["medieval", "modern"]:
		NpcLook.set_era(era)
		for material in [0, 1]:
			for plan: Vector2i in OLD:
				var renderer := BuildingRenderer.new()
				tree.root.add_child(renderer)
				var casts := 0
				var all := 0
				for id in range(1, 25):
					renderer.upsert(house(id, plan.x, plan.y, 2, material), HOME)
					var parts: Dictionary = renderer.batches._entries[id].parts
					for group in parts:
						all += parts[group].v.size()
						casts += parts[group].v.size() if group in ["Body", "Roof"] else 0
				renderer.free()
				var label := "%s, material %d, planta %s" % [era, material, plan]
				check(casts / 24.0 <= OLD[plan][0] * 1.2, "%s: %d vértices na sombra (antes %d)" % [label, casts / 24, OLD[plan][0]])
				check(all / 24.0 <= OLD[plan][1] * 1.2, "%s: %d vértices (antes %d)" % [label, all / 24, OLD[plan][1]])
	NpcLook.set_era("medieval")


## A peça sem as faces escondidas ocupa o mesmo lugar, e toda face tirada está encostada numa peça vizinha, na parede ou no chão.
func test_only_faces_nobody_sees_are_left_out() -> void:
	var whole := AABB(Vector3(-0.5, -0.06, -0.12), Vector3(1.0, 0.12, 0.24))
	var open := BuildingRenderer._open_box_mesh(whole.size, BuildingRenderer.BELOW | BuildingRenderer.face_bit(Vector3.RIGHT))
	check(open.get_aabb().is_equal_approx(whole), "mesma medida: %s" % open.get_aabb())
	eq((MeshArrays.loose(open)[0] as PackedVector3Array).size(), 24, "quatro faces")
	NpcLook.set_era("medieval")
	var renderer := BuildingRenderer.new()
	renderer.merged = false
	tree.root.add_child(renderer)
	var left_out := 0
	for id in range(1, 9):
		var node: Node3D = renderer.make_building(house(id, 5, 4), HOME)
		var boxes: Array = []
		for piece: MeshInstance3D in node.find_children("*", "MeshInstance3D", true, false):
			boxes.append([piece, piece.transform * piece.mesh.get_aabb()])
		for entry: Array in boxes:
			var piece: MeshInstance3D = entry[0]
			if not (piece.mesh in BuildingRenderer._open_boxes.values()):
				continue
			var kept := 0
			for normal: Vector3 in MeshArrays.loose(piece.mesh)[1]:
				kept |= BuildingRenderer.face_bit(normal)
			for dir: Vector3 in [Vector3.RIGHT, Vector3.LEFT, Vector3.UP, Vector3.DOWN, Vector3.BACK, Vector3.FORWARD]:
				if kept & BuildingRenderer.face_bit(dir) != 0:
					continue
				left_out += 1
				var box: AABB = entry[1]
				var at := box.get_center() + dir * box.size * 0.5 # o meio da face que falta
				var under_roof: bool = dir == Vector3.UP and at.y >= (node.get_node("Roof") as Node3D).position.y - 0.01
				var hidden := at.y <= 0.001 or under_roof
				for other: Array in boxes:
					hidden = hidden or (other[0] != piece and (other[1] as AABB).grow(0.001).has_point(at))
				check(hidden, "casa %d: a face %s de %s está à vista" % [id, dir, box])
		node.free()
	check(left_out > 100, "há faces tiradas (%d)" % left_out)
	renderer.free()


func test_a_house_whose_gable_covers_somebody_turns_translucent() -> void:
	NpcLook.set_era("medieval")
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	var taller := 0
	for id in range(1, 9):
		renderer.upsert(house(id, 8, 7), HOME)
		var box: AABB = renderer.nodes[id].get_meta("box")
		var made := Forms.shape(Forms.pick(id, "dwelling", true, 56, 2, "medieval"), Vector2i(8, 7), 2, Grid.floor_height(), 0.0, Grid.units(1.0), id)
		var top := Forms.top_of(made)
		check(box.end.y >= top - 0.001, "casa %d: a caixa (%.2f) chega à cumeeira (%.2f)" % [id, box.end.y, top])
		if top > 2.0 * Grid.floor_height() + 0.9 + 0.1:
			taller += 1
			var behind := Vector3(8.0, top - 0.06, 13.5) # a linha passa rente à cumeeira, acima da caixa de antes
			check(renderer.occluders([[behind, -1]], Vector3.LEFT).has(id), "casa %d: a cumeeira tapa quem está atrás" % id)
		renderer.remove(id)
	check(taller >= 2, "o teste pega casas mais altas que a caixa de antes (%d)" % taller)
	renderer.free()


## A #536: o chão entra num quadro; o que percorre os cantos do mapa fica na tarefa, e a borda sai só dos cantos dela.
func test_the_horizon_edge_is_made_with_the_terrain_off_the_main_thread() -> void:
	const Surface := preload("res://Scenes/render/terrain_surface.gd")
	for plan: Vector2i in [Vector2i(1, 1), Vector2i(1, 5), Vector2i(5, 1), Vector2i(2, 2), Vector2i(7, 4), Vector2i(171, 171)]:
		var seen := {}
		for i in Surface.edge_indices(plan.x, plan.y):
			check(not seen.has(i), "canto %d repetido em %s" % [i, plan])
			seen[i] = true
		var want := 0
		for i in plan.x * plan.y:
			var edge: bool = i % plan.x in [0, plan.x - 1] or i / plan.x in [0, plan.y - 1]
			want += 1 if edge else 0
			if edge != seen.has(i):
				check(false, "canto %d de %s" % [i, plan])
		eq(seen.size(), want, "a borda toda de %s" % plan)
	var app = await S.city_app(tree)
	var land := {}
	for y in 9:
		for x in 14:
			land[Vector2i(x, y)] = 1
	var made: Dictionary = app.world_view.terrain._job(land, {}, []).call() # o que a tarefa devolve
	eq((made.land.image as Image).get_size(), Vector2i(made.data.nx, made.data.ny), "a tarefa do terreno já traz a borda pronta")
	made.root.free()
	app.queue_free()


## Às 18h a parede virada para a câmera (só a luz do céu, a lua vem de trás) saía quase preta e só as janelas apareciam. Vale para a cor de
## toda parede que o jogo desenha: cada forma de casa, cada função, madeira e pedra. O enxaimel é escuro de propósito, sobre reboco claro.
func test_at_night_every_wall_turned_away_from_the_moon_can_be_read() -> void:
	var colors := {}
	for id in range(1, 41):
		for finish: String in ["planks", "plaster", "timber", "modern", "plain"]:
			for key: int in BuildingRenderer.WALL_COLORS:
				colors[BuildingRenderer.wall_color_of({"wall": null}, key, finish, id)] = "casa %s" % finish
	for style: String in Dress.BODIES:
		for key: int in BuildingRenderer.WALL_COLORS:
			colors[BuildingRenderer.wall_color_of(Dress.BODIES[style], key, "", 1)] = style
	check(colors.size() > 20, "%d cores" % colors.size())
	var app = await S.city_app(tree)
	var darkest := {}
	for hour: float in [18.5, 21.0, 0.0, 12.0]:
		app.day_cycle.hold(hour)
		var sky_light: Color = app._environment.ambient_light_color.srgb_to_linear() * app._environment.ambient_light_energy * app._environment.tonemap_exposure
		for color: Color in colors:
			var wall := color.srgb_to_linear()
			var seen := Color(wall.r * sky_light.r, wall.g * sky_light.g, wall.b * sky_light.b).linear_to_srgb().get_luminance()
			if seen < darkest.get(hour, [INF])[0]:
				darkest[hour] = [seen, colors[color]]
	for hour: float in [18.5, 21.0, 0.0]:
		check(darkest[hour][0] > 0.195, "às %.1f h a parede mais escura (%s) tem %.3f de luminância (antes, menos de 0,14)" % [hour, darkest[hour][1], darkest[hour][0]])
	check(darkest[21.0][0] < darkest[12.0][0], "a sombra da noite é mais escura que a do meio-dia: %s" % [darkest])
	app.queue_free()


func test_the_lamps_light_the_street_at_night_in_one_draw() -> void:
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	var glow = renderer.glow
	glow.in_city = true
	for id in range(1, 9):
		renderer.upsert(house(id, 4, 6), HOME)
	var lamps: PackedVector2Array = renderer.posts.all()
	check(lamps.size() >= 8, "cada casa tem o seu lampião (%d)" % lamps.size())
	glow.set_level(0.0)
	eq(glow.visible, false, "de dia não se desenha nada")
	glow.set_level(1.0)
	glow._process(0.0)
	eq([glow.visible, glow.multimesh.instance_count, glow.multimesh.mesh.get_surface_count()], [true, lamps.size(), 1], "à noite, uma mancha por lampião, num só draw")
	renderer.remove(1)
	glow._process(0.0)
	eq(glow.multimesh.instance_count, renderer.posts.all().size(), "a casa que saiu leva a luz dela")
	glow.in_city = false
	eq(glow.visible, false, "no mapa-múndi não há lampião")
	renderer.free()


## A mancha do chão passava 0,93 unidade para trás da fachada, por cima do piso da casa aberta.
func test_the_lamp_light_never_enters_the_open_house() -> void:
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	var glow = renderer.glow
	for id in range(1, 9):
		renderer.upsert(house(id, 4, 6), HOME)
	var points: PackedVector3Array = glow.multimesh.mesh.surface_get_arrays(0)[Mesh.ARRAY_VERTEX]
	var spots: Array[Transform3D] = glow.places()
	eq(spots.size(), renderer.posts.all().size(), "todas à vista")
	var plan: AABB = renderer.nodes[1].get_meta("box") # as oito casas têm a mesma planta
	var ahead := 0.0
	for spot in spots:
		for point in points:
			var at: Vector3 = spot * point
			ahead = maxf(ahead, maxf(maxf(plan.position.x - at.x, at.x - plan.end.x), maxf(plan.position.z - at.z, at.z - plan.end.z)))
			check(not (at.x > plan.position.x and at.x < plan.end.x and at.z > plan.position.z and at.z < plan.end.z), "%s dentro da casa %s" % [at, plan])
	check(ahead > 1.0, "e a rua na frente fica acesa (%.2f)" % ahead)
	glow.cover(1, Rect2(500, 500, 4, 4))
	eq(glow.places().size(), spots.size() - 1, "o lampião da casa aberta some com ela")
	eq(renderer.posts.lamps_moved, true, "e o desenho se refaz")
	glow.cover(99, Rect2(plan.position.x - 30, plan.position.z - 30, 60, 60))
	eq(glow.places().size(), 0, "nem o do vizinho em frente joga luz no piso dela")
	glow.cover(-1)
	eq(glow.places().size(), spots.size(), "fechada, tudo volta")
	renderer.free()


func test_opening_a_house_dims_its_lamp_and_closing_it_brings_it_back() -> void:
	var app = await S.city_app(tree)
	var renderer = app.world_view.buildings
	var id: int = renderer.posts._lamps.keys()[0]
	app.stage.covered_building = id
	app.stage._cover_building()
	eq(renderer.glow.covered, id, "aberta")
	app.stage._uncover_building()
	eq(renderer.glow.covered, -1, "fechada")
	app.queue_free()


## Da cidade ao mapa-múndi: os postes ficavam, e a luz de uma cidade (ou de casa demolida) aparecia na próxima.
func test_leaving_the_city_takes_its_lamps_away() -> void:
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	renderer.upsert(house(1, 4, 6), HOME)
	check(not renderer.posts.all().is_empty() and not renderer.posts.by_cell.is_empty(), "a casa tem poste")
	var world: RefCounted = preload("res://Store/world_store.gd").new()
	world.kind = "World"
	renderer.rebuild(world)
	eq([renderer.posts.all().size(), renderer.posts.by_cell.size(), renderer.glow.places().size()], [0, 0, 0], "nada da cidade anterior")
	renderer.free()


## O #762 põe os centros das células de água depois dos cantos: a borda continua a do mapa, não a cor de capim.
func test_extra_vertices_after_the_corners_do_not_erase_the_horizon() -> void:
	var colors := PackedColorArray()
	for i in 12:
		colors.append(Color(0.1 + i * 0.05, 0.3, 0.2))
	var plain: Dictionary = Backdrop.land_of(colors, 4, 3)
	colors.append_array([Color.RED, Color.RED])
	var more: Dictionary = Backdrop.land_of(colors, 4, 3)
	eq([more.image.get_size(), more.middle], [Vector2i(4, 3), plain.middle], "com vértices a mais")
	eq(Backdrop.land_of(colors.slice(0, 11), 4, 3).image.get_size(), Vector2i(1, 1), "faltando canto, a cor de capim")


func test_the_camera_shell_covers_the_eave_of_every_form() -> void:
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	renderer.merged = false
	for id in range(1, 17):
		var node: Node3D = renderer.upsert(house(id, 4, 6), HOME)
		var shell: AABB = node.get_meta("shell")
		for roof: MeshInstance3D in node.find_children("Roof", "MeshInstance3D", true, false):
			var box: AABB = roof.transform * roof.mesh.get_aabb()
			check(shell.grow(0.001).encloses(box), "casa %d: casca %s, telhado %s" % [id, shell, box])
	renderer.free()


## #575: na casa de enxaimel com sótão, a viga do beiral corria por cima da janela da empena.
func test_the_eave_beam_does_not_cross_the_loft_window() -> void:
	var renderer := BuildingRenderer.new()
	renderer.merged = false
	tree.root.add_child(renderer)
	var lofts := 0
	var crossed := 0
	for id in 60:
		var info := house(id, 5, 8)
		if Forms.pick(id, "dwelling", false, 40, 2, "medieval") != "gambrel":
			continue
		var node: Node3D = renderer.make_building(info, HOME)
		var made: Dictionary = Forms.shape("gambrel", Vector2i(5, 8), 2, Grid.floor_height(), 0.0, Grid.units(1.0), id)
		for window: MeshInstance3D in node.find_children("Window*", "MeshInstance3D", true, false):
			var half: float = window.mesh.get_aabb().size.y / 2.0
			lofts += 1 if window.position.y - half > made.wall_top - 0.1 else 0
			crossed += 1 if absf(window.position.y - made.wall_top) < half else 0
		node.free()
	renderer.free()
	check(lofts > 0, "janelas no sótão: %d" % lofts)
	eq(crossed, 0, "janelas cruzadas pela viga")
