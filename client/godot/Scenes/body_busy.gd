extends RefCounted
## #241: a ação em andamento que ocupa o corpo do jogador, como o motor a diz (`busy` da pose: `action`, `untilMs`, `totalMs`,
## `remainingMs`, aditivo e opcional). Só lê: o tempo que falta vem do motor em ms de mundo e aqui vira tempo real pela escala do relógio.
## O motor decide a duração e o que fica feito ao interromper; o cliente mostra a barra, anima o corpo e não manda passo enquanto dura.

## #255: a pose declarada pelo catálogo (já com o fallback do motor) -> o gesto em laço do rig procedural. O rig não muda: pose sem gesto cai em `rest`.
const POSE_GESTURE := {"work": "work", "eat": "eat", "sleep": "rest", "socialize": "talk", "idle": "rest", "buy": "give", "power": "reach",
	"talk": "talk", "hug": "hug", "kiss": "kiss", "laugh": "laugh", "argue": "argue", "plead": "plead"} ## #259: os gestos da interação social (o nome vem do catálogo; o que o cliente não conhece cai em "talk")

## ação do motor -> o que o corpo está fazendo ("Cortando madeira") e o gesto em laço do rig procedural (`npc_actor.GESTURES`)
const ACTIONS := {
	"gather": {"doing": "Cortando madeira", "gesture": "chop", "stopped": "Parou de cortar madeira."},
	"gather_fuel": {"doing": "Catando lenha", "gesture": "reach", "stopped": "Parou de catar lenha."}, ## #1338: a lenha do fogo de casa
	"work": {"doing": "Trabalhando", "gesture": "work", "stopped": "Parou de trabalhar."},
	"drink": {"doing": "Bebendo", "gesture": "drink", "stopped": "Parou de beber."},
	"sleep": {"doing": "Dormindo", "gesture": "rest", "stopped": "Parou de dormir."},
	"use": {"doing": "Usando", "gesture": "reach", "stopped": "Parou de usar."},
	"fire": {"doing": "No incêndio", "gesture": "", "stopped": "Você largou o balde."}, ## #746
	"social": {"doing": "Interagindo", "gesture": "talk", "stopped": "Parou."},
}

const BODY_LABELED := ["faint", "aid", "retch", "fire"] ## #746 (o incêndio) e #320/#322: tarefas do corpo (caído, acudindo, vomitando na rua) cujo nome é o rótulo do motor (`busy.label`), não "Ocupado"

var sex: Variant = null ## #593: o sexo do corpo (a ficha do motor; o HUD põe): "Ocupada" para a mulher
var action := ""
var use := "" ## #255: o uso do catálogo em curso (`busy.use`), o nome que o jogador lê (`label`), a fase (`walk`: o motor leva o corpo até a peça; `do`: a ação corre) e a pose declarada
var label := ""
var phase := ""
var use_pose := ""
var partner := -1 ## #259: na interação social, o outro corpo (id do NPC) para quem este se vira, e o gesto dele (`partnerPose`)
var partner_pose := ""
var initiator := false
var facing := 0.0 ## graus: para onde o corpo olha no lugar de uso
var slot := Vector2.INF ## o lugar de uso em células (fino), dito pelo motor
var total_ms := 0.0 ## duração em ms de mundo
var _end_msec := 0.0 ## instante real (Time.get_ticks_msec) em que acaba
var _real_total_ms := 0.0
var _factor := 1.0 ## ms de mundo por ms real em vigor (1 em tempo real na escala 1; ~28800 com o mundo acelerado a 8 h/s)
var untooled := false ## #205: corta sem ferramenta (o motor diz)
var units := 0 ## #243: na coleta, quantas unidades a sessão tira (o motor diz); a unidade k sai em k/units do tempo
var accelerated := false ## #241: o motor acelera o mundo até a ação acabar (jogador sozinho: salto de tempo)
var frozen := false ## #543: o mundo parou (pausa do jogador, do admin ou de popup): o que falta não anda, a barra fica onde está
var _frozen_left := 0.0 ## ms de mundo que faltavam quando o mundo parou
const SPEED_UP := 4.0 ## acima de quantas vezes o tempo real normal o rótulo diz "tempo acelerado"


func active() -> bool:
	return action != ""


## Lê a pose do motor: com `busy` guarda a ação e quando acaba (`scale`: tempo de mundo por tempo real); sem ela, limpa.
## Devolve true se o que se mostra mudou (começou, acabou ou outra ação).
func note_pose(pose: Dictionary, now_msec: float, scale: float) -> bool:
	var before := action
	var before_kind := kind()
	var busy: Variant = pose.get("busy")
	if not busy is Dictionary or String(busy.get("action", "")) == "":
		action = ""
		use = ""
		phase = ""
		partner = -1
		units = 0
		accelerated = false
		return before != ""
	action = String(busy.action)
	if action == "go": # #267: "ir até" é andar até o lugar pelo motor, como o uso de móvel na fase de ir: o resto do cliente já o entende (barra "Indo: …", WASD para)
		action = "use"
	use = String(busy.get("use", ""))
	label = String(busy.get("label", ""))
	phase = String(busy.get("phase", ""))
	use_pose = String(busy.get("pose", ""))
	partner = int(busy.get("with", -1)) if busy.get("with") != null else -1
	partner_pose = String(busy.get("partnerPose", "")) if busy.get("partnerPose") != null else ""
	initiator = bool(busy.get("initiator", false))
	facing = float(busy.get("facing", 0.0))
	slot = Vector2(float(busy.slotFx), float(busy.slotFy)) if busy.get("slotFx") != null else Vector2.INF
	units = int(busy.units) if busy.get("units") != null else 0 # o motor manda `units: null` fora da coleta
	untooled = busy.get("untooled") == true
	accelerated = bool(busy.get("accelerated", false))
	total_ms = maxf(1.0, float(busy.get("totalMs", 1)))
	var factor := maxf(scale, 0.001)
	_factor = factor
	_real_total_ms = total_ms / factor
	_end_msec = now_msec + float(busy.get("remainingMs", 0)) / factor
	_frozen_left = maxf(0.0, float(busy.get("remainingMs", 0))) # #543: lida com o mundo parado, a pose do motor diz o que falta e fica assim
	return before != action or before_kind != kind()


## A chave do que o corpo faz para o app animar: a ação, ou (#255) o uso com a pose dele; andando até a peça, `use:walk` (sem gesto).
func kind() -> String:
	if action == "social": # #259
		return "social:walk" if phase == "walk" else "social:%s" % use_pose
	if action != "use":
		return action
	return "use:walk" if phase == "walk" else "use:%s" % use_pose


func clear() -> void:
	action = ""
	use = ""
	partner = -1
	phase = ""
	units = 0
	accelerated = false


## O ritmo do mundo mudou (acelerou, voltou ao normal): o que falta em ms de mundo é o mesmo, o tempo real que ele leva é que muda.
## `base_scale` é a escala do tempo real normal (para dizer se está acelerado).
func retime(now_msec: float, factor: float, base_scale: float) -> void:
	factor = maxf(factor, 0.001)
	if not active():
		return
	accelerated = factor > maxf(base_scale, 0.001) * SPEED_UP
	if is_equal_approx(factor, _factor):
		return
	if frozen: # #543: parado, o que falta não muda; o ritmo novo vale quando o mundo voltar
		_factor = factor
		_real_total_ms = total_ms / factor
		return
	var left_world := maxf(0.0, _end_msec - now_msec) * _factor
	_factor = factor
	_end_msec = now_msec + left_world / factor
	_real_total_ms = total_ms / factor


## #543: o mundo parou (`on`) ou voltou a andar. Parado, o que falta em ms de mundo fica congelado (a barra e o "faltam" não andam com o
## tempo real: o motor não avança a ação); ao voltar, o fim é recontado a partir de agora pelo ritmo em vigor.
func hold(on: bool, now_msec: float) -> void:
	if on == frozen:
		return
	if on:
		_frozen_left = world_left_ms(now_msec)
		frozen = true
	else:
		frozen = false
		_end_msec = now_msec + _frozen_left / maxf(_factor, 0.001)


## O que falta, em ms de mundo.
func world_left_ms(now_msec: float) -> float:
	if not active():
		return 0.0
	return _frozen_left if frozen else maxf(0.0, _end_msec - now_msec) * _factor


## Segundos reais que faltam (0 vencida).
func seconds_left(now_msec: float) -> float:
	return world_left_ms(now_msec) / maxf(_factor, 0.001) / 1000.0


func expired(now_msec: float) -> bool:
	return active() and not frozen and now_msec >= _end_msec


## 0..1 do que já passou (do tempo de mundo, então segue o ritmo mesmo quando ele muda no meio).
func fraction(now_msec: float) -> float:
	if not active():
		return 0.0
	return clampf(1.0 - world_left_ms(now_msec) / maxf(total_ms, 1.0), 0.0, 1.0)


static func doing(kind: String) -> String:
	return String(ACTIONS.get(kind, {}).get("doing", "Em atividade")) # #593: sem gênero (não sabe de quem é)


static func gesture_for(kind: String) -> String:
	if kind == "use:walk" or kind == "social:walk":
		return ""
	if kind.begins_with("social:"):
		return String(POSE_GESTURE.get(kind.substr(7), "talk"))
	if kind.begins_with("use:"):
		return String(POSE_GESTURE.get(kind.substr(4), "rest"))
	return String(ACTIONS.get(kind, {}).get("gesture", "work"))


static func stopped(kind: String) -> String:
	return String(ACTIONS.get(kind, {}).get("stopped", "Parou."))


## "Cortando madeira — 40% · tempo acelerado": a linha da barra. Sem acelerar (mais de um jogador, ou ação curta), diz o que falta em
## horas e minutos de mundo ("· faltam 4 h 12 min"), para o jogador saber quanto vai demorar.
func name_now() -> String:
	if (action in ["use", "social"] or action in BODY_LABELED) and label != "":
		return label
	return doing(action)


func text(now_msec: float) -> String:
	if action in ["use", "social"] and phase == "walk":
		return "Indo: %s…" % label
	var line := "%s — %d%%" % [name_now(), roundi(fraction(now_msec) * 100.0)]
	if units > 1:
		line += " · %d de %d" % [mini(units, int(floor(fraction(now_msec) * units + 0.0001))), units] # #243: quantas já saíram
	if action == "gather" and untooled:
		line += " · sem ferramenta" # #205
	if accelerated:
		return line + " · tempo acelerado"
	var left := world_left_ms(now_msec)
	return line + (" · faltam " + left_text(left) if left >= 60000.0 else "")


## "4 h 12 min", "35 min": horas e minutos de mundo.
static func left_text(world_ms: float) -> String:
	var minutes := int(ceil(world_ms / 60000.0))
	var hours := minutes / 60
	return ("%d h %02d min" % [hours, minutes % 60]) if hours > 0 else "%d min" % minutes


## O que se diz quando o jogador tenta andar ocupado: nunca o erro cru do servidor.
func blocked_note() -> String:
	var word := preload("res://Scenes/gender_text.gd").pick(sex, "Ocupado", "Ocupada") # #593: no gênero do corpo
	return "%s: %s (%s para parar)" % [word, name_now().to_lower(), preload("res://Scenes/play_prefs.gd").label("jump")] # #574: a tecla das Opções


## #205: quanto o corte leva e, sem ferramenta, por que demora (`cut` da oferta da mata); "" quando o motor não diz.
static func cut_note(cut: Variant) -> String:
	if not cut is Dictionary:
		return ""
	if cut.get("noTool") == null:
		return " (cerca de %s)" % _about(float(cut.ms))
	var why := "a ferramenta da casa está em uso" if String(cut.noTool) == "in-use" else "sem ferramenta em casa"
	return " (%s: cerca de %s; com uma, %s)" % [why, _about(float(cut.ms)), _about(float(cut.get("tooledMs", 0)))]


## "54 h", "40 min": um tempo de mundo arredondado, para comparar.
static func _about(world_ms: float) -> String:
	return "%d h" % roundi(world_ms / 3600000.0) if world_ms >= 3600000.0 else left_text(world_ms)


## #255: a frase de quando o jogador para o uso (o nome vem do catálogo do motor).
func stopped_text() -> String:
	return "Parou: %s." % label if action in ["use", "social"] and label != "" else stopped(action)


## O erro do servidor em frase humana: sem prefixo técnico (`walk:`, `conflict:`, `go:`, `use:`...), sem número de ms, com inicial maiúscula
## e ponto final. O jogador nunca vê o texto cru. #599: todo prefixo de comando sai (palavra minúscula sem acento seguida de ":" no começo,
## como o motor escreve `"{Conflict} go: ..."`), não só os de uma lista: o "Go: o corpo está ocupado" de antes vinha de um que faltava.
static func human_error(raw: String) -> String:
	var text := strip_command(raw)
	var open := text.find(" (faltam")
	if open >= 0:
		var close := text.find(")", open)
		text = text.substr(0, open) + (text.substr(close + 1) if close >= 0 else "")
	text = _plain(text.strip_edges())
	if text == "":
		return "O motor recusou."
	text = text.substr(0, 1).to_upper() + text.substr(1)
	return text if text.ends_with(".") or text.ends_with("!") else text + "."


## Quem recusou a conversa e por quê (`ConversationStartDecision`): a mesma frase na janela e no aviso do E.
const TALK_REFUSALS := {
	"RejectedBusy": "%s está no meio de outra coisa e não pode conversar agora.", # #534: a frase não depende do gênero de quem recusa
	"RejectedHostile": "%s não quer falar com você.",
	"RejectedUnavailable": "%s não está disponível para conversar.",
}


static func talk_refusal(decision: String, name: String, why := "") -> String:
	var text := String(TALK_REFUSALS.get(decision, "%s não pode conversar agora.")) % name
	return text if why == "" else text.trim_suffix(".") + ": " + why + "." # #1295: o motivo vem do motor


static var _talk_refused: RegEx = null
static var _raw_target: RegEx = null


## #1244: o que o motor escreve com nome interno vira frase: o código da conversa recusada e o alvo cru ("person 12 talk fora do alcance").
static func _plain(text: String) -> String:
	if _talk_refused == null:
		_talk_refused = RegEx.create_from_string("^conversa recusada: (\\w+)(?:: (.+))?$")
		_raw_target = RegEx.create_from_string("^[a-z_]+ (?:-?\\d+ )?[a-z_:-]+ ((?:fora do alcance ou )?indisponível.*)$")
	var talk := _talk_refused.search(text)
	if talk != null:
		return talk_refusal(talk.get_string(1), "Essa pessoa", talk.get_string(2))
	var target := _raw_target.search(text)
	return target.get_string(1) if target != null else text


static var _command_prefix: RegEx = null


## #599: o texto do motor sem os prefixos de comando em cadeia ("conflict: recusa: ...", "conflict: go: ...", "bad request: ..."),
## sem mais nada mudado. Quem mostra a recusa do motor passa por aqui (ou por `human_error`).
static func strip_command(raw: String) -> String:
	if _command_prefix == null:
		_command_prefix = RegEx.create_from_string("^(?:bad request|(?:npcId, )?x, y|[a-z_]+[A-Za-z]*):") # os nomes de campo também: "x, y:", "npcId:"
	var text := raw.strip_edges()
	var found := _command_prefix.search(text)
	while found != null:
		text = text.substr(found.get_end()).strip_edges()
		found = _command_prefix.search(text)
	return text
