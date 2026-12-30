extends RefCounted
## #1188: a placa de vídeo leva segundos para montar o desenho das pessoas na primeira vez em cada máquina; depois ele fica guardado.
## O jogo avisa antes (`TEXT`) e lembra, na pasta das preferências, para qual placa e qual desenho isso já foi feito.

const UserDir := preload("res://Contract/user_dir.gd")
const TEXT := "Preparando as pessoas…"
const FIRST := "Preparando as pessoas… (só na primeira vez)"
const PAINT := ["res://shaders/people/person.gdshader", "res://shaders/people/person.gdshaderinc"]


static func path() -> String:
	return UserDir.file("desenho.cfg")


## A placa, a versão do driver dela, a do motor e o desenho: mudou qualquer um, é a primeira vez de novo.
static func key() -> String:
	var out := "%s|%s|%s" % [RenderingServer.get_video_adapter_name(), "/".join(OS.get_video_adapter_driver_info()), Engine.get_version_info().string]
	for at in PAINT:
		var code = load(at)
		out += "|%d" % hash(code.code if code != null else "")
	return out.sha256_text()


static func is_first(at := path()) -> bool:
	var file := ConfigFile.new()
	return file.load(at) != OK or String(file.get_value("pessoas", "feito", "")) != key()


static func text(at := path()) -> String:
	return FIRST if is_first(at) else TEXT


static func done(at := path()) -> void:
	var file := ConfigFile.new()
	file.set_value("pessoas", "feito", key())
	file.save(at)
