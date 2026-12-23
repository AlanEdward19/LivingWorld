extends RefCounted
## #794: quanto cada quadro durou, pelo relógio. O `get_process_delta_time()` do Godot para em 133 ms (8 passos de física): quadro mais
## lento contava como 133 ms, e a medida de FPS nunca passava para baixo de 7,5. Todo passo que mede FPS usa este relógio.

var _last_us := Time.get_ticks_usec()


## Segundos desde o último quadro medido (na 1ª vez, desde que o relógio foi criado). Chame uma vez por quadro, logo depois do
## `await process_frame`: o intervalo entre dois inícios de quadro é o quadro inteiro (script, física, desenho e espera da placa).
func tick() -> float:
	var now := Time.get_ticks_usec()
	var seconds := (now - _last_us) / 1000000.0
	_last_us = now
	return seconds


## Um relógio que começa na virada do próximo quadro: a medida só tem quadros inteiros.
static func from_next_frame(tree: SceneTree) -> RefCounted:
	await tree.process_frame
	return new()
