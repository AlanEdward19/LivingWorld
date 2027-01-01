extends RefCounted
## #182: o corpo de quem joga na escada: entra andando, segue a linha do lance e para onde a tecla parar. O andar é do motor: no patamar (ou no
## primeiro degrau, descendo) pede-se a interação `stairs` de sempre, uma vez, e o corpo só sai depois da resposta.

const SPEED := 0.45 ## do passo no plano
const FASTEST := 2.4 ## células/s: nem quem corre muito sobe um lance num quadro
const AUTO := 1.5 ## a tecla E leva o corpo pelos degraus um pouco mais depressa
const FACE := 0.35 ## quanto o rumo tem de apontar para a escada para entrar nela
const STRAIGHT := 0.85 ## de frente assim, entra um passo antes: rente à parede o corpo não chega à borda
const BACK := -0.45 ## contra o rumo mais que isto: volta
const EASE := 3.5 ## 1/s: a câmera vem atrás da linha com folga, sem colar nela; com a tecla E não gira sozinha
const WAIT_S := 1.5 ## depois de uma recusa do motor
const SLACK_S := 1.4 ## quanto se espera o motor sair da célula antes de soltar o corpo

var plan = null ## o lance (`stair_plan.gd`); nulo fora da escada
var at := 0.0
var way := 1
var floor_now := 0 ## o andar que o motor diz
var auto := 0 ## a tecla E: +1 sobe, -1 desce, sem segurar nada
var asking := false
var asked := 0 ## quantas vezes se pediu para trocar de andar, desde que entrou
var turned := 0.0 ## quanto a câmera gira neste quadro (radianos no plano, x para z)
var moved := 0.0
var keys := Vector2.ZERO ## a tecla segurada, quando a câmera gira sozinha (3ª pessoa): é ela, e não o rumo da câmera, que diz subir ou voltar
var _key := Vector2.ZERO ## a tecla com que se entrou
var _key_way := 1
var _from := Vector2.INF ## de onde o corpo entrou: some aos poucos na linha
var _rest := 0.0
var _slack := 0.0


func active() -> bool:
	return plan != null


func leave() -> void:
	plan = null
	auto = 0
	asking = false
	turned = 0.0
	moved = 0.0


## Entra na escada? `plans` são as da casa; `pos` e `direction` em células; `level` é o andar do motor.
func enter(plans: Array, pos: Vector2, direction: Vector2, level: int) -> bool:
	if active() or plans.is_empty() or direction == Vector2.ZERO:
		return false
	var up = null
	var down = null
	for entry in plans:
		if entry.level == level:
			up = entry
		elif entry.level == level - 1:
			down = entry
	var any = up if up != null else down
	if any == null:
		return false
	var side := Vector2(any.side if any == up else any.side_up)
	var local: Vector2 = pos - Vector2(any.cell) - Vector2(0.5, 0.5)
	var deep := 0.5 - local.dot(side) # quanto já passou da borda
	var across := local.dot(side.orthogonal()) * -1.0 # para o lado do primeiro degrau
	var inside := absf(local.x) < 0.5 and absf(local.y) < 0.5
	var facing := direction.dot(-side)
	if not inside and (deep < (-0.45 if facing > STRAIGHT else -0.16) or deep > 0.5 or absf(across) > 0.5):
		return false
	if facing < FACE and not (inside and deep > 0.3):
		return false
	var aim := across + direction.dot(side.orthogonal()) * -0.3
	plan = up if down == null or up != null and aim >= 0.0 else down
	way = 1 if plan == up else -1
	if inside and deep > 0.3 and facing < -0.2: # já estava na escada e quer sair dela
		way = -way
	floor_now = level
	var edges := [0.0, plan.foot_at] if plan == up else [plan.land_at, plan.length()]
	at = plan.nearest(pos, edges[0], edges[1])
	_from = pos
	_start()
	return true


## O motor trocou de andar com o corpo parado na escada (a tecla E): o corpo sobe ou desce os degraus até lá.
func ride(plans: Array, pos: Vector2, from: int, to: int) -> bool:
	if active():
		return false
	for entry in plans:
		if absi(to - from) == 1 and entry.level == mini(from, to) and Rect2(Vector2(entry.cell), Vector2.ONE).grow(0.1).has_point(pos):
			plan = entry
			way = 1 if to > from else -1
			at = plan.foot_at if way > 0 else plan.land_at
			floor_now = to
			_from = pos
			_start()
			auto = way
			return true
	return false


func _start() -> void:
	asking = false
	asked = 0
	_rest = 0.0
	_slack = 0.0
	auto = 0
	_key = Vector2.ZERO


## O andar que o motor diz agora.
func heard(level: int) -> void:
	if not active() or level == floor_now:
		return
	if level != plan.level and level != plan.level + 1:
		leave()
		return
	floor_now = level
	if not asking and absf(at - (plan.land_at if level > plan.level else plan.foot_at)) > 0.05: # foi a tecla E, no meio do lance
		auto = 1 if level > plan.level else -1


func refused() -> void:
	asking = false
	_rest = WAIT_S


## Um quadro. `speed` em células/s. Devolve "up" ou "down" quando é hora de pedir a troca de andar; senão "".
func advance(direction: Vector2, speed: float, delta: float, engine_out := true) -> String:
	turned = 0.0
	moved = 0.0
	_rest = maxf(0.0, _rest - delta)
	if not active():
		return ""
	var line: Vector2 = plan.heading(at)
	var go := auto != 0 or direction != Vector2.ZERO and speed > 0.0
	if auto != 0:
		way = auto
	elif go and keys != Vector2.ZERO:
		if _key == Vector2.ZERO:
			_key = keys.normalized()
			_key_way = way if direction.dot(line * way) >= BACK else -way
		var same := keys.normalized().dot(_key)
		if absf(same) > 0.3:
			way = _key_way if same > 0.0 else -_key_way
	elif go and direction.dot(line * way) < BACK:
		way = -way
	if not go:
		return ""
	var high: int = plan.level + 1
	var step := speed * SPEED * (AUTO if auto != 0 else 1.0) * delta
	var goal := at + step * way
	var ask := ""
	if way > 0 and floor_now < high and goal >= plan.land_at:
		goal = plan.land_at
		ask = "up"
	elif way < 0 and floor_now == high and goal <= plan.foot_at:
		goal = plan.foot_at
		ask = "down"
	if auto != 0 and (way > 0 and goal >= plan.land_at or way < 0 and goal <= plan.foot_at):
		auto = 0
	goal = clampf(goal, 0.0, plan.length())
	moved = absf(goal - at)
	at = goal
	if direction != Vector2.ZERO:
		var off := direction.angle_to(plan.heading(at) * way)
		if absf(off) < 2.0:
			turned = off * (1.0 - exp(-EASE * delta))
	if ask != "":
		if asking or _rest > 0.0 or engine_out: # o motor ainda não chegou à célula da escada: a recusa seria certa
			return ""
		asking = true
		asked += 1
		return ask
	if at <= 0.0 or at >= plan.length():
		_slack += delta
		if engine_out or _slack > SLACK_S:
			leave()
	else:
		_slack = 0.0
	return ""


## Onde o corpo está (células) e a que altura do piso do térreo (unidades).
func place(delta: float) -> Vector3:
	var on: Vector3 = plan.spot(at)
	if _from != Vector2.INF:
		var gap := _from - Vector2(on.x, on.z)
		gap *= exp(-9.0 * delta)
		_from = Vector2(on.x, on.z) + gap
		if gap.length() < 0.004:
			_from = Vector2.INF
		else:
			on.x = _from.x
			on.z = _from.y
	on.y += plan.level * plan.tall
	return on


## Para onde o corpo do motor anda enquanto isto: para dentro da célula, e no fim para fora dela. ZERO = fica.
func lead(server: Vector2) -> Vector2:
	if server == Vector2.INF or not active():
		return Vector2.ZERO
	var inside: bool = Vector2i(floori(server.x), floori(server.y)) == plan.cell
	var middle := Vector2(plan.cell) + Vector2(0.5, 0.5)
	var leaving: bool = way > 0 and floor_now > plan.level and at >= plan.land_at or way < 0 and floor_now == plan.level and at <= plan.foot_at
	if leaving:
		var side := Vector2(plan.side_up if way > 0 else plan.side)
		return side if inside or (server - middle).dot(side) < 0.6 else Vector2.ZERO
	return Vector2.ZERO if inside else (middle - server).normalized()


func engine_out(server: Vector2) -> bool:
	return server == Vector2.INF or not active() or Vector2i(floori(server.x), floori(server.y)) != plan.cell
