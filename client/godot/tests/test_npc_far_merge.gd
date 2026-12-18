extends "res://tests/test_base.gd"
## #527: de longe, na multidão, ninguém faz pose (AD-189) e cada pessoa era 3 a 4 geometrias (tronco, cabeça, cabelo, chapéu):
## 1.500 na cidade de 400, o maior custo de desenho que sobrava. Agora vira uma malha por pessoa, com as mesmas peças e cores.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const FarMerge := preload("res://Scenes/render/npc_far_merge.gd")


func _crowd(count: int) -> Dictionary:
	var nodes := {}
	for id in range(1, count + 1):
		var actor := NpcActor.new()
		actor.setup(id, Vector2i(id, 0), 5, ActionLabels.new())
		actor.set_far(true)
		nodes[id] = actor
	return nodes


## Geometrias que a câmera desenha: visíveis na árvore do corpo e com camada.
func _drawn(actor: Node3D) -> Array:
	var out := []
	for found in actor.find_children("*", "GeometryInstance3D", true, false):
		var geometry := found as GeometryInstance3D
		var shown := geometry.layers != 0
		var node: Node = geometry
		while shown and node != actor:
			shown = (node as Node3D).visible if node is Node3D else true
			node = node.get_parent()
		if shown:
			out.append(geometry)
	return out


func _triangles(pieces: Array) -> int:
	var total := 0
	for piece in pieces:
		var mesh: Mesh = (piece as MeshInstance3D).mesh
		for surface in mesh.get_surface_count():
			var arrays := mesh.surface_get_arrays(surface)
			var indices = arrays[Mesh.ARRAY_INDEX]
			total += (indices.size() if indices != null else (arrays[Mesh.ARRAY_VERTEX] as PackedVector3Array).size()) / 3
	return total


## A malha guarda a cor em 8 bits por canal: igual até 1/255.
func _has_color(colors: PackedColorArray, wanted: Color) -> bool:
	for color in colors:
		if absf(color.r - wanted.r) < 0.006 and absf(color.g - wanted.g) < 0.006 and absf(color.b - wanted.b) < 0.006:
			return true
	return false


func _free(nodes: Dictionary) -> void:
	for id in nodes:
		nodes[id].free()


func test_far_crowd_draws_one_mesh_per_person_with_every_piece_and_colour() -> void:
	var nodes := _crowd(3)
	var before := _drawn(nodes[1])
	check(before.size() >= 3, "controle: de longe a pessoa era tronco, cabeça e cabelo (%d)" % before.size())
	var colors := {}
	for piece in before:
		colors[(piece.material_override as BaseMaterial3D).albedo_color] = true
	var merge := FarMerge.new()
	merge.step(nodes, true, 1000000)
	eq(merge.merged_count(), 3, "as três pessoas juntadas")
	var after := _drawn(nodes[1])
	eq(after.size(), 1, "uma geometria por pessoa")
	eq(_triangles(after), _triangles(before), "com todos os triângulos das peças")
	var merged: MeshInstance3D = after[0]
	eq(merged.material_override, FarMerge.material(), "um material para a multidão inteira")
	eq(merged.cast_shadow, GeometryInstance3D.SHADOW_CASTING_SETTING_OFF, "sem sombra, como o corpo de longe")
	var vertex_colors: PackedColorArray = merged.mesh.surface_get_arrays(0)[Mesh.ARRAY_COLOR]
	for color in colors:
		check(_has_color(vertex_colors, color), "a cor %s de uma peça está na malha" % color)
	check(merged.get_parent() == nodes[1]._body, "presa ao corpo: anda e gira com a pessoa")
	merge.step(nodes, false)
	eq(_drawn(nodes[1]).size(), before.size(), "de volta para perto: as peças se desenham de novo no mesmo quadro")
	_free(nodes)


func test_a_changed_piece_is_merged_again_and_a_new_person_joins() -> void:
	var nodes := _crowd(2)
	var merge := FarMerge.new()
	merge.step(nodes, true, 1000000)
	var made: int = merge.merges
	merge.step(nodes, true, 1000000)
	eq(merge.merges, made, "nada mudou: nada refeito")
	nodes[1]._shirt.albedo_color = Color(0.9, 0.1, 0.1)
	nodes[1]._hair_mesh.visible = false
	merge.step(nodes, true, 1000000)
	eq(merge.merges, made + 1, "a camisa trocou e o cabelo sumiu: só essa pessoa é refeita")
	var merged: MeshInstance3D = _drawn(nodes[1])[0]
	check(_has_color(merged.mesh.surface_get_arrays(0)[Mesh.ARRAY_COLOR], Color(0.9, 0.1, 0.1)), "com a cor nova")
	nodes[3] = _crowd(1)[1]
	for frame in 3: # a revista anda em roda (poucas pessoas por quadro): quem chegou entra numa das próximas voltas
		merge.step(nodes, true, 1000000)
	eq(_drawn(nodes[3]).size(), 1, "quem chega com a vista já de longe também vira uma malha")
	nodes[2].set_far(false)
	merge.step({1: nodes[1], 3: nodes[3]}, true, 1000000)
	_free(nodes)


func test_near_people_are_not_merged() -> void:
	var nodes := _crowd(1)
	nodes[1].set_far(false)
	var merge := FarMerge.new()
	merge.step(nodes, true, 1000000)
	eq(merge.merged_count(), 0, "perto (com pose) ninguém é juntado")
	check(_drawn(nodes[1]).size() >= 5, "as peças continuam se desenhando")
	_free(nodes)
