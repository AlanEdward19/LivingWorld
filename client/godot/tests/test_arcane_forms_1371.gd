extends "res://tests/test_base.gd"
## #1371: a receita dos lugares do mundo escondido: a mesma semente dá o mesmo desenho, sementes diferentes dão desenhos diferentes, e tudo cabe no teto de triângulos.

const Castle := preload("res://Scenes/render/arcane_castle.gd")
const Wilds := preload("res://Scenes/render/arcane_wilds.gd")
const MOST := {"castle": 380000, "street": 200000, "village": 170000, "prison": 60000, "council": 130000, "forest": 140000, "pitch": 140000}


func _make(what: String, word: int) -> Dictionary:
	match what:
		"castle": return Castle.castle_school(word)
		"street": return Wilds.street(word)
		"village": return Wilds.village(word)
		"prison": return Wilds.prison(word)
		"council": return Wilds.council(word)
		"forest": return Wilds.forest(word)
	return Wilds.pitch(word)


func _corners(mesh: ArrayMesh) -> PackedVector3Array:
	return mesh.surface_get_arrays(0)[Mesh.ARRAY_VERTEX]


func test_the_same_seed_builds_the_same_place_and_no_two_seeds_match() -> void:
	for what: String in MOST:
		var first := _make(what, 1)
		var body := _corners(first.body)
		check(body.size() / 3 < int(MOST[what]), "%s: %d triângulos" % [what, body.size() / 3])
		check(_corners(first.glow).size() > 0, "%s tem luz acesa" % what)
		if int(MOST[what]) < 150000: # a receita é a mesma nos grandes; o castelo e as lojas do jogo repetem em test_arcane_look_1371
			eq(_corners(_make(what, 1).body), body, "%s: a mesma semente, o mesmo desenho" % what)
		check(_corners(_make(what, 2).body) != body, "%s: outra semente, outro desenho" % what)
