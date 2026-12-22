extends RefCounted
## #589: detector de penetração do corpo. Só roda em modo de teste (o passo `clipwatch` do `--steps` e os testes headless); o jogo
## normal nunca o chama. Amostra a MALHA do corpo (vértices e pontos ao longo das arestas, em cache por malha) no mundo e confere:
## abaixo do chão sob o ponto (piso da casa ou terreno) e dentro da caixa de cada parte de um móvel (a caixa da malha da parte, no
## giro dela) ou de uma parede. Contato não é penetração: tolerância dura `CONTACT_M`; tecido (assento, colchão, coberta) afunda até
## `SOFT_M`. Ver docs/domain/body-clipping.md.

const Grid := preload("res://Scenes/grid.gd")
const UseAnchor := preload("res://Scenes/use_anchor.gd")

const CONTACT_M := 0.02 ## contato: a malha pode encostar até 2 cm dentro da superfície (pele na almofada, sola no chão)
const SOFT_M := 0.05 ## o macio (material `fabric` ou `leaf` do móvel: assento, colchão, coberta, folhagem) cede até 5 cm sob o corpo
const EDGE_STEP := 0.04 ## unidades do boneco: aresta mais longa que isto ganha pontos no meio (a canela fina atravessando uma tábua)

static var _probe: Dictionary = {} ## Mesh -> PackedVector3Array (vértices únicos e pontos das arestas longas)


## Os pontos de prova de uma malha (no espaço dela), uma vez por malha compartilhada.
static func mesh_points(mesh: Mesh) -> PackedVector3Array:
	if _probe.has(mesh):
		return _probe[mesh]
	var seen := {}
	var out := PackedVector3Array()
	var faces := mesh.get_faces()
	for i in range(0, faces.size(), 3):
		for k in 3:
			var a: Vector3 = faces[i + k]
			var b: Vector3 = faces[i + (k + 1) % 3]
			var steps := maxi(1, ceili(a.distance_to(b) / EDGE_STEP))
			for s in steps:
				var p := a.lerp(b, float(s) / float(steps))
				var key := p.snappedf(0.001)
				if not seen.has(key):
					seen[key] = true
					out.append(p)
	_probe[mesh] = out
	return out


## As malhas do CORPO (tronco, cabeça, membros, roupa, rig): sem as ajudas de tela (anel, halo, aura, bolha), a cama própria, a
## ferramenta, o recipiente e o saco (objetos, não corpo).
static func body_meshes(actor) -> Array:
	var skip := {}
	for node in [actor.get("_ring"), actor.get("_halo"), actor.get("_aura"), actor.get("_bubble_node"), actor.get("_bed"), actor.get("_sickbed"),
			actor.get("_tool"), actor.get("_held"), actor.get("_sack")]:
		if node != null and is_instance_valid(node):
			skip[node] = true
	var out: Array = []
	_collect(actor, skip, out)
	return out


static func _collect(node: Node, skip: Dictionary, out: Array) -> void:
	for child in node.get_children():
		if skip.has(child) or child is StaticBody3D or (child is Node3D and not (child as Node3D).visible):
			continue
		if child is MeshInstance3D and (child as MeshInstance3D).mesh != null:
			out.append(child)
		_collect(child, skip, out)


## Caixas de um móvel (ou da cama própria do NPC): uma por parte desenhada, no mundo. [{inv, half, soft, name}]
static func boxes_of(node: Node3D, name: String) -> Array:
	var out: Array = []
	var parts: Array = node.find_children("*", "MeshInstance3D", true, false)
	if node is MeshInstance3D:
		parts.append(node)
	for found in parts:
		var part := found as MeshInstance3D
		if part.mesh == null or not part.is_visible_in_tree() or bool(part.get_meta("liquid", false)):
			continue # a água (banheira, vaso) não é sólida: o corpo entra nela
		var box := part.mesh.get_aabb()
		var xf := part.global_transform * Transform3D(Basis(), box.get_center())
		var soft := UseAnchor.soft_part(part)
		out.append({"inv": xf.affine_inverse(), "half": box.size / 2.0, "scale": xf.basis.get_scale(), "soft": soft, "name": name,
			"world": part.global_transform * box})
	return out


## Caixa de uma parede (AABB do mundo): dura.
static func wall_box(box: AABB, name: String = "parede") -> Dictionary:
	var xf := Transform3D(Basis(), box.get_center())
	return {"inv": xf.affine_inverse(), "half": box.size / 2.0, "scale": Vector3.ONE, "soft": false, "name": name, "world": box}


## A pior penetração do corpo de `actor` neste quadro. `floor_y` (Callable Vector3 -> float, NAN = sem chão ali) dá o chão sob cada
## ponto; `boxes` as caixas dos móveis e paredes. Devolve {floor_m, floor_part, box_m, box_name, box_part} (0 = sem penetração), em metros; e
## `gap_m`: o vão entre o corpo e o chão no ponto em que ele chega mais perto (#611: quem flutua não encosta em nada).
## `uneven` (#611): o chão ali não é plano (a margem): confere o chão sob TODO ponto do corpo, não só sob o mais baixo de cada parte (na
## ladeira a ponta de cima da sola entra no chão antes da mais baixa).
static func probe(actor: Node3D, floor_y: Callable, boxes: Array, uneven := false) -> Dictionary:
	var meters := Grid.cell_meters
	var out := {"floor_m": 0.0, "floor_part": "", "box_m": 0.0, "box_name": "", "box_part": "", "gap_m": INF}
	for part in body_meshes(actor):
		var mesh_node := part as MeshInstance3D
		var xf := mesh_node.global_transform
		var pts := mesh_points(mesh_node.mesh)
		var near: AABB = (xf * mesh_node.mesh.get_aabb()).grow(0.01)
		var reach := []
		for box in boxes: # só as caixas que a caixa da parte toca (custo ~ contatos, não vértices × peças)
			if near.intersects(box.world):
				reach.append(box)
		var low := INF
		var low_at := Vector3.ZERO
		for p in pts:
			var w := xf * p
			if uneven:
				_against_floor(out, floor_y, w, actor, mesh_node)
			if w.y < low:
				low = w.y
				low_at = w
			for box in reach:
				var local: Vector3 = (box.inv as Transform3D) * w
				var half: Vector3 = box.half
				var d := Vector3(half.x - absf(local.x), half.y - absf(local.y), half.z - absf(local.z))
				if d.x <= 0.0 or d.y <= 0.0 or d.z <= 0.0:
					continue
				var sc: Vector3 = box.scale
				var depth := minf(d.x * sc.x, minf(d.y * sc.y, d.z * sc.z)) * meters
				var thin := minf(half.x * sc.x, minf(half.y * sc.y, half.z * sc.z)) * meters
				var allowed := (SOFT_M if bool(box.soft) else CONTACT_M)
				allowed = minf(allowed, thin * 0.5) if not bool(box.soft) else allowed # tábua fina: atravessar já é visível
				if depth > allowed and depth - allowed > float(out.box_m):
					out.box_m = depth - allowed
					out.box_name = String(box.name)
					out.box_part = part_label(actor, mesh_node)
		if low < INF and not uneven:
			_against_floor(out, floor_y, low_at, actor, mesh_node)
	return out


static func _against_floor(out: Dictionary, floor_y: Callable, at: Vector3, actor: Node3D, mesh_node: MeshInstance3D) -> void:
	var ground: Variant = floor_y.call(at)
	if not ground is float or is_nan(ground):
		return
	var over: float = (at.y - float(ground)) * Grid.cell_meters
	out.gap_m = minf(float(out.gap_m), over)
	var below := -over - CONTACT_M
	if below > float(out.floor_m):
		out.floor_m = below
		out.floor_part = part_label(actor, mesh_node)


## O nome da parte do corpo de uma malha (para o relatório): o primeiro osso conhecido acima dela.
static func part_label(actor, mesh_node: Node) -> String:
	var rig = actor.get("_rig")
	var named := {}
	if rig != null and rig.built:
		for i in 2:
			named[rig._ankles[i]] = "pé"
			named[rig._knees[i]] = "canela"
			named[rig._hands[i]] = "mão"
			named[rig._elbows[i]] = "antebraço"
		named[rig._pelvis] = "quadril"
		named[rig._hem] = "saia"
	named[actor._head] = "cabeça"
	for i in 2:
		named[actor._legs[i]] = "coxa"
		named[actor._arms[i]] = "braço"
	named[actor._body] = "tronco"
	var cur: Node = mesh_node
	while cur != null and cur != actor:
		if named.has(cur):
			return named[cur]
		cur = cur.get_parent()
	return "corpo"


## Vale como penetração?
static func clipped(result: Dictionary) -> bool:
	return float(result.floor_m) > 0.0 or float(result.box_m) > 0.0
