extends RefCounted
## #306: efeitos do uso em curso, só do que o motor diz: o ocupante com `usingUse` (um uso do catálogo acontecendo agora) na peça liga o efeito
## dela; sem uso o efeito some. Vapor no chuveiro e na banheira, fumaça e calor no fogão, a tela acesa da TV com o brilho no rosto de quem
## assiste. O tipo do efeito vem do `model.kind` do catálogo (o mesmo que escolhe o gerador do móvel). Partículas de CPU poucas e luzes sem
## sombra: o custo só existe enquanto o uso dura. Medidas em metros, no referencial do modelo (`Body` de furniture_models.gd).

const Grid := preload("res://Scenes/grid.gd")

const STEAM := "steam"
const SMOKE := "smoke"
const SCREEN := "screen"
const SUDS := "suds" ## #316: a máquina de lavar batendo: espuma no visor da porta
const BY_KIND := {"shower": STEAM, "bathtub": STEAM, "stove": SMOKE, "tv": SCREEN, "washer": SUDS}

static var _puff_meshes: Dictionary = {}
static var _screen_material: StandardMaterial3D


## O efeito que o modelo do descritor tem ("" se nenhum).
static func kind_of(descriptor: Dictionary) -> String:
	var model: Variant = descriptor.get("model")
	return String(BY_KIND.get(String(model.get("kind", "")), "")) if model is Dictionary else ""


## Põe o efeito (apagado) na peça já montada por furniture_models (`piece` com o filho `Body`, em metros). Devolve o nó do efeito ou null.
static func attach(piece: Node3D, descriptor: Dictionary) -> Node3D:
	var kind := kind_of(descriptor)
	var body := piece.get_node_or_null("Body") as Node3D
	if kind == "" or body == null:
		return null
	var raw: Array = descriptor.model.sizeM
	var s := Vector3(float(raw[0]), float(raw[2]), float(raw[1])) # x largura, y altura, z profundidade (m)
	var fx := Node3D.new()
	fx.name = "UseFx"
	fx.set_meta("kind", kind)
	body.add_child(fx)
	match kind:
		STEAM:
			var tub := String(descriptor.model.kind) == "bathtub"
			var at := Vector3(0, s.y * 0.8, 0) if tub else Vector3(0, s.y * 0.5, 0.05)
			var extent := Vector3(s.x * 0.38, 0.02, s.z * 0.3) if tub else Vector3(s.x * 0.32, s.y * 0.28, s.z * 0.32)
			fx.add_child(_puffs(at, extent, Color(0.93, 0.95, 0.97, 0.16), 16, 3.0, Vector2(0.1, 0.25), 0.5))
		SMOKE:
			fx.add_child(_puffs(Vector3(0, s.y + 0.06, 0), Vector3(0.18, 0.01, 0.16), Color(0.8, 0.79, 0.77, 0.2), 10, 1.9, Vector2(0.22, 0.4), 0.26))
			fx.set_meta("light", _light(piece, body, Vector3(0, s.y + 0.18, 0.05), Color("ff8a3d"), 1.3, 0.7))
		SUDS: # a altura da porta do gerador `_washer` (furniture_models.gd)
			var door_y := (s.y - 0.16) * 0.5 + 0.04
			fx.add_child(_puffs(Vector3(0, door_y - 0.04, s.z / 2.0 + 0.025), Vector3(0.09, 0.05, 0.004), Color(0.9, 0.95, 1.0, 0.55), 8, 1.3, Vector2(0.01, 0.04), 0.06))
		SCREEN:
			var glow := MeshInstance3D.new()
			glow.name = "Screen"
			var quad := QuadMesh.new()
			quad.size = Vector2(0.93, 0.51) # a tela do gerador `_tv` (furniture_models.gd)
			glow.mesh = quad
			glow.material_override = _screen()
			glow.position = Vector3(0, 0.78, 0.0235)
			glow.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			fx.add_child(glow)
			fx.set_meta("light", _light(piece, body, Vector3(0, 0.8, 0.55), Color("a9c6ff"), 3.4, 1.1))
	set_active(fx, false)
	return fx


## Liga ou desliga o efeito (visível, emitindo, luz acesa).
static func set_active(fx: Node3D, on: bool) -> void:
	if fx == null or not is_instance_valid(fx):
		return
	fx.visible = on
	for child in fx.get_children():
		if child is CPUParticles3D:
			(child as CPUParticles3D).emitting = on
	var light: Variant = fx.get_meta("light") if fx.has_meta("light") else null
	if light is OmniLight3D and is_instance_valid(light):
		(light as OmniLight3D).visible = on


static func is_active(fx: Node3D) -> bool:
	return fx != null and is_instance_valid(fx) and fx.visible


## A tela acesa tremeluz como imagem mudando e a chama do fogão oscila (só a luz; o tempo é do relógio da tela, sem estado do mundo).
static func flicker(fx: Node3D, seconds: float) -> void:
	var light: Variant = fx.get_meta("light") if fx.has_meta("light") else null
	if not light is OmniLight3D:
		return
	var base := float((light as OmniLight3D).get_meta("energy", 1.0))
	var wobble := 0.78 + 0.14 * sin(seconds * 7.3) * sin(seconds * 2.1 + 1.0) + 0.08 * sin(seconds * 13.7)
	(light as OmniLight3D).light_energy = base * wobble


static func _puffs(at: Vector3, extent: Vector3, color: Color, amount: int, lifetime: float, speed: Vector2, size: float) -> CPUParticles3D:
	var p := CPUParticles3D.new()
	p.name = "Puffs"
	p.position = at
	p.amount = amount
	p.lifetime = lifetime
	p.preprocess = lifetime * 0.5 # já entra com vapor no ar, sem esperar subir
	p.mesh = _puff(size)
	p.emission_shape = CPUParticles3D.EMISSION_SHAPE_BOX
	p.emission_box_extents = extent
	p.direction = Vector3.UP
	p.spread = 18.0
	p.initial_velocity_min = speed.x
	p.initial_velocity_max = speed.y
	p.gravity = Vector3(0, 0.03, 0)
	p.damping_min = 0.05
	p.damping_max = 0.12
	p.angular_velocity_min = -20.0
	p.angular_velocity_max = 20.0
	var grow := Curve.new()
	grow.add_point(Vector2(0.0, 0.45))
	grow.add_point(Vector2(1.0, 1.6))
	p.scale_amount_curve = grow
	var fade := Gradient.new()
	fade.set_color(0, Color(color.r, color.g, color.b, 0.0))
	fade.set_color(1, Color(color.r, color.g, color.b, 0.0))
	fade.add_point(0.25, color)
	p.color_ramp = fade
	p.emitting = false
	return p


## Uma luz sem sombra no lugar `at_m` do modelo (metros), posta no nó da peça (unidades da grade: a luz não herda a escala do `Body`).
static func _light(piece: Node3D, body: Node3D, at_m: Vector3, color: Color, range_m: float, energy: float) -> OmniLight3D:
	var light := OmniLight3D.new()
	light.name = "UseLight"
	light.light_color = color
	light.omni_range = Grid.units(range_m)
	light.light_energy = energy
	light.set_meta("energy", energy)
	light.shadow_enabled = false
	light.position = body.transform * at_m
	piece.add_child(light)
	return light


static func _puff(size: float) -> QuadMesh:
	var key := snappedf(size, 0.01)
	if _puff_meshes.has(key):
		return _puff_meshes[key]
	var mesh := QuadMesh.new()
	mesh.size = Vector2(size, size)
	var material := StandardMaterial3D.new()
	material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	material.billboard_mode = BaseMaterial3D.BILLBOARD_PARTICLES
	material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	material.vertex_color_use_as_albedo = true
	material.albedo_texture = _soft_dot()
	material.cull_mode = BaseMaterial3D.CULL_DISABLED
	mesh.material = material
	_puff_meshes[key] = mesh
	return mesh


static var _dot: GradientTexture2D


## Um disco macio (branco no meio, transparente na borda) para a nuvem não ter quina.
static func _soft_dot() -> GradientTexture2D:
	if _dot != null:
		return _dot
	var gradient := Gradient.new()
	gradient.set_color(0, Color(1, 1, 1, 1))
	gradient.set_color(1, Color(1, 1, 1, 0))
	_dot = GradientTexture2D.new()
	_dot.gradient = gradient
	_dot.fill = GradientTexture2D.FILL_RADIAL
	_dot.fill_from = Vector2(0.5, 0.5)
	_dot.fill_to = Vector2(1.0, 0.5)
	_dot.width = 64
	_dot.height = 64
	return _dot


static func _screen() -> StandardMaterial3D:
	if _screen_material != null:
		return _screen_material
	var m := StandardMaterial3D.new()
	m.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	m.albedo_color = Color("8fb8f0")
	_screen_material = m
	return m
