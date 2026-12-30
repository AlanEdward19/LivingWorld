extends RefCounted
## #1361: o relógio do que a corrida deixa no ar: quanto o mundo anda por segundo de quem olha, e se está parado.

const NpcActor := preload("res://Scenes/npc_actor.gd")

static var halted := Callable() ## () -> bool: quem joga já parou o tempo na tela (menu aberto, pausa pedida), antes de o motor responder


static func stopped() -> bool:
	return NpcActor.frozen or halted.is_valid() and bool(halted.call())


## Segundos de mundo por segundo de tela: a escala de quem corre e o 2× ou 3× do relógio.
static func rate() -> float:
	if stopped():
		return 0.0
	return NpcActor.world_rate * 3600.0 if NpcActor.world_rate > 0.0 else NpcActor.world_share
