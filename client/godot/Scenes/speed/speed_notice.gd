extends Node3D
## #1361: o corpo de quem viu passar quem corre, pela reação que o motor projetou (`notice`): o susto o joga um passo atrás, com o medo ele ergue os braços, quem se admira
## acena, e todos acompanham com a cabeça; depois comenta com quem está ao lado. Se o vento o pegou, o chapéu voa, cai e volta para a cabeça.
## Só desenho: quem reage, e como, é o motor quem diz. O nó só existe enquanto há reação a mostrar.

const Clock := preload("res://Scenes/speed/speed_clock.gd")

const LOOK_S := 2.4 ## acompanha com a cabeça
const TALK_AT := 1.3 ## s: o comentário vem depois do espanto
const AIR_S := 0.9 ## o chapéu no ar
const DOWN_S := 2.6 ## e no chão, até ele o pegar
const HATS := 6 ## chapéus fora da cabeça ao mesmo tempo
const FELT := {"startle": "recoil", "fear": "block"}

var now := 0.0 ## s de mundo
var _hats: Array[Dictionary] = []
var _later: Array[Dictionary] = [] ## {actor, at}: quem ainda vai comentar


## O motor disse que esta pessoa reagiu. A mesma reação chega em vários avisos: vale a primeira.
static func tell(world: Node, actor, notice: Dictionary) -> void:
	var at := float(notice.get("atMs", 0))
	if at == actor.noticed_at:
		return
	actor.noticed_at = at
	if actor.is_self or actor.driven or not actor.is_visible_in_tree():
		return
	actor.glance(Vector3(float(notice.get("x", 0)), actor.position.y + 0.9, float(notice.get("y", 0))), LOOK_S)
	var kind := String(notice.get("kind", "look"))
	if FELT.has(kind):
		actor.play_defense(FELT[kind])
	elif kind == "awe" and int(at / 1000.0 + actor.npc_id) % 3 == 0: # um em cada três aponta: todos juntos era coreografia
		actor.play_gesture("call", 1.1)
	var gust: bool = bool(notice.get("gust", false)) and actor._hat != null and actor._hat.visible
	if gust or bool(notice.get("talks", false)):
		var mine = of(world)
		if gust:
			mine.blow(actor, Vector3(float(notice.get("x", 0)), 0.0, float(notice.get("y", 0))))
		if bool(notice.get("talks", false)):
			mine._later.append({"actor": actor, "at": mine.now + TALK_AT})


static func of(world: Node) -> Node3D:
	var found := world.get_node_or_null("SpeedNotice")
	if found == null:
		found = load("res://Scenes/speed/speed_notice.gd").new()
		found.name = "SpeedNotice"
		world.add_child(found)
	return found


## O chapéu sai para longe do caminho, numa volta no ar, e assenta no chão.
func blow(actor, from: Vector3) -> void:
	if _hats.size() >= HATS or _hats.any(func(one: Dictionary) -> bool: return one.actor == actor):
		return
	var worn: MeshInstance3D = actor._hat
	var flying := MeshInstance3D.new()
	flying.mesh = worn.mesh
	flying.material_override = worn.material_override
	flying.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(flying)
	flying.global_transform = worn.global_transform
	var away: Vector3 = actor.global_position - from
	away.y = 0.0
	away = away.normalized() if away.length() > 0.05 else Vector3(sin(actor.npc_id), 0.0, cos(actor.npc_id))
	_hats.append({"actor": actor, "node": flying, "from": flying.global_transform, "to": actor.global_position + away * (0.9 + 0.2 * (actor.npc_id % 4)), "at": now})
	actor.hat_away(true)


func _process(delta: float) -> void:
	step(delta * Clock.rate())


func step(dt: float) -> void:
	now += dt
	for i in range(_later.size() - 1, -1, -1):
		if now >= _later[i].at:
			var actor = _later[i].actor
			_later.remove_at(i)
			if is_instance_valid(actor) and actor.gesture_playing() == "":
				actor.play_gesture("talk", 1.6)
	for i in range(_hats.size() - 1, -1, -1):
		var one := _hats[i]
		var t: float = now - one.at
		if not is_instance_valid(one.actor) or t >= AIR_S + DOWN_S:
			_land(one)
			_hats.remove_at(i)
			continue
		one.node.global_transform = place(one.from, one.to, t)
	if _hats.is_empty() and _later.is_empty():
		queue_free()


## Onde está o chapéu `t` s depois de voar: sobe um palmo, gira e assenta de lado no chão (`to`), já parado no fim do voo.
static func place(from: Transform3D, to: Vector3, t: float) -> Transform3D:
	var f := clampf(t / AIR_S, 0.0, 1.0)
	var at := from.origin.lerp(to, 1.0 - (1.0 - f) * (1.0 - f))
	at.y = lerpf(from.origin.y, to.y + 0.03, f * f) + 0.9 * f * (1.0 - f)
	return Transform3D(Basis(Vector3.UP, f * 5.0) * Basis(Vector3.RIGHT, sin(f * PI) * 1.4) * from.basis, at)


static func _land(one: Dictionary) -> void:
	if is_instance_valid(one.node):
		one.node.queue_free()
	if is_instance_valid(one.actor):
		one.actor.hat_away(false)


func _exit_tree() -> void:
	for one in _hats:
		_land(one)
	_hats.clear()
