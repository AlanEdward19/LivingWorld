extends Node3D
## #1369: o elevador, desenhado na célula da escada do prédio que o motor diz ter um (`elevator`): cabine de aço, portas que correm quando alguém chega perto, o número do andar em cima e a botoeira.
## Só desenho: quem leva o corpo de um andar ao outro é o motor (a ação `elevator`/`ride`). Origem no chão, no centro da célula; a porta olha para +z.

const Grid := preload("res://Scenes/grid.gd")
const Models := preload("res://Scenes/render/furniture_models.gd")
const NEAR := 1.7 ## células: alguém a menos disto abre a porta
const SPEED := 2.4 ## aberturas por segundo
const STEEL := "aeb4ba"
const DARK := "3a3e44"
const HALF := 0.5
const DOOR := 0.62 ## a largura do vão, em células

var open := 0.0
var level := 0
var _leaves: Array[MeshInstance3D] = []


## O andar por extenso: "T" no térreo.
static func floor_text(at: int) -> String:
	return "T" if at == 0 else str(at)


func setup(at: int, floors: int, tall: float) -> void:
	level = at
	name = "Lift"
	var steel := Models._mat("metal", Color(STEEL))
	var dark := Models._mat("metal", Color(DARK))
	var glow := Models._mat("screen", Color("fff1cf"), 1.4)
	var door_h := minf(Grid.units(2.1), tall - 0.12)
	var side := (1.0 - DOOR) / 2.0
	Models._box(self, Vector3(0.96, 0.02, 0.96), Vector3(0, 0.014, 0), dark, 0.0)
	for x: float in [-1.0, 1.0]:
		Models._box(self, Vector3(side, tall, 0.07), Vector3(x * (HALF - side / 2.0), tall / 2.0, HALF - 0.035), steel, 0.0)
		Models._box(self, Vector3(0.02, 0.03, 0.7), Vector3(x * 0.42, Grid.units(0.95), -0.05), dark, 0.0)
	Models._box(self, Vector3(DOOR, tall - door_h, 0.07), Vector3(0, door_h + (tall - door_h) / 2.0, HALF - 0.035), steel, 0.0)
	Models._box(self, Vector3(0.8, 0.02, 0.03), Vector3(0, Grid.units(0.95), -0.4), dark, 0.0)
	Models._box(self, Vector3(0.96, 0.03, 0.9), Vector3(0, tall - 0.03, -0.04), steel, 0.0)
	Models._box(self, Vector3(0.5, 0.012, 0.5), Vector3(0, tall - 0.052, -0.04), glow, 0.0)
	for face: float in [1.0, -1.0]: # o visor do andar, por fora e por dentro
		var z := HALF + 0.008 if face > 0.0 else HALF - 0.078
		Models._box(self, Vector3(0.2, 0.09, 0.012), Vector3(0, door_h + 0.075, z), Models._mat("plastic", Color("15171a")), 0.0)
		var text := Label3D.new()
		text.text = floor_text(at)
		text.font_size = 48
		text.pixel_size = 0.0014
		text.modulate = Color("ffb347")
		text.shaded = false
		text.position = Vector3(0, door_h + 0.075, z + face * 0.009)
		text.rotation.y = 0.0 if face > 0.0 else PI
		add_child(text)
	var plate := Vector3(DOOR / 2.0 + side * 0.5, Grid.units(1.15), HALF + 0.006)
	Models._box(self, Vector3(0.07, 0.13, 0.012), plate, dark, 0.0)
	for k in 2:
		Models._box(self, Vector3(0.026, 0.026, 0.012), plate + Vector3(0, 0.028 - 0.056 * k, 0.008), glow, 0.0)
	var panel := Vector3(0.462, Grid.units(1.2), 0.12) # a botoeira de dentro, com um botão por andar (até onde cabe)
	Models._box(self, Vector3(0.014, 0.36, 0.16), panel, dark, 0.0)
	for k in mini(floors, 24):
		var lit := k == at
		Models._box(self, Vector3(0.012, 0.018, 0.022), panel + Vector3(-0.01, -0.15 + 0.026 * float(k / 2), -0.03 if k % 2 == 0 else 0.03), glow if lit else steel, 0.0)
	for x: float in [-1.0, 1.0]:
		var leaf := Models._box(self, Vector3(DOOR / 2.0, door_h, 0.025), Vector3(x * DOOR / 4.0, door_h / 2.0, HALF - 0.045), Models._mat("metal", Color("c3c8cd")), 0.0)
		leaf.set_meta("shut", leaf.position.x)
		_leaves.append(leaf)


## As portas: abrem com alguém por perto (posições no plano do pai) e fecham sozinhas.
func tick(delta: float, people: Array) -> void:
	var wanted := 0.0
	for at: Vector3 in people:
		if Vector2(at.x - position.x, at.z - position.z).length() < NEAR:
			wanted = 1.0
			break
	if is_equal_approx(open, wanted):
		return
	open = move_toward(open, wanted, delta * SPEED)
	for leaf in _leaves:
		var shut: float = leaf.get_meta("shut")
		leaf.position.x = shut + signf(shut) * DOOR * 0.5 * smoothstep(0.0, 1.0, open)
