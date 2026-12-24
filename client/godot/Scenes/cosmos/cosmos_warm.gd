extends RefCounted
## #689: aquece os shaders do cosmos. Cada um compila no primeiro quadro em que é desenhado (centenas de ms na primeira vez da máquina,
## dezenas depois): juntos, na abertura da vista, travavam o jogo por mais de um segundo. Aqui cada um é desenhado sozinho numa vista de
## 16 pixels, com o mesmo ambiente da vista de verdade: atrás da tela de entrada (`prewarm.gd`) ou, se ela não deu tempo, um por quadro
## antes de a vista aparecer. O material fica guardado: soltá-lo soltaria o programa.

const Layer := preload("res://Scenes/cosmos/cosmos_layer.gd")
const Tone := preload("res://Scenes/cosmos/cosmos_tone.gd")
const FOLDER := "res://shaders/cosmos/"
const SIDE := Vector2i(16, 16)
## Que malha cada shader desenha na vista: o programa da placa depende dela.
const PLAIN: Array[String] = ["planet", "rock", "gas", "star", "hole", "sky", "deep", "galaxy", "tail", "craft"]
const CROWDS := {"stars": [true, true], "nebula": [false, true], "galaxy_stars": [false, false], "rocks": [false, false], "lights": [true, true], "bubble": [true, true]}
const RIBBONS: Array[String] = ["orbit", "link", "craft_path"]
const SEAMS: Array[String] = ["backdrop", "seam"] ## a costura vive na cena do mapa: aquece diante da câmera dele
const BAKES: Array[String] = ["sky_bake", "galaxy_bake", "galaxy_soft", "nebula_bake"]

static var kept := {} ## shader -> material


static func names() -> Array[String]:
	var out: Array[String] = []
	out.append_array(PLAIN)
	out.append_array(CROWDS.keys())
	out.append_array(RIBBONS)
	out.append_array(BAKES)
	return out


## O que ainda não foi desenhado nesta sessão. Sem placa (testes) não há o que compilar.
static func missing() -> Array[String]:
	if DisplayServer.get_name() == "headless":
		return []
	return names().filter(func(n: String) -> bool: return not kept.has(n))


## Um item por shader para a fila do aquecimento do jogo; a vista pequena nasce no primeiro.
static func steps(holder: Node) -> Array[Callable]:
	var out: Array[Callable] = []
	var booth := [null]
	for n in missing():
		out.append(func() -> void:
			if booth[0] == null:
				booth[0] = stage()
				holder.add_child(booth[0])
			show(booth[0], n))
	if not out.is_empty() and holder is Node3D:
		for n in SEAMS:
			out.append(func() -> void: holder.add_child(seam(n)))
	return out


## O fundo ou a faixa da passagem, transparente e pequeno, para a cena do mapa.
static func seam(shader: String) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	node.mesh = Layer.quad()
	node.scale = Vector3.ONE * 0.05
	var material := ShaderMaterial.new()
	material.shader = load(FOLDER + shader + ".gdshader")
	material.set_shader_parameter("show", 0.0)
	kept[shader] = material
	node.material_override = material
	return node


## A vista pequena, com câmera e o ambiente do cosmos (o brilho e a revelação também compilam).
static func stage() -> SubViewport:
	var port := SubViewport.new()
	port.size = SIDE
	port.own_world_3d = true
	port.positional_shadow_atlas_size = 0
	port.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	port.add_child(Camera3D.new())
	var world := WorldEnvironment.new()
	world.environment = Tone.environment()
	port.add_child(world)
	return port


## Desenha este shader e tira o anterior de cena.
static func show(port: SubViewport, shader: String) -> void:
	for old in port.get_children().filter(func(n: Node) -> bool: return n.is_in_group("cosmos_warm")):
		old.queue_free()
	if kept.has(shader):
		return
	var material := ShaderMaterial.new()
	material.shader = load(FOLDER + shader + ".gdshader")
	kept[shader] = material
	var node := _shape(shader)
	if node is GeometryInstance3D:
		node.material_override = material
		node.custom_aabb = AABB(Vector3.ONE * -1e6, Vector3.ONE * 2e6)
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	else:
		node.material = material
	node.add_to_group("cosmos_warm")
	port.add_child(node)


static func _shape(shader: String) -> Node:
	if shader in BAKES:
		var rect := ColorRect.new()
		rect.size = SIDE
		return rect
	if CROWDS.has(shader):
		var many := MultiMeshInstance3D.new()
		many.multimesh = Layer.crowd(Layer.quad(), 1, CROWDS[shader][0], CROWDS[shader][1])
		return many
	var one := MeshInstance3D.new()
	one.mesh = Layer.ribbon([{"points": PackedVector3Array([Vector3(-1.0, 0.0, -3.0), Vector3(1.0, 0.0, -3.0)]), "color": Color.WHITE, "tag": 0.0}]) if shader in RIBBONS else Layer.quad()
	return one
