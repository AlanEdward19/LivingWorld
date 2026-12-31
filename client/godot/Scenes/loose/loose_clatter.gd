extends RefCounted
## #1192: o que é leve e está perto de um choque pula ou balança no lugar e volta exatamente a ele: o que há no chão da rua e a mobília da casa aberta.
## Só desenho: onde a coisa está quem diz é o motor.

const REACH_U := 1.6
const LASTS_S := 0.6
const MOST := 12 ## coisas por choque

var _hops: Array = [] ## {multi, i, base, built, items, k, t} | {node, base, k, t}


func busy() -> bool:
	return not _hops.is_empty()


## `items`: o `item_renderer` da rua (ou nulo). `pieces`: as peças da casa aberta.
func shake(at: Vector3, force: float, items, pieces: Array) -> void:
	var found := 0
	if items != null and items.visible:
		for shape in items._multis:
			var multi: MultiMesh = items._multis[shape].multimesh
			for i in multi.instance_count:
				var base := multi.get_instance_transform(i)
				var k := force * (1.0 - base.origin.distance_to(at) / REACH_U)
				if k > 0.02 and found < MOST and not _hops.any(func(h: Dictionary) -> bool: return h.get("multi") == multi and h.i == i):
					_hops.append({"multi": multi, "i": i, "base": base, "built": items.built, "items": items, "k": k, "t": 0.0})
					found += 1
	for node: Node3D in pieces:
		var k := force * (1.0 - node.global_position.distance_to(at) / REACH_U)
		if k > 0.02 and found < MOST and not _hops.any(func(h: Dictionary) -> bool: return h.get("node") == node):
			_hops.append({"node": node, "base": node.transform, "k": k, "t": 0.0})
			found += 1


func step(dt: float) -> void:
	for h: Dictionary in _hops.duplicate():
		h.t += dt
		var done: bool = h.t >= LASTS_S
		var left := 1.0 - minf(h.t / LASTS_S, 1.0)
		var sway: float = 0.0 if done else sin(h.t * 32.0) * 0.12 * h.k * left
		if h.has("node"):
			if is_instance_valid(h.node):
				h.node.transform = h.base if done else h.base * Transform3D(Basis(Vector3.BACK, sway * 0.5), Vector3.ZERO)
		elif is_instance_valid(h.items) and h.items.built == h.built:
			var up: float = 0.0 if done else absf(sin(h.t * 14.0)) * 0.22 * h.k * left * left
			var base: Transform3D = h.base
			h.multi.set_instance_transform(h.i, base if done else Transform3D(Basis(Vector3.BACK, sway * 3.0) * base.basis, base.origin + Vector3(0, up, 0)))
		if done:
			_hops.erase(h)


func clear() -> void:
	step(LASTS_S)
