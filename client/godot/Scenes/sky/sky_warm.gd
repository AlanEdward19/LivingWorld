extends RefCounted
## #904: a primeira queda da sessão montava o ruído, as malhas, os sons e cada programa de desenho no quadro em que aparecia: 60 a 100 ms três vezes,
## e 3 s na primeira vez da máquina. Aqui cada um é feito sozinho, num quadro folgado (`prewarm.gd`), assim que se sabe que o mundo tem céu; mundo
## sem cosmos não paga nada. O material fica guardado: soltá-lo soltaria o programa.

const Kit := preload("res://Scenes/power/fx_kit.gd")
const Ambience := preload("res://Scenes/ambience.gd")
const Fall := preload("res://Scenes/sky/fall_show.gd")
const Meteors := preload("res://Scenes/sky/meteor_show.gd")
const Marks := preload("res://Scenes/sky/sky_marks.gd")
const SOUNDS: Array[String] = ["skyfall_near", "skyfall_far"]
const BURST := {"puff": "cloud40", "glow": "quad", "ground": "quad", "spark": "cloud40"} ## os programas dos poderes que o toque usa
const TINY := 0.004 ## quase nada na tela, mas desenhado

static var kept := {} ## nome -> material já desenhado nesta sessão


static func names() -> Array[String]:
	var out: Array[String] = ["fireball", "trail", "crater", "hull", "smoke", "streak"]
	out.append_array(BURST.keys())
	return out


## Um item por quadro; os que esta sessão já fez não voltam.
static func steps(holder: Node3D) -> Array[Callable]:
	var out: Array[Callable] = []
	var missing := names().filter(func(n: String) -> bool: return not kept.has(n))
	if missing.is_empty():
		return out
	out.append(func() -> void: Kit.noise())
	for n in SOUNDS:
		out.append(func() -> void: Ambience.sound(n))
	for n in missing:
		out.append(func() -> void: holder.add_child(sample(n)))
	return out


## Uma peça com o programa e o tipo de malha que a cena de verdade usa: a placa compila para os dois juntos.
static func sample(n: String) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	var material: ShaderMaterial
	if BURST.has(n):
		node.mesh = Kit.mesh(BURST[n])
		material = Kit.own_material(n)
		node.set_instance_shader_parameter("fx", Vector4(0.1, 0.5, TINY, TINY))
		node.set_instance_shader_parameter("p0", Vector4(0.2, 0.2, 0.0, 0.05))
	else:
		material = ShaderMaterial.new()
		material.set_shader_parameter("noise_tex", Kit.noise())
		match n:
			"fireball":
				node.mesh = Kit.mesh("quad")
				material.shader = Fall.FIREBALL
				material.set_shader_parameter("blaze", 0.0)
			"trail":
				node.mesh = Fall._ribbons()
				material.shader = Fall.TRAIL
				material.set_shader_parameter("presence", 0.0)
			"streak":
				node.mesh = Meteors._streaks()
				material.shader = Meteors.STREAK
				material.set_shader_parameter("presence", 0.0)
			"smoke":
				node.mesh = Kit.mesh("cloud40")
				material.shader = Marks.SMOKE
				material.set_shader_parameter("presence", 0.0)
			"crater":
				node.mesh = Marks._bowl()
				material.shader = Marks.CRATER
				node.scale = Vector3.ONE * TINY
			"hull":
				node.mesh = Marks.shape({"shape": "capsule", "size": [0.5, 2.0]})
				material.shader = Marks.HULL
				node.scale = Vector3.ONE * TINY
	node.material_override = material
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if n == "hull" else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF # só o casco faz sombra
	if node.scale == Vector3.ONE:
		node.custom_aabb = AABB(Vector3.ONE * -5.0, Vector3.ONE * 10.0) # quem põe os pontos é o programa
	kept[n] = material
	return node
