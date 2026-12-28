extends Node3D
## #1188: o que ajuda quem perdeu um membro (perna de pau, muleta, gancho), como peças rígidas que seguem os ossos. Feitas por código.

const NpcMesh := preload("res://Scenes/npc_mesh.gd")
const PersonMesh := preload("res://Scenes/people/person_mesh.gd")
const Poses := preload("res://Scenes/people/person_poses.gd")
var _parts: Array = [] ## [nó, tipo, osso, lado, nível]
static var _mats := {}


static func paint(color: Color, rough := 0.8) -> StandardMaterial3D:
	var key := "%s|%s" % [color, rough]
	if not _mats.has(key):
		var m := StandardMaterial3D.new()
		m.albedo_color = color
		m.roughness = rough
		_mats[key] = m
	return _mats[key]


func _piece(mesh: Mesh, color: Color, parent: Node3D, xf := Transform3D.IDENTITY, rough := 0.8) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	node.mesh = mesh
	node.material_override = paint(color, rough)
	node.transform = xf
	parent.add_child(node)
	return node


func build(form: Dictionary) -> void:
	var limb: float = form.size.limb
	for m in form.missing:
		var side := 0 if String(m.side) == "L" else 1
		var node := Node3D.new()
		add_child(node)
		match String(m.get("aid", "")):
			"peg": # copo de couro, haste torneada e ponteira
				_piece(NpcMesh.lathe([Vector2(0.0, -0.030), Vector2(0.030, -0.028), Vector2(0.056, 0.02), Vector2(0.066, 0.10), Vector2(0.066, 0.115), Vector2(0.060, 0.115)], 14), Color("54392a"), node, Transform3D(Basis.from_scale(Vector3(limb, 1, limb))))
				_piece(NpcMesh.lathe([Vector2(0.0, -1.0), Vector2(0.018, -1.0), Vector2(0.017, -0.80), Vector2(0.021, -0.30), Vector2(0.029, -0.10), Vector2(0.034, -0.02), Vector2(0.0, 0.0)], 12), Color("8a6440"), node)
				_piece(NpcMesh.lathe([Vector2(0.0, 0.0), Vector2(0.022, 0.0), Vector2(0.023, 0.028), Vector2(0.019, 0.032)], 12), Color("55524d"), node, Transform3D.IDENTITY, 0.5)
				_parts.append([node, "peg", side, float(m.level)])
			"crutch":
				_piece(NpcMesh.lathe([Vector2(0.0, 0.0), Vector2(0.015, 0.0), Vector2(0.016, 0.5), Vector2(0.018, 1.0), Vector2(0.0, 1.0)], 10), Color("8f6b45"), node)
				_piece(NpcMesh.lathe([Vector2(0.0, -0.065), Vector2(0.018, -0.063), Vector2(0.024, 0.0), Vector2(0.018, 0.063), Vector2(0.0, 0.065)], 10), Color("6d4b35"), node)
				_piece(NpcMesh.lathe([Vector2(0.0, -0.065), Vector2(0.012, -0.063), Vector2(0.013, 0.0), Vector2(0.012, 0.063), Vector2(0.0, 0.065)], 8), Color("7d5a3a"), node)
				_parts.append([node, "crutch", side, float(m.level)])
			"hook":
				_piece(NpcMesh.lathe([Vector2(0.0, -0.05), Vector2(0.026, -0.05), Vector2(0.040, 0.0), Vector2(0.046, 0.085), Vector2(0.041, 0.085)], 14), Color("54392a"), node, Transform3D(Basis.from_scale(Vector3(limb, 1, limb))))
				var curl := TorusMesh.new()
				curl.inner_radius = 0.026; curl.outer_radius = 0.037; curl.rings = 18; curl.ring_segments = 8
				_piece(curl, Color("8b8b88"), node, Transform3D(Basis(Vector3.RIGHT, PI / 2) * Basis.from_scale(Vector3(1, 0.7, 1)), Vector3(0, -0.095, 0)), 0.35)
				_parts.append([node, "hook", side, float(m.level)])


## Depois da pose: cada peça vai ao osso dela; a muleta vai da axila ao chão.
func follow(rig) -> void:
	for part in _parts:
		var node: Node3D = part[0]
		var side: int = part[2]
		var level: float = part[3]
		match part[1]:
			"peg":
				var root: int = (rig.THIGH_L if side == 0 else rig.THIGH_R) + (0 if level < 1.0 else 1)
				var a: Vector3 = rig.at[root]; var b: Vector3 = rig.at[root + 1]
				var from := a.lerp(b, level - floorf(level))
				var down := (b - a).normalized()
				var len := maxf(from.y, 0.05) / maxf(-down.y, 0.3)
				node.transform = Transform3D(Basis(Quaternion(Vector3.DOWN, down)), from)
				var rod := node.get_child(1) as Node3D
				rod.scale = Vector3(1, len, 1)
				(node.get_child(2) as Node3D).position = Vector3(0, -len, 0)
			"crutch":
				var arm: int = rig.ARM_L if side == 0 else rig.ARM_R
				var s := 1.0 if side == 0 else -1.0
				var hand: Vector3 = rig.at[arm + 2] + rig.turn[arm + 2] * Vector3(0, -0.075, 0.0) * rig._scale[rig.HAND_L].y.length()
				var top: Vector3 = Poses.armpit(rig, s)
				var foot := top + (hand - top) * (top.y / maxf(top.y - hand.y, 0.05))
				foot.y = 0.0
				var d := top - foot
				node.transform = Transform3D(Basis(Quaternion(Vector3.UP, d.normalized())), foot)
				(node.get_child(0) as Node3D).scale = Vector3(1, d.length(), 1)
				(node.get_child(1) as Node3D).transform = Transform3D(Basis(Vector3.RIGHT, PI / 2), Vector3(0, d.length(), 0))
				(node.get_child(2) as Node3D).transform = Transform3D(Basis(Vector3.RIGHT, PI / 2), Vector3(0, (hand - foot).length(), 0))
			"hook":
				var root: int = (rig.ARM_L if side == 0 else rig.ARM_R) + (0 if level < 1.0 else 1)
				var a: Vector3 = rig.at[root]; var b: Vector3 = rig.at[root + 1]
				node.transform = Transform3D(rig.turn[root], a.lerp(b, level - floorf(level)))
