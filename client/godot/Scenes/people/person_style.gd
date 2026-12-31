extends RefCounted
## #1420: o estilo do corpo das pessoas, por dado (`res://people/styles/<id>.json`): o molde, o material e as proporções. "" = o de sempre, e é o padrão:
## nenhum estilo se liga sozinho. Liga-se com `-- --person-style=<id>` ou com `living_world/person_style` no projeto. Um estilo novo é um arquivo novo:
##   mold    o molde (feito por tools/people/cut.py a partir do de sempre) · shader o material · paint {parâmetro do material: valor}
##   size    {head, hand, foot, limb, neck…}: multiplica as medidas de qualquer corpo · traits {traço: quanto soma em gente crescida}

const Mold := preload("res://Scenes/people/person_mold.gd")
const FOLDER := "res://people/styles/%s.json"
const SETTING := "living_world/person_style"

static var id := ""
static var spec: Dictionary = {}


static func start() -> void:
	var want := String(ProjectSettings.get_setting(SETTING, ""))
	for a in OS.get_cmdline_user_args():
		if a.begins_with("--person-style="):
			want = a.trim_prefix("--person-style=")
	if want != id:
		use(want)


## Troca o estilo; falso se não existe (fica o que estava). Quem já está vestido só muda quando for refeito.
static func use(to: String) -> bool:
	var read: Variant = {}
	if to != "":
		if not FileAccess.file_exists(FOLDER % to):
			push_warning("estilo de pessoa desconhecido: %s" % to)
			return false
		read = JSON.parse_string(FileAccess.get_file_as_string(FOLDER % to))
		if not read is Dictionary:
			push_warning("estilo de pessoa ilegível: %s" % to)
			return false
	id = to
	spec = read
	Mold.change(String(spec.get("mold", Mold.PATH)))
	return true


## As proporções do estilo por cima das da pessoa: multiplicam, então quem é grande, criança ou de outra raça continua diferente dos outros.
static func shape(form: Dictionary) -> Dictionary:
	if spec.is_empty():
		return form
	var size: Dictionary = form.size
	for key in spec.get("size", {}):
		size[key] = float(size.get(key, 1.0)) * float(spec.size[key])
	var grown := 1.0 - float(form.child) - float(form.baby)
	for key in spec.get("traits", {}):
		form.traits[key] = float(form.traits.get(key, 0.0)) + float(spec.traits[key]) * maxf(grown, 0.0)
	return form


static func paint(material: ShaderMaterial) -> void:
	if spec.has("shader"):
		material.shader = load(String(spec.shader))
	for key in spec.get("paint", {}):
		material.set_shader_parameter(key, spec.paint[key])
