## #527 (AD-372): na vista de longe da multidão (> 150 pessoas) ninguém faz pose (AD-189): cada pessoa é tronco, cabeça, cabelo e o
## que mais estiver no corpo, parados. Essas peças viram UMA malha por pessoa (cor no vértice, um material para a multidão inteira):
## 400 pessoas saem de ~1.500 geometrias para ~400. As peças continuam no corpo (o jogo segue mexendo nelas); só deixam de ser
## desenhadas (`layers = 0`) enquanto a malha juntada as mostra. Voltar para perto desfaz no mesmo quadro.
extends RefCounted

const Merge := preload("res://Scenes/render/building_mesh.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const NODE := "FarMerged"
const BUDGET_USEC := 1000 ## por quadro: juntar 400 pessoas leva ~30 quadros (quem falta é desenhado peça a peça, sem buraco)
const CHECKS_PER_FRAME := 2 ## pessoas já juntadas revistas por quadro (roupa trocada, chapéu, cabelo): 400 em ~3 s; cada revista ~50 µs

static var _material: StandardMaterial3D
static var _shapes: Dictionary = {} ## malha da peça -> [vértices, normais] sem índice

var active := false
var merges := 0 ## testável: malhas juntadas (re)feitas
var _ids: Array = []
var _cursor := 0
var _merged: Dictionary = {} ## id -> pessoa com a malha juntada ligada


## Material único da multidão de longe: o mesmo acabamento do corpo (`NpcActor._mat`), a cor vem do vértice.
static func material() -> StandardMaterial3D:
	if _material == null:
		_material = StandardMaterial3D.new()
		_material.vertex_color_use_as_albedo = true
		_material.vertex_color_is_srgb = true
		_material.roughness = 0.85
		_material.rim_enabled = true
		_material.rim = 0.28
		_material.rim_tint = 0.45
	return _material


## Uma vez por quadro, depois das pessoas trocarem de nível de detalhe. `on` = a vista de longe da multidão.
func step(nodes: Dictionary, on: bool, budget_usec: int = BUDGET_USEC) -> void:
	if not on:
		if active:
			release_all()
		return
	active = true
	var start := Time.get_ticks_usec()
	var checked := 0
	var visits := 0
	while visits < nodes.size():
		if _cursor >= _ids.size():
			_ids = nodes.keys()
			_cursor = 0
		var id: int = _ids[_cursor]
		_cursor += 1
		visits += 1
		var actor = nodes.get(id)
		if actor == null or not is_instance_valid(actor):
			_merged.erase(id)
			continue
		var was: bool = _merged.has(id)
		var rebuilt := refresh(actor)
		if rebuilt:
			_merged[id] = actor
		elif not actor.far_lod:
			_merged.erase(id)
		if was and not rebuilt:
			checked += 1
		if checked >= CHECKS_PER_FRAME or Time.get_ticks_usec() - start >= budget_usec:
			break
	FrameCost.add("npc_far_merge", start)


## Junta (ou refaz, se as peças mudaram) a malha da pessoa. Devolve se refez.
func refresh(actor) -> bool:
	var body: Node3D = actor._body
	if body == null:
		return false
	if not actor.far_lod: # voltou a ter pose (detalhe próprio): peças de volta
		_restore(body)
		return false
	var parts := _parts(body)
	var signature := []
	for piece in parts:
		signature.append([piece.get_instance_id(), piece.mesh.get_instance_id(), (piece.material_override as BaseMaterial3D).albedo_color,
			Merge._relative(piece, body), piece.visible])
	var node := body.get_node_or_null(NODE) as MeshInstance3D
	if node != null and node.get_meta("signature", []) == signature:
		return false
	_restore(body)
	if parts.is_empty():
		return false
	var into := {"v": PackedVector3Array(), "n": PackedVector3Array(), "c": PackedColorArray()}
	for piece in parts:
		_append(into, piece, body)
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = into.v
	arrays[Mesh.ARRAY_NORMAL] = into.n
	arrays[Mesh.ARRAY_COLOR] = into.c
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	if node == null:
		node = MeshInstance3D.new()
		node.name = NODE
		node.material_override = material()
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		body.add_child(node)
	node.mesh = mesh
	node.visible = true
	node.set_meta("signature", signature)
	node.set_meta("parts", parts)
	for piece in parts:
		draw_piece(piece, false)
	merges += 1
	return true


## De volta para perto (ou a pessoa sai da multidão): as peças voltam a se desenhar e a malha juntada some, no mesmo quadro.
func release_all() -> void:
	for id in _merged:
		var actor = _merged[id]
		if is_instance_valid(actor) and actor._body != null:
			_restore(actor._body)
	_merged.clear()
	active = false


## #564: uma pessoa só volta para perto (na vista de gente a figura de longe é por pessoa): as peças voltam no mesmo quadro.
func release(id: int, actor) -> void:
	if is_instance_valid(actor) and actor._body != null:
		_restore(actor._body)
	_merged.erase(id)


func merged_count() -> int:
	return _merged.size()


static func _restore(body: Node3D) -> void:
	var node := body.get_node_or_null(NODE) as MeshInstance3D
	if node == null:
		return
	for piece in node.get_meta("parts", []):
		if is_instance_valid(piece):
			draw_piece(piece, true)
	node.set_meta("parts", [])
	node.set_meta("signature", [])
	node.visible = false


## A peça se desenha, ou só a malha juntada a mostra. #1379: no Godot 4.7 a luz não se desliga da peça que passa a `layers = 0`; ela guarda
## a peça já solta e o jogo cai ao soltar a luz (sair para o título, fechar). Fora de cena na hora da troca, a ligação se desfaz antes.
static func draw_piece(piece: MeshInstance3D, on: bool) -> void:
	var shown := piece.is_visible_in_tree()
	if shown:
		RenderingServer.instance_set_visible(piece.get_instance(), false)
	piece.layers = 1 if on else 0
	if shown:
		RenderingServer.instance_set_visible(piece.get_instance(), true)


## Peças que entram na malha: opacas, de cor lisa e sem sombra (como todo o corpo de longe). As demais seguem sozinhas.
static func _parts(body: Node3D) -> Array:
	var out := []
	for found in body.find_children("*", "MeshInstance3D", true, false):
		var piece := found as MeshInstance3D
		if piece.name == NODE or piece.mesh == null or piece.mesh.get_surface_count() == 0 or not _shown(piece, body):
			continue
		if piece.cast_shadow != GeometryInstance3D.SHADOW_CASTING_SETTING_OFF:
			continue
		var material := piece.material_override as BaseMaterial3D
		if material == null or material.transparency != BaseMaterial3D.TRANSPARENCY_DISABLED or material.albedo_texture != null:
			continue
		if material.emission_enabled and material.emission != Color.BLACK:
			continue
		if material.cull_mode != BaseMaterial3D.CULL_BACK:
			continue
		out.append(piece)
	return out


static func _shown(piece: Node3D, body: Node3D) -> bool:
	var node: Node = piece
	while node != null and node != body:
		if node is Node3D and not (node as Node3D).visible:
			return false
		node = node.get_parent()
	return true


static func _append(into: Dictionary, piece: MeshInstance3D, body: Node3D) -> void:
	if not _shapes.has(piece.mesh):
		if _shapes.size() > 256: # malhas do corpo são poucas e compartilhadas; um teto para a que for só de uma pessoa
			_shapes.clear()
		_shapes[piece.mesh] = Merge._shape(piece.mesh)
	var cached: Array = _shapes[piece.mesh]
	var xf := Merge._relative(piece, body)
	into.v.append_array(xf * (cached[0] as PackedVector3Array))
	into.n.append_array(Transform3D(xf.basis.inverse().transposed(), Vector3.ZERO) * (cached[1] as PackedVector3Array))
	var colors := PackedColorArray()
	colors.resize((cached[0] as PackedVector3Array).size())
	colors.fill((piece.material_override as BaseMaterial3D).albedo_color)
	into.c.append_array(colors)
