extends RefCounted
## #634 (AD-413): o estado do relógio de quem joga, um só por vez. A faixa de pausa, o botão de velocidade aceso, o aviso do pulo e o
## aviso de tempo real saem todos daqui, então não se contradizem ("Tempo acelerado" com "pausado (menu aberto)" e o 1× aceso).
## A ordem é a de quem vence: a pausa do admin para tudo; uma janela aberta (que o motor segura, #240) para o pulo e a velocidade;
## o pulo vale sobre a velocidade de antes; a pausa do jogador (0); senão o tempo corre na velocidade do motor.

const TimeRuler := preload("res://Scenes/time_ruler.gd")

const ADMIN := "admin" ## o admin pausou o mundo (ADR-0015)
const HELD := "held" ## uma janela ou a roda aberta: o motor não roda ticks enquanto ela durar
const SKIP := "skip" ## o tempo pula (pular, dormir, crescer)
const PAUSED := "paused" ## o jogador pausou (velocidade 0)
const RUNNING := "running" ## o tempo corre na velocidade do motor (1× é o tempo real)


## `held`: há janela aberta E o motor a honra (só para quem está sozinho no mundo).
static func of(admin_paused: bool, held: bool, speed: int, skipping: bool) -> String:
	if admin_paused:
		return ADMIN
	if held:
		return HELD
	if skipping or speed == TimeRuler.SKIP:
		return SKIP
	return PAUSED if speed == 0 else RUNNING


## O degrau aceso na régua: com o mundo parado (qualquer pausa) a pausa; no pulo o Pular; correndo, a velocidade do motor.
static func lit(state: String, speed: int) -> int:
	match state:
		ADMIN, HELD, PAUSED:
			return 0
		SKIP:
			return TimeRuler.SKIP
	return speed


## O mundo está parado para quem joga.
static func stopped(state: String) -> bool:
	return state == ADMIN or state == HELD or state == PAUSED
