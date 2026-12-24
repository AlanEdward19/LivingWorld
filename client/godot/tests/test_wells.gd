extends "res://tests/test_base.gd"
## #194: poço e chafariz na tela: desenho, dica, ficha e deltas. Formas de tests/contracts (`livingState.wells`, `wellUpserts`/`wellRemoved`).

const T := preload("res://tests/test_inspector.gd")
const O := preload("res://tests/observable_fixtures.gd")
const Registry := preload("res://Store/entity_registry.gd")
const Validator := preload("res://Contract/shape_validator.gd")
const Selection := preload("res://Scenes/selection.gd")

const HOME_WELL := 13
const FOUNTAIN := 14


static func well(extra := {}) -> Dictionary:
	var body := {"id": HOME_WELL, "kind": "poco", "cityId": "city-a", "location": {"x": 5, "y": 1}, "access": "pago", "dry": false,
		"buildingId": 4, "householdId": 3, "fill": 0.7, "condition": 0.9, "depthM": 6, "price": 2, "builtAtMs": 3 * 3600000}
	body.merge(extra, true)
	return body


static func fountain(extra := {}) -> Dictionary:
	var body := {"id": FOUNTAIN, "kind": "chafariz", "cityId": "city-a", "location": {"x": 2, "y": 2}, "access": "livre", "dry": false,
		"fill": 1.0, "condition": 1.0, "depthM": 0, "price": 0, "builtAtMs": 3 * 3600000}
	body.merge(extra, true)
	return body


static func dig(progress: float) -> Dictionary:
	return {"id": 31, "kind": "poco", "cityId": "city-a", "location": {"x": 3, "y": 4}, "progress": progress, "stalled": false,
		"payer": "cidade", "crew": [8], "helpers": [], "onSite": [], "hoursTotal": 120, "hoursLeft": int(120 * (1.0 - progress)),
		"hoursByCrew": 0, "hoursByHelpers": 0, "haulHoursLeft": 0, "paid": 0, "spent": 0, "offerPm": 1000, "startedAtMs": 3600000,
		"lastWorkedAtMs": 3600000, "materials": []}


static func city_app(tree: SceneTree, wells: Array, works: Array = []) -> Node:
	var env := O.city()
	env.payload.livingState["wells"] = wells
	env.payload.livingState["works"] = works
	var fake = O.transport()
	fake.on("GET /visual/subscribe?scope=City", {"status": 200, "body": env})
	fake.on("GET /entities/well/%d" % HOME_WELL, {"status": 200, "body": {"kind": "well", "id": str(HOME_WELL), "name": "poço da casa dos Lima",
		"state": {"well": well(), "householdName": "casa dos Lima", "level": 700, "capacity": 1000, "inflowPerDay": 90, "drawn": 4000, "income": 35},
		"links": [], "recentEvents": []}})
	var app = await T.make_app(tree, fake)
	await app.enter_scope("City", "city-a")
	return app


static func delta(tick: int, payload: Dictionary) -> Dictionary:
	var envelope := O.delta(payload)
	envelope.payload.atMs = tick * 3600000
	return envelope


func test_fixtures_follow_the_contract_shapes() -> void:
	var shape: Dictionary = Validator.load_shape("city-subscribe").payload.livingState
	var changes: Dictionary = Validator.load_shape("visual-delta").payload
	eq(Validator.validate([well(), fountain()], shape["wells?"]), [], "poços do retrato")
	eq(Validator.validate([well(), fountain()], changes["wellUpserts?"]), [], "wellUpserts")
	eq(Validator.validate([HOME_WELL], changes["wellRemoved?"]), [], "wellRemoved")


func test_wells_are_drawn_and_can_be_reached() -> void:
	var app = await city_app(tree, [well(), fountain()])
	var renderer = app.world_view.wells
	eq(renderer.positions.size(), 2, "os dois na cena")
	check(app.point_of(Registry.ref(Registry.WELL, HOME_WELL)) != Vector3.INF, "Ir até lá leva ao poço")
	eq(renderer.get_child_count(), 2, "uma malha por forma, seja qual for o número de poços")
	var full: int = renderer.instance_count()
	app.stream.delta_applied.emit(delta(11, {"wellUpserts": [well({"dry": true, "fill": 0.0})]}))
	eq(renderer.instance_count(), full - 1, "seco: sem o disco de água")
	app.stream.delta_applied.emit(delta(12, {"wellRemoved": [HOME_WELL]}))
	check(not renderer.positions.has("well:%d" % HOME_WELL), "abandonado: some da cena")
	eq(app.store.wells.size(), 1, "e da store")


func test_redraws_only_when_the_look_changes() -> void:
	var app = await city_app(tree, [well()])
	var before: int = app.world_view.wells._drawn
	app.stream.delta_applied.emit(delta(11, {"wellUpserts": [well({"price": 3})]}))
	eq(app.world_view.wells._drawn, before, "o preço mudou: o desenho é o mesmo")
	app.stream.delta_applied.emit(delta(12, {"wellUpserts": [well({"condition": 0.4})]}))
	check(app.world_view.wells._drawn != before, "gasto: a borda cai e o telhadinho some")


func test_the_sheet_says_whose_it_is_who_may_draw_and_how_much_water_it_has() -> void:
	var app = await city_app(tree, [well(), fountain({"dry": true, "fill": 0.0, "condition": 0.4})])
	await app.inspect(Registry.ref(Registry.WELL, HOME_WELL))
	eq(app.inspector._kind.text, "Fonte de água", "o tipo em português no alto da ficha")
	var text: String = app.inspector.text
	for piece in ["Poço de uma casa · 6 m", "700 de 1000", "mina 90 por dia", "pagam pela água (2 por viagem)", "Estado: 90%", "rendeu 35"]:
		check(piece in text, "'%s' na ficha: %s" % [piece, text])
	var refs: Array = app.inspector.link_refs.map(func(r): return Registry.key(r))
	for key in ["household:3", "building:4"]:
		check(key in refs, "link %s: %s" % [key, refs])
	await app.inspect(Registry.ref(Registry.WELL, FOUNTAIN))
	for piece in ["Chafariz da cidade", "seco", "de graça", "gasto"]:
		check(piece in app.inspector.text, "'%s' na ficha: %s" % [piece, app.inspector.text])


func test_the_hint_and_the_dig_name_the_water_work() -> void:
	var app = await city_app(tree, [well()], [dig(0.3)])
	var selection = Selection.new(app)
	check("70% cheio" in selection.describe(Registry.ref(Registry.WELL, HOME_WELL)), selection.describe(Registry.ref(Registry.WELL, HOME_WELL)))
	check("poço" in selection.describe(Registry.ref(Registry.WORK, 31)), selection.describe(Registry.ref(Registry.WORK, 31)))
	check(app.world_view.wells.positions.has("work:31"), "a cova aparece no lugar da obra")
	var before: int = app.world_view.wells.instance_count()
	app.stream.delta_applied.emit(delta(11, {"workUpserts": [dig(0.9)]}))
	check(app.world_view.wells.instance_count() > before, "a borda de pedra sobe no fim")
	app.stream.delta_applied.emit(delta(12, {"workRemoved": [31], "wellUpserts": [well({"id": 20, "location": {"x": 3, "y": 4}})]}))
	check(not app.world_view.wells.positions.has("work:31") and app.world_view.wells.positions.has("well:20"), "pronta: o poço no lugar da cova")


## #308: o relevo chega depois do retrato; o poço já desenhado sobe com o chão.
func test_a_well_already_drawn_rises_with_the_relief() -> void:
	var Grid = load("res://Scenes/grid.gd")
	var app = await city_app(tree, [well()])
	var before: float = app.world_view.wells.positions["well:%d" % HOME_WELL].y
	var corners := PackedFloat32Array()
	corners.resize(11 * 11)
	corners.fill(6.0)
	Grid.use_hills(corners.to_byte_array(), 10, 10)
	check(Grid.hilly(), "há relevo")
	app.world_view.relief_changed()
	var after: float = app.world_view.wells.positions["well:%d" % HOME_WELL].y
	check(absf(after - before - Grid.lift_at(5.5, 1.5)) < 0.01 and after > before + 0.5, "de %.2f para %.2f" % [before, after])
	Grid.clear_hills()
