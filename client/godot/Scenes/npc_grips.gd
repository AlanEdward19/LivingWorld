extends RefCounted
## #1188: onde e como se segura cada peça. A peça manda e a mão vai até ela: por ferramenta, a pega (origem da peça, com o cabo em +Y até a
## cabeça dela e o gume em +Z), quanto a segunda mão fica dali, e por onde a pega passa no gesto. O golpe sai de um número só, o `arm` que a
## pose já balançava entre `SwingRoom.ARM_HIGH` e `ARM_LOW`; a conta do espaço do golpe e o desenho usam esta mesma função.

const Pose := preload("res://Scenes/body_pose.gd")
const HIGH := -2.1
const LOW := -0.3

## `second`: a segunda mão, ao longo do cabo (0 = só uma). `up` e `down`: [ângulo da mão em volta do ombro (0 embaixo, PI/2 à frente), distância
## do ombro, inclinação do cabo (rad: PI/2 em pé, 0 para a frente, negativo para o chão)] no alto e embaixo. `bend`: o tronco a mais no fim.
## `tight`: a inclinação do cabo no golpe curto, junto do corpo (falta espaço à frente). `twist`: o tronco vira de lado (rad), a mão da frente para a peça, e o rabo do cabo passa ao lado da barriga. `side`: quanto a pega fica para o lado da mão que manda. `stand`: comprida em pé, apoiada no chão; a mão pega onde alcança.
const TOOLS := {
	"hoe": {"tight": [-0.85, -1.25], "second": -0.13, "up": [1.50, 0.27, 0.65], "down": [1.12, 0.27, -1.12], "bend": 0.28, "side": 0.02, "twist": 0.6},
	"pick": {"tight": [-0.80, -1.20], "second": -0.13, "up": [1.75, 0.235, 1.75], "down": [1.12, 0.27, -0.95], "bend": 0.24, "side": 0.02, "twist": 0.6},
	"axe": {"tight": [-0.80, -1.25], "second": -0.13, "up": [1.75, 0.235, 1.75], "down": [1.20, 0.27, -0.55], "bend": 0.15, "side": 0.02, "twist": 0.6},
	"rod": {"tight": [1.42, 1.30], "second": -0.14, "up": [1.15, 0.26, 1.0], "down": [1.15, 0.27, 0.62], "bend": 0.0, "side": 0.03, "twist": 0.45},
	"peel": {"tight": [1.86, 1.68], "tight_twist": 0.2, "second": -0.14, "up": [1.15, 0.26, 0.10], "down": [1.35, 0.27, -0.12], "bend": 0.08, "side": 0.03, "twist": 0.75},
	"hammer": {"tight": [1.35, 0.75], "second": 0.0, "up": [1.85, 0.27, 1.85], "down": [1.05, 0.27, 0.10], "bend": 0.05, "side": 0.16},
	"scale": {"second": 0.0, "up": [1.40, 0.27, 0.0], "down": [1.30, 0.27, 0.0], "bend": -0.08, "side": 0.14},
	"needle": {"second": -0.09, "up": [1.25, 0.27, 0.9], "down": [1.15, 0.27, 0.5], "bend": 0.05, "side": 0.03, "twist": 0.0},
	"spear": {"stand": true, "ahead": 0.15, "bend": -0.12, "side": 0.27},
	"staff": {"stand": true, "ahead": 0.17, "bend": -0.10, "side": 0.26},
}
const STAND_HAND := 0.17 ## quanto abaixo do ombro a mão segura a peça em pé


static func of(kind: String) -> Dictionary:
	return TOOLS.get(kind, TOOLS.hammer)


static func part_of(arm: float) -> float:
	return clampf(inverse_lerp(HIGH, LOW, arm), 0.0, 1.0)


## O tronco a mais que o gesto pede com o braço em `arm`.
static func bend(kind: String, arm: float) -> float:
	var g := of(kind)
	return float(g.bend) * (1.0 if g.has("stand") else part_of(arm))


## O quanto o tronco vira no gesto (rad em volta de y), para a peça apontar para a frente da pessoa.
static func twist(kind: String, s: float, tight := false) -> float:
	return -s * _turned(of(kind), tight)


static func _turned(g: Dictionary, tight: bool) -> float:
	return float(g.tight_twist if tight and g.has("tight_twist") else g.get("twist", 0.0))


## A ferramenta no corpo (unidades do boneco, antes de o tronco inclinar): `s` = o lado da mão que manda (−1 a direita).
static func place(kind: String, arm: float, s: float, shoulder_y := Pose.SHOULDER_Y, tight := false) -> Transform3D:
	var g := of(kind)
	if g.has("stand"):
		return Transform3D(Basis.IDENTITY, Vector3(float(g.side) * s, 0.016, g.ahead))
	var k := part_of(arm)
	var turn := lerpf(g.up[0], g.down[0], k)
	var out := lerpf(g.up[1], g.down[1], k)
	var tilt := lerpf(g.up[2], g.down[2], k)
	if tight and g.has("tight"): # o braço só faz o fim do arco
		tilt = lerpf(g.tight[0], g.tight[1], clampf(inverse_lerp(0.75, 1.0, k), 0.0, 1.0))
		out *= 0.9
	return Transform3D(Basis(Vector3.UP, s * _turned(g, tight)) * Basis(Vector3.RIGHT, PI * 0.5 - tilt), Vector3(float(g.side) * s, shoulder_y - out * cos(turn), out * sin(turn)))


static func stands(kind: String) -> bool:
	return of(kind).has("stand")


## Com que mão (0 = a direita, do lado −x; 1 = a esquerda) a pessoa manda; −1 sem nenhuma. Uma em dez é canhota; quem perdeu a mão usa a outra.
static func main_hand(id: int, person: Dictionary) -> int:
	var first := 1 if bool(person.get("left_handed", posmod(hash(id * 7 + 3), 10) == 0)) else 0
	if has_hand(person, first):
		return first
	return 1 - first if has_hand(person, 1 - first) else -1


static func has_hand(person: Dictionary, i: int) -> bool:
	for m in person.get("missing", []):
		if String(m.get("limb", "")) == "arm" and String(m.get("side", "")) == ("R" if i == 0 else "L"):
			return false
	return true


## Como se leva uma peça de `box` (unidades do boneco): pela alça (parte fina no alto), fechada na mão (fina), ou nos dois lados (o resto).
enum {HANDLE, FIST, SIDES}
const FIST_WIDE := 0.045
static func carry_of(box: AABB, handle: Variant) -> int:
	if handle != null:
		return HANDLE
	return FIST if minf(box.size.x, box.size.z) <= FIST_WIDE * 2.0 and maxf(box.size.x, box.size.z) <= FIST_WIDE * 3.0 else SIDES


## A alça de uma peça inventada: a parte fina e deitada mais alta, acima das outras. {at, axis} no espaço da peça (m); null sem alça.
static func handle_of(design: Dictionary) -> Variant:
	var best: Variant = null
	var top := -INF
	var parts: Array = design.get("parts", [])
	for part: Dictionary in parts:
		var size: Array = part.get("size", [])
		var at: Array = part.get("offset", [0, 0, 0])
		top = maxf(top, float(at[1]))
		var axis := String(part.get("axis", ""))
		if String(part.get("shape", "")) == "cylinder" and size.size() > 1 and float(size[0]) <= 0.03 and float(size[1]) >= 0.08 and axis in ["x", "z"]:
			if best == null or float(at[1]) > best.at.y:
				best = {"at": Vector3(at[0], at[1], at[2]), "axis": Vector3.RIGHT if axis == "x" else Vector3.BACK}
	return best if best != null and parts.size() > 1 and best.at.y >= top - 0.001 else null
