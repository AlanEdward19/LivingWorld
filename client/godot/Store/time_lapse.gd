extends RefCounted
## #1466: o tempo corrido (`day_cycle.steady`): com dias, meses ou anos por segundo a neve, a chuva e a cor do chão piscariam a tela inteira.
## Aqui o clima que a tela desenha muda no máximo uma vez a cada `HOLD_MS` e sem o que é do dia (chuva, raio, vento, lama, geada): ficam a
## estação, a neve no chão, a folhagem e a temperatura. O dado do motor não se perde: ao voltar ao ritmo comum, vale o último que ele disse.

const HOLD_MS := 2000 ## ida e volta (nevado, verde, nevado) leva ao menos o dobro: um quarto de ciclo por segundo

var on := false
var clock: Callable = Time.get_ticks_msec ## ms de tela (o teste troca)
var _raw: Dictionary = {}
var _held := {} ## o que mudou à espera da hora de mostrar: sinal -> true
var _shown_at := {} ## sinal -> quando saiu por último


func set_on(store, value: bool) -> void:
	if on == value:
		return
	on = value
	_shown_at = {}
	if on:
		_raw = store.climate
		tell(store, &"climate_changed")
		return
	store.climate = _raw
	_raw = {}
	_held = {}
	store.burst.tell(store, &"climate_changed")
	store.burst.tell(store, &"crops_changed")


## O clima que o motor acaba de dizer. No tempo corrido a tela segue com o de antes até a hora de trocar.
func climate(store, said: Dictionary) -> void:
	if on and not store.climate.is_empty():
		_raw = said
		_held[&"climate_changed"] = true
	elif on: # o primeiro clima deste mundo
		_raw = said
		store.climate = calm_climate(said)
	else:
		store.climate = said


## Avisa a tela: já, ou na hora certa se o tempo corre.
func tell(store, what: StringName) -> void:
	if not on:
		store.burst.tell(store, what)
		return
	_held[what] = true
	flush(store)


## O que esperou o bastante sai agora. Chamado a cada delta, que no tempo corrido chega algumas vezes por segundo.
func flush(store) -> void:
	var now: int = clock.call()
	for what: StringName in _held.keys():
		if now - int(_shown_at.get(what, -HOLD_MS)) < HOLD_MS:
			continue
		_shown_at[what] = now
		_held.erase(what)
		if what == &"climate_changed":
			store.climate = calm_climate(_raw)
		store.burst.tell(store, what)


static func calm_climate(said: Dictionary) -> Dictionary:
	if not said.get("weather") is Dictionary:
		return said
	var shown := said.duplicate()
	shown.weather = calm(said.weather)
	return shown


## O tempo sem o que é de um dia só. {} continua {} (o motor não mandou).
static func calm(weather: Dictionary) -> Dictionary:
	if weather.is_empty():
		return weather
	var shown := weather.duplicate()
	var snowy := float(weather.get("snow_cm", 0.0)) > 0.0 or String(weather.get("ground", "")) == "snow"
	shown.merge({"precipitation": "none", "intensity": "none", "mm": 0.0, "storm": false, "hail": false, "frost": false, "heat_wave": false,
		"cold_wave": false, "wind": 0.0, "wind_from": -1.0, "wet_pm": 0, "ground": "snow" if snowy else "dry", "sunrise": -1.0, "sunset": -1.0}, true)
	return shown
