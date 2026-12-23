extends RefCounted
## #589: a varredura do detector de penetração no jogo real (só o passo `clipwatch` do `--steps`; o jogo normal nunca cria isto). A cada
## quadro confere todo corpo desenhado de perto (o rig ligado: casa aberta, câmera perto na rua, o corpo do jogador) contra o chão e os
## móveis e paredes perto dele (`clip_probe.gd`) e conta cada quadro com penetração por caso (pose, peça, parte do corpo).

const ClipProbe := preload("res://Scenes/clip_probe.gd")
const Grid := preload("res://Scenes/grid.gd")
const NumText := preload("res://Scenes/num_text.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")

var frames := 0 ## quadros conferidos
var clipped_frames := 0 ## quadros com ao menos um corpo penetrando
var bodies := 0 ## corpos conferidos (soma por quadro)
var relief_cells := 0 ## células com relevo no terreno desenhado (a margem do rio): o chão de verdade ali não é o plano
var unrested := 0 ## #600: corpos sentados ou deitados sem nada que os apoie (soma por quadro)
var seated := 0 ## #600: corpos assentados numa pose de sentar ou deitar (soma por quadro): sem nenhum, a varredura não viu uso
var bank_bodies := 0 ## #611: corpos conferidos na margem ou no leito (o chão que não é plano), soma por quadro
var worst_float_m := 0.0 ## #611: o maior vão entre a parte mais baixa de quem está ali e o chão sob ela (o pé de apoio que flutua)
var float_example := ""
var floating := 0 ## #611: quantos dos corpos da margem estavam a mais de 2 cm do chão
var cases: Dictionary = {} ## "tipo|pose|obstáculo|parte" -> {count, worst_m, example}
var shot_dir := "" ## pasta das capturas do 1º quadro de cada caso ("" = sem captura)
var _boxes_key := ""
var _boxes: Array = []


## Os corpos que a câmera mostra de perto agora (na rua: os de corpo inteiro a até 12 unidades do foco) e o que há em volta: [[ator, chão (Callable), caixas]].
func _scene(app: Node) -> Array:
	var out: Array = []
	var stage = app.get("stage")
	if stage != null and stage.active and stage.interior_view != null:
		var view = stage.interior_view
		var level: int = view.current_floor
		var key := "%d|%d|%d" % [view.get_instance_id(), level, view._pieces.size()]
		if key != _boxes_key:
			_boxes_key = key
			_boxes = []
			for piece in view._pieces:
				var node: Node3D = piece.node
				if is_instance_valid(node) and node.is_visible_in_tree():
					_boxes.append_array(ClipProbe.boxes_of(node, String(node.name)))
			for wall: AABB in view.wall_boxes():
				_boxes.append(ClipProbe.wall_box(wall))
		var base: float = level * Grid.floor_height()
		var floor_y := func(_p: Vector3) -> float: return base
		var actors: Array = view.occupant_nodes.values()
		if view._adopted != null and is_instance_valid(view._adopted):
			actors.append(view._adopted)
		var world_view = app.get("world_view") # no modo jogador os moradores da casa são as figuras do mundo (o interior não as refaz)
		if world_view != null:
			var focus: Vector3 = app.rig.target if app.get("rig") != null else Vector3.ZERO
			for actor in world_view.npc_nodes.values():
				if not actor in actors and is_instance_valid(actor) and actor.position.distance_to(focus) <= 12.0 and not actor.far_lod:
					actors.append(actor)
		for actor in actors:
			if is_instance_valid(actor) and actor.is_visible_in_tree():
				out.append([actor, floor_y, _boxes + _own_bed(actor)])
		return out
	var world_view = app.get("world_view")
	if world_view == null:
		return out
	var street := func(p: Vector3) -> float: # o chão desenhado: a margem do rio onde há relevo, o plano 0 no resto (rua e lote por cima)
		var y: float = world_view.ground_at(p)
		return 0.0 if is_nan(y) else y
	var focus: Vector3 = app.rig.target if app.get("rig") != null else Vector3.ZERO
	for actor in world_view.npc_nodes.values():
		if not is_instance_valid(actor) or not actor.is_visible_in_tree() or actor.far_lod or actor.bubble or actor.position.distance_to(focus) > 12.0:
			continue
		out.append([actor, street, _own_bed(actor)])
	return out


## #611: a célula do corpo ou uma vizinha tem relevo (quem pisa na beira, seco, tem um pé sobre a descida).
static func _by_relief(relief: Dictionary, cell: Vector2i) -> bool:
	for dy in range(-1, 2):
		for dx in range(-1, 2):
			if relief.has(cell + Vector2i(dx, dy)):
				return true
	return false


static func _own_bed(actor) -> Array:
	var out: Array = []
	for node in [actor.get("_bed"), actor.get("_sickbed")]:
		if node != null and is_instance_valid(node) and node.is_visible_in_tree():
			out.append_array(ClipProbe.boxes_of(node, "cama própria"))
	return out


## #600: o corpo está assentado (a chegada terminou) numa pose que pede apoio: sentado, deitado na cama. Na água e no chão a regra é outra.
static func resting(actor: Node3D) -> bool:
	if not actor.has_method("base_pose") or actor.is_moving() or float(actor.get("_blend")) < 1.0:
		return false
	var pose: String = actor.base_pose()
	return UseMotion.seated(pose) or (UseMotion.base_of(pose) == UseMotion.LIE and not bool(UseMotion.MOTIONS[pose].get("floor", false)))


## Um quadro: confere todos e guarda os casos. Devolve quantos corpos penetravam.
func sample(app: Node) -> int:
	frames += 1
	var world_view = app.get("world_view")
	if world_view != null and world_view.terrain != null:
		relief_cells = world_view.terrain.relief.size()
	var bad := 0
	for entry in _scene(app):
		var actor: Node3D = entry[0]
		bodies += 1
		if resting(actor):
			seated += 1
			var air := ClipProbe.rest_gap(actor, entry[1], entry[2])
			if air > ClipProbe.REST_M:
				unrested += 1
				_add(app, "sentado no ar|%s|sem assento|quadril" % actor.base_pose(), air, actor)
		var bank: bool = world_view != null and world_view.terrain != null and _by_relief(world_view.terrain.relief, Grid.to_cell(actor.global_position))
		var result := ClipProbe.probe(actor, entry[1], entry[2], bank)
		if bank and float(result.gap_m) < INF and not actor.in_air(): # quem o motor pôs no ar não pisa ali; o que entra no chão conta para todos
			bank_bodies += 1
			if float(result.gap_m) > worst_float_m:
				worst_float_m = float(result.gap_m)
				float_example = "npc %d em %s, %s" % [int(actor.get("npc_id")), str(actor.global_position.snappedf(0.01)), _state(actor)]
			if float(result.gap_m) > 0.02:
				floating += 1
		if not ClipProbe.clipped(result):
			continue
		bad += 1
		var pose: String = actor.base_pose() if actor.has_method("base_pose") else "?"
		var moving: bool = actor.has_method("is_moving") and actor.is_moving()
		if float(result.floor_m) > 0.0:
			_add(app, "chão|%s%s|piso|%s" % [pose, " (andando)" if moving else "", result.floor_part], float(result.floor_m), actor)
		if float(result.box_m) > 0.0:
			_add(app, "móvel|%s%s|%s|%s" % [pose, " (andando)" if moving else "", result.box_name, result.box_part], float(result.box_m), actor)
	if bad > 0:
		clipped_frames += 1
	return bad


func _add(app: Node, key: String, depth: float, actor: Node3D) -> void:
	var entry: Dictionary = cases.get(key, {"count": 0, "worst_m": 0.0, "example": ""})
	entry.count += 1
	if depth > float(entry.worst_m):
		entry.worst_m = depth
		entry.example = "npc %d em %s" % [int(actor.get("npc_id")), str(actor.global_position.snappedf(0.01))]
		entry["state"] = _state(actor)
	if int(entry.count) == 1 and shot_dir != "":
		var file := "%s/clip-%02d.png" % [shot_dir, cases.size()]
		app.get_viewport().get_texture().get_image().save_png(file)
		entry["shot"] = file
	cases[key] = entry


func report(label: String) -> String:
	var lines := PackedStringArray()
	lines.append("clipwatch[%s]: quadros=%d com_penetracao=%d corpos=%d assentados=%d no_ar=%d casos=%d relevo=%d na_margem=%d flutuando=%d vao_max_cm=%s%s" % [label, frames, clipped_frames, bodies,
		seated, unrested, cases.size(), relief_cells, bank_bodies, floating, NumText.decimal(worst_float_m * 100.0, 1), (" (%s)" % float_example) if float_example != "" else ""])
	var keys := cases.keys()
	keys.sort_custom(func(a, b): return int(cases[a].count) > int(cases[b].count))
	for key in keys:
		var c: Dictionary = cases[key]
		lines.append("  %s: %d quadros, pior %s cm (%s)%s" % [key, int(c.count), NumText.decimal(float(c.worst_m) * 100.0, 1), c.example, (" " + String(c.shot)) if c.has("shot") else ""])
		if c.has("state"):
			lines.append("    estado no pior: %s" % c.state)
	return "\n".join(lines)


## O que o corpo fazia no pior quadro do caso (para achar a causa): a pose, o uso, o gesto, a reação, a postura, o rig e a mistura.
static func _state(actor: Node3D) -> String:
	var rig = actor.get("_rig")
	var on: bool = rig != null and rig.get("active") == true
	var body = actor.get("_body")
	var spec = actor.get("spec")
	var call := func(method: String) -> Variant: return actor.call(method) if actor.has_method(method) else ""
	return "pose=%s uso=%s gesto=%s reação=%s postura=%s rig=%s passada=%s mistura=%s corpo_y=%s andando=%s" % [actor.get("pose"),
		actor.get("use_pose"), call.call("gesture_playing"), call.call("defense_playing"), spec.get("posture", "") if spec is Dictionary else "",
		on, NumText.decimal(float(rig.gait) if on else 0.0, 2), NumText.decimal(float(actor.get("_blend")) if actor.get("_blend") != null else 1.0, 2),
		NumText.decimal(float(body.position.y) if body is Node3D else 0.0, 3), call.call("is_moving")]
