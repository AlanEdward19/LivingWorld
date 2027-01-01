extends "res://Scenes/character_preview.gd"
## #1534: o espelho da loja e do guarda-roupa: o corpo de quem joga, o mesmo do mundo, com a peça que se olha por cima do que ele veste.

var _own: Dictionary = {} ## o que ele veste de verdade


func show_person(who: Node3D) -> void:
	clear()
	visible = who != null
	if who == null:
		return
	actor = NpcActor.new()
	actor.setup(who.npc_id, Vector2i.ZERO, -1, ActionLabels.new(), who.look)
	actor.position = Vector3.ZERO
	_viewport.add_child(actor)
	actor.full_rig = true
	actor.spec = who.spec.duplicate()
	if not actor.spec.is_empty():
		actor._apply_look({})
	_own = who.worn.duplicate()
	if not who.worn_outer.is_empty():
		_own["outer"] = who.worn_outer
	actor.apply_outfit(_own)
	set_process(true)


## O boneco com as peças no lugar das que ele veste; `whole`: um conjunto inteiro, que troca tudo.
func try_on(parts: Array, whole := false) -> void:
	if actor == null or parts.is_empty():
		return
	var next := _own.duplicate()
	var slots: Array = parts.map(func(p: Dictionary) -> String: return String(p.get("slot", "")))
	if slots == ["over"]:
		next["outer"] = {"kind": "cold", "color": parts[0].get("color"), "dirt": 0, "condition": 100, "parts": parts}
	else:
		next["parts"] = parts if whole else mixed(_own.get("parts", []), parts[0])
		next["color"] = next.parts[0].get("color")
		next["dirt"] = 0
		if slots[0] in ["top", "full"]:
			next.erase("outer") # o agasalho taparia o que se quer ver
	actor.apply_outfit(next)


## A roupa do corpo com uma peça trocada, como o motor troca: a inteira tira a de cima e a de baixo, e o contrário.
static func mixed(own: Array, piece: Dictionary) -> Array:
	var slot := String(piece.get("slot", ""))
	var out := own.filter(func(p: Dictionary) -> bool:
		var at := String(p.get("slot", ""))
		return at != slot and not (slot == "full" and at in ["top", "bottom"]) and not (slot in ["top", "bottom"] and at == "full"))
	if slot in ["head", "feet"]:
		out.append(piece) # a de cima segue na frente: é dela a cor do tronco
	else:
		out.push_front(piece)
	return out
