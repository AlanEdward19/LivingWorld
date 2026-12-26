extends RefCounted
## #615: só medição: `bodies:<segundos>[,rótulo]` compara, duas vezes por segundo, onde cada pessoa está desenhada na rua com onde o motor a
## tem (`GET /admin/bodies`, a conta do alcance do golpe) e imprime a distância em metros de quem anda e de quem está parado. Quem está dentro de
## um prédio fechado não aparece na rua (o boneco espera na entrada; o lugar dele é do interior, ao abrir a casa) e sai à parte. O desenho é lido
## antes e depois do pedido e vale o do instante da resposta, pelo relógio de rota: a 60× o próprio pedido leva segundos de mundo.

const Grid := preload("res://Scenes/grid.gd")
const EVERY_S := 0.5


static func run(app: Node, arg: String) -> void:
	var seconds := float(arg.get_slice(",", 0)) if arg != "" else 30.0
	var label := arg.get_slice(",", 1) if "," in arg else ""
	var npcs = app.world_view.npcs
	var walking: Array = []
	var still: Array = []
	var inside: Array = []
	var worst: Array = []
	var clock_off := 0.0
	var until := Time.get_ticks_msec() + int(seconds * 1000.0)
	while Time.get_ticks_msec() < until:
		var before := _drawn(npcs)
		var tick_before: float = npcs.clock.tick
		var reply: Dictionary = await app.api.transport.request("GET", "/admin/bodies", null)
		if not reply.body is Dictionary or not reply.body.has("bodies"):
			print("bodies: ERRO: sem resposta do motor (", reply.get("status"), ")")
			return
		var tick_after: float = npcs.clock.tick
		var at := float(reply.body.atMs) / 3600000.0
		clock_off = maxf(clock_off, maxf(tick_before - at, at - tick_after) * 3600.0)
		var share := clampf((at - tick_before) / (tick_after - tick_before), 0.0, 1.0) if tick_after > tick_before else 1.0
		var after := _drawn(npcs)
		for body in reply.body.bodies:
			var id := int(body.id)
			if not before.has(id) or not after.has(id):
				continue
			var drawn: Vector2 = (before[id] as Vector2).lerp(after[id], share)
			var off := drawn.distance_to(Vector2(float(body.x), float(body.y))) * Grid.cell_meters
			var walks: bool = npcs.nodes[id].walk != null and not npcs.nodes[id].walk.done or body.action == "Travel"
			if body.get("inside", false) and not walks:
				inside.append(off)
				continue
			(walking if walks else still).append(off)
			worst.append([off, id, body.action, walks, _why(npcs.nodes[id], npcs.clock.tick)])
		await app.get_tree().create_timer(EVERY_S).timeout
	worst.sort_custom(func(a, b): return a[0] > b[0])
	print("bodies: %s andando %s | parado %s | dentro n=%d | relogio_fora_max_s=%.2f" % [label, _line(walking), _line(still), inside.size(), clock_off])
	var told := {}
	for entry in worst:
		if told.size() >= 8:
			break
		if not told.has(entry[1]):
			told[entry[1]] = true
			print("bodies-pior: %s %.2f m id=%d %s %s %s" % [label, entry[0], entry[1], entry[2], "andando" if entry[3] else "parado", entry[4]])


## #615: `slowwalk:<segundos>[,rótulo]`: quadro a quadro, o tempo (de mundo) que cada um passa a andar a menos de SLOW_MPS sem estar de pé, por
## motivo: `adiantado` (espera o motor), `cede` a passagem, ou `perna` (o passo que o motor deu à rota já é esse).
const SLOW_MPS := 0.8


static func slow(app: Node, arg: String) -> void:
	var label := arg.get_slice(",", 1) if "," in arg else ""
	var npcs = app.world_view.npcs
	var last := {} # id -> [rota, andado]
	var runs := {} # id -> [motivo, segundos]
	var ended := {"adiantado": [], "cede": [], "perna": []}
	var walked_s := 0.0
	var stood_s := 0.0
	var tick: float = npcs.clock.tick
	var until := Time.get_ticks_msec() + int(float(arg.get_slice(",", 0)) * 1000.0)
	while Time.get_ticks_msec() < until:
		await app.get_tree().process_frame
		var dt: float = (npcs.clock.tick - tick) * 3600.0
		tick = npcs.clock.tick
		if dt <= 0.0:
			continue
		for id in npcs.nodes:
			var walk = npcs.nodes[id].walk
			var why := ""
			if walk != null and not walk.done and not npcs.interior_hidden.has(id):
				var was = last.get(id)
				if was != null and was[0] == walk and walk._walked > 0.0:
					var mps: float = (walk._walked - was[1]) * Grid.cell_meters / dt
					if walk.waiting:
						stood_s += dt
					else:
						walked_s += dt
						if mps < SLOW_MPS:
							why = "perna" if walk.pace_mps() < SLOW_MPS + 0.02 else ("cede" if walk.give > 0.0 or walk.halt > 0.0 else "adiantado")
				last[id] = [walk, walk._walked]
			else:
				last.erase(id)
			if runs.has(id) and runs[id][0] != why:
				ended[runs[id][0]].append(runs[id][1])
				runs.erase(id)
			if why != "":
				runs[id] = [why, float(runs[id][1]) + dt if runs.has(id) else dt]
	for id in runs:
		ended[runs[id][0]].append(runs[id][1])
	var text := ""
	for why in ended:
		var spans: Array = ended[why]
		spans.sort()
		var sum := 0.0
		for s in spans:
			sum += s
		text += " | %s: %d vezes, %.1f s (%.2f%%), p95 %.2f s, max %.2f s" % [why, spans.size(), sum, 100.0 * sum / maxf(walked_s, 0.01),
			spans[int(spans.size() * 0.95)] if not spans.is_empty() else 0.0, spans[-1] if not spans.is_empty() else 0.0]
	print("slowwalk: %s andando=%.0f s de_pe=%.0f s%s" % [label, walked_s, stood_s, text])


static func _drawn(npcs) -> Dictionary:
	var out := {}
	for id in npcs.nodes:
		var actor = npcs.nodes[id]
		if not npcs.interior_hidden.has(id) and is_instance_valid(actor):
			out[id] = Vector2(actor.position.x, actor.position.z)
	return out


static func _why(actor, tick: float) -> String:
	var walk = actor.walk
	if walk == null:
		return "sem rota, celula=%s" % actor.cell
	return "rota: atraso_saida=%.1fs trecho_antes=%.1fm falta=%.1fm fim_motor=%.1fs propria=%s espera=%s" % [(walk.from_tick - walk.start_tick) * 3600.0,
		walk.lead * Grid.cell_meters, walk.left() * Grid.cell_meters, (walk.end_tick - tick) * 3600.0, walk.own, walk.waiting]


static func _line(values: Array) -> String:
	if values.is_empty():
		return "n=0"
	values.sort()
	var over := values.filter(func(v): return v > 1.0).size()
	return "n=%d p50=%.2f p95=%.2f max=%.2f m acima_de_1m=%.1f%%" % [values.size(), values[values.size() / 2], values[int(values.size() * 0.95)], values[-1], 100.0 * over / values.size()]
