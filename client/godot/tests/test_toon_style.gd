extends "res://tests/test_base.gd"
## #327: o estilo cel shading (toon) em avaliação liga e desliga em runtime sem trocar material nem perder o que era.

const ToonStyle := preload("res://Scenes/render/toon_style.gd")
const SurfaceTextures := preload("res://Scenes/render/surface_textures.gd")
const DayCycle := preload("res://Scenes/day_cycle.gd")
const App := preload("res://Scenes/app.gd")
const DevSteps := preload("res://Scenes/dev_steps.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Fx := preload("res://tests/fixtures.gd")


func _box(material: Material) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	var mesh := BoxMesh.new()
	mesh.material = material
	node.mesh = mesh
	return node


func _scene() -> Dictionary:
	var stage := Node3D.new()
	tree.root.add_child(stage)
	var wood := StandardMaterial3D.new()
	wood.albedo_color = Color("8a5a3a")
	SurfaceTextures.apply(wood, "fabric", 2.0)
	stage.add_child(_box(wood))
	var toon := ToonStyle.new()
	toon.root = stage
	stage.add_child(toon)
	return {"stage": stage, "wood": wood, "toon": toon, "tex": wood.albedo_texture}


static func _range(tex: Texture2D) -> int:
	var data := tex.get_image().get_data()
	var low := 255
	var high := 0
	for i in 64 * 64: # o nível 0 (L8) vem primeiro
		low = mini(low, data[i])
		high = maxi(high, data[i])
	return high - low


func test_off_by_default_and_toggling_returns_every_material_as_it_was() -> void:
	var s := _scene()
	var wood: StandardMaterial3D = s.wood
	eq(s.toon.enabled, false, "o toon nasce desligado (o dono decide)")
	eq(wood.diffuse_mode, BaseMaterial3D.DIFFUSE_BURLEY, "desligado não mexe no material")
	var roughness := wood.roughness
	s.toon.set_enabled(true)
	eq(wood.diffuse_mode, BaseMaterial3D.DIFFUSE_TOON, "ligado: luz em faixas")
	eq(wood.specular_mode, BaseMaterial3D.SPECULAR_TOON, "brilho duro")
	check(wood.albedo_texture != s.tex and wood.albedo_texture != null, "a textura procedural vira a versão chapada")
	check(_range(wood.albedo_texture) < _range(s.tex), "chapada: menos contraste que a original (%d contra %d)" % [_range(wood.albedo_texture), _range(s.tex)])
	eq(s.toon.converted_count(), 1)
	s.toon.set_enabled(false)
	eq(wood.diffuse_mode, BaseMaterial3D.DIFFUSE_BURLEY, "desligado volta ao que era")
	eq(wood.specular_mode, BaseMaterial3D.SPECULAR_SCHLICK_GGX)
	eq(wood.roughness, roughness)
	eq(wood.albedo_texture, s.tex, "e a textura original")
	check(not wood.has_meta(ToonStyle.META), "sem rastro no material")
	s.stage.queue_free()


func test_what_enters_the_tree_while_on_converts_on_the_next_frame() -> void:
	var s := _scene()
	s.toon.set_enabled(true)
	var later := StandardMaterial3D.new()
	var npc := _box(null)
	npc.material_override = later # como o boneco: material no nó, posto depois de entrar na árvore
	s.stage.add_child(npc)
	await tree.process_frame
	await tree.process_frame
	eq(later.diffuse_mode, BaseMaterial3D.DIFFUSE_TOON, "o NPC que nasceu com o toon ligado também fica toon")
	s.toon.set_enabled(false)
	eq(later.diffuse_mode, BaseMaterial3D.DIFFUSE_BURLEY, "e volta junto")
	s.stage.queue_free()


func test_particle_puffs_get_hard_edges_and_other_unlit_materials_stay() -> void:
	var s := _scene()
	var puff := StandardMaterial3D.new()
	puff.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	puff.billboard_mode = BaseMaterial3D.BILLBOARD_PARTICLES
	puff.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	var particles := CPUParticles3D.new()
	var quad := QuadMesh.new()
	quad.material = puff
	particles.mesh = quad
	s.stage.add_child(particles)
	var screen := StandardMaterial3D.new()
	screen.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	s.stage.add_child(_box(screen))
	s.toon.set_enabled(true)
	eq(puff.transparency, BaseMaterial3D.TRANSPARENCY_ALPHA_SCISSOR, "vapor e fumaça com borda dura")
	eq(screen.diffuse_mode, BaseMaterial3D.DIFFUSE_BURLEY, "tela sem luz fica como está")
	check(not screen.has_meta(ToonStyle.META))
	s.toon.set_enabled(false)
	eq(puff.transparency, BaseMaterial3D.TRANSPARENCY_ALPHA, "desligado: nuvem macia de novo")
	s.stage.queue_free()


func test_outline_modes_post_hull_and_off() -> void:
	var s := _scene()
	var wood: StandardMaterial3D = s.wood
	eq(s.toon.outline, "post", "o contorno padrão é o pós-processo (custo fixo por pixel)")
	s.toon.set_enabled(true)
	eq(s.toon.outline_visible(), true, "quad de tela cheia aceso")
	eq(wood.next_pass, null, "sem casca no modo post")
	s.toon.set_outline("hull")
	eq(s.toon.outline_visible(), false)
	check(wood.next_pass is ShaderMaterial, "casca invertida como passada a mais")
	s.toon.set_outline("off")
	eq(wood.next_pass, null)
	eq(s.toon.outline_visible(), false)
	s.toon.set_outline("hull")
	s.toon.set_enabled(false)
	eq(wood.next_pass, null, "desligar tira a casca")
	eq(s.toon.outline_visible(), false)
	s.stage.queue_free()


func test_the_shadow_side_takes_the_palette_color_and_comes_back() -> void:
	var s := _scene()
	var sun := DirectionalLight3D.new()
	s.stage.add_child(sun)
	var environment := Environment.new()
	environment.ssao_intensity = 1.6
	var cycle := DayCycle.new()
	s.stage.add_child(cycle)
	cycle.bind(sun, environment, null)
	var color := environment.ambient_light_color
	var energy := environment.ambient_light_energy
	s.toon.environment = environment
	s.toon.day_cycle = cycle
	s.toon.set_enabled(true)
	check(environment.ambient_light_color != color, "a sombra ganha a cor da paleta")
	check(environment.ambient_light_energy > energy)
	check(environment.ssao_intensity < 1.6, "a oclusão macia diminui")
	cycle.advance(0.0)
	check(environment.ambient_light_color != color, "o ciclo do dia mantém a cor ao reaplicar")
	s.toon.set_enabled(false)
	eq(environment.ambient_light_color, color, "desligado: a luz ambiente de sempre")
	eq(environment.ambient_light_energy, energy)
	check(is_equal_approx(environment.ssao_intensity, 1.6), "e a oclusão de antes")
	s.stage.queue_free()


func test_the_dev_step_switches_the_style_of_the_running_app() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": [{"actionType": 1, "label": "Dormindo"}]})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": true, "ticksPerSecond": 1.0, "atMs": 0, "tickDeltaMs": 3600000, "year": 0}})
	var world := Fx.snapshot(0, {"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")
	world.scope.kind = 0
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": world})
	var app := App.new()
	tree.root.add_child(app)
	await app.start(transport, false)
	eq(app.toon.enabled, false, "o jogo abre sem toon")
	await DevSteps.run(app, ["look:toon=1"])
	eq(app.toon.enabled, true, "look:toon=1 liga")
	check(app.toon.converted_count() > 0, "os materiais da cena viram toon")
	await DevSteps.run(app, ["look:outline=hull"])
	eq(app.toon.outline, "hull")
	await DevSteps.run(app, ["look:toon=0"])
	eq(app.toon.enabled, false, "look:toon=0 desliga")
	eq(app.toon.converted_count(), 0, "e devolve tudo")
	app.queue_free()
