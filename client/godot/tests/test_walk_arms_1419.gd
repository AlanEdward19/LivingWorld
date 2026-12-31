extends "res://tests/test_base.gd"
## #1419: os dois braços de quem anda, medidos quadro a quadro no corpo desenhado: nenhum tranco no ombro nem no antebraço, o ciclo fecha, um braço
## faz o que o outro faz meio ciclo depois, cada um contra a perna do seu lado, e o cotovelo não abre para fora a cada passo.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const PersonSkin := preload("res://Scenes/people/person_skin.gd")
const Rig := preload("res://Scenes/people/person_rig.gd")
const NpcRig := preload("res://Scenes/npc_rig.gd")
const Grid := preload("res://Scenes/grid.gd")
const ActionLabels := preload("res://Store/action_labels.gd")

const FPS := 60.0
const PEOPLE := {
	"homem": {}, "mulher": {"sex": "Female", "height_cm": 163}, "criança": {"stage": "Child", "age": 8, "height_cm": 125}, "idoso": {"stage": "Elder", "age": 80, "height_cm": 165},
	"alto": {"height_cm": 200}, "gordo": {"person": {"body": {"fat": 1.0, "fat_belly": 1.0}}}, "magro": {"person": {"body": {"fat": 0.0, "frame": 0.0}}},
	"forte": {"person": {"body": {"muscle_arms": 1.0, "muscle_trunk": 1.0, "frame": 1.0}}},
}


func _walker(who: Dictionary, speed: float, tool := "", running := false, id := 3) -> NpcActor:
	NpcActor.frozen = false
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(id, Vector2i.ZERO, 5 if tool == "" else 2, ActionLabels.new(), {})
	var seen := {"stage": "Adult", "age": 30, "sex": "Male", "height_cm": 175, "profession_name": ""}
	seen.merge(who, true)
	seen.erase("person")
	actor.apply_observable(seen)
	actor.look = actor.look.duplicate()
	actor.look["person"] = who.get("person", {})
	if tool != "":
		actor._set_tool_kind(tool)
	actor.set_detail(true)
	actor.skin = PersonSkin.put_on(actor)
	actor.skin.pinned = true
	actor.running = running
	actor.move_to(Vector2i(4000, 0), 4000.0 * Grid.CELL / speed)
	return actor


## Por quadro, no peito: {phase, up: [giro do braço], fore: [giro do antebraço], hand: [punho], out: [quanto o cotovelo sai da linha ombro–punho para fora], wide: [quanto ele fica ao lado do ombro], foot: [avanço do pé]}.
func _record(actor: NpcActor, seconds := 5.0) -> Array:
	var out := []
	for f in int((2.0 + seconds) * FPS):
		actor.skin._posed = -1000 # o teste anda mais depressa que o relógio
		actor.advance(1.0 / FPS)
		if f < 2.0 * FPS:
			continue
		var r: Rig = actor.skin.fig.rig
		var chest: Basis = r.turn[Rig.CHEST].inverse()
		var now := {"phase": actor._rig.phase, "up": [], "fore": [], "hand": [], "out": [], "wide": [], "foot": []}
		for i in 2: # 0 = a direita
			var root := Rig.ARM_R if i == 0 else Rig.ARM_L
			now.up.append((chest * r.turn[root]).get_rotation_quaternion())
			now.fore.append((chest * r.turn[root + 1]).get_rotation_quaternion())
			now.hand.append(chest * (r.at[root + 2] - r.at[root]))
			now.out.append((chest * (r.at[root + 1] - r.at[root].lerp(r.at[root + 2], 0.5))).x * (-1.0 if i == 0 else 1.0))
			now.wide.append((chest * (r.at[root + 1] - r.at[root])).x * (-1.0 if i == 0 else 1.0))
			now.foot.append((r.at[Rig.FOOT_R if i == 0 else Rig.FOOT_L] - r.at[Rig.PELVIS]).z)
		out.append(now)
	return out


func _turns(r: Rig) -> Dictionary:
	var chest: Basis = r.turn[Rig.CHEST].inverse()
	var now := {"up": [], "fore": []}
	for root: int in [Rig.ARM_R, Rig.ARM_L]:
		now.up.append((chest * r.turn[root]).get_rotation_quaternion())
		now.fore.append((chest * r.turn[root + 1]).get_rotation_quaternion())
	return now


## O maior giro num quadro e o maior tranco de cada braço, em graus.
func _worst(frames: Array, i: int) -> Vector2:
	var most := Vector2.ZERO
	for part in ["up", "fore"]:
		var last := Vector3.ZERO
		for f in range(1, frames.size()):
			var step: Quaternion = frames[f][part][i] * (frames[f - 1][part][i] as Quaternion).inverse()
			if step.w < 0.0:
				step = -step
			var turn := Vector3(step.x, step.y, step.z) * 2.0
			most.x = maxf(most.x, rad_to_deg(turn.length()))
			if f > 1:
				most.y = maxf(most.y, rad_to_deg((turn - last).length()))
			last = turn
	return most


func _span(frames: Array, key: String, i: int) -> float:
	var all := frames.map(func(f): return f[key][i].z if key == "hand" else f[key][i])
	return all.max() - all.min()


## A mão `i` (avanço) quando a fase vale `phase`.
func _hand_at(frames: Array, i: int, phase: float) -> float:
	for f in range(1, frames.size()):
		if frames[f].phase >= phase and frames[f - 1].phase < phase:
			return lerpf(frames[f - 1].hand[i].z, frames[f].hand[i].z, inverse_lerp(frames[f - 1].phase, frames[f].phase, phase))
	return NAN


func _check_walk(name: String, frames: Array, free: Array = [0, 1]) -> void:
	var beat := rad_to_deg(frames[-1].phase - frames[0].phase) / (frames.size() - 1) # graus de passada por quadro: quem anda depressa balança depressa
	for i in 2:
		var side := "%s, braço %s" % [name, "direito" if i == 0 else "esquerdo"]
		var worst := _worst(frames, i)
		check(worst.x < 0.5 + 0.9 * beat, "%s: gira %.1f graus num quadro (a passada, %.1f)" % [side, worst.x, beat])
		check(worst.y < 0.6 + 1.3 * beat * deg_to_rad(beat), "%s: tranco de %.1f graus" % [side, worst.y])
		if not i in free:
			continue
		check(_span(frames, "out", i) < 0.02, "%s: o cotovelo entra e sai %.3f m a cada passo" % [side, _span(frames, "out", i)])
		check(_span(frames, "hand", i) > 0.10, "%s: balança (%.2f m)" % [side, _span(frames, "hand", i)])
		var against := 0.0
		for f in frames:
			against += (f.hand[i].z - 0.03) * f.foot[i]
		check(against < 0.0, "%s: vai contra a perna do mesmo lado" % side)
		var from: float = frames[0].phase + 0.3
		for k in 8:
			var at := from + TAU * k / 8.0
			check(absf(_hand_at(frames, i, at) - _hand_at(frames, i, at + TAU)) < 0.012, "%s: o ciclo fecha" % side)
	if free.size() == 2:
		var ratio := _span(frames, "hand", 1) / _span(frames, "hand", 0)
		check(ratio > 0.78 and ratio < 1.28, "%s: um braço balança como o outro (%.2f)" % [name, ratio])


func test_the_arms_of_every_body_swing_without_a_jolt() -> void:
	for name in PEOPLE:
		for speed: float in [0.35, 0.65, 0.93, 1.25]:
			var actor := _walker(PEOPLE[name], speed)
			_check_walk("%s a %.2f" % [name, speed], _record(actor))
			actor.free()


func test_who_carries_a_tool_swings_the_free_arm_and_keeps_the_tool_steady() -> void:
	for tool in ["hoe", "axe", "rod", "peel", "needle", "hammer", "scale", "spear", "staff"]:
		var actor := _walker({}, 0.93, tool)
		var both: bool = float(actor.Grips.of(tool).get("second", 0.0)) != 0.0
		_check_walk(tool, _record(actor), [] if both else [1 - actor.main_hand()])
		actor.free()
	var left := _walker({"person": {"left_handed": true}}, 0.93, "hammer")
	_check_walk("canhoto", _record(left), [0])
	left.free()


func test_who_carries_someone_has_steady_arms() -> void:
	var actor := _walker({}, 0.8)
	actor.carries = true
	var frames := _record(actor)
	for i in 2: # as mãos ficam sob a pessoa, e o tronco assenta a cada pisada: é o que resta de movimento
		check(_worst(frames, i).x < 4.0 and _worst(frames, i).y < 3.0, "com alguém no colo, braço %d: %s" % [i, _worst(frames, i)])
	actor.free()


func test_the_runner_has_no_jolt_either() -> void:
	var actor := _walker({}, 2.4, "", true)
	var frames := _record(actor)
	for i in 2:
		var worst := _worst(frames, i)
		check(worst.x < 14.0 and worst.y < 4.5, "correndo, braço %d: %.1f graus num quadro, tranco %.1f" % [i, worst.x, worst.y])
		var wide: float = frames.map(func(f): return f.wide[i]).max()
		check(wide < 0.13, "correndo, braço %d: o cotovelo vai junto do corpo, não abre como asa (%.2f m)" % [i, wide])
	actor.free()


## De mais longe o corpo é o mesmo com uma pose mais simples (sem o rig): os braços também não dão tranco.
func test_from_farther_the_simple_pose_has_no_jolt() -> void:
	for running in [false, true]:
		var actor := _walker({}, 0.93, "", running)
		actor.set_detail(false)
		var frames := []
		for f in 180:
			var r: Rig = actor.skin.fig.rig
			actor.skin._posed = -1000
			actor.advance(1.0 / FPS)
			if f < 60:
				continue
			frames.append(_turns(r))
			for i in 2:
				var chest: Basis = r.turn[Rig.CHEST].inverse()
				var out: float = (chest * (r.at[Rig.FORE_R if i == 0 else Rig.FORE_L] - r.at[Rig.ARM_R if i == 0 else Rig.ARM_L])).x * (-1.0 if i == 0 else 1.0)
				check(out < 0.13, "o cotovelo não abre para fora (%.2f m)" % out)
		for i in 2:
			check(_worst(frames, i).y < (6.0 if running else 2.0), "o braço não dá tranco (%.1f graus)" % _worst(frames, i).y)
		check(actor._rig == null or not actor._rig.active, "é a pose simples")
		actor.free()


## Parar e voltar a andar não dá estalo.
func test_stopping_and_starting_is_smooth() -> void:
	var actor := _walker({}, 0.93)
	var frames := _record(actor, 1.0)
	actor.move_to(actor.cell, 0.001)
	for go in 2:
		for f in 60:
			actor.skin._posed = -1000
			actor.advance(1.0 / FPS)
			frames.append(_turns(actor.skin.fig.rig))
		actor.move_to(actor.cell + Vector2i(400, 0), 400.0 * Grid.CELL / 0.93)
	for i in 2:
		check(_worst(frames, i).x < 9.0, "ao parar e ao sair, o braço %d gira %.1f graus num quadro" % [i, _worst(frames, i).x])
	actor.free()


## O boneco por baixo (o corpo de longe): o cotovelo de quem anda dobra para a frente, nunca para trás.
func test_the_doll_bends_the_elbow_forward() -> void:
	var actor := _walker({}, 0.93)
	for f in 240:
		actor.advance(1.0 / FPS)
		if f > 60:
			for i in 2:
				check(actor._rig._elbows[i].rotation.x < 0.0, "o antebraço dobra para a frente (%.2f)" % actor._rig._elbows[i].rotation.x)
	actor.free()


## Cada pessoa anda do seu jeito, sempre o mesmo.
func test_people_do_not_swing_all_alike() -> void:
	var seen := {}
	for id in 40:
		var own := NpcRig.own_swing(id)
		check(own == NpcRig.own_swing(id), "o mesmo id, o mesmo andar")
		check(own.x > 0.78 and own.x < 1.22 and own.y > 0.78 and own.y < 1.22 and absf(own.x - own.y) < 0.15, "dentro do natural: %s" % own)
		seen[snappedf(own.x, 0.03)] = true
	check(seen.size() >= 6, "há andares diferentes: %d" % seen.size())
