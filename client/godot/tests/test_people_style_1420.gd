extends "res://tests/test_base.gd"
## #1420: o estilo do corpo é dado, vem desligado, e o corpo de cada estilo aceita tudo o que muda numa pessoa.

const Style := preload("res://Scenes/people/person_style.gd")
const Mold := preload("res://Scenes/people/person_mold.gd")
const Form := preload("res://Scenes/people/person_form.gd")
const Mesh_ := preload("res://Scenes/people/person_mesh.gd")
const Figure := preload("res://Scenes/people/person_figure.gd")
const IDS := ["talhado", "pintado"]


func _built(extra: Dictionary = {}, level := 0) -> Dictionary:
	Mold.load_once()
	var data := {"sex": "Male", "age": 33, "height_cm": 177.0, "body": {}, "wear": {"top": "tunic"}, "cut": "short"}
	data.merge(extra, true)
	return Mesh_.build(Form.of(data), level)


func _points(built: Dictionary) -> int:
	return (Mesh_.to_mesh(built, null).surface_get_arrays(0)[Mesh.ARRAY_VERTEX] as PackedVector3Array).size()


func test_no_style_is_on_until_someone_asks() -> void:
	Style.start()
	eq(Style.id, "", "de fábrica vale o corpo de sempre")
	eq(Mold.path, Mold.PATH, "com o molde de sempre")
	check(Figure.body_material().shader.resource_path.ends_with("person.gdshader"), "e o material de sempre")


func test_each_style_builds_every_kind_of_body() -> void:
	var usual := _points(_built())
	for id in IDS:
		check(Style.use(id), "o estilo %s existe" % id)
		check(_points(_built()) < usual * 0.6, "%s tem muito menos faces que o corpo de sempre" % id)
		for extra in [{"age": 0.6, "height_cm": 0.0}, {"age": 7, "height_cm": 0.0}, {"age": 80, "cut": "bun"}, {"body": {"fat": 1.0, "fat_belly": 1.0}},
				{"sex": "Female", "pregnancy": 1.0, "wear": {"top": "dress"}}, {"height_cm": 132.0, "species": {"head": 1.22, "leg": 0.84, "girth": 1.42}},
				{"missing": [{"limb": "arm", "side": "R", "level": 0.55}]}, {"missing": [{"limb": "leg", "side": "L", "level": 1.3, "aid": "peg"}]}]:
			for level in 4:
				var box := Mesh_.to_mesh(_built(extra, level), null).get_aabb()
				check(box.is_finite() and box.size.y > 0.4 and box.size.y < 2.9, "%s: malha sã no nível %d para %s: %s" % [id, level, extra, box])
		eq(var_to_bytes(_built()), var_to_bytes(_built()), "%s: o mesmo dado dá a mesma malha" % id)
		check(Mesh_.to_mesh(_built({"body": {"fat": 1.0, "fat_belly": 1.0}}), null).get_aabb().size.z > Mesh_.to_mesh(_built({"body": {"fat": 0.0}}), null).get_aabb().size.z * 1.1,
			"%s: o gordo continua mais fundo que o magro" % id)
	Style.use("")
	eq(_points(_built()), usual, "de volta ao corpo de sempre, igual ao que era")
	Figure.body_material()


func test_an_unknown_style_changes_nothing() -> void:
	check(not Style.use("nao-existe"), "estilo que não existe é recusado")
	eq(Style.id, "", "e fica o que estava")
	eq(Mold.path, Mold.PATH, "com o molde que estava")
