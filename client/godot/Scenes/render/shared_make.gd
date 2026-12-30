extends RefCounted
## O que se faz uma vez e todos usam (programa de desenho, malha de copa, ruído). O terreno monta em outro fio (`terrain_renderer.gd`): sem a
## trava, os dois fios mexiam no mesmo dicionário e o jogo fechava ao abrir o mundo (#1320). A trava guarda só a consulta, nunca o preparo:
## quem prepara fala com a placa, que pode esperar pelo fio principal.

static var _gate := Mutex.new()
static var _kept := {}


static func got(key: String) -> Variant:
	_gate.lock()
	var found: Variant = _kept.get(key)
	_gate.unlock()
	return found


## Guarda `made` e devolve o que vale: se o outro fio chegou antes, o dele.
static func keep(key: String, made: Variant) -> Variant:
	_gate.lock()
	if not _kept.has(key):
		_kept[key] = made
	var found: Variant = _kept[key]
	_gate.unlock()
	return found


static func once(key: String, make: Callable) -> Variant:
	var found: Variant = got(key)
	return found if found != null else keep(key, make.call())


static func on_main() -> bool:
	return OS.get_thread_caller_id() == OS.get_main_thread_id()
