extends RefCounted
## #546: o roteiro `--steps` da linha de comando, num script mínimo: a partida (`boot.gd`) o lê sem compilar o `dev_steps.gd`,
## e o jogo (`app.gd`) também (#1093): ~9% do que se lia para abrir o mundo eram roteiros que quem joga não usa.

const ReelSteps := preload("res://Scenes/dev/reel_pace.gd")


static func parse(args: PackedStringArray) -> Array:
	for i in args.size():
		if args[i] == "--steps" and i + 1 < args.size():
			return args[i + 1].split(";", false)
	return []


## Só quem pediu um roteiro lê os roteiros.
static func run(app, steps: Array) -> void:
	await load("res://Scenes/dev_steps.gd").run(app, steps)
