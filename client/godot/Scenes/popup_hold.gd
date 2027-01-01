extends Node
## #240: pede ao motor a pausa de popup (comando "hold" do canal /players/ws). Ligado enquanto houver popup aberto, renovado a cada
## RENEW_S (o servidor solta sozinho em 30 s sem renovar, ao desconectar e se um segundo jogador entrar; só o único conectado é honrado).
## Sem canal aberto (espectador, sem sessão) não faz nada.
## #225: além do popup do modal, outros motivos seguram o mundo (`set_reason`): o criador de personagem aberto pelo observador. O canal
## pode estar abrindo no instante do pedido; o pedido é refeito a cada RETRY_S até ele abrir (no máximo RETRIES vezes).

const RENEW_S := 10.0
const RETRY_S := 0.5
const RETRIES := 20

var api
var held := false ## o último pedido (popup do modal ou algum motivo)
var sent: Array = [] ## on/off enviados (os testes leem)
var reasons: Dictionary = {} ## motivo -> true (ex.: "creator")
var _modal := false
var _timer: Timer
var _retries_left := 0


func bind(modal) -> void:
	modal.changed.connect(set_hold)
	_timer = Timer.new()
	_timer.wait_time = RENEW_S
	_timer.timeout.connect(func(): _send(true))
	add_child(_timer)


func set_hold(on: bool) -> void:
	_modal = on
	_apply()


## #225: liga/solta um motivo nomeado; o mundo fica parado enquanto houver ao menos um (ou o popup do modal).
func set_reason(reason: String, on: bool) -> void:
	if on:
		reasons[reason] = true
	else:
		reasons.erase(reason)
	_apply()


func _apply() -> void:
	var on := _modal or not reasons.is_empty()
	if on == held:
		return
	held = on
	if _timer != null:
		if on and _timer.is_inside_tree(): # ao sair do jogo o modal ainda avisa, já fora da árvore
			_timer.start()
		elif not on:
			_timer.stop()
	_retries_left = RETRIES if on else 0
	_send(on)


func _send(on: bool) -> void:
	if api == null or api.player_channel == null or not api.player_channel.is_open():
		if on and held and _retries_left > 0 and is_inside_tree(): # o canal ainda abrindo (sessão recém-criada): tenta de novo logo
			_retries_left -= 1
			get_tree().create_timer(RETRY_S).timeout.connect(func(): if held: _send(true))
		return
	sent.append(on)
	api.player_hold(on)


## #237: o app saiu (voltar ao menu, trocar de mundo): o hold não pode ficar preso; solta já em vez de esperar os 30 s do servidor.
func _exit_tree() -> void:
	release()


func release() -> void:
	if held:
		held = false
		_send(false)
