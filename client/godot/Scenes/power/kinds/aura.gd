extends RefCounted
## #692 `aura`: labaredas em volta do corpo, clarão e vento no chão, fagulhas que sobem e a luz que pulsa na rua. A carga do motor
## (`power.charge`) engrossa tudo.

const STAGE := "charge"
const SOCKET := ""
const HITS_AT_START := false
const BOUNDS := 3.0
const HUSH := 14.0 ## por segundo: quão depressa a chama baixa ao correr


static func parts(fx) -> Array:
	return [["aura", "quad"], ["ground", "quad"], ["aura", "quad"], ["spark", "cloud24" if float(fx.data.noise) < 0.6 else "cloud40"]]


static func step(fx, dt: float) -> void:
	var s: float = fx.size()
	var charge: float = clampf(fx.charge, 0.0, 1.0)
	var pulse: float = 1.0 + 0.10 * sin(fx.age * 7.0) + 0.05 * sin(fx.age * 17.3)
	var rise: float = 1.0 + 0.7 * exp(-fx.age * 3.0) # estoura ao acender e assenta
	fx.memory.hush = lerpf(fx.memory.get("hush", 0.0), _running(fx.actor) if fx.memory.get("form", false) else 0.0, 1.0 - exp(-dt * HUSH))
	var on: float = fx.presence() * (1.0 - float(fx.memory.hush))
	var tall: float = fx.tall * 1.75 * s * (1.0 + charge * 0.35) * lerpf(1.0, rise, 0.45)
	var wide: float = fx.tall * (0.62 + fx.width() * 0.75) * s * (1.0 + charge * 0.3) * lerpf(1.0, rise, 0.3)
	for i in [0, 2]:
		fx.put(i, fx.feet)
		fx.p0(i, Vector4(wide, tall, 0.0 if i == 0 else 1.0, charge))
		fx.clock(i, 0.0, on, (0.9 + 0.5 * charge) * pulse * rise)
	fx.put(1, fx.feet + Vector3(0, 0.025, 0))
	fx.p0(1, Vector4(2.0, wide * 1.7, 0.0, 0.0))
	fx.clock(1, 0.0, on, (0.42 + 0.6 * charge) * pulse * rise)
	fx.put(3, fx.feet)
	fx.wide(3, 0.011 * s)
	fx.p0(3, Vector4(0.0, tall * 1.05, 0.0, 0.06 * s))
	fx.p1(3, Vector4(1.0, wide * 0.62, 0.0, 0.0))
	fx.clock(3, 0.0, on, 1.0 + charge)
	fx.show_light(fx.feet + Vector3(0, fx.tall * 0.8, 0), on * 1.0 * pulse * rise * (1.0 + charge), (3.2 + 2.0 * charge) * s + 1.0)


## #1361: só a chama da forma (`memory.form`): 0..1: corre tanto que a chama esconderia o corpo e o rastro dele; parado, freando ou andando ela volta.
static func _running(actor) -> float:
	if not is_instance_valid(actor) or not "blurred" in actor:
		return 0.0
	if actor.blurred:
		return 1.0
	return smoothstep(0.02, 0.25, actor._rig.rush) if actor._rig != null else 0.0
