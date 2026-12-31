extends Node
## #1361: quem alguém leva nos braços (`heldBy` do motor): deitado no colo, de lado, com um braço nas costas e o outro sob os joelhos. Vai com quem o leva, na rua e em casa, e sobe do
## chão no gesto de erguer. Só nasce com o primeiro; sem ninguém no colo não faz nada por quadro.

const UP_S := 0.55 ## do chão ao colo, e de volta
const WAIT_S := 0.3 ## o tempo de se abaixar até ela
const BACK := 0.85 ## o quanto se deita (rad)
const AHEAD := 0.30 ## do corpo de quem leva ao centro do colo, e a altura dele (partes do boneco)
const HIGH := 0.64 ## na cintura: mais alto, ela tapa o rosto de quem a leva

var actor_of := Callable() ## (id) -> o boneco, na rua ou em casa
var held := {} ## id -> {by, weight, wait, from: Transform3D, off}


static func attach(app) -> void:
	var told := func(id: int, by: int) -> void: _tell(app, id, by)
	app.world_view.npcs.arms_told = told
	if app.stage != null:
		app.stage.interior_view.arms_told = told


static func _tell(app, id: int, by: int) -> void:
	var people = app.world_view.get_node_or_null("CarriedPeople")
	if people == null:
		if by < 0:
			return
		people = new()
		people.name = "CarriedPeople"
		people.process_priority = 100 # depois dos bonecos e da câmera
		people.actor_of = func(id: int) -> Variant: return _seen(app, id)
		app.world_view.add_child(people)
	people.tell(id, by)


## O boneco que está à vista: dentro da casa aberta, quem desceu do colo é o da casa, e o da rua da mesma pessoa está escondido.
static func _seen(app, id: int) -> Variant:
	var indoors = app.stage.interior_view.occupant_nodes.get(id) if app.stage != null else null
	return indoors if is_instance_valid(indoors) and indoors.visible else app._actor_by_id(id)


func tell(id: int, by: int) -> void:
	var now: Variant = held.get(id)
	if by >= 0 and (now == null or now.off):
		var actor = actor_of.call(id)
		held[id] = {"by": by, "weight": now.weight if now != null else 0.0, "wait": WAIT_S, "from": actor.global_transform if actor != null else Transform3D.IDENTITY, "off": false}
	elif by >= 0 and now.by != by: # de um colo para o outro
		var before = actor_of.call(now.by)
		if before != null:
			before.carries = false
		now.by = by
	elif by < 0 and now != null and not now.off:
		now.off = true
		now.wait = 0.0
	set_process(not held.is_empty())


func _process(dt: float) -> void:
	for id: int in held.keys():
		var state: Dictionary = held[id]
		var body = actor_of.call(id)
		var bearer = actor_of.call(state.by)
		if state.wait > 0.0:
			state.wait -= dt
		else:
			state.weight = move_toward(state.weight, 0.0 if state.off else 1.0, dt / UP_S)
		if bearer != null:
			bearer.carries = not state.off and state.weight > 0.0
		if body == null:
			if state.off:
				held.erase(id)
			continue
		if state.off and (state.weight <= 0.0 or bearer == null):
			body.leave_seat()
			held.erase(id)
			continue
		if bearer == null:
			continue
		body.sit_in(body.position, body.rotation.y, body.rotation.x)
		if body.veil != null and bearer.veil == null: # vai com quem a leva, por mais que ele ande num quadro: não some para voltar adiante
			body.veil.drop(body)
		var lap := lap_of(bearer, body)
		if state.off: # pousa ao lado dos pés de quem a levava
			var foot: Vector3 = bearer.global_transform * Vector3(0, 0, 0.45)
			state.from = Transform3D(lap.basis.orthonormalized().rotated(lap.basis.x.normalized(), BACK).scaled(body.scale), foot)
		body.global_transform = state.from.interpolate_with(lap, smoothstep(0.0, 1.0, state.weight))
	if held.is_empty():
		set_process(false)


## Onde o corpo fica no colo: de través, a cabeça do lado esquerdo, deitado para trás sobre o quadril.
static func lap_of(bearer: Node3D, body: Node3D) -> Transform3D:
	var stand := bearer.global_transform.basis.orthonormalized()
	var basis := (stand * Basis(Vector3.UP, -PI / 2.0) * Basis(Vector3.RIGHT, -BACK)).scaled(body.scale)
	var spot: Vector3 = bearer.global_transform * Vector3(0, HIGH * float(bearer.hip_y) / 0.5, AHEAD)
	return Transform3D(basis, spot - basis * Vector3(0, float(body.shin) + 0.1, 0))


func _exit_tree() -> void:
	held.clear()
