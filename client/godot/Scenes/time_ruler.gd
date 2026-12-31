extends RefCounted
## #535 (AD-391): a régua do tempo, a mesma no observador, na Vila e no Sandbox. Os degraus vêm do motor (`speeds` do status do relógio e do
## tempo do jogador): 0 é a pausa, cada velocidade é "N×" = N vezes o tempo real (1× = 1 s de jogo por segundo, na escala `timeScale` do mundo)
## e o último, "Pular", é o pulo (`skipHoursPerSecond` horas por segundo). As teclas são a ordem: F1 a pausa, depois as velocidades e o pulo
## (#1452; `PlayPrefs`, ações `speed_*`). Observando, os números também valem: 0 a pausa, 1..N, N+1 o pulo.

const SKIP := -1 ## o degrau do pulo (o motor usa o mesmo número)
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const NumText := preload("res://Scenes/num_text.gd") ## #534: a vírgula decimal do pt-BR


## As velocidades que o motor declara (`speeds`; o servidor da #260 mandava só `maxSpeed`: 1..máximo, padrão 3).
static func speeds_of(view: Dictionary) -> Array:
	if view.get("speeds") is Array and not (view.speeds as Array).is_empty():
		return (view.speeds as Array).map(func(v): return int(v))
	var top := int(view.get("maxSpeed", 3)) if view.get("maxSpeed") != null else 3
	return range(1, maxi(1, top) + 1)


## Os degraus com tecla, sem a pausa: as velocidades e, por último, o pulo.
static func rungs_of(view: Dictionary) -> Array:
	var list := speeds_of(view)
	list.append(SKIP)
	return list


## O rótulo do degrau, igual em todo modo: "II" a pausa, "10×", "Pular" o pulo (em texto: o símbolo ⏭ vira emoji na fonte do jogo).
static func label(value: int) -> String:
	if value == 0:
		return "II"
	return "Pular" if value == SKIP else "%d×" % value


## Quanto tempo de jogo passa por segundo real neste degrau ("1 s", "5 min", "8 h"), pela escala e pelo pulo que o motor diz.
static func rate_text(value: int, view: Dictionary) -> String:
	if value == SKIP:
		return _amount(float(view.get("skipHoursPerSecond", 8.0)) * 3600.0)
	var scale := float(view.get("timeScale", 1.0)) if view.get("timeScale") != null else 1.0
	return _amount(value * scale)


static func _amount(seconds: float) -> String:
	if seconds < 60.0:
		return "%s s" % _short(seconds)
	if seconds < 3600.0:
		return "%s min" % _short(seconds / 60.0)
	if seconds < 86400.0:
		return "%s h" % _short(seconds / 3600.0)
	return "%s dias" % _short(seconds / 86400.0)


static func _short(value: float) -> String:
	return str(roundi(value)) if absf(value - roundf(value)) < 0.05 or value >= 10.0 else NumText.decimal(value)


## A tecla do degrau `rung` (0 = a pausa); "" = passou das que existem.
static func key_text(rung: int) -> String:
	return PlayPrefs.key_name(PlayPrefs.code("speed_%d" % rung)) if rung < PlayPrefs.RUNGS else ""


## A dica do degrau com a tecla e o que ele quer dizer em tempo de jogo por segundo. `rung` é a ordem dele na régua.
static func tooltip(value: int, rung: int, view: Dictionary) -> String:
	var key := " (%s)" % key_text(rung) if key_text(rung) != "" else ""
	if value == 0:
		return "Pausa%s" % key
	if value == SKIP:
		return "Pular%s: o tempo corre %s de jogo por segundo, com o corpo parado; outra velocidade volta" % [key, rate_text(value, view)]
	return "%s%s: %s de jogo por segundo%s" % [label(value), key, rate_text(value, view), " · tempo real" if value == 1 else ""]


## "F1 pausa · F2: 1× · … · F7: pular": a linha da ajuda, montada da lista do motor.
static func keys_text(view: Dictionary) -> String:
	var parts: Array[String] = ["%s pausa" % key_text(0)]
	var rungs := rungs_of(view)
	for i in mini(rungs.size(), PlayPrefs.RUNGS - 1):
		parts.append("%s: %s" % [key_text(i + 1), label(int(rungs[i])).to_lower() if int(rungs[i]) == SKIP else label(int(rungs[i]))])
	return " · ".join(parts)
