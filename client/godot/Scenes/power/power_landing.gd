extends MeshInstance3D
## #1019: o anel no chão que mostra onde o corpo do jogador vai pousar, enquanto ele salta, balança ou cai. O lugar é o do motor (`air.toCell`,
## chão seco e com saída). Um nó e um desenho, criado no primeiro salto e escondido fora dele; sem `_process`.

const Grid := preload("res://Scenes/grid.gd")
const RADIUS := 0.36 ## u: cabe dentro da célula
const WIDTH := 0.05
const OVER := 0.05 ## acima do chão, para não brigar com ele


func _init() -> void:
	name = "PowerLanding"
	visible = false
	var torus := TorusMesh.new()
	torus.outer_radius = RADIUS
	torus.inner_radius = RADIUS - WIDTH
	mesh = torus
	scale = Vector3(1.0, 0.2, 1.0)
	var material := StandardMaterial3D.new()
	material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	material.albedo_color = Color(0.85, 0.95, 1.0, 0.7)
	material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	material_override = material
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF


## No meio da célula, no chão desenhado (`ground`: Callable (Vector3) -> altura) ou no telhado em que o arco acaba.
func mark(cell: Vector2i, height_m: float, ground: Callable) -> void:
	var at := Grid.to_world(cell)
	if visible and position.x == at.x and position.z == at.z:
		return
	at.y = float(ground.call(at)) + Grid.units(height_m) + OVER
	position = at
	visible = true
