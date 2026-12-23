extends "res://tests/test_base.gd"
## #679: servidor lento e canal que cai em sequência. Cada delta com lacuna pedia o seu replay; os que respondiam depois do primeiro
## pareciam ter lacuna e cada um assinava a cidade de novo, abrindo outro canal sem fechar o anterior (220 canais abertos e 554 snapshots
## em voo no log de 22/12): o cliente passava de 11 GB e caía. O servidor daqui responde depois de `latency` quadros e publica no canal.

const CursorStream := preload("res://Contract/cursor_stream.gd")
const Fx := preload("res://tests/fixtures.gd")
const Fake := preload("res://tests/fake_transport.gd")
const ReelSteps := preload("res://Scenes/dev/reel_steps.gd")


## Um servidor com relógio de quadros: `step()` anda um quadro. O estado do mundo é `sequence`; quem aplicou tudo está certo.
class SlowServer extends RefCounted:
	signal ticked()
	const FRAME_MS := 33
	var latency := 12 ## quadros até a resposta
	var frame := 0
	var sequence := 0
	var log_from := 0 ## o replay só tem deltas a partir daqui (retenção)
	var channels: Array = []
	var in_flight := {"subscribe": 0, "replay": 0}
	var most_in_flight := {"subscribe": 0, "replay": 0}
	var asked := {"subscribe": 0, "replay": 0}
	var most_channels := 0
	var snapshot_read_at := -1 ## o quadro em que o servidor leu o mundo do último snapshot

	func now_ms() -> int:
		return frame * FRAME_MS

	## Já provou o estouro: o teste para e falha, em vez de encher a memória da máquina.
	func blown() -> bool:
		return in_flight.subscribe + in_flight.replay > 60 or channels.size() > 200

	func step() -> void:
		if blown():
			return
		frame += 1
		ticked.emit()

	func publish() -> void:
		if blown():
			return
		sequence += 1
		for channel in open_channels():
			channel.push(Fx.delta(sequence - 1, sequence))

	func open_channels() -> Array:
		return channels.filter(func(c): return c.open)

	func wait(frames: int) -> void:
		var until := frame + frames
		while frame < until:
			await ticked

	func request(_method: String, path: String, _body: Variant = null, _headers: Dictionary = {}) -> Dictionary:
		var what := "replay" if "/replay" in path else "subscribe"
		asked[what] += 1
		in_flight[what] += 1
		most_in_flight[what] = maxi(most_in_flight[what], in_flight[what])
		var answer := {"status": 0, "body": null}
		await wait(latency / 2)
		if what == "subscribe": # o servidor lê o mundo no meio do caminho: a resposta já chega velha
			answer = {"status": 200, "body": Fx.snapshot(sequence)}
			snapshot_read_at = frame
		else:
			var since := int(path.get_slice("sinceSequence=", 1))
			var deltas: Array = []
			for seq in range(maxi(since, log_from), sequence):
				deltas.append(Fx.delta(seq, seq + 1))
			answer = {"status": 200, "body": deltas}
		await wait(latency - latency / 2)
		in_flight[what] -= 1
		return answer

	func open_channel(_path: String, _headers: Dictionary = {}):
		var channel := Fake.FakeChannel.new()
		channels.append(channel)
		most_channels = maxi(most_channels, open_channels().size())
		return channel


## O cliente do teste: o que ele aplicou, na ordem, e o maior número de sequência que ele viu.
func _client(server: SlowServer) -> Array:
	var stream = CursorStream.new(server, tree)
	stream.validate_shapes = false
	stream.sleeper = func(seconds: float) -> void: await server.wait(ceili(seconds * 1000.0 / SlowServer.FRAME_MS))
	if "now_ms" in stream:
		stream.now_ms = server.now_ms
	var applied: Array = []
	stream.snapshot_received.connect(func(e): applied.append(["snapshot", int(e.cursor.sequence)]))
	stream.delta_applied.connect(func(e): applied.append([int(e.fromCursor.sequence), int(e.toCursor.sequence)]))
	return [stream, applied]


## Todo delta aplicado continua o que veio antes (nada pulado, nada repetido): o mundo da tela é o do servidor.
func _broken_steps(applied: Array) -> int:
	var broken := 0
	var at := -1
	for step in applied:
		if step[0] is int and step[0] != at:
			broken += 1
		at = step[1]
	return broken


const MINUTE := 60000 / SlowServer.FRAME_MS


## A corrida real: o delta escapa entre o snapshot e o canal, e os seguintes chegam antes da resposta.
func test_a_slow_server_gets_one_request_at_a_time_and_the_world_stays_right() -> void:
	var server := SlowServer.new()
	var pair := _client(server)
	var stream = pair[0]
	stream.subscribe("City", "c-1")
	for i in MINUTE:
		if i % 6 == 0: # 5 deltas por segundo, como o servidor
			server.publish()
		server.step()
	eq(server.most_channels, 1, "um canal por escopo")
	eq(server.most_in_flight.subscribe, 1, "uma assinatura em voo por vez")
	check(server.most_in_flight.replay <= 1, "um replay em voo por vez, foram %d" % server.most_in_flight.replay)
	check(server.asked.subscribe <= 2, "assinaturas no minuto: %d" % server.asked.subscribe)
	for _i in server.latency * 3:
		server.step()
	eq(int(stream.cursor.sequence), server.sequence, "em dia com o servidor")
	eq(_broken_steps(pair[1]), 0, "nenhum delta pulado nem repetido")
	print("       679 lento: %d assinaturas/min, %d replays, canais=%d, em voo=%s" % [server.asked.subscribe, server.asked.replay, server.most_channels, server.most_in_flight])


func test_a_channel_that_keeps_falling_waits_longer_each_time_and_recovers() -> void:
	var server := SlowServer.new()
	var pair := _client(server)
	var stream = pair[0]
	stream.subscribe("City", "c-1")
	for i in 3 * MINUTE:
		if i % 6 == 0:
			server.publish()
		for channel in server.open_channels():
			if i % 15 == 0:
				channel.drop() # nenhum canal dura mais que meio segundo
		server.step()
	eq(server.most_channels, 1, "um canal por vez")
	check(server.asked.subscribe + server.asked.replay <= 3 * 14, "pedidos em 3 min: %s" % server.asked)
	check(server.most_in_flight.subscribe <= 1 and server.most_in_flight.replay <= 1, "um pedido em voo: %s" % server.most_in_flight)
	print("       679 caindo: %s em 3 min, em voo=%s" % [server.asked, server.most_in_flight])
	for i in MINUTE: # o canal parou de cair
		if i % 6 == 0 and i < MINUTE - server.latency * 3:
			server.publish()
		server.step()
	eq(stream.state, "online", "voltou")
	eq(int(stream.cursor.sequence), server.sequence, "e está em dia")
	eq(_broken_steps(pair[1]), 0, "nenhum delta pulado nem repetido")


## O replay já não tem o que faltou (retenção): um snapshot novo, pelo mesmo canal.
func test_a_gap_the_replay_cannot_fill_takes_one_snapshot_on_the_same_channel() -> void:
	var server := SlowServer.new()
	var pair := _client(server)
	var stream = pair[0]
	await _online(stream, server)
	server.sequence += 50
	server.log_from = server.sequence
	for i in server.latency * 6:
		if i % 3 == 0:
			server.publish()
		server.step()
	for _i in server.latency * 3:
		server.step()
	eq(server.asked.subscribe, 2, "a assinatura e um snapshot novo")
	eq(server.channels.size(), 1, "o canal é o mesmo")
	eq(int(stream.cursor.sequence), server.sequence)
	eq(_broken_steps(pair[1]), 0)


## Sem assinante o servidor não publica nem numera: depois da queda, um replay vazio não prova que nada mudou. Quem saiu da cidade nesse
## meio-tempo ficaria parado na tela para sempre.
func test_an_empty_replay_after_a_drop_takes_a_snapshot() -> void:
	var server := SlowServer.new()
	var pair := _client(server)
	var stream = pair[0]
	await _online(stream, server)
	server.open_channels()[0].drop()
	for _i in 200:
		server.step()
	eq(pair[1].filter(func(s): return s[0] is String).size(), 2, "o snapshot de agora entrou")
	eq(stream.state, "online")
	eq(server.open_channels().size(), 1)


## A queda no meio da recuperação de uma lacuna: o replay emenda, mas ninguém escutava depois dela. Se todos saíram da casa nesse
## intervalo não vem outro delta que mostre a lacuna, e as pessoas ficariam paradas na tela: vale um snapshot lido depois da queda.
func test_a_drop_while_the_gap_is_being_replayed_takes_a_snapshot_read_after_it() -> void:
	var server := SlowServer.new()
	var pair := _client(server)
	var stream = pair[0]
	await _online(stream, server)
	server.sequence += 1
	server.publish() # lacuna: o replay saiu
	for _i in server.latency - 2: # o servidor já leu o que faltava
		server.step()
	eq(server.in_flight.replay, 1, "o replay ainda não voltou")
	_drop_and_settle(server, stream, pair[1])


## O mesmo quando a lacuna já virou snapshot: o que estava em voo foi lido antes da queda, então outro é pedido.
func test_a_drop_while_the_gap_snapshot_is_in_flight_takes_another_one() -> void:
	var server := SlowServer.new()
	var pair := _client(server)
	var stream = pair[0]
	await _online(stream, server)
	server.sequence += 50
	server.log_from = server.sequence # o replay não emenda: vem o snapshot
	server.publish()
	while server.in_flight.subscribe == 0:
		server.step()
	for _i in server.latency - 2:
		server.step()
	eq(server.in_flight.subscribe, 1, "o snapshot ainda não voltou")
	_drop_and_settle(server, stream, pair[1])


func _drop_and_settle(server: SlowServer, stream, applied: Array) -> void:
	server.open_channels()[0].drop()
	var fell := server.frame
	for _i in 400: # nenhum delta: o mundo do escopo ficou quieto
		server.step()
	check(server.snapshot_read_at > fell, "snapshot lido depois da queda: leu no quadro %d, caiu no %d" % [server.snapshot_read_at, fell])
	eq(server.most_in_flight.subscribe, 1, "uma assinatura em voo por vez")
	eq(server.open_channels().size(), 1, "um canal aberto")
	eq(stream.state, "online")
	server.publish()
	eq(int(stream.cursor.sequence), server.sequence, "e os deltas voltam a entrar")
	eq(_broken_steps(applied), 0)


## O teto da fila: com uma resposta muito lenta chegam mais deltas do que cabem. Sai o mais velho, a memória não cresce, e como o que
## sobrou já não emenda com o replay entra um snapshot: o mundo da tela termina certo.
func test_the_deltas_waiting_for_a_very_slow_answer_have_a_ceiling() -> void:
	var server := SlowServer.new()
	var pair := _client(server)
	var stream = pair[0]
	await _online(stream, server)
	server.latency = CursorStream.HELD_MAX * 3
	server.sequence += 1
	var most := 0
	for _i in CursorStream.HELD_MAX * 3 - 1:
		server.publish()
		server.step()
		most = maxi(most, stream._held.size())
	eq(server.in_flight.replay, 1, "o replay ainda não voltou")
	eq(most, CursorStream.HELD_MAX, "a fila enche e para no teto")
	eq(int(stream._held[-1].toCursor.sequence), server.sequence, "o mais novo fica")
	server.latency = 12
	for _i in 100:
		server.step()
	eq(server.asked, {"subscribe": 2, "replay": 1}, "um replay e um snapshot novo")
	eq(stream._held.size(), 0, "a fila esvazia")
	eq(int(stream.cursor.sequence), server.sequence, "em dia com o servidor")
	eq(server.channels.size(), 1, "o canal é o mesmo")
	eq(_broken_steps(pair[1]), 0)


## Trocar de escopo no meio de uma recuperação abandona a antiga: nada dela entra no escopo novo.
func test_changing_scope_during_a_recovery_drops_the_old_one() -> void:
	var server := SlowServer.new()
	var pair := _client(server)
	var stream = pair[0]
	await _online(stream, server)
	server.sequence += 1
	server.publish() # lacuna: o replay saiu
	server.step()
	stream.subscribe("World")
	for _i in server.latency * 4:
		server.step()
	eq(server.open_channels().size(), 1, "só o canal do escopo novo")
	eq(stream.state, "online")
	server.publish()
	eq(int(stream.cursor.sequence), server.sequence, "o escopo novo recebe os deltas")
	eq(_broken_steps(pair[1]), 0)


func _online(stream, server: SlowServer) -> void:
	stream.subscribe("City", "c-1")
	for _i in server.latency + 2:
		server.step()
	eq(stream.state, "online", "assinado")


class Printed extends Logger:
	var lines: Array[String] = []

	func _log_message(message: String, _error: bool) -> void:
		lines.append(message.strip_edges())


class FakeApp extends Node:
	var api := {"transport": null}
	var world_view = null


## O motor não respondeu no fim da cena: a gravação diz o motivo (`reel-erro:` faz o gameplay-reel.sh sair com 1) e a cena fecha.
## (Erro de script faz o teste falhar: o runner os conta.)
func test_the_cut_step_reports_a_status_without_body_and_still_closes_the_scene() -> void:
	var app := FakeApp.new()
	app.api.transport = Fake.new() # sem rota: status 0, sem corpo
	ReelSteps.scene_name = "casa"
	var printed := Printed.new()
	OS.add_logger(printed)
	var known: bool = await ReelSteps.run_step(app, "cut", "")
	OS.remove_logger(printed)
	ReelSteps.scene_name = ""
	app.free()
	check(known, "o passo terminou")
	eq(printed.lines.filter(func(l): return l.begins_with("reel-erro: cut casa")).size(), 1, "o motivo: %s" % [printed.lines])
	eq(printed.lines.filter(func(l): return l.begins_with("reel-mark: end casa")).size(), 1, "a cena fecha no vídeo")
