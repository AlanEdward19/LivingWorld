extends "res://tests/test_base.gd"
## #531: lista de pessoas sem erro de script em criança (profession null) e idade com singular/plural.

const Panels := preload("res://Scenes/panels.gd")
const AgeText := preload("res://Scenes/age_text.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")


func test_age_text_singular_plural_and_months() -> void:
	eq(AgeText.years(0), "menos de 1 ano")
	eq(AgeText.years(1), "1 ano")
	eq(AgeText.years(2), "2 anos")
	eq(AgeText.months(0), "recém-nascido")
	eq(AgeText.months(1), "1 mês")
	eq(AgeText.months(8), "8 meses")
	eq(AgeText.months(12), "1 ano")
	eq(AgeText.months(30), "2 anos")


func test_child_row_with_null_profession_has_no_script_error() -> void:
	# A API manda "profession": null para criança: a chave existe, então get(..., "") devolvia null e String(null) quebrava.
	eq(Panels.NpcListPanel.row_text({"name": "Fenina Holrenen", "ageYears": 1, "profession": null}), "Fenina Holrenen · 1 ano")
	eq(Panels.NpcListPanel.row_text({"name": "Nene", "ageYears": 0, "profession": null}), "Nene · menos de 1 ano")
	eq(Panels.NpcListPanel.row_text({"name": "Alina Vallor", "ageYears": 34, "profession": "Lavrador"}), "Alina Vallor · 34 anos · Lavrador")


func test_page_with_children_loads_all_rows() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /npcs", {"status": 200, "body": {"total": 3, "items": [
		{"id": {"value": 1}, "name": "Fenina Holrenen", "ageYears": 1, "profession": null, "action": 5, "place": "home"},
		{"id": {"value": 2}, "name": "Bento Holrenen", "ageYears": 4, "profession": null},
		{"id": {"value": 3}, "name": "Alina Vallor", "ageYears": 34, "profession": "Lavrador"}]}})
	var api := ApiClient.new(transport)
	api.validate_shapes = false
	var panel := Panels.NpcListPanel.new()
	panel.api = api
	await panel.load_page()
	eq(panel.rows.size(), 3, "a página com crianças carrega inteira")
	eq(panel._list.get_item_text(0), "Fenina Holrenen · 1 ano")
	check("Fenina Holrenen · 1 ano" in panel.row_tooltip({"name": "Fenina Holrenen", "ageYears": 1, "profession": null, "place": "home"}), "dica da criança sem erro")
	panel.free()
