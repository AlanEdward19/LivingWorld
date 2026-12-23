extends "res://tests/test_base.gd"
## #540: nada de vazio em volta do mapa (céu e chão até o horizonte num fundo de tela cheia), chuva que se vê em qualquer zoom quando o
## relógio diz chuva, e casas de formas diferentes pelo que o motor manda.

const O := preload("res://tests/observable_fixtures.gd")
const S := preload("res://tests/test_street_life.gd")
const W := preload("res://tests/test_weather.gd")
const Backdrop := preload("res://Scenes/render/sky_backdrop.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const Forms := preload("res://Scenes/render/house_forms.gd")
const Look := preload("res://Scenes/render/weather_look.gd")
const DayCycle := preload("res://Scenes/day_cycle.gd")
const Grid := preload("res://Scenes/grid.gd")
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
	check("POSITION = vec4(VERTEX.xy, 0.0, 1.0)" in Backdrop.SHADER, "desenhado na tela inteira, atrás de tudo (profundidade 0 = infinito)")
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
