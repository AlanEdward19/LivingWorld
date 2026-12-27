extends RefCounted
## #1192: a peça que sai da mão de quem é lançado (a ferramenta, o recipiente): voa com o corpo, quica, para no chão e volta à mão quando ele se levanta.
## Só desenho: no motor ela nunca deixou de ser dele.

const SPIN := 7.0 ## rad/s por u/s do impulso, no máximo SPIN_MAX
const SPIN_MAX := 14.0
const BOUNCE := 0.3
const LOW_U := 0.03

var source: Node3D ## a peça de verdade, escondida enquanto a cópia voa
var node: Node3D
var speed := Vector3.ZERO
var spin := Vector3.ZERO
var resting := false
var _half := 0.05


func _init(from: Node3D, parent: Node3D, way: Vector3, speed_u: float) -> void:
	source = from
	node = from.duplicate(0)
	parent.add_child(node)
	node.global_transform = from.global_transform
	node.reset_physics_interpolation()
	source.visible = false
	speed = way * speed_u * 0.8 + Vector3(0, speed_u * 0.35, 0)
	spin = Vector3(way.z, 0.4, -way.x) * minf(speed_u * SPIN, SPIN_MAX)


func step(dt: float, gravity: float, ground_of: Callable, solids: Array[AABB]) -> void:
	if resting:
		return
	dt = minf(dt, 1.0 / 30.0)
	speed.y -= gravity * dt
	var from := node.global_position
	var to := from + speed * dt
	for box in solids:
		if box.has_point(to) and not box.has_point(from):
			speed = Vector3(-speed.x * BOUNCE, speed.y, -speed.z * BOUNCE)
			to = from
			break
	var angle := spin.length() * dt
	if angle > 0.0001:
		node.global_basis = Basis(spin.normalized(), angle) * node.global_basis
	var floor_y: float = ground_of.call(to) + LOW_U
	if to.y < floor_y:
		to.y = floor_y
		speed = Vector3(speed.x * 0.55, -speed.y * BOUNCE, speed.z * 0.55)
		spin *= 0.5
		if speed.length() < 0.35:
			resting = true
			_lay()
	node.global_position = to


## Parada, a peça deita: o lado mais comprido dela fica no plano do chão.
func _lay() -> void:
	var basis := node.global_basis
	var up := basis.y.normalized()
	var flat := Vector3(up.x, 0.0, up.z)
	if flat.length() < 0.05:
		flat = Vector3(1, 0, 0)
	node.global_basis = Basis(Quaternion(up, flat.normalized())) * basis


func back() -> void:
	if is_instance_valid(source):
		source.visible = true
	if is_instance_valid(node):
		node.queue_free()
