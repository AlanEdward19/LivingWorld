extends RefCounted
## #828: a casa que o `scripts/client-stress.sh` mede. O cenário dizia "casa aberta", mas o mundo nascia pausado, o motor recusava a posse
## e a medida era do mapa. Aqui a pessoa entra no corpo de verdade, a linha `casa: …` diz que cena é (relógio do motor e onde está cada
## um) e o `perf` diz se o corpo estava mesmo dentro (`dentro=<prédio>`): quem lê o log não precisa acreditar no nome do cenário.


## O prédio em que o corpo está, com a planta desenhada; -1 no mapa, na rua, sem corpo ou enquanto a casa não chegou.
static func inside(app: Node) -> int:
	var hud = app.get("player_hud")
	var stage = app.get("stage")
	if hud == null or stage == null or not hud.is_active or int(hud.building_id) < 0 or not stage.active:
		return -1
	return int(hud.building_id) if int(app.store.interior.get("building", -1)) == int(hud.building_id) else -1


## Entra no corpo da primeira pessoa da casa (como o início rápido do título) e espera a planta, até `limit_s` segundos reais.
static func enter(app: Node, limit_s: float) -> bool:
	var until := Time.get_ticks_msec() + int(limit_s * 1000.0)
	if not app.player_hud.is_active:
		await app.enter_first_of_family()
	while (inside(app) < 0 or app.store.npcs.is_empty()) and app.player_hud.is_active and Time.get_ticks_msec() < until:
		await app.get_tree().create_timer(0.1).timeout
	return inside(app) >= 0


## `casa: corpo=Marina prédio=4 em=8,9 relogio=07:00:00 gente=11@40,52|12@46,50`: a mesma cena dá a mesma linha (o relógio é o do motor).
static func line(app: Node) -> String:
	var hud = app.player_hud
	if inside(app) < 0:
		return "casa: FALHOU: o corpo não está dentro da casa (posse=%s prédio=%d scope=%s)" % [hud.is_active, int(hud.building_id), app.store.kind]
	var ids: Array = app.store.npcs.keys()
	if ids.is_empty():
		return "casa: FALHOU: ninguém na cena (nem o próprio corpo): o retrato da cidade não chegou"
	ids.sort()
	var people: Array[String] = []
	for id in ids:
		var cell: Vector2i = app.store.npcs[id].cell
		people.append("%d@%d,%d" % [id, cell.x, cell.y])
	var seconds := int(app.clock_panel.status.get("atMs", 0)) / 1000
	return "casa: corpo=%s prédio=%d em=%d,%d relogio=%02d:%02d:%02d gente=%s" % [String(hud.npc_name).replace(" ", "_"), inside(app),
		floori(hud.fine.x), floori(hud.fine.y), seconds / 3600, seconds / 60 % 60, seconds % 60, "|".join(people)]


## Espera o corpo chegar ao móvel e começar o uso ("" = começou). Só vale com o mundo andando no tempo de quem joga.
static func use_started(app: Node, limit_s: float) -> String:
	var busy = app.player_hud.busy
	var until := Time.get_ticks_msec() + int(limit_s * 1000.0)
	while Time.get_ticks_msec() < until:
		if busy.active() and busy.action == "use" and busy.phase == "do":
			return ""
		await app.get_tree().create_timer(0.1).timeout
	return "o corpo não começou o uso em %d s (%s)" % [int(limit_s), "a caminho" if busy.active() else "parado"]


## Pede o uso e diz se o motor aceitou. Pedido que o motor recusa, ou que o corpo nem chegou a fazer, volta com o motivo ("" = aceito).
static func use(app: Node, entry: Dictionary) -> String:
	var hud = app.player_hud
	var heard := {"done": false, "why": "o corpo não fez o pedido"}
	var on_acted := func(_verb: String) -> void: heard.done = true
	var on_warning := func(text: String) -> void: heard.why = text
	hud.acted.connect(on_acted)
	hud.warning.connect(on_warning)
	await hud.interact(entry)
	hud.acted.disconnect(on_acted)
	hud.warning.disconnect(on_warning)
	return "" if heard.done else String(heard.why)
