extends "res://tests/test_base.gd"
## #1371: as vestes do mundo mágico: o dado do motor lido com cuidado, as peças costuradas do molde em todos os níveis e o corpo vestido.

const Garb := preload("res://Scenes/people/mage_garb.gd")
const Sewing := preload("res://Scenes/people/garb_sewing.gd")
const Mold := preload("res://Scenes/people/person_mold.gd")
const Form := preload("res://Scenes/people/person_form.gd")
const PersonMesh := preload("res://Scenes/people/person_mesh.gd")
const Parse := preload("res://Store/observable_parse.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const UNIFORM := {"name": "veste da escola", "cloth": "1d1b24", "trim": "a8321f", "hat": "pointed", "cape": true, "scarf": "e8a23a"}


func test_the_garb_of_the_engine_is_read_and_a_broken_one_is_ignored() -> void:
	var read: Dictionary = Parse.power({"garb": UNIFORM, "veiled": true})
	eq(read.garb.cloth, Color("1d1b24"), "o pano")
	eq(read.garb.hat, "pointed", "o chapéu")
	check(read.veiled, "quem ninguém vê")
	eq(Parse.power({}).garb, {}, "sem veste")
	eq(Garb.read({"cloth": "azul"}), {}, "cor que não é cor")
	eq(Garb.read({"cloth": "112233", "hat": "panela"}).hat, "", "chapéu que não existe")


func test_the_sewn_pieces_keep_every_level_and_stay_within_the_ceiling() -> void:
	Mold.load_once()
	for name: String in Sewing.NAMES:
		var p: Dictionary = Sewing.piece(name)
		check(p.n > 0 and p.last <= p.far and p.far <= p.mid and p.mid <= p.n, "%s: níveis %d/%d/%d/%d" % [name, p.n, p.mid, p.far, p.last])
		var ceil := [p.n, p.n, p.mid, p.far]
		for level in p.tris.size():
			for v in p.tris[level]:
				if v < 0 or v >= (p.n if level < 2 else ceil[level]):
					check(false, "%s: ponto %d fora do nível %d" % [name, v, level])
					return
	eq(Sewing.piece("hair_"), null, "o que não é daqui")
	var wear := {"colors": {}}
	Garb.dress(wear, Garb.read(UNIFORM))
	for level in 4:
		var plain: Dictionary = PersonMesh.build(Form.of({"age": 30, "cut": ""}), level).body
		var robed: Dictionary = PersonMesh.build(Form.of({"age": 30, "cut": "", "wear": wear}), level).body
		print("nível %d: %d triângulos sem veste, %d com" % [level, _count(plain), _count(robed)])
		check(_count(robed) < _count(plain) * 1.55 + 60, "a veste pesa demais no nível %d" % level)


func _count(body: Dictionary) -> int:
	return (body.tris[0].size() + body.tris[1].size()) / 3


func test_the_person_puts_the_robe_on_sleeps_without_it_and_vanishes() -> void:
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(3, Vector2i.ZERO, 5, null, {})
	actor.apply_observable({"stage": "Adult", "age": 30, "sex": "Female", "height_cm": 168, "profession_name": "Lavrador"})
	var before: Color = actor._shirt.albedo_color
	Garb.tell(actor, Parse.power({"garb": UNIFORM}))
	check(actor._shirt.albedo_color != before, "o boneco de longe também muda de cor")
	var From := load("res://Scenes/people/person_from_npc.gd")
	var worn: Dictionary = From.of(actor).wear
	check("cape" in worn.extra and "scarf" in worn.extra and worn.hat == "pointed", "capa, cachecol e chapéu")
	actor.apply_outfit({"kind": "sleep"})
	check(not From.of(actor).wear.has("extra"), "na cama não há veste")
	Garb.tell(actor, Parse.power({"veiled": true}))
	check(actor.blurred, "sob o manto ninguém a vê")
	Garb.tell(actor, {})
	check(not actor.blurred, "e volta")
	eq(actor._shirt.albedo_color.to_html(), actor.Look.worn_cloth(actor.Look.garment_color(actor.worn, actor._cloth_base), 0, 100).to_html(), "sem resíduo da veste")
	actor.free()
