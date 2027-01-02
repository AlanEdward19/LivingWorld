extends RefCounted
## Rotas HTTP não-streaming da API (relógio, lista de NPCs, ficha, catálogo, resumos). Toda resposta
## com forma congelada em tests/contracts/shape.*.json é validada aqui; cenas e painéis só recebem
## `{ok, status, body}` e nunca montam rota nem leem código HTTP.
const WorldTime := preload("res://Contract/world_time.gd")

const ShapeValidator := preload("res://Contract/shape_validator.gd")
const JsonRaw := preload("res://Contract/json_raw.gd")

signal contract_error(route: String, errors: Array)

var transport
var validate_shapes := true


func _init(p_transport) -> void:
	transport = p_transport


func _fetch(path: String, shape_name: String = "", extra_headers: Dictionary = {}) -> Dictionary:
	var response: Dictionary = await transport.request("GET", path, null, extra_headers)
	return _checked(path, response, shape_name)


func _checked(route: String, response: Dictionary, shape_name: String, sample: int = 0) -> Dictionary:
	var result := {"ok": response.status == 200, "status": response.status, "body": response.body, "errors": []}
	if result.ok and validate_shapes and shape_name != "":
		var shape = ShapeValidator.load_shape(shape_name)
		if shape != null:
			var errors := ShapeValidator.validate(response.body, shape, "$", sample)
			if not errors.is_empty():
				result.ok = false
				result.errors = errors
				contract_error.emit(route, errors)
	return result


func clock_status() -> Dictionary:
	return await _fetch("/simulation/status", "simulation-status")


func clock_command(action: String) -> Dictionary:
	return await transport.request("POST", "/simulation/" + action)


func set_speed(ticks_per_second: float) -> Dictionary:
	return await transport.request("POST", "/simulation/speed", {"ticksPerSecond": ticks_per_second})


## #535 (AD-391): o degrau da régua do tempo que o observador escolhe: uma velocidade do mundo (vezes o tempo real) ou −1, o pulo.
func observer_speed(speed: int) -> Dictionary:
	return await transport.request("POST", "/simulation/observer-speed", {"speed": speed})


## #1466: «Avançar até»: o que este mundo oferece, o avanço agora, o pedido, a resposta de quem joga junto e as ordens (pause, resume, stop, close).
func advance_options() -> Dictionary:
	return await _fetch("/simulation/advance/options", "advance-options")


func advance() -> Dictionary:
	return await _fetch("/simulation/advance", "advance")


func advance_ask(body: Dictionary) -> Dictionary:
	return _checked("/simulation/advance", await transport.request("POST", "/simulation/advance", body, _player_headers()), "advance")


func advance_answer(player_id: String, agree: bool, body: String) -> Dictionary:
	return _checked("/simulation/advance/answer", await transport.request("POST", "/simulation/advance/answer",
		{"playerId": player_id, "agree": agree, "body": body if body != "" else null}, _player_headers()), "advance")


func advance_order(order: String, player_id: String = "") -> Dictionary:
	return _checked("/simulation/advance/" + order, await transport.request("POST", "/simulation/advance/" + order,
		{"playerId": player_id if player_id != "" else null}, _player_headers()), "advance")


## Identidade do mundo em andamento (ADR-0027): nome, período de origem ("" se desconhecido) e rótulos dos eixos de tecnologia.
## #1442: com `player_id`, diz também qual é o personagem próprio de quem joga (`own`), mesmo fora do mundo.
func world_info(player_id: String = "") -> Dictionary:
	return await _fetch("/world/info" + ("?playerId=" + player_id.uri_encode() if player_id != "" else ""), "world-info", _player_headers())


func world_calendar() -> Dictionary:
	return await _fetch("/world/calendar", "world-calendar")


## #243: as árvores cortadas (em parte ou até o toco) e a madeira de cada uma (`{trees:[{x,y,left,capacity,stage}]}`); a que ninguém
## tocou segue a regra do cliente.
## #1597: são milhares de zonas relidas a cada poucos segundos. `known` é a marca (`etag`) da resposta que já se tem: se nada mudou, vem
## 304 e nenhum corpo. Quando muda, a forma é conferida por amostra (AD-189): item a item parava o quadro.
func world_trees(known: String = "") -> Dictionary:
	var response: Dictionary = await transport.request("GET", "/world/trees", null, {"If-None-Match": known} if known != "" else {})
	var result := _checked("/world/trees", response, "world-trees", TREES_SAMPLE)
	result.etag = String(response.get("etag", ""))
	return result


const TREES_SAMPLE := 48


## #912: as incursões (a aberta e as que acabaram) e os universos conhecidos. A lista não tem forma congelada só dela: quem lê confere campo a campo.
func incursions() -> Dictionary:
	return await _fetch("/multiverse/incursions")


func universes() -> Dictionary:
	return await _fetch("/multiverse/universes")


## #912: a simulação sob demanda em curso (`stage`, `progress`, `done`); 404 = nenhuma. Cancelar só adia: amanhã o motor retoma.
func multiverse_job() -> Dictionary:
	return await transport.request("GET", "/multiverse/jobs/current")


func cancel_multiverse_job(job_id: String, player_id: String) -> Dictionary:
	return await transport.request("DELETE", "/multiverse/jobs/%s?playerId=%s" % [job_id.uri_encode(), player_id.uri_encode()])


## #308 (ADR-0072): o relevo que o motor usa: altura por canto de célula, rocha à mostra e grutas; mundo plano responde `width` 0.
func world_relief() -> Dictionary:
	return await _fetch("/world/relief", "world-relief")


## #308: as minas abertas: a boca e as células cavadas de cada uma (`{mines:[{workplaceId, spent, mouth, cuts}]}`).
func world_mines() -> Dictionary:
	return await _fetch("/world/mines", "world-mines")


## #1600: o retrato simples das cidades; `known` = as versões já desenhadas (`id:versão,...`), que não voltam. `viewer`: o corpo com que se olha, -1 = quem só assiste.
func far_cities(known: String, viewer: int) -> Dictionary:
	return await _fetch("/world/far-cities?playerNpcId=%d%s" % [viewer, "" if known == "" else "&known=" + known], "world-far-cities")


## #308: o corte vertical do mapa na linha de células `y` (uma coluna de camadas por célula, de oeste a leste).
func world_section(y: int) -> Dictionary:
	return await _fetch("/world/section?y=%d" % y, "world-section")


func action_catalog() -> Dictionary:
	return await _fetch("/visual/catalog/actions", "action-catalog")


## #225: `filters` aceita professionId, action e place (home|work|elsewhere|street), os filtros da lista do observador.
func npc_page(query: String, skip: int, take: int, city_id: String = "", filters: Dictionary = {}) -> Dictionary:
	var path := "/npcs?skip=%d&take=%d" % [skip, take]
	if query != "":
		path += "&q=" + query.uri_encode()
	if city_id != "":
		path += "&cityId=" + city_id.uri_encode()
	for key in ["professionId", "action", "place"]:
		if filters.has(key):
			path += "&%s=%s" % [key, str(filters[key]).uri_encode()]
	return await _fetch(path, "npc-directory")


func npc_detail(id: int) -> Dictionary:
	return await _fetch("/npcs/%d" % id, "npc-inspect")


## Marca (`on`) ou desmarca o NPC na watchlist: com ela o rastro de cognição é retido por inteiro.
func watch_npc(id: int, on: bool) -> Dictionary:
	var response: Dictionary = await transport.request("POST" if on else "DELETE", "/npcs/%d/watchlist" % id)
	return {"ok": response.status == 200, "status": response.status, "body": response.body}


## Publica o que a câmera observa (`scope` = {kind, cityId?, buildingId?}) ou, com `{}`, retira a fonte.
func observation_scope(source_id: String, scope: Dictionary) -> Dictionary:
	var response: Dictionary = await transport.request("POST", "/observation/scope", {"sourceId": source_id, "scope": scope if not scope.is_empty() else null})
	return {"ok": response.status == 200, "status": response.status, "body": response.body}


## Leitura do cérebro (AD-160b): a rede termo → grupo → ação de agora, os ganhos que o NPC aprendeu e o valor que ele dá ao
## próprio estado. Projeção do servidor; nada é gravado.
func npc_brain(id: int) -> Dictionary:
	var response: Dictionary = await transport.request("GET", "/npcs/%d/brain" % id)
	return {"ok": response.status == 200, "status": response.status, "body": response.body}


## "E se…?" do painel Cérebro: o servidor roda a decisão do NPC com estímulos sobrepostos; nada é gravado.
func decision_sandbox(id: int, overrides: Dictionary) -> Dictionary:
	var response: Dictionary = await transport.request("POST", "/npcs/%d/decision-sandbox" % id, overrides)
	return _checked("/npcs/%d/decision-sandbox" % id, {"status": response.status, "body": response.body}, "decision-sandbox")


# --- narrativas (crenças da comunidade, nunca a verdade do motor) ------------------------------

func biography(npc_id: int) -> Dictionary:
	return await _fetch("/narratives/biographies/%d" % npc_id, "narrative-biography")


func chronicle(city_id: String, period_start: int, period_end: int, top_k: int) -> Dictionary:
	return await _fetch("/narratives/chronicles?location=%s&periodStart=%d&periodEnd=%d&topK=%d" % [city_id.uri_encode(), period_start, period_end, top_k], "narrative-chronicle")


func reports() -> Dictionary:
	return await _fetch("/narratives/reports", "narrative-reports")


## Crenças vivas da comunidade (nunca `/history/truth`: é rota de motor).
func beliefs(city_id: String) -> Dictionary:
	return await _fetch("/history/beliefs?communityId=%s" % city_id.uri_encode(), "history-beliefs")


# --- jogador encarnado: sessão por token e canal persistente (ADR-0048, AD-197a) ----------------------------

class _Pending:
	signal done(reply: Dictionary)

var player_token := "" ## sessão do jogador (POST /sessions); vazio = modo local, o playerId vai na rota como antes
var player_channel = null ## canal persistente `/players/ws`; aberto, os comandos vão por ele (sem novo aperto de mão a cada clique)
var _player_seq := 0
var _player_pending: Dictionary = {} ## seq -> _Pending
const CHANNEL_TIMEOUT_S := 5.0


signal ghost_seen(seen: Dictionary) ## #783: o corpo viu, ouviu ou deixou de perceber um fantasma (`{how, text, npcId, x, y, floor, observable, appearance}`), empurrado pelo canal
signal mind_said(line: Dictionary) ## #207: a pessoa possuída respondeu ou pensou (`{kind, npcId, text, about, ...}`), empurrado pelo canal


## Pede uma sessão: devolve `{ok, status, body:{sessionToken, playerId}}` e guarda o token.
func create_session(player_id: String = "") -> Dictionary:
	# #271: o id guardado no disco vai junto: no modo local o servidor o aceita e o corpo preso por uma queda volta para quem reconecta (em servidor público ele é ignorado)
	var response: Dictionary = await transport.request("POST", "/sessions", {"playerId": player_id} if player_id != "" else null)
	var result := _checked("/sessions", {"status": response.status, "body": response.body}, "")
	if result.ok and result.body is Dictionary and String(result.body.get("sessionToken", "")) != "":
		player_token = String(result.body.sessionToken)
	else:
		result.ok = false
	return result


## Abre o canal persistente do jogador com o token da sessão (sem token, nada).
func open_player_channel() -> void:
	if player_token == "" or player_channel != null or not transport.has_method("open_channel"):
		return
	player_channel = transport.open_channel("/players/ws", {"Authorization": "Bearer " + player_token})
	player_channel.message.connect(_on_player_reply)
	player_channel.closed.connect(_drop_player_channel) # #542: método, não lambda (a lambda prendia o cliente no canal que ele guarda: vazava ao sair)


func close_player_channel() -> void:
	if player_channel != null:
		player_channel.close()
	_drop_player_channel()


func _drop_player_channel() -> void:
	player_channel = null
	ghost_seen.emit({"how": "gone"}) # #783: sem canal ninguém diz que ele se foi; ao voltar, o motor manda de novo o que ainda está lá
	for seq in _player_pending.keys():
		_player_pending[seq].done.emit({"status": 0, "body": null})
	_player_pending.clear()


func _on_player_reply(data) -> void:
	if data is Dictionary and data.get("push") == "mind": # #207: sem `seq`: ninguém pediu
		mind_said.emit(data)
		return
	if data is Dictionary and data.get("push") == "ghost": # #783
		ghost_seen.emit(data)
		return
	if not (data is Dictionary) or not _player_pending.has(int(data.get("seq", -1))):
		return
	var seq := int(data.seq)
	var pending = _player_pending[seq]
	_player_pending.erase(seq)
	var body = data.get("body") if bool(data.get("ok", false)) else {"error": data.get("error", "")}
	pending.done.emit({"status": int(data.get("status", 0)), "body": body})


func _player_headers() -> Dictionary:
	return {} if player_token == "" else {"Authorization": "Bearer " + player_token}


## Um comando do jogador: pelo canal persistente se estiver aberto, senão pela rota HTTP. Resposta igual nos dois caminhos.
func _player_command(command: Dictionary, method: String, path: String, body: Variant) -> Dictionary:
	if player_channel != null and player_channel.is_open():
		_player_seq += 1
		var seq := _player_seq
		var pending := _Pending.new()
		_player_pending[seq] = pending
		command["seq"] = seq
		if player_channel.send(command):
			Engine.get_main_loop().create_timer(CHANNEL_TIMEOUT_S).timeout.connect(func():
				if _player_pending.has(seq):
					_player_pending.erase(seq)
					pending.done.emit({"status": 0, "body": null}), CONNECT_ONE_SHOT)
			return await pending.done
		_player_pending.erase(seq)
	return await transport.request(method, path, body, _player_headers())


## #240: pausa de popup (só pelo canal persistente): o motor honra se este for o único jogador conectado; vence em 30 s sem renovar.
func player_hold(on: bool) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "hold", "on": on}, "POST", "/players/hold", {"on": on})
	return {"ok": response.status == 200, "held": response.body is Dictionary and bool(response.body.get("held", false))}


## #207: entra na mente da pessoa possuída (`inside` falso = saiu). Só pelo canal persistente: o que ela diz não tem rota HTTP.
func player_mind(inside: bool = true) -> Dictionary:
	return await _channel_only({"command": "mind", "inside": inside})


## Fala com ela; a resposta chega depois por `mind_said`.
func player_mind_say(text: String) -> Dictionary:
	return await _channel_only(preload("res://lang/lang.gd").tagged({"command": "mindSay", "text": text}))


func _channel_only(command: Dictionary) -> Dictionary:
	if player_channel == null or not player_channel.is_open():
		return {"ok": false, "status": 0, "body": null}
	var response: Dictionary = await _player_command(command, "", "", null)
	return {"ok": response.status == 200 and response.body is Dictionary, "status": response.status, "body": response.body}


func incarnate(npc_id: int, player_id: String) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "incarnate", "npcId": npc_id}, "POST", "/players/%d/incarnate" % npc_id, {"playerId": player_id})
	return _checked("/players/incarnate", {"status": response.status, "body": response.body}, "player-incarnate")


## #222 (AD-197e): posse plena, do admin (o transporte manda o X-Admin-Token) com a sessão do jogador: a pessoa não recusa ordens.
func player_possess(npc_id: int) -> Dictionary:
	var response: Dictionary = await transport.request("POST", "/players/%d/possess" % npc_id, {}, _player_headers())
	return _checked("/players/possess", {"status": response.status, "body": response.body}, "player-incarnate")


## #252 (sandbox do casal): troca de corpo. O motor solta o corpo conduzido SEM fazê-lo sumir (volta à vontade dele, na casa dele) e passa a
## conduzir `npc_id` no mesmo modo de posse; recusa (409/422) deixa o jogador no corpo de antes.
func player_switch(player_id: String, npc_id: int) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "switch", "npcId": npc_id}, "POST", "/players/%s/switch" % player_id.uri_encode(), {"npcId": npc_id})
	return _checked("/players/switch", {"status": response.status, "body": response.body}, "player-incarnate")


## AD-197q: de onde dá para sair como pessoa nova (`{cities:[{cityId,name,aggregateCount,detailedCount}]}`), do motor.
func player_origins() -> Dictionary:
	var response: Dictionary = await transport.request("GET", "/players/origins", null, _player_headers())
	return _checked("/players/origins", {"status": response.status, "body": response.body}, "player-origins")


## AD-197t: o que o criador oferece numa cidade (faixas, teto de dinheiro, ofícios, trajes, origens e as famílias com os papéis possíveis).
func player_city_options(city_id: String) -> Dictionary:
	var response: Dictionary = await transport.request("GET", "/players/origins/%s" % city_id.uri_encode(), null, _player_headers())
	return _checked("/players/origins/city", {"status": response.status, "body": response.body}, "player-city-options")


## AD-197t: a prévia que o motor valida da escolha (`spec`); só lê, nada vai ao registro. 409 com o motivo se for incoerente.
func player_character_preview(player_id: String, spec: Dictionary) -> Dictionary:
	var response: Dictionary = await transport.request("POST", "/players/%s/character/preview" % player_id.uri_encode(), spec, _player_headers())
	return _checked("/players/character/preview", {"status": response.status, "body": response.body}, "player-character-preview")


## AD-197t: cria a pessoa que o jogador montou e a encarna (nome, idade, traços, cidade, família ou chegada, dinheiro, aparência).
func player_character(player_id: String, spec: Dictionary) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "character", "spec": spec}, "POST", "/players/%s/character" % player_id.uri_encode(), spec)
	return _checked("/players/character", {"status": response.status, "body": response.body}, "player-character")


## AD-197q: uma amostra nova do agregado da cidade (`filter`: sex, minAge, maxAge, professionId, count). Cada pedido é registrado
## pelo motor; 409 com o motivo quando o agregado está vazio ou ninguém passa no filtro.
func player_candidates(player_id: String, city_id: String, filter: Dictionary = {}) -> Dictionary:
	var body := filter.duplicate()
	body["cityId"] = city_id
	var command := body.duplicate()
	command["command"] = "candidates"
	var response: Dictionary = await _player_command(command, "POST", "/players/%s/candidates" % player_id.uri_encode(), body)
	return _checked("/players/candidates", {"status": response.status, "body": response.body}, "player-candidates")


## AD-197q: entrar como o candidato `npc_id` da amostra `sample`: o motor materializa a pessoa e a encarna.
func player_create(player_id: String, city_id: String, npc_id: int, sample: int) -> Dictionary:
	var body := {"cityId": city_id, "npcId": npc_id, "sample": sample}
	var command := body.duplicate()
	command["command"] = "create"
	var response: Dictionary = await _player_command(command, "POST", "/players/%s/create" % player_id.uri_encode(), body)
	return _checked("/players/create", {"status": response.status, "body": response.body}, "player-create")


## `action` = nome da ação (Eat, Sleep, Work, Socialize, Idle, Buy, UsePower); "" devolve a escolha ao motor. `power_id` (AD-196)
## vai só com UsePower: o poder que o NPC porta (o servidor recusa com 400 o que ele não porta).
func player_action(player_id: String, action: String, power_id: String = "") -> Dictionary:
	var body := {"action": null if action == "" else action}
	if power_id != "":
		body["powerId"] = power_id
	var command := {"command": "action", "action": body.action}
	if power_id != "":
		command["powerId"] = power_id
	var response: Dictionary = await _player_command(command, "POST", "/players/%s/action" % player_id.uri_encode(), body)
	return _checked("/players/action", {"status": response.status, "body": response.body}, "player-action")


## AD-197e: um passo do personagem na direção (−1..1 em cada eixo): intenção, o motor decide onde ele chega (resposta com x, y).
func player_move(player_id: String, dx: int, dy: int) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "move", "dx": dx, "dy": dy}, "POST", "/players/%s/move" % player_id.uri_encode(), {"dx": dx, "dy": dy})
	return _checked("/players/move", {"status": response.status, "body": response.body}, "")


## AD-197k: o rumo do passo solto (milésimos por eixo; 0, 0 para); a resposta é a pose com a posição fina e a velocidade.
func player_walk(player_id: String, dx: int, dy: int, run: bool = false, wseq: int = 0, pace: int = 100, push: bool = false) -> Dictionary:
	var body := {"dx": dx, "dy": dy}
	if push:
		body["push"] = true # #1448: já encostado, só quer ir para lá: o corpo fica, e a pose diz o que barra
	if wseq > 0:
		body["wseq"] = wseq # #248: número do comando; a pose do motor devolve o último aplicado (`seq`)
	if run:
		body["run"] = true # #222: Shift corre; o motor decide se o corpo aguenta (cansado, anda)
		body["pace"] = pace # #1361: 0 = a corrida de qualquer pessoa; até 100 = quanto da corrida por poder
	var command := body.duplicate()
	command["command"] = "walk"
	var response: Dictionary = await _player_command(command, "POST", "/players/%s/walk" % player_id.uri_encode(), body)
	return _checked("/players/walk", {"status": response.status, "body": response.body}, "")


## #956: a pose do corpo sem mandar nada: o motor não anda, não para e não registra.
func player_pose(player_id: String) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "pose"}, "GET", "/players/%s/pose" % player_id.uri_encode(), null)
	return _checked("/players/pose", {"status": response.status, "body": response.body}, "")


## #248: a máscara de passos ao redor do corpo (a regra do chão do motor): `x`/`y` do canto, `size`, `floor`, `buildingId`, `crowdLimit`, `mask`.
func player_ground(player_id: String, radius: int = 8) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "ground", "r": radius}, "GET", "/players/%s/ground?r=%d" % [player_id.uri_encode(), radius], null)
	return _checked("/players/ground", {"status": response.status, "body": response.body}, "")


## #222: pular; o motor diz se o corpo consegue e quanto tempo fica no ar (`airMs`), ou 409 com o motivo.
func player_jump(player_id: String) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "jump"}, "POST", "/players/%s/jump" % player_id.uri_encode(), {})
	return _checked("/players/jump", {"status": response.status, "body": response.body}, "")


## #241: interrompe a ação que ocupa o corpo (cortar madeira...); o motor deixa a parte proporcional e devolve a pose, ou 409 sem ação.
func player_interrupt(player_id: String) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "interrupt"}, "POST", "/players/%s/interrupt" % player_id.uri_encode(), {})
	return _checked("/players/interrupt", {"status": response.status, "body": response.body}, "")


## AD-197d: golpe no NPC sob a mira; o motor valida o alcance e a vontade da pessoa possuída.
func player_strike(player_id: String, npc_id: int) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "strike", "npcId": npc_id}, "POST", "/players/%s/strike" % player_id.uri_encode(), {"npcId": npc_id})
	return _checked("/players/strike", {"status": response.status, "body": response.body}, "")


## #234: esquiva (janela curta de evitar o golpe); o motor responde a `pose` com `combat`, ou 409 na recarga da guarda.
func player_dodge(player_id: String) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "dodge"}, "POST", "/players/%s/dodge" % player_id.uri_encode(), {})
	return _checked("/players/dodge", {"status": response.status, "body": response.body}, "")


## #234: bloqueio (segurar a guarda): deixa passar só parte do golpe; 409 na recarga.
## #1446: `held` verdadeiro = quem joga segura o botão (ergue ou renova, sem recarga); falso = soltou; nulo = a janela curta.
func player_block(player_id: String, held = null) -> Dictionary:
	var said := {} if held == null else {"held": held}
	var response: Dictionary = await _player_command({"command": "block"}.merged(said), "POST", "/players/%s/block" % player_id.uri_encode(), said)
	return _checked("/players/block", {"status": response.status, "body": response.body}, "")


## AD-197d: o que o corpo alcança agora e o que dá para fazer ali (`{offers:[{kind,id,label,verbs,x,y,resources}]}`), do motor.
func player_reach(player_id: String) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "reach"}, "GET", "/players/%s/reach" % player_id.uri_encode(), null)
	return _checked("/players/reach", {"status": response.status, "body": response.body}, "player-reach")


## #235: as metas do corpo (nascem do estado do motor, cada uma com motivo, urgência e próximo passo) e o progresso das habilidades.
func player_goals(player_id: String, with_start: bool = false) -> Dictionary:
	## #238: `with_start` pede também o ponto de partida (casa, família, emprego, mata): só o guia da primeira posse usa
	var path := "/players/%s/goals" % player_id.uri_encode() + ("?start=true" if with_start else "")
	var response: Dictionary = await transport.request("GET", path, null, _player_headers())
	return _checked("/players/goals", {"status": response.status, "body": response.body}, "player-goals")


## #455: as falas que o corpo pode dizer a `npc_id` agora, do motor (texto, a interação que dispara, se vale e o motivo); escolher uma é `player_interact(..., "dialogue", npc_id, id)`.
func player_dialogue(player_id: String, npc_id: int) -> Dictionary:
	var response: Dictionary = await transport.request("GET", "/players/%s/dialogue/%d" % [player_id.uri_encode(), npc_id], null, _player_headers())
	return _checked("/players/dialogue", {"status": response.status, "body": response.body}, "player-dialogue")


## #235: o diário do corpo: o que o mundo registrou sobre ele e o que o jogador fez, os marcos de vida marcados.
func player_diary(player_id: String) -> Dictionary:
	var response: Dictionary = await transport.request("GET", "/players/%s/diary" % player_id.uri_encode(), null, _player_headers())
	return _checked("/players/diary", {"status": response.status, "body": response.body}, "player-diary")


## #1465: o diário com `news`, as notícias do personagem: o que ele viu ou lhe contaram, na versão dele.
func player_news(player_id: String) -> Dictionary:
	var response: Dictionary = await transport.request("GET", "/players/%s/diary?news=true" % player_id.uri_encode(), null, _player_headers())
	return _checked("/players/diary", {"status": response.status, "body": response.body}, "player-diary")


## AD-197d: interagir com uma oferta (porta, estoque, banca, cama, pessoa, casa); a recusa da vontade vem 409 com o motivo.
func player_interact(player_id: String, kind: String, id: int, verb: String, resource_id: int = -1, quantity: int = -1) -> Dictionary:
	var body := {"kind": kind, "id": id, "verb": verb}
	if resource_id >= 0:
		body["resourceId"] = resource_id
	if quantity > 0:
		body["quantity"] = quantity
	var command := body.duplicate()
	command["command"] = "interact"
	var response: Dictionary = await _player_command(command, "POST", "/players/%s/interact" % player_id.uri_encode(), body)
	return _checked("/players/interact", {"status": response.status, "body": response.body}, "player-interact")


## #264: o modo comprar lido do motor (catálogo com o estoque da loja, peças da casa, beleza dos cômodos, tintas, preço da obra); 404 sem casa própria.
func player_home(player_id: String) -> Dictionary:
	var response: Dictionary = await transport.request("GET", "/players/%s/home" % player_id.uri_encode(), null, _player_headers())
	return _checked("/players/home", {"status": response.status, "body": response.body}, "")


## #1366: o celular de quem se joga: contatos, mensagens, banco, vagas e imóveis. Só leitura; tudo se faz por `interact {kind:"phone"}`.
func player_phone(player_id: String) -> Dictionary:
	var response: Dictionary = await transport.request("GET", "/players/%s/phone" % player_id.uri_encode(), null, _player_headers())
	return _checked("/players/phone", {"status": response.status, "body": response.body}, "")


## #1566: os jornais que esta pessoa pode ler agora, as edições guardadas e as decisões que esperam por ela. Só leitura; tudo se faz por `interact {kind:"press"}`.
func player_press(player_id: String) -> Dictionary:
	var response: Dictionary = await transport.request("GET", "/players/%s/press" % player_id.uri_encode(), null, _player_headers())
	return _checked("/players/press", {"status": response.status, "body": response.body}, "")


## #264: o motor diz se o verbo de casa (`buy:objeto:andar:x:y:giro`, `wall:...`) vale agora e por quê, sem mudar nada (o fantasma verde ou vermelho).
func player_home_check(player_id: String, verb: String) -> Dictionary:
	var response: Dictionary = await transport.request("GET", "/players/%s/home/check?verb=%s" % [player_id.uri_encode(), verb.uri_encode()], null, _player_headers())
	return _checked("/players/home/check", {"status": response.status, "body": response.body}, "")


## AD-197c: o tempo como o jogador o vê (`GET /players/{id}/time`): o ritmo (Fast, RealTime, Accelerated, Manual), se ele pode
## pular o tempo agora (só quem joga sozinho), o pulo em curso e o que o acordou. O cliente só mostra o que o motor diz.
func player_time(player_id: String) -> Dictionary:
	var response: Dictionary = await transport.request("GET", "/players/%s/time" % player_id.uri_encode(), null, _player_headers())
	return _checked("/players/time", {"status": response.status, "body": response.body}, "player-time")


## AD-197c: dormir até a hora do dia `until_hour` (0..horas do dia − 1) ou, com −1, acelerando até descansar.
func player_sleep(player_id: String, until_hour: int = -1) -> Dictionary:
	var command := {"command": "sleep"}
	var body := {}
	if until_hour >= 0:
		command["untilHour"] = until_hour
		body["untilHour"] = until_hour
	var response: Dictionary = await _player_command(command, "POST", "/players/%s/sleep" % player_id.uri_encode(), body)
	return _checked("/players/sleep", {"status": response.status, "body": response.body}, "player-time")


## AD-197c: acelerar parado (o corpo fica à toa, o mundo corre e as necessidades caem).
func player_accelerate(player_id: String, until_return: bool = false) -> Dictionary:
	var command := {"command": "accelerate"}
	var body: Variant = null
	if until_return: # #267: "Pular para a volta do turno": o salto acaba quando alguém da casa volta do trabalho
		command["untilReturn"] = true
		body = {"untilReturn": true}
	var response: Dictionary = await _player_command(command, "POST", "/players/%s/accelerate" % player_id.uri_encode(), body)
	return _checked("/players/accelerate", {"status": response.status, "body": response.body}, "player-time")


## #267: ir até uma pessoa (`npcId`), um prédio (`buildingId`, a soleira) ou uma célula (`x`, `y`) pela rota do motor: o corpo anda sozinho; WASD ou interromper param. `label` é só o nome que se mostra.
func player_go(player_id: String, target: Dictionary, label: String = "") -> Dictionary:
	var body := target.duplicate()
	if label != "":
		body["label"] = label
	var command := body.duplicate()
	command["command"] = "go"
	var response: Dictionary = await _player_command(command, "POST", "/players/%s/go" % player_id.uri_encode(), body)
	return _checked("/players/go", {"status": response.status, "body": response.body}, "")


## #260: a velocidade do tempo do jogador: 0 pausa, 1 normal, 2 e 3 acelerados. Só quem joga sozinho; o motor valida (409 com outro jogador) e devolve o tempo.
func player_speed(player_id: String, speed: int) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "speed", "speed": speed}, "POST", "/players/%s/speed" % player_id.uri_encode(), {"speed": speed})
	return _checked("/players/speed", {"status": response.status, "body": response.body}, "player-time")


## AD-197c: encerrar o pulo de tempo (acordar).
## #220: a criança pequena cresce com o tempo acelerado até `until` ("birthday", o próximo aniversário, ou "playable", a idade em que o
## jogador conduz o dia). Só quem joga sozinho; o motor recusa (409) com o motivo.
func player_grow(player_id: String, until: String = "birthday") -> Dictionary:
	var response: Dictionary = await _player_command({"command": "grow", "until": until}, "POST", "/players/%s/grow" % player_id.uri_encode(), {"until": until})
	return _checked("/players/grow", {"status": response.status, "body": response.body}, "player-time")


func player_wake(player_id: String) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "wake"}, "POST", "/players/%s/wake" % player_id.uri_encode(), null)
	return _checked("/players/wake", {"status": response.status, "body": response.body}, "player-time")


## #1462: vasculhar a memória da pessoa possuída: ela cede um pouco e lembra uma coisa (`told`), uma vez por hora do mundo.
func player_persuade(player_id: String) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "persuade"}, "POST", "/players/%s/persuade" % player_id.uri_encode(), null)
	return {"ok": response.status == 200, "status": response.status, "body": response.body}


func player_logout(player_id: String) -> Dictionary:
	var response: Dictionary = await _player_command({"command": "logout"}, "POST", "/players/%s/logout" % player_id.uri_encode(), null)
	# #63 (AD-366): o carimbo do sumiço é opcional na forma (a pessoa possuída retoma a vida e não some); `away` e `dazed` dizem o que houve
	return _checked("/players/logout", {"status": response.status, "body": response.body}, "player-logout")


# --- console de admin (ADR-0015): o token vem de LW_ADMIN_TOKEN no transporte; o ator vai no cabeçalho -------

func _admin(method: String, path: String, actor: String, body: Variant, shape_name: String) -> Dictionary:
	var response: Dictionary = await transport.request(method, path, body, {"X-Admin-Actor": actor})
	return _checked(path, {"status": response.status, "body": response.body}, shape_name)


## Criação ao vivo (ADR-0033): corpo = item do cenário; exige o token de admin e o mundo fora de pausa de admin.
func admin_create_household(actor: String, body: Dictionary) -> Dictionary:
	return await _admin("POST", "/authoring/households", actor, body, "authoring-household")


func admin_create_workplace(actor: String, body: Dictionary) -> Dictionary:
	return await _admin("POST", "/authoring/workplaces", actor, body, "authoring-workplace")


func admin_pause(actor: String, reason: String, max_ticks: int) -> Dictionary:
	return await _admin("POST", "/admin/world/pause", actor, {"reason": reason, "maxMs": WorldTime.ms(max_ticks)}, "admin-pause")


## ADR-0050: entrou no mundo só para olhar; quem entra num corpo já entrou.
func enter_world() -> Dictionary:
	return await transport.request("POST", "/simulation/enter", {})


func admin_resume(actor: String) -> Dictionary:
	return await _admin("POST", "/admin/world/resume", actor, null, "admin-pause")


func admin_speed(actor: String, ticks_per_second: float) -> Dictionary:
	return await _admin("POST", "/admin/world/speed", actor, {"ticksPerSecond": ticks_per_second}, "admin-pause")


func admin_search(actor: String, query: String, kind: String) -> Dictionary:
	return await _fetch("/admin/search?q=%s&kind=%s" % [query.uri_encode(), kind.uri_encode()], "admin-search", {"X-Admin-Actor": actor})


func admin_audit(actor: String, from_tick: int) -> Dictionary:
	return await _fetch("/admin/audit?fromMs=%d" % WorldTime.ms(from_tick), "admin-audit", {"X-Admin-Actor": actor})


# --- economia (só leitura) ------------------------------------------------------------------

func treasury(city_id: String) -> Dictionary:
	return await _fetch("/cities/%s/treasury" % city_id.uri_encode(), "city-treasury")


## História da cidade (#125): `belief` é o que os moradores contam; `truth` só responde a quem tem a credencial de motor,
## e o servidor guarda o nome de quem leu.
func trajectory(city_id: String, view: String, actor: String = "admin") -> Dictionary:
	var token := OS.get_environment("LW_ENGINE_SCOPE_TOKEN")
	var headers := {"X-Engine-Scope": token, "X-Admin-Actor": actor} if view == "truth" and token != "" else {}
	return await _fetch("/cities/%s/trajectory?view=%s" % [city_id.uri_encode(), view], "city-trajectory-" + view, headers)


func workplace_trades(workplace_id: int) -> Dictionary:
	return await _fetch("/workplaces/%d/trades" % workplace_id, "workplace-trades")


## Tecnologias emergidas da cultura (sem nome, só o vetor: ADR-0013).
func technologies(culture_id: int) -> Dictionary:
	return await _fetch("/cultures/%d/technologies" % culture_id, "culture-technologies")


# --- conversa com NPC (só estas três rotas escrevem; o cliente não aplica nada ao mundo) -----

func conversation_start(npc_id: int) -> Dictionary:
	var response: Dictionary = await transport.request("POST", "/conversations/start", {"npcId": npc_id})
	return _checked("/conversations/start", {"status": response.status, "body": response.body}, "conversation-start")


## #707: `player_id` = de quem é o corpo que fala (no modo local; com sessão, o token diz): o motor ouve o nome por que chamou a pessoa.
func conversation_send(session_id: int, message: String, player_id: String = "") -> Dictionary:
	var said := {"sessionId": session_id, "message": message}
	if player_id != "":
		said["playerId"] = player_id
	var response: Dictionary = await transport.request("POST", "/conversations/send", said, _player_headers())
	return _checked("/conversations/send", {"status": response.status, "body": response.body}, "conversation-send")


func conversation_end(session_id: int) -> Dictionary:
	var response: Dictionary = await transport.request("POST", "/conversations/end", {"sessionId": session_id})
	return {"ok": response.status == 200, "status": response.status, "body": response.body}


## Comando explícito: transforma um morador anônimo do pool em NPC detalhado. O GET nunca faz isso.
func materialize_npc(id: int) -> Dictionary:
	var response: Dictionary = await transport.request("POST", "/npcs/%d/materialize" % id)
	return _checked("/npcs/%d/materialize" % id, {"status": response.status, "body": response.body}, "npc-inspect")


func interior_snapshot(building_id: int) -> Dictionary:
	return await _fetch("/visual/subscribe?scope=Interior&refId=%d&mode=Spectator" % building_id, "interior-subscribe")


## Retrato do mundo pela rota sem estado (só leitura): a camada `Roads` é relida daqui sem recarregar a cena (AD-177).
func world_snapshot(viewer := -1) -> Dictionary: # viewer: #1371, o corpo com que se olha (-1 = nenhum)
	return await _fetch("/visual/subscribe?scope=World&mode=Spectator&map=rows" + ("&playerNpcId=%d" % viewer if viewer >= 0 else ""), "world-subscribe")


func city_snapshot(city_id: String) -> Dictionary:
	return await _fetch("/visual/subscribe?scope=City&refId=%s&mode=Spectator" % city_id.uri_encode(), "city-subscribe")


## #575: o mesmo retrato, sem conferir o contrato aqui (o do mundo da metrópole leva mais de 1 s): quem pede confere fora do quadro.
func scope_picture(kind: String, ref_id: String = "") -> Dictionary:
	var ref := "&refId=" + ref_id.uri_encode() if ref_id != "" else ""
	var response: Dictionary = await transport.request("GET", "/visual/subscribe?scope=%s%s&mode=Spectator" % [kind, ref])
	return {"ok": response.status == 200 and response.body is Dictionary, "status": response.status, "body": response.body}


# --- mundos e períodos (menu principal) ---------------------------------------

## Cada período com o cartão do menu (AD-175): nome, época, descrição, pessoas, vilas, ofícios e tecnologia de partida.
func periods() -> Dictionary:
	return await _fetch("/periods", "periods")


# --- conta Claude do jogador (#1458) ------------------------------------------

## O estado da conta: ligada ou não, modelo, teto e gasto. Nunca traz a chave.
func llm_status() -> Dictionary:
	return await _fetch("/llm/status", "llm-status")


## Liga com a chave que o jogador colou. Ela só vai ao servidor deste computador; a de outro nunca a recebe (`not-local`).
func llm_account_link(key: String, chosen: Dictionary) -> Dictionary:
	if not is_local(String(transport.get("base_url")) if transport.get("base_url") != null else ""):
		return {"ok": false, "status": 0, "body": {"error": "not-local"}}
	return await _account("POST", "/link", chosen.merged({"key": key}))


## `enabled`, `accepted`, `model`, `dailyCapCents` e `chronicles` (as crônicas da cidade pela IA): só o que vier muda.
func llm_account_settings(body: Dictionary) -> Dictionary:
	return await _account("POST", "/settings", body)


func llm_account_test() -> Dictionary:
	return await _account("POST", "/test", null)


func llm_account_forget() -> Dictionary:
	return await _account("DELETE", "", null)


## A resposta boa é o estado novo; a recusa traz só `error`, o código do motivo.
func _account(method: String, path: String, body: Variant) -> Dictionary:
	var response: Dictionary = await transport.request(method, "/llm/account" + path, body)
	if response.status != 200:
		return {"ok": false, "status": response.status, "body": response.body}
	return _checked("/llm/account" + path, {"status": response.status, "body": response.body}, "llm-status")


## O endereço é deste computador ("" = transporte de teste, sem rede).
static func is_local(url: String) -> bool:
	if url == "":
		return true
	var host := url.get_slice("://", 1).get_slice("/", 0)
	if "@" in host: # "localhost:x@outro" vai para "outro"
		return false
	host = host.substr(0, host.find("]") + 1) if host.begins_with("[") else host.get_slice(":", 0)
	return host in ["localhost", "127.0.0.1", "[::1]"]


## #106: os pacotes de dado que o servidor tem. Servidor anterior: `ok` falso.
func packs() -> Dictionary:
	return await _fetch("/packs", "packs")


## #46: os modelos do criador (`kind`: family, plan, power, building, magic), guardados no servidor.
func creator_templates(kind: String) -> Dictionary:
	return await _fetch("/creator/templates?kind=%s" % kind, "creator-templates")


func save_creator_template(kind: String, template_name: String, block: String) -> Dictionary:
	return _said(await transport.request("POST", "/creator/templates", {"kind": kind, "name": template_name, "block": block}))


func delete_creator_template(id: String) -> Dictionary:
	return _said(await transport.request("DELETE", "/creator/templates/%s" % id.uri_encode()))


## Se um bloco serve (`body.error` nulo) e, de uma planta, os leitos, as vagas e os pontos de uso dela. Não guarda nada.
func check_creator_block(kind: String, block: String, scenario: String = "") -> Dictionary:
	return _said(await transport.request("POST", "/creator/check", {"kind": kind, "block": block, "scenarioJson": scenario if scenario != "" else null}))


## #1440: os cartões, as matérias, os preços e os poderes prontos com que se monta um poder.
func power_maker() -> Dictionary:
	return await _fetch("/creator/power-maker")


## O que o motor diz do poder em construção: se serve, o que faz e quanto deveria custar. Não guarda nada.
func weigh_power(block: String) -> Dictionary:
	return _said(await transport.request("POST", "/creator/power-maker/weigh", {"block": block}))


## #1371: o que se pode mudar no mundo mágico, com nomes de exemplo.
func creator_magic() -> Dictionary:
	return await _fetch("/creator/magic")


## Tudo o que um poder em dado pode usar: efeitos, custos e os campos da genética (#64).
func power_primitives() -> Dictionary:
	return await _fetch("/authoring/extraordinary/primitives", "extraordinary-primitives")


static func _said(response: Dictionary) -> Dictionary:
	var ok: bool = response.status >= 200 and response.status < 300
	var body = response.body
	var error := "" if ok else (String(body.get("error", "")) if body is Dictionary else "")
	return {"ok": ok, "status": response.status, "body": body, "error": error if ok or error != "" else "O mundo não respondeu."}


## `pack_ids` (#732): o catálogo com estes pacotes no lugar dos que o período traz; nulo = o do período como ele é.
func period_catalog(period_id: String, pack_ids: Variant = null) -> Dictionary:
	return await _fetch("/periods/%s/catalog" % period_id.uri_encode() + ("" if pack_ids == null else "?packs=" + ",".join(pack_ids).uri_encode()))


## Cenário do período como TEXTO cru (ver JsonRaw), com a seed trocada; "" se o período não carregou.
func period_scenario(period_id: String, seed_value: int) -> String:
	var response: Dictionary = await transport.request("GET", "/periods/%s" % period_id.uri_encode())
	if response.status != 200:
		return ""
	var scenario: String = JsonRaw.member(String(response.get("text", "")), "periodDefinition")
	return JsonRaw.replace_member(scenario, "Seed", str(seed_value)) if scenario != "" else ""


func world_preview(scenario_json: String, pack_ids: Array[String] = []) -> Dictionary:
	var response: Dictionary = await transport.request("POST", "/worlds/preview", _with_packs({"scenarioJson": scenario_json}, pack_ids))
	return {"ok": response.status == 200, "status": response.status, "body": response.body}


## A prévia que ninguém mais espera (saiu da tela, ou já pediu outra).
func cancel_world_preview() -> void:
	if transport.has_method("cancel"):
		transport.cancel("/worlds/preview")


## `start_running` (AD-175) pede o mundo já rodando; o servidor exige o token de admin da sessão (403 sem ele).
func world_create(scenario_json: String, world_name: String, period_id: String = "", start_running := false, pack_ids: Array[String] = [], life_id := "") -> Dictionary:
	var response: Dictionary = await transport.request("POST", "/worlds/create" + _running_query(start_running), _with_packs({"scenarioJson": scenario_json, "name": world_name, "periodId": period_id}.merged({"lifeId": life_id} if life_id != "" else {}), pack_ids))
	return {"ok": response.status == 200, "status": response.status, "body": response.body}


## Criação em segundo plano (AD-175): 202 com `jobId`, `statusUrl` e as etapas; o andamento vem de `world_create_job`.
func world_create_async(scenario_json: String, world_name: String, period_id: String = "", start_running := false, pack_ids: Array[String] = [], life_id := "") -> Dictionary:
	var response: Dictionary = await transport.request("POST", "/worlds/create/async" + _running_query(start_running), _with_packs({"scenarioJson": scenario_json, "name": world_name, "periodId": period_id}.merged({"lifeId": life_id} if life_id != "" else {}), pack_ids))
	return {"ok": response.status == 202, "status": response.status, "body": response.body}


## Etapa real em que a criação está (`stage`, `stageLabel`, `stageIndex` de `stageCount`), e no fim `result` ou `error`.
func world_create_job(status_url: String) -> Dictionary:
	return await _fetch(status_url, "world-create-job")


## Sem pacote escolhido o pedido é o de sempre. #812: num período que já pede pacotes vai a lista mesmo vazia: o jogador tirou todos.
func _with_packs(body: Dictionary, pack_ids: Array[String]) -> Dictionary:
	if not pack_ids.is_empty() or JsonRaw.member(String(body.scenarioJson), "Packs") != "":
		body["packIds"] = pack_ids
	return body


func _running_query(start_running: bool) -> String:
	return "?startRunning=true" if start_running else ""


# --- retoques do mundo recém-criado (autoria) ---------------------------------

func power_catalog() -> Dictionary:
	return await _fetch("/authoring/extraordinary/catalog")


## #692: o bloco `Presentation` do cenário (efeitos e formas por dado); 404 ou sem resposta = o mundo não tem.
## `viewer` (#1371): o corpo com que se olha, -1 = só assistindo; sem dizer, vem sem os lugares escondidos.
func power_presentation(viewer: Variant = null) -> Dictionary:
	return await _fetch("/extraordinary/presentation" + ("" if viewer == null else "?playerNpcId=%d" % int(viewer)))


## #1371: as fotos que se mexem e quem aparece nelas; vazio para o corpo que não as acha.
func power_pictures(viewer: int) -> Dictionary:
	return await _fetch("/extraordinary/pictures?playerNpcId=%d" % viewer)


## ADR-0073: os poderes, as formas e a energia do corpo do jogador; usar (em si, numa pessoa ou numa célula), carregar e trocar de forma.
## `height` (m, só no voo): a altura a que o corpo vai; menor que zero = não dita.
func player_powers(player_id: String) -> Dictionary:
	return _checked("/players/powers", await transport.request("GET", "/players/%s/powers" % player_id.uri_encode(), null, _player_headers()), "")


func player_power_use(player_id: String, power_id: String, npc_id: int = -1, cell: Variant = null, height: float = -1.0, risk: float = -1.0, held: Variant = null, cancel := false, pitch: Variant = null) -> Dictionary:
	var body := {"powerId": power_id}
	if pitch != null:
		body["pitch"] = pitch # #1361: quanto a mira sobe, em graus: o feixe vai para onde se olha
	if cancel:
		body["cancel"] = true # #1452: desistiu do que segurava: acaba sem sair
	if held is bool:
		body["held"] = held # #1452: verdadeiro enquanto se segura, falso ao soltar
	if risk >= 0.0:
		body["seenDeathPercent"] = risk # #1158: o risco que o jogador leu; se já subiu, o motor recusa
	if height >= 0.0:
		body["z"] = height
	if npc_id >= 0:
		body["npcId"] = npc_id
	elif cell is Vector2i:
		body["x"] = cell.x
		body["y"] = cell.y
	return await _power_command("power", "use", player_id, body)


## #1308: muda a altura de quem já voa por este poder; sem `height`, fica na de agora, que quem sabe é o motor. No chão, recusa: não decola.
func player_power_steer(player_id: String, power_id: String, height: float = -1.0) -> Dictionary:
	var body := {"powerId": power_id, "aloft": true}
	if height >= 0.0:
		body["z"] = height
	return await _power_command("power", "use", player_id, body)


## #1361: desliga o voo: o corpo cai dali.
func player_power_let_go(player_id: String, power_id: String) -> Dictionary:
	return await _power_command("power", "use", player_id, {"powerId": power_id, "aloft": true, "cancel": true})


## #1452: a barra de atalhos do personagem: `slots` são 9 espaços ("power:id", "form:id", "item:recurso" ou nulo); nulo = ele ainda não tem a sua.
func player_hotbar(player_id: String) -> Dictionary:
	return _checked("/players/hotbar", await transport.request("GET", "/players/%s/hotbar" % player_id.uri_encode(), null, _player_headers()), "")


func player_set_hotbar(player_id: String, slots: Array) -> Dictionary:
	return _checked("/players/hotbar", await _player_command({"command": "hotbar", "slots": slots}, "POST", "/players/%s/hotbar" % player_id.uri_encode(), {"slots": slots}), "")


## `verb`: "hold" leva o recurso da mochila na mão, "stow" guarda o que está nela, "use" come ou bebe uma unidade.
func player_hand(player_id: String, verb: String, resource_id: int = -1) -> Dictionary:
	var body := {"verb": verb}
	if resource_id >= 0:
		body["resourceId"] = resource_id
	return _checked("/players/hand", await _player_command({"command": "hand"}.merged(body), "POST", "/players/%s/hand" % player_id.uri_encode(), body), "")


func player_power_charge(player_id: String, on: bool) -> Dictionary:
	return await _power_command("charge", "charge", player_id, {"on": on})


## #1369: liga ou desliga a câmera lenta de quem tem o poder.
func player_power_focus(player_id: String, on: bool) -> Dictionary:
	return await _power_command("focus", "focus", player_id, {"on": on})


func player_power_form(player_id: String, form_id: String, risk: float = -1.0) -> Dictionary:
	var body := {"formId": form_id} if form_id != "" else {}
	if risk >= 0.0:
		body["seenDeathPercent"] = risk
	return await _power_command("form", "form", player_id, body)


func _power_command(command: String, route: String, player_id: String, body: Dictionary) -> Dictionary:
	var sent := body.duplicate()
	sent["command"] = command
	return _checked("/players/powers/" + route, await _player_command(sent, "POST", "/players/%s/powers/%s" % [player_id.uri_encode(), route], body), "")


## #1368: todo poder que se pode dar neste mundo (dele, dos pacotes e os do jogador), as origens e, com `npc_id`, o que essa pessoa já tem (`has`).
func powers_to_give(npc_id: int = -1) -> Dictionary:
	return await _fetch("/powers/catalog" + ("?npc=%d" % npc_id if npc_id >= 0 else ""), "power-catalog")


## `origin` = um id das origens do catálogo; sem ela é o comando antigo, só com poder que o mundo já tem.
func grant_power(npc_id: int, power_id: String, origin: String = "", mastery: String = "") -> Dictionary:
	var body := {"powerId": power_id}
	if origin != "":
		body["origin"] = origin
	if mastery != "":
		body["mastery"] = mastery
	var response: Dictionary = await transport.request("POST", "/authoring/npcs/%d/extraordinary/grant" % npc_id, body)
	return {"ok": response.status == 200, "status": response.status, "body": response.body}


func revoke_power(npc_id: int, power_id: String) -> Dictionary:
	var response: Dictionary = await transport.request("POST", "/authoring/npcs/%d/extraordinary/revoke" % npc_id, {"powerId": power_id})
	return {"ok": response.status == 200, "status": response.status, "body": response.body}


func rewrite_personality(npc_id: int, values: Dictionary) -> Dictionary:
	var response: Dictionary = await transport.request("PUT", "/authoring/npcs/%d/personality" % npc_id, values)
	return {"ok": response.status == 200, "status": response.status, "body": response.body}


func saved_worlds() -> Dictionary:
	return await _fetch("/worlds", "saved-worlds")


func load_saved_world(id: String, start_running := false) -> Dictionary:
	var response: Dictionary = await transport.request("POST", "/worlds/%s/load" % id.uri_encode() + _running_query(start_running))
	return _checked("/worlds/load", response, "")


## Novo nome (AD-175). Erro do servidor (vazio, longo demais, repetido) vem em `error`, já em frase para o jogador.
func rename_world(id: String, new_name: String) -> Dictionary:
	var response: Dictionary = await transport.request("POST", "/worlds/%s/rename" % id.uri_encode(), {"name": new_name})
	var body = response.body
	var error := String(body.get("error", "")) if body is Dictionary else ""
	return {"ok": response.status == 200, "status": response.status, "body": body, "error": error}


## Grava o mundo aberto agora (AD-175); `body.savedAtUtc` diz quando.
func save_world() -> Dictionary:
	var response: Dictionary = await transport.request("POST", "/world/save")
	return _checked("/world/save", {"status": response.status, "body": response.body}, "world-save")


func delete_saved_world(id: String) -> Dictionary:
	var response: Dictionary = await transport.request("DELETE", "/worlds/%s" % id.uri_encode())
	return {"ok": response.status == 204, "status": response.status, "body": response.body}
