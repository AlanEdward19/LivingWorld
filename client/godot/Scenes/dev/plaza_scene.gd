extends RefCounted
## #1320: a praça que o `scripts/client-stress.sh` mede, a mesma em toda rodada. A câmera seguia quem tinha mais gente *desenhada* em volta com o
## mundo já andando: uma rodada via um canto da cidade e a seguinte, outro. Aqui a pessoa sai do estado do motor com o mundo parado (17:00 em
## ponto), e a linha `praca: tick=… id=… em_volta=…` diz a cena: quem mede só solta o mundo depois dela e descarta a rodada que disser outra.

const Grid := preload("res://Scenes/grid.gd")


## [id, quantos] de quem tem mais gente (ele incluído) a até `reach` células; empate: o menor id. Quem está em casa (`indoor`) conta como vizinho,
## mas só é seguido se ninguém está na rua. [-1, 0] sem ninguém.
static func pick(cells: Dictionary, reach: float, indoor: Dictionary = {}) -> Array:
	var ids := cells.keys()
	ids.sort()
	var outside := ids.filter(func(id): return not indoor.has(id))
	var best := [-1, 0]
	for id in (ids if outside.is_empty() else outside):
		var count := 0
		for other in ids:
			if Vector2(cells[id] - cells[other]).length_squared() <= reach * reach:
				count += 1
		if count > best[1]:
			best = [id, count]
	return best


## Escolhe a pessoa e devolve [id, linha]; id -1 com a linha de FALHOU se a cena não serve de medida.
static func open(app: Node, reach_m: float) -> Array:
	var status: Dictionary = app.clock_panel.status
	if not app.clock_paused(status):
		return [-1, "praca: FALHOU: o mundo já anda, e a cena seria outra a cada rodada"]
	var cells := {}
	var indoor := {}
	var boxes: Array = app.world_view.buildings.nodes.values().map(func(node): return node.get_meta("box", AABB()))
	for id in app.store.npcs:
		cells[id] = app.store.npcs[id].cell
		var at := Grid.on_ground(Grid.to_world(cells[id]), 0.5)
		if boxes.any(func(box: AABB): return box.has_point(at)):
			indoor[id] = true
	var found := pick(cells, Grid.units(reach_m) / Grid.CELL, indoor)
	if found[0] < 0 or not app.world_view.npc_nodes.has(found[0]):
		return [-1, "praca: FALHOU: ninguém na cena (o retrato da cidade não chegou)"]
	var ms := int(status.get("atMs", 0))
	var spot: Vector2i = cells[found[0]]
	return [found[0], "praca: tick=%d hora=%02d:%02d:%02d id=%d em_volta=%d em=%d,%d na_rua=%d gente=%d" % [ms, ms / 3600000 % 24, ms / 60000 % 60, ms / 1000 % 60,
		found[0], found[1], spot.x, spot.y, cells.size() - indoor.size(), cells.size()]]


## Espera o mundo andar ("" = anda): quem mede o solta quando lê a linha da cena.
static func moving(app: Node, limit_s: float) -> String:
	var until := Time.get_ticks_msec() + int(limit_s * 1000.0)
	while app.clock_paused(app.clock_panel.status):
		if Time.get_ticks_msec() > until:
			return "o mundo não andou em %d s" % int(limit_s)
		await app.get_tree().create_timer(0.1).timeout
	return ""
