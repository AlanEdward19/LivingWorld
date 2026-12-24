extends RefCounted
## #722: o poder dentro de casa. Diz à camada em que espaço o efeito está: na casa aberta, o cômodo (nada dele passa da parede, a luz faz sombra
## nela); na casa fechada, o prédio inteiro (nada aparece na rua e a luz fica lá dentro). Diz ao som quantas paredes há até quem ouve.
## Só lê a planta que o motor mandou; perguntado quando o efeito nasce ou muda de célula, nunca por quadro.

const Grid := preload("res://Scenes/grid.gd")
const Room := preload("res://Scenes/power/power_room.gd")
const ClimbSkin := preload("res://Scenes/power/climb_skin.gd")
const Parse := preload("res://Store/observable_parse.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")

const EAR := 0.95 ## em alturas do corpo
const BELOW := 0.5 ## u abaixo do piso: o que se deita no chão não é cortado


static func attach(app, layer, director) -> void:
	layer.wall_casters = InteriorView.LAMP_SHADOW_LAYER
	layer.room_of = func(at: Vector3) -> Dictionary: return room_of(app, at)
	layer.floor_at = func(at: Vector3) -> float: return app.stage.interior_view.floor_under(at) if _open(app) else NAN
	layer.walls_to = func(at: Vector3) -> int: return walls_to(app, at)
	director.node_of = func(id: int) -> Variant: return body_of(app, id)
	director.solids_of = func(at: Vector3, reach: float) -> Array: return solids_of(app, at, reach)
	if app.stage == null:
		return
	app.stage.interior_view.powers_told = func(id: int, actor, raw: Variant) -> void:
		director.observe(id, actor, Parse.power(raw), app.world_view.npcs.clock.tick * 3600000.0)
	app.stage.interior_view.tell_powers() # quem já estava na casa aberta


static func detach(app) -> void:
	if app.stage != null and is_instance_valid(app.stage):
		app.stage.interior_view.powers_told = Callable()


static func _open(app) -> bool:
	return app.stage != null and app.stage.active


## O boneco que está na tela: o da casa aberta ou o da rua.
static func body_of(app, id: int) -> Variant:
	var inner = app.stage.interior_view.occupant_nodes.get(id) if _open(app) else null
	return inner if inner != null else app.world_view.npc_nodes.get(id)


## {} na rua; {box, shut}: o espaço livre em volta do ponto, e se é de uma casa fechada.
static func room_of(app, at: Vector3) -> Dictionary:
	if _open(app):
		var box: AABB = app.stage.interior_view.room_at(at)
		if box.size != Vector3.ZERO:
			return {"box": box, "shut": false}
	var walls: Dictionary = app.world_view.npcs.room.walls
	var cell := Grid.to_cell(at)
	var id = walls.get(cell)
	var node = app.world_view.building_nodes.get(id) if id != null else null
	if node == null or (_open(app) and id == app.stage.covered_building):
		return {}
	var shell: AABB = node.get_meta("shell", AABB()) # já no patamar do lote (`building_renderer.raise`)
	var top := shell.end.y
	if at.y > top or _over_roof(node, at):
		return {} # voa por cima ou está no telhado (#953)
	return {"box": Room.space(Room.free_rect(cell, func(c: Vector2i) -> bool: return walls.get(c) == id), shell.position.y, top), "shut": true}


## Acima da água do telhado, ainda que abaixo da cumeeira. Só quem passa do alto da parede faz a casa ser medida.
static func _over_roof(node, at: Vector3) -> bool:
	var high := at.y - float(node.get_meta("level", 0.0)) # #308: a casca é medida no plano do lote
	if high <= float(node.get_meta("roof", {}).get("base", INF)):
		return false
	var tread := ClimbSkin.surface(ClimbSkin.of(node), at.x, at.z)
	return not is_nan(tread) and high > tread


static func solids_of(app, at: Vector3, reach: float) -> Array:
	if _open(app) and app.stage.interior_view.room_at(at).size != Vector3.ZERO:
		return Room.panels(app.stage.interior_view.panels_near(at, reach))
	return Room.around(at, reach, app.world_view.building_nodes, app.world_view.npcs.room)


## Paredes entre o ponto e o ouvido do corpo do jogador. Sem corpo, quem olha a casa aberta ouve tudo dela, e a fechada abafa.
static func walls_to(app, at: Vector3) -> int:
	var count := 1 if room_of(app, at).get("shut", false) else 0
	var body = app.world_view.npc_nodes.get(app.player_hud.npc_id) if app.player_hud != null and app.player_hud.is_active else null
	if body == null or not _open(app):
		return count
	return count + app.stage.interior_view.walls_between(body.position + Vector3(0, EAR * body.scale.y, 0), at)
