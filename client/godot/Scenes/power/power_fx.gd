extends RefCounted
## #692: um efeito vivo: o dado dele, de quem sai, até onde vai e as peças que tomou emprestadas da camada (`PowerLayer`). Quem sabe
## desenhar é o interpretador do `kind` (`kinds/<kind>.gd`): `parts(fx)` diz as peças, por ordem de importância; `step(fx)` as move.

const Grid := preload("res://Scenes/grid.gd")

const FADE_IN := 0.14
const FADE_OUT := 0.32
const LIGHT_GAP := 0.25 ## u: a luz fica a isto do limite do cômodo, na frente da parede (`WallPanels.THICKNESS`) e não dentro dela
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
var indoors: Dictionary = {} ## #722: {box, shut}: o cômodo (ou o prédio fechado) em que ele está; {} na rua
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


## #722: a luz fica do lado de cá da parede e abaixo do topo dela, mesmo quando o golpe segue para fora do cômodo.
func _in_room(at: Vector3) -> Vector3:
	var box: AABB = indoors.box
	var gap := Vector3(LIGHT_GAP, LIGHT_GAP, LIGHT_GAP).min(box.size * 0.5)
	return at.clamp(box.position + Vector3(gap.x, 0.05, gap.z), box.end - gap)


func show_light(at: Vector3, energy: float, reach: float) -> void:
	if light == null:
		return
	light.position = at if indoors.is_empty() else _in_room(at)
	var lit: float = energy * float(data.light) * layer.flash_scale()
	light.light_energy = minf(lit, CALM_LIGHT) if layer.calm else lit
	light.omni_range = reach
