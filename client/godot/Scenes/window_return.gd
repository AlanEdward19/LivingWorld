extends RefCounted
## #1446: o clique que devolve o foco à janela do jogo não é uma ordem ao mundo. No Windows o clique pode chegar antes do aviso do foco, por isso
## valem os dois: a janela ainda está fora, ou voltou agora há pouco.

const GRACE_MS := 200

var _away := false
var _back_ms := -GRACE_MS


func note(what: int, now_ms: int = Time.get_ticks_msec()) -> void:
	if what == Node.NOTIFICATION_APPLICATION_FOCUS_OUT:
		_away = true
	elif what == Node.NOTIFICATION_APPLICATION_FOCUS_IN and _away:
		_away = false
		_back_ms = now_ms


## Como se a janela nunca tivesse saído (os passos de foto clicam com ela atrás de outra).
func forget() -> void:
	_away = false
	_back_ms = -GRACE_MS


func swallows(now_ms: int = Time.get_ticks_msec()) -> bool:
	return _away or now_ms - _back_ms < GRACE_MS
