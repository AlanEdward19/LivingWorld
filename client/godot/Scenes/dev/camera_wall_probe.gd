extends RefCounted
## #598: o verificador de "câmera dentro de parede" da gravação (`reel_steps.gd`, passo `rec`/`cut`) e do teste. Um quadro está dentro de
## parede quando um ponto do plano perto da câmera (o centro, os 4 cantos e os 4 meios das bordas: o que vira pixel) cai num sólido
## desenhado agora: um painel ou uma verga da casa em foco (do tamanho de agora, inteira ou baixa, opaca ou translúcida: translúcida
## ainda é parede) ou a caixa de um prédio visível do mundo. Não é usado em produção (só a gravação e os testes o chamam).

const Grid := preload("res://Scenes/grid.gd")
const Dress := preload("res://Scenes/render/building_dress.gd")


## Os pontos do plano perto (mundo) de uma câmera em perspectiva: `fov_deg` vertical (o Camera3D mantém a altura), `aspect` largura/altura.
static func near_points(xf: Transform3D, near: float, fov_deg: float, aspect: float) -> Array:
	var half_h := near * tan(deg_to_rad(fov_deg) * 0.5)
	var half_w := half_h * aspect
	var out: Array = []
	for sx in [-1.0, 0.0, 1.0]:
		for sy in [-1.0, 0.0, 1.0]:
			out.append(xf * Vector3(sx * half_w, sy * half_h, -near))
	return out


## O rótulo do primeiro sólido (`[[rótulo, AABB]]`) que contém algum dos pontos; "" se nenhum.
static func hit(points: Array, solids: Array) -> String:
	for solid in solids:
		var box: AABB = solid[1]
		for p: Vector3 in points:
			if box.has_point(p):
				return String(solid[0])
	return ""


## Os sólidos desenhados agora perto de `focus` (até `reach` unidades): painéis e vergas visíveis da casa em foco (pela malha, que encolhe
## com a parede baixa) e as caixas dos prédios visíveis do mundo (o prédio coberto pela casa some do desenho e daqui). #641: a caixa do
## prédio é maciça, menos a do prédio em que o corpo seguido (`body`) está: ali o cômodo é ar (a câmera de cômodo, AD-197s2) e contam as
## paredes dele. `room_hit` diz quando a câmera está nesse cômodo.
static func solids(app: Node, focus: Vector3, reach: float = 8.0, body := Vector3.INF) -> Array:
	var out: Array = []
	var stage = app.get("stage")
	if stage != null and stage.active and stage.interior_view != null:
		for wall in stage.interior_view._walls:
			var node: MeshInstance3D = wall.node
			if not is_instance_valid(node) or not node.is_visible_in_tree():
				continue
			var size: Vector3 = (wall.mesh as BoxMesh).size
			var box: AABB = node.global_transform * AABB(-size * 0.5, size)
			if _near(box, focus, reach):
				out.append(["verga" if bool(wall.get("lintel", false)) else "parede", box])
	var world_view = app.get("world_view")
	if world_view != null and world_view.get("buildings") != null:
		for id in world_view.buildings.nodes:
			var node: Node3D = world_view.buildings.nodes[id]
			if node == null or not is_instance_valid(node) or not node.is_visible_in_tree():
				continue
			var box: AABB = node.get_meta("box", AABB())
			if box.size != Vector3.ZERO and _near(box, focus, reach):
				var walls: Array = node.get_meta("walls", [])
				if walls.is_empty() or not box.has_point(body):
					out.append(["prédio %s" % id, box])
				else:
					for wall: AABB in walls:
						out.append(["parede do prédio %s" % id, wall])
				out.append(["telhado %s" % id, roof_solid(box, node.get_meta("shell", box))]) # #641: o beiral e a cumeeira também são prédio
	return out


## #641: o volume do telhado de um prédio do mundo: da altura das paredes (a caixa vai 0,9 m acima delas) ao topo da casca, com o beiral.
## Abaixo do beiral, fora da caixa, é ar (quem anda rente à parede fica ali): não conta.
static func roof_solid(box: AABB, shell: AABB) -> AABB:
	var wall_top := maxf(box.end.y - Dress.u(0.9), box.position.y)
	return AABB(Vector3(shell.position.x, wall_top, shell.position.z), Vector3(shell.size.x, maxf(shell.end.y - wall_top, 0.0), shell.size.z))


static func _near(box: AABB, focus: Vector3, reach: float) -> bool:
	return box.grow(reach).has_point(focus)


## O que a câmera do jogo (`cam`) toca agora: "" ou "<sólido> modo=<1ª/3ª>" (com o ponto da câmera em metros do corpo, para o relatório).
static func camera_hit(app: Node, cam: Camera3D) -> String:
	if cam == null or cam.projection != Camera3D.PROJECTION_PERSPECTIVE:
		return ""
	var size: Vector2 = app.get_viewport().get_visible_rect().size
	var points := near_points(cam.global_transform, cam.near, cam.fov, size.x / maxf(size.y, 1.0))
	var body: Vector3 = _body(app)
	var what := hit(points, solids(app, cam.global_position, 8.0, body))
	if what == "":
		return ""
	var off := (cam.global_position - body) * Grid.cell_meters
	return "%s modo=%s câmera-corpo=(%.2f,%.2f,%.2f)m" % [what, String(app.rig.mode) if app.get("rig") != null else "?", off.x, off.y, off.z]


static func _body(app: Node) -> Vector3:
	return app.rig.target if app.get("rig") != null else Vector3.ZERO


## #641: a câmera de gente está na caixa do prédio do mundo em que o corpo seguido também está (câmera de cômodo)? O relatório a conta à
## parte: não é a câmera que entrou num prédio, é o corpo que está nele.
static func room_hit(app: Node, cam: Camera3D) -> bool:
	var buildings = _buildings(app)
	if cam == null or cam.projection != Camera3D.PROJECTION_PERSPECTIVE or buildings == null:
		return false
	for node in buildings.nodes.values():
		if is_instance_valid(node) and node.is_visible_in_tree():
			var box: AABB = node.get_meta("box", AABB())
			if box.has_point(cam.global_position) and box.has_point(_body(app)):
				return true
	return false


## #641: as peças de prédio que o recorte escondeu agora, {id do nó: true} (o relatório conta as que somem e voltam em menos de meio segundo).
static func cut_pieces(app: Node) -> Dictionary:
	var out := {}
	var buildings = _buildings(app)
	if buildings == null or app.get("rig") == null or app.rig.mode == app.rig.ISO:
		return out
	for id in _shown_through(buildings):
		for piece: GeometryInstance3D in _pieces(buildings.nodes[id]):
			if piece.transparency > 0.8: # o véu de antes (0,9) e o recorte de agora (1,0)
				out[piece.get_instance_id()] = true
	return out


## #641: a peça de prédio do mundo desenhada translúcida (nem opaca nem cortada) que a linha da câmera ao corpo seguido atravessa: "" ou
## "translúcido prédio <id>". Só a câmera em perspectiva (na isométrica o prédio inteiro esmaece de propósito).
static func see_through_hit(app: Node, cam: Camera3D) -> String:
	if cam == null or cam.projection != Camera3D.PROJECTION_PERSPECTIVE or app.get("rig") == null or app.rig.mode == app.rig.ISO:
		return ""
	var buildings = _buildings(app)
	if buildings == null:
		return ""
	var from := cam.global_position
	var to: Vector3 = app.rig.target + Vector3(0, app.rig.eye_height() * 0.55, 0)
	for id in _shown_through(buildings):
		for piece: GeometryInstance3D in _pieces(buildings.nodes[id]):
			if piece.transparency > 0.001 and piece.transparency < 0.999 and _box(piece).intersects_segment(from, to) != null:
				return "translúcido prédio %s (%s)" % [id, piece.name]
	return ""


## #641: janelas, portas e enfeites soltos na câmera de gente (1ª/3ª pessoa): a peça presa à parede (`mounted`) ainda desenhada numa
## parede que se vê através (esmaecida ou recortada): a janela acesa brilha e fica no ar, um quadro bege solto. Quantas há agora.
## A parede da peça é a que contém o centro dela; se nenhuma, as que ela toca (a folha da porta no vão).
static func loose_mounts(app: Node, cam: Camera3D) -> int:
	if cam == null or cam.projection != Camera3D.PROJECTION_PERSPECTIVE or app.get("rig") == null or app.rig.mode == app.rig.ISO:
		return 0
	var buildings = _buildings(app)
	if buildings == null:
		return 0
	var loose := 0
	for id in _shown_through(buildings):
		var walls: Array = []
		var mounts: Array = []
		for piece: GeometryInstance3D in _pieces(buildings.nodes[id]):
			if mounted(piece):
				mounts.append(piece)
			elif not String(piece.name).begins_with("Roof") and not String(piece.name).begins_with("Lamp") and piece is MeshInstance3D:
				walls.append([_box(piece).grow(MOUNT_GROW), piece.transparency])
		for mount: GeometryInstance3D in mounts:
			var box := _box(mount)
			if mount.transparency >= 0.999:
				continue
			var own := walls.filter(func(w): return (w[0] as AABB).has_point(box.get_center()))
			if own.is_empty():
				own = walls.filter(func(w): return (w[0] as AABB).intersects(box))
			if own.any(func(w): return float(w[1]) > 0.001):
				loose += 1
	return loose


const MOUNT_GROW := 0.03 ## a janela fica 5 mm à frente da face da parede: esta folga a prende à parede em que está


## A peça presa à parede (anda com ela na translucidez): janela acesa ou apagada, folha da porta e placa ou toldo da fachada.
static func mounted(piece: Node) -> bool:
	var name := String(piece.name)
	name = name.get_slice("@", 1) if name.begins_with("@") else name
	return name.begins_with("Window") or name.begins_with("Door") or name in ["Sign", "Awning"]


static func _buildings(app: Node):
	var world_view = app.get("world_view")
	return world_view.buildings if world_view != null and world_view.get("buildings") != null else null


## Os prédios que podem estar translúcidos agora (cobrem o corpo ou estão abertos), desenhados.
static func _shown_through(buildings) -> Array:
	var ids := {}
	ids.merge(buildings.faded)
	ids.merge(buildings.opened)
	return ids.keys().filter(func(id): return buildings.nodes.has(id) and is_instance_valid(buildings.nodes[id]) and buildings.nodes[id].is_visible_in_tree())


static func _pieces(node: Node) -> Array:
	return node.find_children("*", "GeometryInstance3D", true, false).filter(func(p): return (p as Node3D).is_visible_in_tree() and not (p is GPUParticles3D))


static func _box(piece: GeometryInstance3D) -> AABB:
	return piece.global_transform * piece.get_aabb()


## A foto do quadro com a câmera na parede (o último desenhado), em $LW_REEL_DIR (sem a pasta, nada): a prova de como ele aparece na tela.
static func shoot(app: Node, file: String) -> void:
	var dir := OS.get_environment("LW_REEL_DIR")
	if dir == "" or DisplayServer.get_name() == "headless":
		return
	app.get_viewport().get_texture().get_image().save_png(dir.path_join(file + ".png"))
