extends "res://tests/test_base.gd"
## #612: a cabeça (com o cabelo, o chapéu e a barba de cada um) nunca fica abaixo do chão: quem dorme na rua deitado, quem cai, e quem
## levanta e sai andando. O chão do deitado vem da malha medida da cabeça de cada corpo, não de uma altura fixa para todos.

const ActionLabels := preload("res://Store/action_labels.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ClipProbe := preload("res://Scenes/clip_probe.gd")

const IDLE := 5
const SLEEP := 1
const WORK := 2
## profissões que põem chapéu (palha, boné, capacete, capuz, pano) e nenhuma
const TRADES := ["", "Lavrador", "Ferreiro", "Guarda", "Sacerdote", "Padeiro"]
## os genes do motor: sem genes, cabelo liso e porte médio, e o cabelo mais volumoso com o porte mais largo
const LOOKS := [{}, {"skin_tone": 50, "hair_tone": 30, "hair_curl": 100, "build": 100}]
const BODIES := [
	{"stage": "Adult", "age": 34, "sex": "Male", "height_cm": 182},
	{"stage": "Adult", "age": 29, "sex": "Female", "height_cm": 158},
	{"stage": "Elder", "age": 74, "sex": "Female", "height_cm": 160},
	{"stage": "Child", "age": 9, "sex": "Female", "height_cm": 128},
]


func _actor(id: int, action: int, body: Dictionary, trade: String, detail: bool, look: Dictionary) -> Node3D:
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(id, Vector2i(0, 0), action, ActionLabels.new(), look)
	var obs := body.duplicate()
	obs["profession_name"] = trade
	actor.apply_observable(obs)
	actor.enable_bed(false) # sem cama própria: dorme no chão da rua
	actor.set_detail(detail)
	return actor


## Dormir no chão da rua, cair e levantar para andar, com cada cabelo e cada chapéu, nos corpos de perto (rig) e simples.
func test_lying_on_the_street_and_getting_up_keep_every_head_above_the_ground() -> void:
	NpcActor.frozen = false
	var flat := func(_p: Vector3) -> float: return 0.0
	var seen := 0
	for id in 10: # o id escolhe o cabelo (curto, longo, rabo, coque, chanel, cacheado...) e a barba
		for b in BODIES.size():
			for trade in TRADES:
				for detail in [true, false]:
					for case in ["dorme", "levanta", "caído"]:
						var look: Dictionary = LOOKS[(id + b) % LOOKS.size()]
						var actor := _actor(id, SLEEP if case != "caído" else IDLE, BODIES[b], trade, detail, look)
						if case == "caído":
							actor.set_action(IDLE, ActionLabels.new(), "fallen")
						var worst := {"floor_m": 0.0, "floor_part": "", "at": 0}
						for i in 30:
							if i == 12 and case == "levanta": # acorda e sai andando
								actor.set_action(WORK, ActionLabels.new())
								actor.move_to(Vector2i(4, 0), 1.0)
							actor.advance([0.05, 0.12, 0.08][i % 3])
							var r := ClipProbe.probe(actor, flat, [])
							if float(r.floor_m) > float(worst.floor_m):
								worst = {"floor_m": r.floor_m, "floor_part": r.floor_part, "at": i}
						seen += 1
						if float(worst.floor_m) > 0.0:
							failures.append("%s id %d corpo %d ofício '%s' genes=%s rig=%s: %.1f cm abaixo do chão (%s) no quadro %d" % [case, id, b, trade, not look.is_empty(), detail,
								float(worst.floor_m) * 100.0, worst.floor_part, worst.at])
						actor.free()
	check(seen == 10 * BODIES.size() * TRADES.size() * 2 * 3, "conferiu cada cabelo, chapéu, corpo e caso (%d)" % seen)
