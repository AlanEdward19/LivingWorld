extends RefCounted
## #1398: a pele muito escura sumia na sombra e à noite. O material da pele (`person.gdshaderinc`) devolve um pouco mais da luz do céu, na medida da
## luz ambiente do lugar onde a câmera está: num porão sem luz não sobra nada, e nenhuma pele brilha.

const FLOOR := 0.06 ## o mesmo `SKY_FLOOR` do material
const ENDS := 0.28 ## a claridade (linear) a partir da qual a pele não precisa

static var ambient := Vector3.ZERO ## a que o material recebeu


## Uma vez por quadro: a luz ambiente do ambiente que vale para esta câmera.
static func follow(camera: Camera3D) -> void:
	var here: Environment = null
	if camera != null and camera.is_inside_tree():
		here = camera.environment if camera.environment != null else camera.get_world_3d().environment
	var now := of(here)
	if now.is_equal_approx(ambient):
		return
	ambient = now
	RenderingServer.global_shader_parameter_set(&"lw_ambient", now)


static func of(here: Environment) -> Vector3:
	if here == null:
		return Vector3.ZERO
	var c := here.ambient_light_color.srgb_to_linear() * here.ambient_light_energy
	var all := c.r * 0.3 + c.g * 0.59 + c.b * 0.11
	return Vector3(c.r, c.g, c.b) * (0.83 / (1.0 + 0.62 * all)) # proporcional no escuro; de dia, com céu de sobra, cresce menos: 0,75 da luz da noite, 0,65 da do meio-dia


## Quanto da luz do céu a pele devolve, com o piso: cresce sempre com a claridade dela, então um tom nunca alcança o outro.
static func returned(skin: Color) -> float:
	var l := light_of(skin)
	return l + FLOOR * (1.0 - smoothstep(0.0, ENDS, l))


static func light_of(skin: Color) -> float:
	var c := skin.srgb_to_linear()
	return c.r * 0.3 + c.g * 0.59 + c.b * 0.11
