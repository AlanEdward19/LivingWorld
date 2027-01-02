extends RefCounted
## #1446: a posição de combate de quem joga: punhos erguidos, e o clique golpeia sem segurar a guarda. Só do cliente: o motor decide cada golpe.
## Um toque arma e outro desarma; golpear ou apanhar também arma, e essa baixa sozinha quando a luta esfria.

const CALM_MS := 15000 ## sem luta por este tempo, a que se armou sozinha baixa
const SWING_MS := 500 ## entre um golpe no ar e outro

var armed := false
var chosen := false ## quem armou foi o jogador: não baixa com o tempo
var _fought := 0
var _swung := -SWING_MS


func toggle() -> void:
	armed = not armed
	chosen = armed


func fight(now_ms: int) -> void:
	armed = true
	_fought = now_ms


## `away`: o corpo foi fazer outra coisa (janela, conversa, sono, tarefa, banco, carro).
func tick(now_ms: int, away: bool) -> void:
	if armed and (away or not chosen and now_ms - _fought >= CALM_MS):
		drop()


func drop() -> void:
	armed = false
	chosen = false


## O golpe que não acha ninguém: só o gesto. Falso = o braço ainda volta do anterior.
func swing(now_ms: int) -> bool:
	if now_ms - _swung < SWING_MS:
		return false
	_swung = now_ms
	return true
