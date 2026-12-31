extends "res://tests/test_base.gd"
## #1371: a receita do castelo-escola e da rua escondida: a mesma semente dá o mesmo desenho, sementes diferentes dão desenhos diferentes, e tudo cabe no teto de triângulos.

const Arcane := preload("res://Scenes/render/arcane_forms.gd")
const MOST := 60000


func _corners(mesh: ArrayMesh) -> PackedVector3Array:
	return mesh.surface_get_arrays(0)[Mesh.ARRAY_VERTEX]


func test_the_same_seed_builds_the_same_castle_and_street_and_no_two_seeds_match() -> void:
	var seen: Array[PackedVector3Array] = []
	for word in [1, 2, 3, 4]:
		for made: Dictionary in [Arcane.castle(word), Arcane.street(word)]:
			var body := _corners(made.body)
			check(body.size() / 3 < MOST, "%d triângulos" % (body.size() / 3))
			check(_corners(made.glow).size() > 0, "tem janela acesa")
			check(not seen.has(body), "semente %d repetiu um desenho" % word)
			seen.append(body)
	eq(_corners(Arcane.castle(2).body), seen[2], "o mesmo castelo")
	eq(_corners(Arcane.street(2).body), seen[3], "a mesma rua")
