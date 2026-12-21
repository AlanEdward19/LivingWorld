extends "res://tests/test_base.gd"
## #543 (auditoria AAA): o HUD do jogador. Em 1280x720, 1600x900 e 1920x1080, com o cartão cheio (humor, momentos, sete necessidades, a
## dica da necessidade), a barra da ação, a relação, dois avisos longos, a dica do E, a briga, o relógio, a meta, a velocidade e o guia:
## nada se sobrepõe, nada cobre o guia nem o painel da volta, nada fica no miolo (40% x 40%) e tudo cabe na tela. A barra da ação não anda
## com o mundo parado; a conversa mostra cada fala uma vez; a faixa de teclas só diz o que vale agora.

const PlayerFrame := preload("res://Scenes/player_frame.gd")
const InteriorStage := preload("res://Scenes/interior_stage.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const Toasts := preload("res://Scenes/toasts.gd")
const BodyBusy := preload("res://Scenes/body_busy.gd")
const ConversationWindow := preload("res://Scenes/conversation_window.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const ActionLabels := preload("res://Store/action_labels.gd")

const SIZES: Array[Vector2i] = [Vector2i(1280, 720), Vector2i(1600, 900), Vector2i(1920, 1080)]
const NEEDS := {"health": 100, "hunger": 52, "thirst": 100, "sleep": 92,
	"needRates": {"health": 0.0, "hunger": -4.0, "thirst": 2.0, "sleep": -1.0, "hygiene": -2.0, "fun": -1.5, "bladder": -6.0},
	"catalogNeeds": [{"id": "hygiene", "name": "Higiene", "value": 94, "urgent": false, "color": "4cc9b0"},
		{"id": "fun", "name": "Diversão", "value": 76, "urgent": false, "color": "e07ab0"},
		{"id": "bladder", "name": "Bexiga", "value": 18, "urgent": true, "color": "e0c34a"},
		{"id": "social", "name": "Social", "value": 61, "urgent": false, "color": "7aa0e0"}],
	"needHint": {"alert": "Você está com a bexiga cheia", "object": "Vaso"},
	"mood": {"emotionName": "Tranquilo", "reason": "Fome é a mais baixa (52%)", "icon": "calm", "color": "9fc9a2",
		"moments": [{"name": "Bem descansado", "value": 2, "hoursLeft": 3}, {"name": "Cheira mal", "value": -2}]}}
const RAFAEL := {"kind": "person", "id": 8, "label": "Rafael", "relation": {"stateLabel": "Casados", "mood": "Bem", "affection": 72, "trust": 62,
	"mineAffection": 72, "mineTrust": 62, "last": "Conversaram sobre o dia"}}
const LONG_TOASTS := ["Agora o tempo corre em tempo real (1 segundo de jogo por segundo). As teclas de número mudam a velocidade.",
	"Não foi dessa vez: o Escritório escolheu outra pessoa para a vaga de Auxiliar administrativo. Tente outra vaga no painel da carreira (O)."]


## O HUD numa "tela" do tamanho pedido (a janela headless não muda de tamanho: um Control faz o papel dela), cheio como no jogo.
func _screen(size: Vector2i, floors := false) -> Array:
	var host := Control.new()
	host.size = Vector2(size)
	tree.root.add_child(host)
	var frame := PlayerFrame.new()
	host.add_child(frame)
	frame.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	frame.visible = true
	var toasts := Toasts.new()
	toasts.compact = true
	host.add_child(toasts)
	frame.toasts = toasts
	if floors: # #595: dentro de uma casa de dois andares o rótulo "Andar 1 de 2" entra na pilha da base
		var stage := InteriorStage.new()
		host.add_child(stage)
		stage.active = true
		stage.floor_label.visible = true
		stage.floor_label.text = "Andar 1 de 2  (PgUp/PgDn)"
		stage.slot_sources.append(frame)
		frame.floor_label = stage.floor_label
	frame.set_speed({"canSetSpeed": true, "speed": 1, "speeds": [1, 3, 10, 60, 300]})
	frame.set_body("Marina Albuquerque", "Parado", NEEDS)
	frame.set_busy("Indo: Beber água…", 0.3)
	frame.set_switch("Rafael")
	frame.set_purse(120, null, Callable())
	frame.set_free_will(true)
	frame.set_relation(RAFAEL, 0)
	frame.set_clock("Dia 1 · 07:00 · Amanhecer · Verão · 13 °C · 300×")
	frame.goal_label.text = "Meta: Bater papo com Rafael · a 11 m, à frente e à direita, depois do corredor da cozinha"
	frame.set_prompt("Sofá: Sentar")
	frame.set_combat(1500, "Block", 0)
	frame.set_hint_context(true, true)
	for text in LONG_TOASTS:
		toasts.push(text)
	for i in 4:
		await tree.process_frame
	return [host, frame, toasts]


func _no_overlap(where: String, rects: Dictionary, others: Dictionary = {}) -> void:
	var keys := rects.keys()
	for i in keys.size():
		for j in range(i + 1, keys.size()):
			var a: Rect2 = rects[keys[i]]
			var b: Rect2 = rects[keys[j]]
			check(not a.intersects(b), "%s: %s %s não cobre %s %s" % [where, keys[i], a, keys[j], b])
		for other in others:
			check(not (rects[keys[i]] as Rect2).intersects(others[other]), "%s: %s %s não cobre o %s %s" % [where, keys[i], rects[keys[i]], other, others[other]])


func test_the_hud_never_overlaps_itself_the_guide_nor_the_middle_at_each_window_size() -> void:
	for size in SIZES:
		var made: Array = await _screen(size)
		var frame = made[1]
		frame.guide.steps = [{"title": "Quem você é", "text": "Você é Marina Albuquerque. Mora com Rafael na Rua das Acácias; a despensa tem comida para dois dias."}]
		frame.guide.index = 0
		frame.guide.visible = true
		frame.guide._show()
		for i in 3:
			await tree.process_frame
		var where := "%dx%d" % [size.x, size.y]
		var rects: Dictionary = frame.hud_layout()
		for key in ["card", "busy", "relation", "hints", "prompt", "guard", "cooldown", "clock", "goal", "speed", "toast0"]:
			check(rects.has(key), "%s: %s está na tela" % [where, key])
		var screen := Rect2(Vector2.ZERO, Vector2(size))
		var middle := PlayerFrame.middle_of(Vector2(size))
		for key in rects:
			check(screen.encloses(rects[key]), "%s: %s %s cabe na tela" % [where, key, rects[key]])
			check(not (rects[key] as Rect2).intersects(middle), "%s: %s %s fora do miolo %s" % [where, key, rects[key], middle])
		_no_overlap(where, rects, frame.popup_layout())
		made[0].queue_free()


## #595: dentro de casa o "Andar 1 de 2" ficava sobre a faixa de teclas. Agora é uma peça da pilha da base: nada da base se cobre, com e sem faixa de teclas.
func test_the_floor_label_stacks_above_the_key_strip_at_every_window_size() -> void:
	for size in SIZES:
		for strip in [true, false]:
			var made: Array = await _screen(size, true)
			var frame = made[1]
			frame.hints.visible = strip
			for i in 3:
				await tree.process_frame
			var where := "%dx%d faixa=%s" % [size.x, size.y, strip]
			var rects: Dictionary = frame.hud_layout()
			check(rects.has("floor"), "%s: o rótulo do andar está na tela" % where)
			check(rects.has("prompt") and rects.has("busy") and rects.has("card"), "%s: dica do E, barra da ação e cartão juntos" % where)
			_no_overlap(where, rects, frame.popup_layout())
			if strip:
				check((rects.floor as Rect2).end.y <= (rects.hints as Rect2).position.y, "%s: o andar %s fica acima da faixa %s" % [where, rects.floor, rects.hints])
			check(Rect2(Vector2.ZERO, Vector2(size)).encloses(rects.floor), "%s: o andar cabe na tela" % where)
			var toast_bottom := 0.0
			for key in rects:
				if String(key).begins_with("toast"):
					toast_bottom = maxf(toast_bottom, (rects[key] as Rect2).end.y)
			check(toast_bottom <= (rects.floor as Rect2).position.y + 0.5, "%s: os avisos terminam acima do andar" % where)
			made[0].queue_free()


## #595: no modo comprar (a moldura some, o rodapé do modo aparece) o rótulo do andar sobe acima do rodapé, que cresce com o texto.
func test_the_floor_label_stacks_above_the_buy_footer() -> void:
	const BuyMode := preload("res://Scenes/buy_mode.gd")
	for size in SIZES:
		var host := Control.new()
		host.size = Vector2(size)
		tree.root.add_child(host)
		var stage := InteriorStage.new()
		host.add_child(stage)
		var mode := BuyMode.new()
		host.add_child(mode)
		stage.slot_sources.append(mode)
		stage.active = true
		stage.floor_label.visible = true
		stage.floor_label.text = "Andar 1 de 2  (PgUp/PgDn)"
		mode.visible = true
		mode._reason.text = "Não cabe aqui: a peça encosta na parede do banheiro e bloqueia a porta."
		mode._hint.text = "Compre na loja: o móvel fica reservado em seu nome. Traga nas mãos, de carro ou peça a entrega; depois ele vai para o depósito da casa."
		for i in 3:
			await tree.process_frame
		var foot: Rect2 = mode._foot.get_global_rect()
		var floor_rect: Rect2 = stage.floor_label.get_global_rect()
		check(not floor_rect.intersects(foot), "%dx%d: o andar %s não cobre o rodapé %s" % [size.x, size.y, floor_rect, foot])
		check(floor_rect.end.y <= foot.position.y, "%dx%d: o andar fica acima do rodapé" % [size.x, size.y])
		host.queue_free()


## #595: o observador (sem HUD do jogador): o rótulo do andar fica acima da linha de ajuda da base, que ocupa HELP_BAND px.
func test_the_floor_label_clears_the_observer_help_line() -> void:
	for size in SIZES:
		var host := Control.new()
		host.size = Vector2(size)
		tree.root.add_child(host)
		var stage := InteriorStage.new()
		host.add_child(stage)
		stage.floor_label.visible = true
		stage.floor_label.text = "Andar 1 de 2  (PgUp/PgDn)"
		for i in 3:
			await tree.process_frame
		var rect: Rect2 = stage.floor_label.get_global_rect()
		check(rect.end.y <= float(size.y) - InteriorStage.HELP_BAND + 0.5, "%dx%d: o andar %s fica acima da linha de ajuda" % [size.x, size.y, rect])
		host.queue_free()


func test_the_hud_leaves_the_return_panel_alone() -> void:
	for size in SIZES:
		var made: Array = await _screen(size)
		var frame = made[1]
		frame.return_panel.open({"name": "Marina", "daysAway": 400, "ageYears": 31, "declaredDeadDaysAfter": 90, "declaredDeadBy": "a vila",
			"mourned": [{"name": "Rafael", "tie": "marido"}, {"name": "Ana", "tie": "irmã"}], "employed": false, "know": [{"name": "Rafael", "tie": "marido"}],
			"stillUnaware": [{"name": "Ana", "tie": "irmã"}]}, 365)
		frame.blocked = true # o painel é um popup: o app avisa a moldura (a dica do E sai do meio)
		for i in 3:
			await tree.process_frame
		var popups: Dictionary = frame.popup_layout()
		check(popups.has("return"), "%dx%d: o painel da volta está aberto" % [size.x, size.y])
		_no_overlap("%dx%d" % [size.x, size.y], frame.hud_layout(), popups)
		made[0].queue_free()


func test_a_long_toast_wraps_beside_the_card_instead_of_crossing_it() -> void:
	var made: Array = await _screen(Vector2i(1280, 720))
	var frame = made[1]
	var toasts = made[2]
	var card: Rect2 = frame.card.get_global_rect()
	for child in toasts.get_children():
		var rect: Rect2 = child.get_global_rect()
		check(rect.position.x >= card.end.x, "o aviso %s começa à direita do cartão %s" % [rect, card])
		check(rect.size.x <= PlayerFrame.TOAST_MAX_W + 1.0, "e quebra em linhas (%s px)" % rect.size.x)
	check(toasts.stack_height() <= toasts.max_height + 0.5, "a pilha cabe entre a dica do E e a faixa de teclas")
	made[0].queue_free()


func test_the_toast_lasts_four_seconds_in_the_player_mode() -> void:
	var toasts := Toasts.new()
	tree.root.add_child(toasts)
	toasts.compact = true
	toasts.push("Velocidade 3×.")
	toasts._process(Toasts.COMPACT_LIFETIME - 0.2)
	eq(toasts.visible_texts().size(), 1, "ainda na tela antes dos 4 s")
	toasts._process(0.3)
	eq(toasts.visible_texts(), [], "some aos 4 s")
	toasts.queue_free()


## Aceite: pausa de 5 s, a barra da ação varia 0%.
func test_the_action_bar_does_not_move_while_the_world_is_stopped() -> void:
	var busy := BodyBusy.new()
	busy.note_pose({"busy": {"action": "use", "label": "Sentar e comer", "phase": "do", "totalMs": 900000, "remainingMs": 882000}}, 0.0, 1.0)
	busy.hold(true, 1000.0)
	var frozen := busy.fraction(1000.0)
	eq(busy.fraction(6000.0), frozen, "5 s de pausa: a barra não anda")
	eq(busy.text(6000.0), busy.text(1000.0), "nem o que falta")
	check(not busy.expired(10000000.0), "parado, a ação não vence")
	busy.hold(false, 6000.0)
	check(absf(busy.fraction(7000.0) - (frozen + 1000.0 / 900000.0)) < 0.0001, "o tempo volta e ela segue de onde parou")


func test_the_hud_bar_stays_put_with_a_popup_open() -> void:
	var transport := FakeTransport.new()
	transport.on("POST /players/7/incarnate", {"status": 200, "body": {"npcId": 7, "playerId": "p-1"}})
	var hud := PlayerHud.new()
	hud.api = ApiClient.new(transport)
	hud.labels = ActionLabels.new()
	hud.player_id = "p-1"
	hud.frame = PlayerFrame.new()
	tree.root.add_child(hud)
	tree.root.add_child(hud.frame)
	await hud.incarnate(7, "Ana")
	hud.set_rpg(true)
	hud.apply_pose({"playerId": "p-1", "npcId": 7, "x": 3, "y": 4, "readyInMs": 6000, "fx": 3.5, "fy": 4.5, "speedMps": 1.4, "cellMeters": 1.5,
		"running": false, "busy": {"action": "gather", "untilMs": 900000, "totalMs": 6000, "remainingMs": 5000}})
	var popup := {"open": true}
	hud.input_blocked = func() -> bool: return popup.open # a roda, a conversa ou a mochila aberta: o motor segura o mundo
	await tree.process_frame
	var before: float = hud.frame.busy_bar.value
	var label: String = hud.frame.busy_label.text
	var started := Time.get_ticks_msec()
	while Time.get_ticks_msec() - started < 400:
		await tree.process_frame
	eq(hud.frame.busy_bar.value, before, "com o mundo parado a barra não anda (0%)")
	eq(hud.frame.busy_label.text, label, "nem o rótulo")
	popup.open = false
	started = Time.get_ticks_msec()
	while Time.get_ticks_msec() - started < 300:
		await tree.process_frame
	check(hud.frame.busy_bar.value > before, "fechado o popup, ela volta a andar (%s > %s)" % [hud.frame.busy_bar.value, before])
	hud.frame.queue_free()
	hud.queue_free()


## Aceite: duas falas enviadas, duas linhas do jogador e duas respostas, cada uma uma vez só na janela.
func test_each_line_of_the_conversation_shows_once() -> void:
	var transport := FakeTransport.new()
	transport.on("POST /conversations/start", {"status": 200, "body": {"decision": "Accepted", "sessionId": 5}})
	transport.on("POST /conversations/send", {"status": 200, "body": {"dialogue": "O dia mal começou, meu bem. Por enquanto, tudo em ordem.", "emotion": "friendly", "intent": "greet", "proposedActions": [], "fallback": "none", "ended": false, "source": "rules"}})
	var window := ConversationWindow.new()
	window.api = ApiClient.new(transport)
	window.game_style = true
	tree.root.add_child(window)
	await window.start(8, "Rafael")
	await window.send("Bom dia, Rafael! Como vai?")
	transport.on("POST /conversations/send", {"status": 200, "body": {"dialogue": "Agora estou comendo. Até aqui, tudo tranquilo.", "emotion": "friendly", "intent": "ask", "proposedActions": [], "fallback": "none", "ended": false, "source": "rules"}})
	await window.send("Oi amor, como foi seu dia?")
	await tree.process_frame
	eq(window.lines.filter(func(l): return l.who == "Você").size(), 2, "duas falas do jogador")
	eq(window.lines.filter(func(l): return l.who == "Rafael").size(), 2, "duas respostas")
	var shown: Array = []
	_texts(window, shown)
	for reply in ["O dia mal começou", "Agora estou comendo"]:
		eq(shown.filter(func(t): return reply in t).size(), 1, "'%s' aparece uma vez: %s" % [reply, shown])
	window.queue_free()


func _texts(node: Node, out: Array) -> void:
	if node is Label and (node as Label).is_visible_in_tree() and (node as Label).text != "":
		out.append((node as Label).text)
	for child in node.get_children():
		_texts(child, out)


func test_the_key_strip_says_only_what_works_now() -> void:
	var calm := PlayerFrame.hint_text(0, false, false)
	for key in ["R golpe", "bloquear", "esquivar", "tempo", "B comprar", "V paredes"]:
		check(not key in calm, "na rua, sem briga e sem o motor dizer as velocidades: sem '%s' (%s)" % [key, calm])
	var home := PlayerFrame.hint_text(5, false, true)
	check("0–5 tempo" in home and "B comprar" in home and "V paredes" in home, "em casa e com o tempo do motor: %s" % home)
	var fight := PlayerFrame.hint_text(0, true, false)
	check("R golpe" in fight and "bloquear" in fight and "esquivar" in fight, "numa briga, o combate: %s" % fight)
	eq(PlayerFrame.wheel_title(1), "O que fazer\n1 escolhe · Esc fecha", "uma linha na roda: '1 escolhe', não '1–1'")
	eq(PlayerFrame.wheel_title(8), "O que fazer\n1–8 escolhe · Esc fecha")
	eq(PlayerFrame.queue_text([{"label": "Beber água"}]), "Fila: 1 Beber água\n(Shift+1 tira da fila)", "fila de um: 'Shift+1', não 'Shift+1–1'")
	eq(PlayerFrame.queue_text([{"label": "Beber água"}, {"label": "Dormir"}]), "Fila: 1 Beber água · 2 Dormir\n(Shift+1–2 tira da fila)")


func test_the_e_prompt_names_what_is_at_hand_not_a_trip_to_the_shop() -> void:
	var entries := [{"text": "Ir à loja de móveis", "kind": "freight", "id": 3, "verb": "goto:shop", "resource": -1},
		{"text": "Pia: Beber água", "kind": "object", "id": 4, "verb": "use:drink", "resource": -1}]
	eq(PlayerHud.aimed_only(entries).map(func(e): return e.text), ["Pia: Beber água"], "a ida à loja fica na roda, não na dica do E")
	eq(PlayerHud.aimed_only([entries[0]]), [], "sem alvo, a dica não inventa um")


func test_the_slow_step_says_why_in_words() -> void:
	eq(PlayerFrame.ground_label({"slowPct": 22, "cause": "body", "terrain": 3, "terrainPct": 200}), "Chão pesado · passo 22% mais lento pelo peso e pela saúde",
		"o corpo que atrasa o passo diz o quê (antes 'Chão pesado −22% (corpo)')")


## A issue: no modo comprar a dica do rodapé saía cortada pela base da tela (o rodapé crescia para baixo com o texto que quebra).
func test_the_buy_footer_grows_up_and_stays_on_screen() -> void:
	const BuyMode := preload("res://Scenes/buy_mode.gd")
	for size in SIZES:
		var host := Control.new()
		host.size = Vector2(size)
		tree.root.add_child(host)
		var mode := BuyMode.new()
		host.add_child(mode)
		mode.visible = true
		mode._reason.text = "Não cabe aqui: a peça encosta na parede do banheiro e bloqueia a porta."
		mode._hint.text = "Compre na loja: o móvel fica reservado em seu nome. Traga nas mãos, de carro ou peça a entrega; depois ele vai para o depósito da casa."
		for i in 3:
			await tree.process_frame
		var foot: Rect2 = mode._foot.get_global_rect()
		check(foot.end.y <= float(size.y) + 0.5, "%dx%d: o rodapé %s termina na tela" % [size.x, size.y, foot])
		host.queue_free()


## #573: contraste WCAG do texto da faixa de teclas, composto como o motor desenha: fundo da faixa e texto, os dois vezes o alfa do nó, sobre o chão.
static func _lin(c: float) -> float:
	return c / 12.92 if c <= 0.04045 else pow((c + 0.055) / 1.055, 2.4)


static func _lum(c: Color) -> float:
	return 0.2126 * _lin(c.r) + 0.7152 * _lin(c.g) + 0.0722 * _lin(c.b)


func _strip_contrast(label: Label, ground: Color) -> float:
	var a := label.modulate.a
	var bg := ground
	var back = label.get_theme_stylebox("normal")
	if back is StyleBoxFlat:
		bg = ground.lerp(Color(back.bg_color, 1.0), back.bg_color.a * a)
	var fg: Color = label.get_theme_color("font_color")
	var text := bg.lerp(Color(fg, 1.0), fg.a * a)
	var hi := maxf(_lum(text), _lum(bg))
	var lo := minf(_lum(text), _lum(bg))
	return (hi + 0.05) / (lo + 0.05)


func test_the_key_strip_stays_readable_by_day_and_night_after_the_fade() -> void:
	var night := Color(0.05, 0.07, 0.15) # o piso azul-escuro da captura das 22:00
	var day := Color(0.75, 0.78, 0.70) # o chão claro do dia
	var made: Array = await _screen(SIZES[1])
	var frame = made[1]
	frame.rest_hints(0.05, 0.1)
	await wait_until(func(): return frame.hints.modulate.a < 0.85)
	await wait_until(func(): return frame.hints.modulate.a <= PlayerFrame.HINTS_DIM_ALPHA + 0.001 or frame.hints.modulate.a < 0.5)
	var dim: float = frame.hints.modulate.a
	check(dim > 0.5 and dim < 1.0, "discreta, mas não some: alfa %s" % dim)
	for ground in [night, day]:
		var ratio := _strip_contrast(frame.hints, ground)
		check(ratio >= 4.5, "contraste da faixa depois do fade >= 4,5:1 sobre %s: %.2f" % [ground, ratio])
	frame.set_hint_context(false, true) # muda o contexto: volta a 100%
	eq(frame.hints.modulate.a, 1.0, "mudou o contexto: a faixa volta a 100%")
	await wait_until(func(): return frame.hints.modulate.a < 0.85)
	var key := InputEventKey.new()
	key.keycode = KEY_W
	key.pressed = true
	frame._input(key)
	eq(frame.hints.modulate.a, 1.0, "uma tecla usada: a faixa volta a 100%")
	made[0].queue_free()
