extends RefCounted
## #695: o que a tela do multiverso pergunta ao motor e o que manda. Só repassa: instante, risco, custo e chegada são do servidor.

const POLL_S := 0.3 ## de quanto em quanto se pergunta o andamento de uma simulação longa

var api
var available := false ## o mundo aberto liga o bloco Multiverse
var asked := false
var universes: Array = []
var timeline: Dictionary = {}
var incursions: Array = [] ## as em curso primeiro
var collides := false ## o servidor conhece as colisões entre universos (#691); servidor de antes = 404
var _previews := {} ## pedido -> resposta (com a tela aberta o mundo está parado e o passado não muda; limpa ao recarregar)


func _init(p_api) -> void:
	api = p_api


## O mundo aberto tem linhas do tempo? (409 = não liga o bloco; servidor antigo = 404)
func probe() -> bool:
	var response: Dictionary = await api._fetch("/multiverse/preview")
	asked = response.status != 0
	available = response.ok
	return available


## Lê os universos e a linha aberta (com `player_id`, só o que o personagem sabe dela). Falso se o servidor não respondeu.
func load_all(player_id: String = "") -> bool:
	_previews.clear()
	var list: Dictionary = await api._fetch("/multiverse/universes")
	var line: Dictionary = await api._fetch("/multiverse/timeline?limit=60" + ("&playerId=" + player_id.uri_encode() if player_id != "" else ""), "multiverse-timeline",
		api._player_headers() if player_id != "" else {})
	if not list.ok or not line.ok:
		return false
	universes = list.body
	timeline = line.body
	await load_incursions()
	return true


func load_incursions() -> void:
	var response: Dictionary = await api._fetch("/multiverse/incursions")
	collides = response.ok and response.body is Array
	incursions = response.body if collides else []


## A colisão em curso do universo aberto ({} = nenhuma).
func collision() -> Dictionary:
	var here := String(current().get("id", ""))
	for incursion in incursions:
		if incursion.get("endedMs") == null and here in incursion.universes:
			return incursion
	return {}


## Começa uma colisão com `universe_id`, por ordem de quem criou o mundo. Vazio = começou.
func start_incursion(universe_id: String) -> String:
	return await _incursion("/multiverse/incursions", {"universeId": universe_id})


## Quem criou o mundo fecha a fenda de vez.
func mend_incursion(id: String) -> String:
	return await _incursion("/multiverse/incursions/%s/mend" % id.uri_encode(), {})


func _incursion(path: String, body: Dictionary) -> String:
	var response: Dictionary = await api.transport.request("POST", path, body, {})
	if response.status in [200, 202]:
		return ""
	if response.body is Dictionary and String(response.body.get("error", "")).begins_with("Multiverse.Incursions:"):
		return "Neste mundo os universos não colidem. Dá para ligar isso ao criar um mundo novo."
	return refusal(response)


## Só os universos: qual deles está aberto agora.
func look() -> Dictionary:
	var list: Dictionary = await api._fetch("/multiverse/universes")
	if list.ok:
		universes = list.body
	return list


func universe(id: String) -> Dictionary:
	for u in universes:
		if String(u.id) == id:
			return u
	return {}


func current() -> Dictionary:
	for u in universes:
		if bool(u.get("isCurrent", false)):
			return u
	return {}


## A linha de onde todas saem (a primeira da lista do servidor).
func root() -> Dictionary:
	return universes[0] if not universes.is_empty() else {}


func preview_instant(at_ms: int, player_id: String, power_id: String = "") -> Dictionary:
	return await _preview("toMs=%d" % at_ms, player_id, power_id)


func preview_universe(id: String, player_id: String, power_id: String = "") -> Dictionary:
	return await _preview("universeId=%s" % id, player_id, power_id)


func _preview(what: String, player_id: String, power_id: String) -> Dictionary:
	return await _kept("/multiverse/preview?" + what + ("&playerId=" + player_id.uri_encode() if player_id != "" else "") + ("&powerId=" + power_id.uri_encode() if power_id != "" else ""), "multiverse-preview", api._player_headers() if player_id != "" else {})


func _kept(path: String, shape: String, headers := {}) -> Dictionary:
	if not _previews.has(path):
		var response: Dictionary = await api._fetch(path, shape, headers)
		if not response.ok:
			return response
		_previews[path] = response
	return _previews[path]


## Duas linhas no último dia que as duas já viveram. Com `player_id`, a resposta marca quem ele conhece.
func compare(a: String, b: String, player_id: String = "") -> Dictionary:
	return await _kept("/multiverse/diff?a=%s&b=%s&limit=40" % [a, b] + ("&playerId=" + player_id.uri_encode() if player_id != "" else ""), "multiverse-diff",
		api._player_headers() if player_id != "" else {})


## Apaga uma linha guardada (só quem criou o mundo), mesmo a marcada para ficar se `pinned`. Vazio = apagou; senão, por que não.
func remove(id: String, pinned: bool = false) -> String:
	var response: Dictionary = await api.transport.request("DELETE", "/multiverse/universes/" + id + ("?pinned=true" if pinned else ""))
	return "" if response.status in [200, 204] else refusal(response, "apagar a linha")


## `as_player`: vai com o meio do próprio corpo (paga e arrisca); senão é ordem de quem criou o mundo. Sem `player_id`, só a câmera vai.
## `power_id`: o poder (ou `object:<recurso>`) com que quem joga vai (#1167); vazio = o melhor que tiver. `seen`: o risco de morrer que ele leu, em % (#1158).
func jump(at_ms: int, player_id: String, as_player: bool, line_name: String = "", power_id: String = "", seen: Variant = null) -> Dictionary:
	return await _travel("/multiverse/jump", {"toMs": at_ms} if line_name == "" else {"toMs": at_ms, "name": line_name}, player_id, as_player, power_id, seen)


func enter(universe_id: String, player_id: String, as_player: bool, power_id: String = "", seen: Variant = null) -> Dictionary:
	return await _travel("/multiverse/enter", {"universeId": universe_id}, player_id, as_player, power_id, seen)


## #1167: a passagem que o jogador abre, as que ele percebe, se já está sendo levado e se sabe que dia é.
func crossing(player_id: String) -> Dictionary:
	return await api._fetch("/multiverse/crossing?playerId=" + player_id.uri_encode(), "multiverse-crossing", api._player_headers())


## Solta a tecla: desiste. A resposta é a de `crossing`, com o que isso custou em `last`; 409 = já não dava para voltar atrás.
func give_up(player_id: String) -> Dictionary:
	return await api.transport.request("DELETE", "/multiverse/crossing?playerId=" + player_id.uri_encode(), null, api._player_headers())



## #1174: o que ele responde a quem zela pela história (`return`, `mend`, `serve`, `leave` ou `refuse`). A resposta é a de `crossing`.
func answer_guardian(player_id: String, answer: String) -> Dictionary:
	return await _travel("/multiverse/guardian/answer", {"answer": answer}, player_id, true, "", null)


## As linhas que o personagem conhece, com o que ele lembra de cada uma.
func known(player_id: String) -> Dictionary:
	return await api._fetch("/multiverse/known?playerId=" + player_id.uri_encode(), "multiverse-known", api._player_headers())


func _travel(path: String, body: Dictionary, player_id: String, as_player: bool, power_id: String, seen: Variant) -> Dictionary:
	if power_id != "":
		body["powerId"] = power_id
	if seen != null:
		body["seenDeathPercent"] = seen
	if player_id != "":
		body["playerId"] = player_id
		body["asPlayer"] = as_player
	var response: Dictionary = await api.transport.request("POST", path, body, api._player_headers() if player_id != "" else {})
	var ok: bool = response.status in [200, 202] and response.body is Dictionary
	return {"ok": ok, "status": response.status, "body": response.body, "error": "" if ok else refusal(response)}


## O corpo que o jogador conduz agora, do lado do servidor (−1 = nenhum).
func body_of(player_id: String) -> int:
	if player_id == "":
		return -1
	var response: Dictionary = await api._fetch("/players/%s/diary" % player_id.uri_encode(), "", api._player_headers())
	return int(response.body.get("npcId", -1)) if response.ok and response.body is Dictionary else -1


func job(id: String) -> Dictionary:
	return await api._fetch("/multiverse/jobs/" + id, "multiverse-job")


func cancel(id: String, player_id: String) -> void:
	await api.transport.request("DELETE", "/multiverse/jobs/%s?playerId=%s" % [id, player_id.uri_encode()], null, api._player_headers() if player_id != "" else {})


## #1463: sem frase do servidor, o que houve e o que fazer. O número fica no diário do jogo, para quem o conserta.
const SILENT := "O mundo não respondeu. Espere um instante e tente de novo."
const GARBLED := "O jogo não entendeu a resposta do mundo. Feche o jogo, abra de novo e veja onde você está antes de tentar outra vez."
const GONE := "Esse lugar ou esse dia já não existe. Escolha outro."
const STRANGER := "O mundo não reconheceu você. Volte ao menu, entre de novo neste mundo e tente outra vez."
const BROKEN := "O mundo tropeçou ao %s. Espere um instante, veja como ficou e tente de novo." ## não promete que nada mudou: daqui não se sabe


static func _without_words(response: Dictionary, doing: String) -> String:
	var status := int(response.get("status", 0))
	push_warning("Passagem recusada sem frase: %d %s" % [status, response.get("errors", [])])
	if status in [200, 202]:
		return GARBLED
	if status in [401, 403]:
		return STRANGER
	return GONE if status == 404 else BROKEN % doing


## A recusa do servidor em português, sem o nome do campo na frente.
static func refusal(response: Dictionary, doing := "abrir a passagem") -> String:
	if int(response.get("status", 0)) == 0:
		return SILENT
	var body: Variant = response.get("body")
	var error := String(body.get("error", "")) if body is Dictionary else ""
	if error == "":
		return _without_words(response, doing)
	var cut := error.find(": ")
	while cut > 0 and not " " in error.substr(0, cut): # o nome do campo (e o do tipo de recusa) é para quem lê o contrato
		error = error.substr(cut + 2)
		cut = error.find(": ")
	return error[0].to_upper() + error.substr(1) + ("" if error.ends_with(".") else ".")
