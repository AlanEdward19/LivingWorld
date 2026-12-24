extends RefCounted
## #692: um efeito vivo: o dado dele, de quem sai, até onde vai e as peças que tomou emprestadas da camada (`PowerLayer`). Quem sabe
## desenhar é o interpretador do `kind` (`kinds/<kind>.gd`): `parts(fx)` diz as peças, por ordem de importância; `step(fx)` as move.

const Grid := preload("res://Scenes/grid.gd")

const FADE_IN := 0.14
const FADE_OUT := 0.32
const LIGHT_BACK_M := 1.0 ## m: perto da parede a luz recua do efeito até isto, para alcançar mais do cômodo; além disso não pareceria vir dele
const FLOOR_GAP := 0.05 ## u: a luz não encosta no piso nem no forro
const CALM_LIGHT := 0.95 ## com "Reduzir clarões" a luz na rua não passa do que uma aura acende

var id := 0
var data: Dictionary
var kind: GDScript
var layer: Node3D
var actor: Node3D = null ## o corpo de quem sai (pode sumir a qualquer hora)
var had_actor := false
var target: Node3D = null
var had_target := false ## apontava para um corpo
var from := Vector3.ZERO ## a boca do efeito (a mão, o peito, a cabeça)
var feet := Vector3.ZERO ## o chão sob quem faz
var to := Vector3.ZERO
var aim := Vector3.ZERO ## a ponta como foi pedida; dentro de casa `to` para na parede
var normal := Vector3.ZERO ## para onde olha a superfície em que bate (a teia deita nela); zero = não dita
var room := Vector4(9, 9, 9, 9) ## u de superfície à esquerda, à direita, acima e abaixo de `to`
var tall := 1.15 ## altura do corpo (u)
var age := 0.0
var life := 1.0 ## s; INF = dura até `stop`
var leaving := -1.0 ## s desde que começou a sumir (−1 = ainda não)
var seed_value := 0.0
var charge := 0.0 ## 0..1, do `power.charge` do motor
var parts: Array[MeshInstance3D] = []
var light: OmniLight3D = null
var landed := false ## já bateu (projétil, feixe)
var hit_from := Vector3.ZERO ## escudo: de onde veio o último golpe
var hit_age := -1.0
var mine := false ## sai do corpo do jogador: nunca perde a vez
var plan: Dictionary = {} ## {start, hit} em ms de mundo: quando o motor diz que sai e que bate
var solids: Array = [] ## paredes que ele não pode cruzar (o fio): cruzou, some antes de ser desenhado
var indoors: Dictionary = {} ## #722: {box, shut, house, rooms}: o cômodo (ou o prédio fechado) em que ele está; {} na rua
var spot := Vector3i.MAX ## célula e andar em que `indoors` foi perguntado
var programs: Array = [] ## o programa de cada peça; "" = material só dele
var walls := 0 ## paredes entre ele e quem ouve
var memory: Dictionary = {} ## o que o interpretador guarda entre quadros


func size() -> float:
	return float(data.scale)


func width() -> float:
	return Grid.units(float(data.width))


func progress() -> float:
	return clampf(age / life, 0.0, 1.0) if life < INF else 0.0


## 0..1: aparece rápido, some devagar.
func presence() -> float:
	var on := smoothstep(0.0, FADE_IN, age)
	if leaving >= 0.0:
		return on * (1.0 - smoothstep(0.0, FADE_OUT, leaving))
	return on * (smoothstep(0.0, minf(FADE_OUT, life * 0.4), life - age) if life < INF else 1.0)


## 0..1 do caminho até bater: pelo relógio do mundo quando o motor marcou o instante, senão em `seconds` do próprio efeito.
func flown(seconds: float) -> float:
	if plan.is_empty():
		return clampf(age / maxf(seconds, 0.02), 0.0, 1.0)
	return clampf((float(layer.clock_ms.call()) - plan.start) / (plan.hit - plan.start), 0.0, 1.0)


func alive() -> bool:
	return leaving < FADE_OUT and age < life


func color(i: int) -> Color:
	return data.colors[i]


func put(i: int, at: Vector3) -> void:
	if i < parts.size():
		parts[i].position = at


func p0(i: int, value: Vector4) -> void:
	if i < parts.size():
		parts[i].set_instance_shader_parameter("p0", value)


func p1(i: int, value: Vector4) -> void:
	if i < parts.size():
		parts[i].set_instance_shader_parameter("p1", value)


## Largura própria da peça (u); `turn` gira os sorteios (outra leva de fagulhas).
func wide(i: int, value: float, turn: float = 0.0) -> void:
	if i < parts.size():
		parts[i].set_instance_shader_parameter("misc", Vector4(value, float(data.noise), fposmod(seed_value + turn, 1.0), size()))


## O relógio da peça: progresso próprio (`k`) e presença, no brilho do efeito.
func clock(i: int, k: float, on: float, bright: float = 1.0) -> void:
	if i < parts.size():
		parts[i].visible = on > 0.004
		parts[i].set_instance_shader_parameter("fx", Vector4(age, k, on, bright * float(data.intensity) * layer.flash_scale()))


## #722: o cômodo em que a luz está (o que passa por uma porta tem dois): o mais perto do ponto.
func _lit_room(at: Vector3) -> AABB:
	var best: AABB = indoors.box
	var gap := INF
	for room_box: AABB in indoors.get("rooms", []):
		var off := at.distance_squared_to(at.clamp(room_box.position, room_box.end))
		if off < gap:
			gap = off
			best = room_box
	return best


## #722: dentro de casa a luz não tem sombra (uma só custava 5% do quadro): alcança até a parede mais próxima e, perto de uma, recua para o
## meio do cômodo, o que aumenta o alcance. O piso e o forro não a limitam (chegaria ao chão valendo zero): os andares de cima não são desenhados.
func _light_indoors(at: Vector3, reach: float) -> void:
	var box := _lit_room(at)
	var half := box.size * 0.5
	var spot_ := at.clamp(box.position, box.end)
	var near := (spot_ - box.position).min(box.end - spot_)
	var r := room_reach(near.x, near.z, Grid.units(LIGHT_BACK_M), minf(reach, minf(half.x, half.z)))
	light.position = spot_.clamp(box.position + Vector3(r, FLOOR_GAP, r), box.end - Vector3(r, FLOOR_GAP, r))
	light.omni_range = r


## Até onde a luz alcança sem tocar parede: `a` e `b` são as distâncias às paredes dos dois eixos, `back` o quanto ela pode recuar no total.
static func room_reach(a: float, b: float, back: float, want: float) -> float:
	var near := minf(a, b)
	var far := maxf(a, b)
	var r := near + back # recua só da mais próxima
	if r > far: # das duas, na diagonal
		r = (near + far + sqrt(2.0 * back * back - (far - near) * (far - near))) * 0.5
	return minf(r, want)


func show_light(at: Vector3, energy: float, reach: float) -> void:
	if light == null:
		return
	if indoors.is_empty():
		light.position = at
		light.omni_range = reach
	else:
		_light_indoors(at, reach)
	var lit: float = energy * float(data.light) * layer.flash_scale()
	light.light_energy = minf(lit, CALM_LIGHT) if layer.calm else lit
