extends "res://tests/test_base.gd"
## #1366: o celular só mostra o que o motor diz e devolve o verbo de cada botão; sair do emprego e entregar as chaves pedem confirmação.

const PhoneView := preload("res://Scenes/phone/phone_view.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const PhoneButton := preload("res://Scenes/phone/phone_button.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")

const PHONE := {"id": 7, "name": "Celular", "owner": "Marina",
	"contacts": [{"id": 9, "name": "Rafael", "relation": "Casados", "affection": 80,
		"notes": [{"id": 3, "mine": false, "text": "Oi, Marina!", "when": "19h", "amount": 0, "reply": null, "canAnswer": true}],
		"messages": [{"verb": "message:9:how", "label": "Perguntar como vai", "why": null}, {"verb": "message:9:joke", "label": "Mandar uma piada", "why": "você já mandou isso; espere 3 h"}]}],
	"bank": {"wallet": 1200, "house": 1500, "maxTransfer": 5000, "bills": [{"id": "aluguel", "name": "Aluguel", "open": 240, "fee": 0, "dueMs": 1, "cut": false, "late": true, "usage": 0, "dueText": "Vence hoje"}],
		"moves": [{"text": "Para Rafael", "amount": -20, "when": "ontem"}]},
	"work": {"searched": true, "job": {"title": "Auxiliar", "wagePerHour": 9, "startHour": 9, "hours": 8, "nextTitle": "Analista", "nextWagePerHour": 14, "good": 1, "promoteAfter": 3, "promoteAt": 65},
		"listings": [{"career": "ensino", "careerName": "Ensino", "employer": 4, "title": "Monitora", "wagePerHour": 8, "startHour": 8, "hours": 6, "free": 1, "chance": 0.55}],
		"careers": [{"id": "ensino", "name": "Ensino", "levels": [{"title": "Monitora", "wagePerHour": 8, "startHour": 8, "hours": 6, "minSkill": 0}, {"title": "Professora", "wagePerHour": 15, "startHour": 8, "hours": 6, "minSkill": 20}]}, {"id": "beleza", "name": "Beleza", "here": false, "levels": [{"title": "Aprendiz", "wagePerHour": 7, "startHour": 9, "hours": 8, "minSkill": 0}]}]},
	"housing": {"now": "Vocês não pagam aluguel onde moram.", "canLeave": true, "everyDays": 28,
		"offers": [{"verb": "rent:11", "building": 11, "name": "Casa do pomar", "rent": 240, "landlord": "Prefeitura", "free": 1, "floors": 1, "cells": 20, "x": 24, "y": 48}]}}


func _made(reply: Dictionary = {"status": 200, "body": PHONE}) -> Array:
	var transport := FakeTransport.new()
	transport.on("GET /players/p-1/phone", reply)
	transport.on("POST /players/p-1/interact", {"status": 200, "body": {"kind": "phone", "id": 0, "verb": "x", "quantity": 0, "value": 0, "note": "Feito.", "pose": {"npcId": 7, "playerId": "p-1", "x": 3, "y": 3}}})
	transport.on("POST /players/p-1/go", {"status": 200, "body": {}})
	var phone := PhoneView.new()
	phone.api = ApiClient.new(transport)
	phone.player_of = func() -> String: return "p-1"
	tree.root.add_child(phone)
	return [phone, transport]


func _press(phone: Node, text: String) -> void:
	for button in phone.find_children("*", "Button", true, false):
		if button.text == text:
			button.pressed.emit()
			return
	check(false, "não há o botão «%s»" % text)


func _verbs(transport) -> Array:
	return transport.bodies.get("POST /players/p-1/interact", []).map(func(b: Dictionary) -> String: return "%s:%s:%d" % [b.kind, b.verb, int(b.id)])


func _text_of(node: Node) -> String:
	var out := ""
	if node is Label or node is Button:
		out += node.text + "\n"
	for child in node.get_children():
		out += _text_of(child)
	return out


func test_a_message_an_answer_and_money_go_to_the_engine_as_verbs() -> void:
	var made := _made()
	var phone = made[0]
	check(await phone.open(), "abre")
	check(_text_of(phone).contains("Rafael  ·  Casados  ·  espera resposta"), _text_of(phone))
	phone.find_child("contact_9", true, false).pressed.emit()
	await phone.act("answer:3:yes")
	await phone.act("message:9:how")
	check(_text_of(phone).contains("Feito."), "o que o motor respondeu aparece")
	for button in phone.find_children("*", "Button", true, false):
		if button.text == "Mandar uma piada":
			check(button.disabled and button.tooltip_text.contains("espere 3 h"), "o motivo do motor")
	phone.find_child("amount", true, false).value = 25
	phone.find_child("send", true, false).pressed.emit()
	await wait_until(func() -> bool: return not phone.busy)
	eq(_verbs(made[1]), ["phone:answer:3:yes:0", "phone:message:9:how:0", "phone:send:9:25:0"])
	phone.queue_free()


func test_bank_jobs_and_homes_show_the_engine_and_ask_before_the_serious_ones() -> void:
	var made := _made()
	var phone = made[0]
	await phone.open()
	phone.show_app("bank")
	check(_text_of(phone).contains("1.200 moedas") and _text_of(phone).contains("−20"), _text_of(phone))
	_press(phone, "Pagar 240 moedas")
	await wait_until(func() -> bool: return not phone.busy)
	phone.show_app("jobs")
	check(_text_of(phone).contains("Próximo cargo: Analista") and _text_of(phone).contains("Chance de 55%") and _text_of(phone).contains("Monitora (8/h) → Professora (15/h, habilidade 20)") and _text_of(phone).contains("Beleza (sem vaga nesta cidade): "), _text_of(phone))
	_press(phone, "Candidatar-se")
	await wait_until(func() -> bool: return not phone.busy)
	_press(phone, "Pedir demissão…")
	eq(_verbs(made[1]).size(), 2, "o primeiro clique só pergunta")
	_press(phone, "Confirmar: deixar o emprego")
	await wait_until(func() -> bool: return not phone.busy)
	phone.show_app("homes")
	check(_text_of(phone).contains("Casa do pomar  ·  240 moedas a cada 28 dias"), _text_of(phone))
	_press(phone, "Alugar e mudar")
	await wait_until(func() -> bool: return not phone.busy)
	_press(phone, "Entregar as chaves…")
	eq(_verbs(made[1]), ["phone:pay:aluguel:0", "job:apply:ensino@4:7", "phone:quit:0", "phone:rent:11:0"])
	_press(phone, "Ir ver")
	check(await wait_until(func() -> bool: return not phone.is_open), "fecha e a pessoa vai a pé")
	eq(int(made[1].bodies["POST /players/p-1/go"][0].buildingId), 11)
	phone.queue_free()


class Hud extends RefCounted:
	var player_id := "p-1"
	var npc_id := 7
	var is_active := true


class Frame extends RefCounted:
	var visible := true


class FakeApp extends RefCounted:
	var player_hud := Hud.new()
	var player_frame := Frame.new()
	var buy_mode = null


func test_the_button_appears_only_after_the_engine_says_there_is_a_phone() -> void:
	for case in [[{"status": 200, "body": PHONE}, true], [{"status": 404, "body": {"error": "not_found: sem celular"}}, false]]:
		var made := _made(case[0])
		var button := PhoneButton.new()
		button.app = FakeApp.new()
		button.phone = made[0]
		check(not button.wanted(), "antes de saber, não mostra")
		button._learn()
		check(await wait_until(func() -> bool: return made[0].known_for == "p-1"), "perguntou")
		eq(button.wanted(), case[1])
		button.app.player_hud.npc_id = 9 # trocou de corpo com o mesmo jogador
		made[1].on("GET /players/p-1/phone", {"status": 404, "body": {"error": "not_found: sem celular nesta idade"}})
		button._learn()
		check(await wait_until(func() -> bool: return made[0].known_for == "p-1" and not made[0].busy), "perguntou de novo")
		check(not button.wanted(), "a criança não tem celular")
		button.app.player_hud.is_active = false
		button._learn()
		eq(made[0].known_for, "")
		button.free()
		made[0].queue_free()


func test_no_phone_in_this_world_says_why_and_the_key_is_t() -> void:
	var made := _made({"status": 404, "body": {"error": "not_found: sem celular neste mundo ou nesta idade"}})
	var phone = made[0]
	var said: Array = []
	phone.warning.connect(func(text: String): said.append(text))
	check(not await phone.open(), "não abre")
	eq(said, ["Sem celular neste mundo ou nesta idade"])
	eq([phone.known_for, phone.exists], ["p-1", false])
	await phone.ask()
	eq(said.size(), 1, "perguntar para o botão não avisa nada")
	phone.forget()
	eq(phone.known_for, "", "outro corpo ou outro mundo: pergunta de novo")
	eq(PhoneButton.key(), KEY_T, "a de fábrica")
	PlayPrefs.use(1.0, false, 1.0, {"phone": KEY_L})
	eq(PhoneButton.key(), KEY_L, "a que o jogador pôs nas Opções")
	PlayPrefs.use(1.0, false, 1.0, {"map": KEY_T}) # quem joga deu o T a outra ação: o celular vai para uma tecla livre
	check(not PhoneButton.key() in [KEY_T, KEY_NONE], "nenhuma ação das Opções fica sem tecla")
	var button := PhoneButton.new()
	button.phone = phone
	phone.is_open = true
	var unknown := InputEventKey.new()
	unknown.pressed = true
	button._unhandled_key_input(unknown)
	check(phone.is_open, "a tecla sem código não fecha o celular")
	phone.is_open = false
	button.free()
	PlayPrefs.reset()
	phone.queue_free()
