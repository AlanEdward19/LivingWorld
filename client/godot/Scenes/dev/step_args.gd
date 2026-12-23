extends RefCounted
## #546: o roteiro `--steps` da linha de comando, num script mínimo: a partida (`boot.gd`) o lê sem compilar o `dev_steps.gd`.


static func parse(args: PackedStringArray) -> Array:
	for i in args.size():
		if args[i] == "--steps" and i + 1 < args.size():
			return args[i + 1].split(";", false)
	return []
