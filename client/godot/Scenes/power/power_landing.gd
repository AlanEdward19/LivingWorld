extends MeshInstance3D
## #1019: o anel no chão que mostra onde o corpo do jogador vai pousar, enquanto ele salta, balança ou cai. O lugar é o do motor (`air.toCell`,
## chão seco e com saída). Um nó e um desenho, criado no primeiro salto e escondido fora dele; sem `_process`.

const Grid := preload("res://Scenes/grid.gd")
const RADIUS := 0.36 ## u: cabe dentro da célula
const WIDTH := 0.05
const OVER := 0.05 ## acima do chão, para não brigar com ele
const FLAT := Vector3(1.0, 0.2, 1.0)
const PROBE := 0.1 ## u: a inclinação da água é a daqui em volta do meio


func _init() -> void:
	name = "PowerLanding"
	visible = false
	var torus := TorusMesh.new()
	torus.outer_radius = RADIUS
	torus.inner_radius = RADIUS - WIDTH
	mesh = torus
	scale = FLAT
	var material := StandardMaterial3D.new()
	material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	material.albedo_color = Color(0.85, 0.95, 1.0, 0.7)
	material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	material_override = material
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF


## No meio da célula, no chão desenhado (`ground`: Callable (Vector3) -> altura) ou no telhado em que o arco acaba. A altura do motor é a do alto da
## parede; a água desenhada passa dela, e o anel se deita na água (`roof`: Callable (Vector3) -> altura ou NAN).
func mark(cell: Vector2i, height_m: float, ground: Callable, roof := Callable()) -> void:
	var at := Grid.to_world(cell)
	if visible and position.x == at.x and position.z == at.z:
		return
	at.y = float(ground.call(at)) + Grid.units(height_m)
	var up := Vector3.UP
	if height_m > 0.0 and roof.is_valid() and not is_nan(roof.call(at)):
		at.y = roof.call(at)
		var lean := Vector2(_slope(at, Vector3.RIGHT, roof), _slope(at, Vector3.BACK, roof))
		up = Vector3(-lean.x, 1.0, -lean.y).normalized()
		var over := 0.0 # a cumeeira ou a platibanda debaixo do aro: o anel sobe até passar por cima dela
		for k in 8:
			var rim := Vector2.from_angle(TAU * k / 8.0) * RADIUS
			var y: float = roof.call(at + Vector3(rim.x, 0, rim.y))
			if not is_nan(y):
				over = maxf(over, y - at.y - rim.dot(lean))
		at.y += over
	elif height_m <= 0.0 and Grid.hilly(): # #1128: no chão da encosta o anel se deita nela
		var tilt := Grid.tilt_at(at.x, at.z)
		up = Vector3(-tilt.x, 1.0, -tilt.z).normalized()
	basis = Basis(Quaternion(Vector3.UP, up)) * Basis.from_scale(FLAT)
	position = at + up * OVER
	visible = true


static func _slope(at: Vector3, way: Vector3, roof: Callable) -> float:
	var rise: float = (float(roof.call(at + way * PROBE)) - float(roof.call(at - way * PROBE))) / (2.0 * PROBE)
	return 0.0 if is_nan(rise) else rise
