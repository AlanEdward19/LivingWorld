extends RefCounted
## #535 (AD-391): a régua do tempo, a mesma no observador, na Vila e no Sandbox. Os degraus vêm do motor (`speeds` do status do relógio e do
## tempo do jogador): 0 é a pausa, cada velocidade é "N×" = N vezes o tempo real (1× = 1 s de jogo por segundo, na escala `timeScale` do mundo)
## e "Pular" é o pulo (`skipHoursPerSecond` horas por segundo). #1466: depois dele vêm os ritmos longos que o motor declarar (`longPaces`:
## 1 dia/s … Máximo), com o nome que ele dá. As teclas são a ordem: F1 a pausa, F2 em diante os degraus, até F12 (#1452; `PlayPrefs`,
## ações `speed_*`). Observando, os números também valem: 0 a pausa, 1 a 9 os primeiros degraus.

const SKIP := -1 ## o degrau do pulo (o motor usa o mesmo número)
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const NumText := preload("res://Scenes/num_text.gd") ## #534: a vírgula decimal do pt-BR
static var _long_names := {} ## degrau -> nome do ritmo longo, como o motor o disse por último


## As velocidades que o motor declara (`speeds`; o servidor da #260 mandava só `maxSpeed`: 1..máximo, padrão 3).
static func speeds_of(view: Dictionary) -> Array:
	if view.get("speeds") is Array and not (view.speeds as Array).is_empty():
		return (view.speeds as Array).map(func(v): return int(v))
	var top := int(view.get("maxSpeed", 3)) if view.get("maxSpeed") != null else 3
	return range(1, maxi(1, top) + 1)


## Os degraus, sem a pausa: as velocidades, o pulo e os ritmos longos (#1466).
static func rungs_of(view: Dictionary) -> Array:
	var list := speeds_of(view)
	list.append(SKIP)
	for pace in _long_paces(view):
		_long_names[int(pace.rung)] = String(pace.label)
		list.append(int(pace.rung))
	return list


static func _long_paces(view: Dictionary) -> Array:
	return view.longPaces if view.get("longPaces") is Array else []


static func is_long(value: int) -> bool:
	return value < SKIP


## #1466: quanto o mundo está andando de fato num ritmo longo ("2,3 dias/s"); vazio fora dele ou antes da primeira medida.
static func achieved_text(view: Dictionary) -> String:
	if view.get("speed") == null or not is_long(int(view.speed)) or view.get("achievedHoursPerSecond") == null:
		return ""
	return "%s/s" % _amount(float(view.achievedHoursPerSecond) * 3600.0)


## O rótulo do degrau, igual em todo modo: "II" a pausa, "10×", "Pular" o pulo (em texto: o símbolo ⏭ vira emoji na fonte do jogo).
static func label(value: int) -> String:
	if value == 0:
		return "II"
	if is_long(value):
		return String(_long_names.get(value, "Pular"))
	return "Pular" if value == SKIP else "%d×" % value


## Quanto tempo de jogo passa por segundo real neste degrau ("1 s", "5 min", "8 h"), pela escala e pelo pulo que o motor diz.
static func rate_text(value: int, view: Dictionary) -> String:
	if value == SKIP:
		return _amount(float(view.get("skipHoursPerSecond", 8.0)) * 3600.0)
	if is_long(value):
		for pace in _long_paces(view):
			if int(pace.rung) == value and pace.get("hoursPerSecond") != null:
				return _amount(float(pace.hoursPerSecond) * 3600.0)
		return "o máximo"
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
	if is_long(value):
		var got := achieved_text(view) if view.get("speed") != null and int(view.speed) == value else ""
		return "%s%s: %s%s" % [label(value), key,
			"o mundo corre quanto esta máquina aguenta" if rate_text(value, view) == "o máximo" else "o mundo corre %s de jogo por segundo, se a máquina aguentar" % rate_text(value, view),
			" · agora: %s" % got if got != "" else ""]
	if value == SKIP:
		return "Pular%s: o tempo corre %s de jogo por segundo, com o corpo parado; outra velocidade volta" % [key, rate_text(value, view)]
	return "%s%s: %s de jogo por segundo%s" % [label(value), key, rate_text(value, view), " · tempo real" if value == 1 else ""]


## "F1 pausa · F2: 1× · … · F7: pular", e os ritmos longos na linha de baixo: a linha da ajuda, montada da lista do motor.
static func keys_text(view: Dictionary) -> String:
	var lines: Array[String] = ["%s pausa" % key_text(0), ""]
	var rungs := rungs_of(view)
	for i in mini(rungs.size(), PlayPrefs.RUNGS - 1):
		var value := int(rungs[i])
		var line := 1 if is_long(value) else 0
		lines[line] += "%s%s: %s" % [" · " if lines[line] != "" else "", key_text(i + 1), label(value).to_lower() if value == SKIP else label(value)]
	return "\n".join(lines).strip_edges()
