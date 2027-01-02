extends Node3D
## #692 (ADR-0075): a camada de poderes: recebe "este efeito, deste corpo até ali" e desenha pelo dado (`Presentation`). Não decide nada do
## mundo: o que existe e quando vem da projeção `power {...}` do motor.
## Orçamento declarado: no máximo MAX_EFFECTS vivos, MAX_DRAWS desenhos e MAX_LIGHTS luzes. As peças são nós emprestados de uma reserva só
## (qualquer peça serve a qualquer efeito); apertou, o efeito novo perde as peças menos importantes (cada vaga tem a dela guardada: nenhum
## fica sem desenho) e, cheia, sai o mais longe da câmera. O do corpo do jogador nunca sai e desenha inteiro, tirando do mais longe.
## Sem efeito vivo não há processo por quadro nem nó criado.

const Grid := preload("res://Scenes/grid.gd")
const Fx := preload("res://Scenes/power/power_fx.gd")
const Kit := preload("res://Scenes/power/fx_kit.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const Room := preload("res://Scenes/power/power_room.gd")
const Eyes := preload("res://Scenes/power/kinds/eyes.gd")
const WallPanels := preload("res://Scenes/wall_panels.gd")
## Um interpretador por `kind`. Efeito novo é só dado; `kind` novo é um arquivo a mais aqui.
const NATURAL_MS := {"aura": 4000.0, "beam": 1600.0, "projectile": 900.0, "burst": 1600.0, "trail": 2000.0, "tether": 1500.0,
	"transform": 2200.0, "shield": 4000.0, "eyes": 4000.0, "ground": 6000.0, "sky": 8000.0, "portal": 4000.0, "breath": 1400.0}
const KINDS := {"aura": preload("res://Scenes/power/kinds/aura.gd"), "beam": preload("res://Scenes/power/kinds/beam.gd"),
	"projectile": preload("res://Scenes/power/kinds/projectile.gd"), "burst": preload("res://Scenes/power/kinds/burst.gd"),
	"trail": preload("res://Scenes/power/kinds/trail.gd"), "tether": preload("res://Scenes/power/kinds/tether.gd"),
	"transform": preload("res://Scenes/power/kinds/transform.gd"), "shield": preload("res://Scenes/power/kinds/shield.gd"),
	"eyes": preload("res://Scenes/power/kinds/eyes.gd"), "ground": preload("res://Scenes/power/kinds/ground.gd"),
	"sky": preload("res://Scenes/power/kinds/sky.gd"), "portal": preload("res://Scenes/power/kinds/portal.gd"),
	"breath": preload("res://Scenes/power/kinds/breath.gd")} # #1369

const MAX_EFFECTS := 64
const MAX_DRAWS := 200
const MAX_LIGHTS := 8
const MIN_PARTS := 1 ## com o orçamento apertado cada efeito ainda desenha o essencial
const FAR_U := 34.0 ## além disso (u da câmera) o efeito nasce só com as peças principais
const SHAKE_FULL_U := 8.0 ## até aqui o tremor chega inteiro; some em SHAKE_GONE_U
const SHAKE_GONE_U := 40.0
const NEAR_TIE_U := 0.5 ## dois efeitos a esta diferença de distância estão "igualmente longe": sai o golpe mais velho
const NEXT_TO_U := 1.6 ## u: o alvo a mais que isto do ponto do impacto não foi atingido
const ACROSS := ["beam", "projectile", "tether", "breath"] ## vão de um ponto a outro: o espaço deles é o das duas pontas
const UNDER_SKY := ["sky"] ## #722: é do céu da cidade: não cabe num cômodo
const WALL_FRONT := WallPanels.THICKNESS + Kit.ROOM_FADE ## u: o golpe para a isto do limite do cômodo: na frente da parede, sem que o recorte o apague
const STUB := 0.05 ## u: quem dispara colado na parede ainda tem um risco de golpe
const FLOOR_DIP := 0.5 ## u: o que se deita no piso não é cortado por ele
const FOV_BACK := 5.0 ## por segundo: a volta do campo de visão

signal sounded(fx, stage: String, at: Vector3) ## o som liga aqui: stage = charge, fire, impact, loop
signal landed(at: Vector3, strength: float) ## alguém pousou com força

const SWEEP := 14.0 ## 1/s: a ponta do feixe segurado chega à mira nova

var catalog = Presentation.new()
var ground_at := Callable() ## (Vector3) -> altura do chão ou NAN
var floor_at := Callable() ## #722: (Vector3) -> o piso do andar dele na casa aberta, ou NAN
var room_of := Callable() ## #722: (Vector3) -> {} na rua, {box, shut} dentro de casa (`power_indoors.gd`)
var walls_to := Callable() ## #722: (Vector3) -> paredes entre o ponto e quem ouve
var eye := Callable() ## () -> Vector3: onde está a câmera (tremor, som e detalhe pela distância)
var shake_cb := Callable()
var fov_cb := Callable() ## (graus)
var clock_ms := Callable() ## () -> o relógio do mundo em ms: quem tem instante marcado pelo motor (`plan`) chega por ele
var calm := false ## Opções: "Reduzir clarões": brilho mais baixo, sem clarão branco, sem tremor nem golpe de campo de visão
var calm_of := Callable() ## () -> bool: a opção de agora (vale na hora, sem reabrir o mundo)
var daylight := Callable() ## () -> 0..1: a claridade do céu (a poeira escurece à noite)
var _day := 1.0
var hold := 0.0 ## s que faltam da pausa de impacto (só o desenho espera; o motor segue)

var _live: Array = [] ## Fx vivos, do mais velho ao mais novo
var _free: Array[MeshInstance3D] = []
var _made := 0
var _lights: Array[OmniLight3D] = []
var _free_lights: Array[OmniLight3D] = []
var _next := 1
var _fov := 0.0
var _used := 0 ## peças emprestadas agora


var look := Callable() ## #1361: (de onde) -> o ponto do mundo sob a mira de quem joga, ou nulo


func _init() -> void:
	name = "PowerLayer"


func _ready() -> void: # ao entrar na cena o Godot liga o processo de quem tem `_process`
	process_priority = 10 # #1361: depois da pose do quadro e da câmera: o raio sai do olho de agora
	set_process(not _live.is_empty())


func active() -> int:
	return _live.size()


func draws() -> int:
	return _used


## Nós já criados (peças e luzes): crescem até o pico e param; nunca por efeito.
func nodes_made() -> int:
	return _made + _lights.size()


func flash_scale() -> float:
	return 0.6 if calm else 1.0


## O quanto um clarão que estoura (e não dura) aparece.
var bits := Callable() ## #1320: (ponto, para onde, cor, tamanho): os pedaços que saltam da batida (`render/shards.gd`)


func burst_scale() -> float:
	return 0.25 if calm else 1.0


## A claridade do céu agora, 0..1.
func daylight_now() -> float:
	return daylight.call() if daylight.is_valid() else 1.0


## Relida a cada quadro de quem está à vista: a opção vale também para o que já está aceso.
func read_calm() -> bool:
	if calm_of.is_valid():
		calm = calm_of.call()
	return calm


## Toca um efeito do catálogo. `spec`: actor, target (nós), from, to (Vector3), ms (duração; 0 = a do dado), loop (dura até `stop`), charge.
## `solids`: paredes que a linha dele não pode cruzar; `normal`: para onde olha a superfície em `to`; `room`: quanto dela há em volta do ponto. `plan` {start, hit} (ms de mundo): o disparo sai e bate nesses instantes do motor. Devolve o número do efeito, ou 0 se o catálogo não o
## tem (o motor pode mandar um id que o cenário não descreve) ou se a casa está cheia e ele seria o mais longe.
func play(effect_id: String, spec: Dictionary = {}) -> int:
	var data: Variant = catalog.effects.get(effect_id)
	return play_data(data, spec) if data is Dictionary else 0


func play_data(data: Dictionary, spec: Dictionary = {}) -> int:
	read_calm()
	_match_sky()
	var fx := Fx.new()
	fx.id = _next
	_next += 1
	fx.data = data
	fx.kind = KINDS[data.kind]
	fx.layer = self
	fx.actor = spec.get("actor")
	fx.target = spec.get("target")
	fx.had_actor = fx.actor != null
	fx.had_target = fx.target != null
	fx.seed_value = fposmod(fx.id * 0.61803, 1.0)
	fx.charge = float(spec.get("charge", 0.0))
	fx.from = spec.get("from", Vector3.ZERO)
	fx.to = spec.get("to", fx.from + Vector3(0, 0, 4))
	fx.aim = fx.to
	fx.memory.fixed_to = spec.has("to")
	fx.solids = spec.get("solids", [])
	fx.normal = spec.get("normal", Vector3.ZERO)
	fx.room = spec.get("room", fx.room)
	fx.mine = bool(fx.actor.get("driven")) if is_instance_valid(fx.actor) and fx.actor.get("driven") != null else false
	fx.life = INF if spec.get("loop", false) else _life_ms(data, float(spec.get("ms", 0.0))) / 1000.0 + float(fx.kind.get_script_constant_map().get("AFTER_S", 0.0))
	if spec.has("plan") and clock_ms.is_valid() and float(spec.plan.hit) > float(spec.plan.start):
		fx.plan = spec.plan
	_anchor(fx)
	_settle(fx)
	if _live.size() >= MAX_EFFECTS:
		var out = _least(fx)
		if out == fx:
			return 0
		_drop(out)
	_borrow(fx)
	_live.append(fx)
	fx.kind.step(fx, 0.0)
	set_process(true)
	var stage := "loop" if fx.life == INF else String(fx.kind.STAGE)
	if not fx.kind.HITS_AT_START:
		_announce(fx, stage, fx.from)
		return fx.id
	var at: Vector3 = fx.memory.get("at", fx.from) # o que estoura longe soa e treme lá, não em quem lançou
	if stage != "impact":
		_announce(fx, stage, at)
	impact(fx, at)
	return fx.id


func stop(id: int) -> void:
	for fx in _live:
		if fx.id == id and fx.leaving < 0.0:
			fx.leaving = 0.0


## #1452: o mesmo efeito dura mais `seconds` e passa a apontar para `target` ou para o ponto `to` (os dois nulos: para onde já apontava).
func go_on(id: int, seconds: float, target: Node3D, to: Variant) -> void:
	var fx = find(id)
	if fx == null or fx.leaving >= 0.0:
		return
	if fx.life < INF:
		fx.life = maxf(fx.life, fx.age + seconds)
	if target != null:
		fx.target = target
		fx.had_target = true
		fx.memory.fixed_to = false
	elif to != null:
		fx.target = null
		fx.memory.fixed_to = true
		fx.memory.sweep = to # vai até lá em alguns quadros, em vez de saltar
	var far: float = fx.from.distance_to(to if to != null else fx.aim) + fx.kind.BOUNDS * fx.size() + 2.0
	for node: MeshInstance3D in fx.parts:
		if node.custom_aabb.size.x < far * 2.0:
			node.custom_aabb = AABB(Vector3.ONE * -far, Vector3.ONE * far * 2.0)


func clear() -> void:
	while not _live.is_empty():
		_drop(_live[0])
	_rest()


func find(id: int):
	for fx in _live:
		if fx.id == id:
			return fx
	return null


## O escudo de quem levou o golpe ondula de onde ele veio.
func note_hit(actor: Node3D, from: Vector3) -> void:
	for fx in _live:
		if fx.actor == actor and fx.data.kind == "shield":
			fx.hit_from = from - fx.from
			fx.hit_age = 0.0


## O instante em que bate: som, tremor, campo de visão, pausa e, se o alvo tem escudo, a ondulação.
func impact(fx, at: Vector3) -> void:
	_announce(fx, "impact", at)
	if fx.target != null and is_instance_valid(fx.target) and Vector2(fx.target.position.x - at.x, fx.target.position.z - at.z).length() < NEXT_TO_U:
		note_hit(fx.target, fx.from)
	if calm:
		return
	var camera: Dictionary = fx.data.camera
	var near := 1.0 if not eye.is_valid() else 1.0 - smoothstep(SHAKE_FULL_U, SHAKE_GONE_U, (eye.call() as Vector3).distance_to(at))
	if float(camera.shake) * near > 0.01 and shake_cb.is_valid():
		shake_cb.call(float(camera.shake) * near)
	if absf(float(camera.fov) * near) > 0.05:
		_fov = float(camera.fov) * near
		_send_fov()
	hold = maxf(hold, float(camera.hitStopMs) / 1000.0 * (1.0 if near > 0.4 else 0.0))


## A vida do efeito: a do uso no motor, a do dado ou, sem nenhuma, a natural do tipo.
static func _life_ms(data: Dictionary, asked: float) -> float:
	for ms in [asked, float(data.durationMs)]:
		if ms > 0.0:
			return maxf(ms, 60.0)
	return NATURAL_MS[data.kind]


func _match_sky() -> void:
	var day := daylight_now()
	if absf(day - _day) > 0.03:
		_day = day
		for inside in [false, true]:
			Kit.material("puff", inside).set_shader_parameter("day", day)


## O baque de quem pousa: o chão treme conforme a queda e a distância.
func thump(at: Vector3, strength: float) -> void:
	landed.emit(at, strength)
	read_calm()
	var near := 1.0 if not eye.is_valid() else 1.0 - smoothstep(SHAKE_FULL_U, SHAKE_GONE_U, (eye.call() as Vector3).distance_to(at))
	if not calm and shake_cb.is_valid() and strength * near > 0.02:
		shake_cb.call(strength * near)


func _announce(fx, stage: String, at: Vector3) -> void:
	sounded.emit(fx, stage, at)


func _process(delta: float) -> void:
	var started := Time.get_ticks_usec()
	advance(delta)
	FrameCost.add("power_fx", started)


## Um quadro. Na pausa de impacto o desenho espera (o tremor e o campo de visão seguem).
func advance(delta: float) -> void:
	read_calm()
	if _fov != 0.0:
		_fov = lerpf(_fov, 0.0, 1.0 - exp(-FOV_BACK * delta))
		if absf(_fov) < 0.02:
			_fov = 0.0
		_send_fov()
	var dt := delta
	if hold > 0.0:
		dt = maxf(0.0, delta - hold)
		hold = maxf(0.0, hold - delta)
	for i in range(_live.size() - 1, -1, -1):
		var fx = _live[i]
		fx.age += dt
		if fx.leaving >= 0.0:
			fx.leaving += dt
		if fx.hit_age >= 0.0:
			fx.hit_age += dt
		if fx.had_actor and not is_instance_valid(fx.actor) and fx.life == INF and fx.leaving < 0.0:
			fx.leaving = 0.0 # quem fazia saiu da cena
		if not fx.alive():
			_drop(fx)
			continue
		if fx.memory.has("sweep"):
			fx.aim = fx.aim.lerp(fx.memory.sweep, 1.0 - exp(-SWEEP * dt))
		_anchor(fx)
		if fx.had_actor and room_of.is_valid() and _spot(fx.from) != fx.spot:
			_move_in(fx)
		if not fx.solids.is_empty() and Room.blocked(fx.from, fx.to, fx.solids):
			_drop(fx) # na hora: apagando aos poucos, cruzaria a parede nesse tempo
			continue
		fx.kind.step(fx, dt)
	if _live.is_empty() and _fov == 0.0 and hold == 0.0:
		_rest()


func _rest() -> void:
	hold = 0.0
	if _fov != 0.0:
		_fov = 0.0
		_send_fov()
	set_process(false)


func _send_fov() -> void:
	if fov_cb.is_valid():
		fov_cb.call(_fov)


## Onde o efeito nasce e aonde vai, pelos corpos (que andam) ou pelos pontos ditos.
func _anchor(fx) -> void:
	if fx.actor != null and is_instance_valid(fx.actor):
		var body: Node3D = fx.actor
		var unit := body.scale.y
		fx.tall = 1.15 * unit
		var lift: float = body.power.lift * unit if body.get("power") != null and fx.data.kind != "ground" else 0.0 # quem voa leva a aura junto; a marca fica no chão
		var at := Room.at_of(body)
		fx.feet = at + Vector3(0, lift, 0)
		fx.from = at + _socket(body, String(fx.data.get("socket", "")) if fx.data.get("socket", "") != "" else String(fx.kind.SOCKET)) if fx.kind.SOCKET != "" else fx.feet
	elif fx.age == 0.0:
		fx.feet = Vector3(fx.from.x, height_under(fx.from), fx.from.z)
	if fx.target != null and is_instance_valid(fx.target) and not fx.memory.fixed_to:
		fx.aim = Room.at_of(fx.target) + Vector3(0, 0.68 * fx.target.scale.y, 0)
	elif fx.age == 0.0 and not fx.memory.fixed_to and fx.actor != null and is_instance_valid(fx.actor):
		fx.aim = fx.from + Vector3(sin(fx.actor.rotation.y), 0, cos(fx.actor.rotation.y)) * 4.0
	_from_the_eyes(fx)
	fx.to = _this_side(fx)


## #1361: o raio dos olhos de quem joga vai ao que está sob a mira, e a cabeça o acompanha.
func _from_the_eyes(fx) -> void:
	if fx.actor == null or not is_instance_valid(fx.actor) or fx.leaving >= 0.0 or not fx.data.kind in ["eyes", "beam"]:
		return
	var socket := String(fx.data.get("socket", ""))
	if (socket if socket != "" else String(fx.kind.SOCKET)) != "eyes":
		return
	if fx.mine and look.is_valid():
		var point: Variant = look.call(fx.from)
		if point != null:
			fx.aim = point
			fx.memory.fixed_to = true
	if not (fx.target != null or fx.memory.fixed_to):
		return
	Eyes.turn(fx)
	fx.from = Room.at_of(fx.actor) + _socket(fx.actor, "eyes")


## #722: a ponta do que vai de um lugar a outro, até a parede do cômodo: o impacto fica do lado de quem golpeou, não dentro nem atrás dela.
static func _this_side(fx) -> Vector3:
	if fx.indoors.is_empty() or not fx.data.kind in ACROSS:
		return fx.aim
	var box: AABB = fx.indoors.box
	var line: Vector3 = fx.aim - fx.from
	var part := 1.0
	for axis in [Vector3.AXIS_X, Vector3.AXIS_Z]:
		if line[axis] != 0.0:
			var wall: float = box.end[axis] - WALL_FRONT if line[axis] > 0.0 else box.position[axis] + WALL_FRONT
			part = minf(part, (wall - fx.from[axis]) / line[axis])
	return fx.aim if part >= 1.0 else fx.from + line * maxf(part, minf(STUB / line.length(), 1.0))


## Ponto do corpo no mundo, relativo aos pés: o próprio ator diz onde está a mão ou o olho (a pose mexe), senão as proporções de sempre.
static func _socket(body: Node3D, socket: String) -> Vector3:
	if body.has_method("power_socket"):
		return body.power_socket(socket)
	var at: Vector3 = {"hands": Vector3(0, 0.80, 0.42), "chest": Vector3(0, 0.68, 0), "eyes": Vector3(0, 1.0, 0.13)}.get(socket, Vector3.ZERO)
	return body.basis * at


## A célula e o andar do ponto, contado do chão dali (#308: todo o lote de uma casa está no patamar dela).
static func _spot(at: Vector3) -> Vector3i:
	var cell := Room.Grid.to_cell(at)
	return Vector3i(cell.x, floori((at.y - Room.Grid.lift_of(cell)) / Room.Grid.floor_height() + 0.02), cell.y)


## #722: em que cômodo o efeito está agora. O que vai de um ponto a outro ocupa os cômodos das duas pontas; o que estoura longe, o de lá.
func _settle(fx) -> void:
	fx.spot = _spot(fx.from)
	fx.indoors = {}
	if not room_of.is_valid() or fx.data.kind in UNDER_SKY:
		return
	var away_: bool = fx.memory.fixed_to or fx.had_target
	fx.indoors = room_of.call(fx.aim if away_ and fx.kind.HITS_AT_START else fx.from)
	if away_ and fx.data.kind in ACROSS and not fx.indoors.is_empty():
		var there: Dictionary = room_of.call(fx.aim)
		if not there.is_empty() and there.house == fx.indoors.house: # a casa vizinha não é outro cômodo desta
			fx.indoors = {"box": (fx.indoors.box as AABB).merge(there.box), "shut": fx.indoors.shut, "house": there.house, "rooms": [fx.indoors.box, there.box]}
	fx.to = _this_side(fx)


## Quem anda com o efeito trocou de célula: se trocou de espaço, as peças e a luz acompanham.
func _move_in(fx) -> void:
	var before: Dictionary = fx.indoors
	_settle(fx)
	if fx.indoors.hash() != before.hash():
		_house(fx)
		_shade(fx)


## As peças do efeito no material do cômodo (ou no da rua).
func _house(fx) -> void:
	for i in fx.parts.size():
		if fx.programs[i] == "":
			continue
		var node: MeshInstance3D = fx.parts[i]
		node.material_override = Kit.material(fx.programs[i], not fx.indoors.is_empty())
		if not fx.indoors.is_empty():
			var box: AABB = fx.indoors.box
			var wall := Vector3(WallPanels.THICKNESS, 0, WallPanels.THICKNESS) # a vista corta a parede baixa: sem isto ele aparecia por cima dela
			node.set_instance_shader_parameter("room_lo", box.position + wall - Vector3(0, FLOOR_DIP, 0))
			node.set_instance_shader_parameter("room_hi", box.end - wall)


## Da casa fechada nenhuma luz sai para a rua; na aberta, ela fica no cômodo (`PowerFx._light_indoors`).
func _shade(fx) -> void:
	if not fx.indoors.is_empty() and fx.indoors.shut:
		_put_out(fx)


func height_under(at: Vector3) -> float:
	if floor_at.is_valid():
		var storey: float = floor_at.call(at)
		if not is_nan(storey):
			return storey
	if ground_at.is_valid():
		var y: Variant = ground_at.call(at)
		if y is float and not is_nan(y):
			return y
	return Grid.lift_at(at.x, at.z)


func _borrow(fx) -> void:
	var wanted: Array = fx.kind.parts(fx)
	var share := int(ceil(float(MAX_DRAWS) / MAX_EFFECTS)) # o que cabe a cada um com a casa cheia
	var count := wanted.size()
	if fx.mine:
		_make_room(count)
	elif away(fx) > FAR_U:
		count = mini(count, 2)
	if not fx.mine and MAX_DRAWS - _used < MAX_DRAWS / 3: # enchendo: só o essencial de cada um
		count = mini(count, share)
	count = clampi(count, MIN_PARTS, maxi(_room(), MIN_PARTS))
	var box: float = fx.kind.BOUNDS * fx.size() + fx.from.distance_to(fx.to) + 2.0 # o programa move os vértices: a caixa é dita aqui
	for i in count:
		var spec: Array = wanted[i] # [programa, malha, material próprio?]
		var node: MeshInstance3D = _free.pop_back() if not _free.is_empty() else _make()
		node.mesh = Kit.mesh(spec[1])
		node.material_override = spec[2] if spec.size() > 2 else Kit.material(spec[0])
		node.basis = Basis()
		node.position = fx.from
		node.custom_aabb = AABB(Vector3.ONE * -box, Vector3.ONE * box * 2.0)
		node.visible = true
		var hue := _paint(fx)
		node.set_instance_shader_parameter("c0", hue[0])
		node.set_instance_shader_parameter("c1", hue[1])
		node.set_instance_shader_parameter("c2", hue[2])
		node.set_instance_shader_parameter("misc", Vector4(fx.width(), float(fx.data.noise), fx.seed_value, fx.size()))
		node.set_instance_shader_parameter("p1", Vector4.ZERO)
		fx.parts.append(node)
		fx.programs.append(spec[0] if spec.size() <= 2 else "")
	if not fx.indoors.is_empty():
		_house(fx)
	_used += count
	if fx.mine and float(fx.data.light) > 0.0 and _free_lights.is_empty() and _lights.size() >= MAX_LIGHTS:
		_free_light()
	if float(fx.data.light) > 0.0 and (not _free_lights.is_empty() or _lights.size() < MAX_LIGHTS):
		fx.light = _free_lights.pop_back() if not _free_lights.is_empty() else _make_light()
		fx.light.light_color = fx.color(0).lerp(Color.WHITE, 0.15)
		fx.light.light_energy = 0.0
		fx.light.visible = true
		_shade(fx)


static func _paint(fx) -> Array:
	return [fx.data.colors[0], fx.data.colors[1], fx.data.colors[2]]


func _make() -> MeshInstance3D:
	var node := MeshInstance3D.new()
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.gi_mode = GeometryInstance3D.GI_MODE_DISABLED
	add_child(node)
	_made += 1
	return node


func _make_light() -> OmniLight3D:
	var lamp := OmniLight3D.new()
	lamp.shadow_enabled = false
	lamp.omni_attenuation = 1.3
	lamp.light_specular = 0.4
	add_child(lamp)
	_lights.append(lamp)
	return lamp


func _drop(fx) -> void:
	_live.erase(fx)
	for node in fx.parts:
		node.visible = false
		_free.append(node)
	_used -= fx.parts.size()
	fx.parts.clear()
	_put_out(fx)
	if fx.kind.has_method("done"):
		fx.kind.done(fx)


func _put_out(fx) -> void:
	if fx.light != null:
		fx.light.visible = false
		_free_lights.append(fx.light)
		fx.light = null


## Quantas peças o próximo efeito pode pegar: uma fica guardada para cada vaga que ainda sobra depois dele.
func _room() -> int:
	return MAX_DRAWS - _used - maxi(MAX_EFFECTS - _live.size() - 1, 0) * MIN_PARTS


## A distância da câmera à ponta mais perto do efeito (0 sem câmera ligada).
func away(fx) -> float:
	if not eye.is_valid():
		return 0.0
	var from: Vector3 = eye.call()
	return minf(from.distance_to(fx.from), from.distance_to(fx.to))


## O efeito do jogador desenha inteiro: os mais longe largam o que não é essencial até caber.
func _make_room(count: int) -> void:
	if _room() >= count:
		return
	var others: Array = _live.filter(func(fx) -> bool: return not fx.mine and fx.parts.size() > MIN_PARTS)
	var gap := {}
	for fx in others:
		gap[fx] = away(fx)
	others.sort_custom(func(a, b) -> bool: return gap[a] > gap[b])
	for fx in others:
		while fx.parts.size() > MIN_PARTS and _room() < count:
			var node: MeshInstance3D = fx.parts.pop_back()
			node.visible = false
			_free.append(node)
			_used -= 1


func _free_light() -> void:
	var far = null
	for fx in _live:
		if fx.light != null and not fx.mine and (far == null or away(fx) > away(far)):
			far = fx
	if far != null:
		_put_out(far)


## Quem dá a vez quando lota: o mais longe da câmera, contando o que chega (`fresh`); empatados, o golpe mais velho antes de um que dura
## (aura, escudo). O do jogador só entra na conta se não há outro.
func _least(fresh):
	var pool: Array = _live.filter(func(fx) -> bool: return not fx.mine)
	if pool.is_empty():
		if not fresh.mine:
			return fresh
		pool = _live
	var gap := {}
	var far := 0.0
	for fx in pool:
		gap[fx] = away(fx)
		far = maxf(far, gap[fx])
	if not fresh.mine and away(fresh) > far + NEAR_TIE_U:
		return fresh
	pool = pool.filter(func(fx) -> bool: return gap[fx] >= far - NEAR_TIE_U)
	for fx in pool:
		if fx.life < INF:
			return fx
	return pool[0]
