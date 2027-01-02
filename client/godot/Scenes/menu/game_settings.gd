extends RefCounted
## Preferências locais do jogador (só desta máquina, nada vai ao servidor): tamanho da interface, volume, tela cheia,
## vsync, idioma, dicas já vistas e se já entrou em algum mundo. Guardadas em `user://settings.cfg` (#587: `--steps` e os
## scripts de desenvolvimento gravam numa pasta isolada, ver `Contract/user_dir.gd`).
## #574 (AD-395): gráficos (resolução da janela, sombras, escala 3D) e controles (sensibilidade e inversão do mouse, teclas,
## tamanho das legendas). Tudo vale na hora (`apply`) e volta igual ao reabrir o jogo.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Reach := preload("res://Scenes/render/view_reach.gd") ## #1616
const Music := preload("res://Scenes/music.gd")
const UserDir := preload("res://Contract/user_dir.gd")
const DEFAULT_PATH := "user://settings.cfg"
const UI_SCALES: Array[float] = [0.85, 1.0, 1.15, 1.3, 1.5]
## Janela (fora da tela cheia): só as que cabem no monitor aparecem nas Opções. A do projeto (1600×900) é o padrão.
const RESOLUTIONS: Array[Vector2i] = [Vector2i(1280, 720), Vector2i(1366, 768), Vector2i(1600, 900), Vector2i(1920, 1080), Vector2i(2560, 1080),
	Vector2i(2560, 1440), Vector2i(3440, 1440), Vector2i(3840, 2160), Vector2i(5120, 1440)]
const DEFAULT_RESOLUTION := Vector2i(1600, 900)
## Sombras: 0 desligadas · 1 baixas · 2 médias · 3 altas (o que o jogo sempre teve; o padrão). Por nível: fração da distância
## da sombra do sol (a que a cena deu), divisões em cascata, atlas do sol, filtro suave do sol, atlas das luzes de dentro de casa.
const Space := preload("res://Scenes/cosmos/cosmos_quality.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd") ## #1320: o nível de cada efeito visual
const SUN_SIZE := 0.6 ## #1320: tamanho do sol em graus: a sombra abre com a distância (`penumbra`)
const SHADOW_NAMES: Array[String] = ["Desligadas", "Baixas", "Médias", "Altas"]
const SHADOW_HIGH := 3
const SHADOW_LEVELS: Array[Dictionary] = [
	{},
	{"distance": 0.5, "mode": DirectionalLight3D.SHADOW_PARALLEL_2_SPLITS, "atlas": 2048, "soft": 0, "positional": 1024},
	{"distance": 0.75, "mode": DirectionalLight3D.SHADOW_PARALLEL_4_SPLITS, "atlas": 4096, "soft": 1, "positional": 2048},
	{"distance": 1.0, "mode": DirectionalLight3D.SHADOW_PARALLEL_4_SPLITS, "atlas": -1, "soft": -1, "positional": -1}, # -1: o do projeto
]
## Escala da imagem 3D (a interface fica nítida): menos pixels por quadro, mais FPS. Abaixo de 100% o FSR 1 reamostra.
const RENDER_SCALES: Array[float] = [1.0, 0.85, 0.75, 0.67, 0.5]
const SENSITIVITY_MIN := 0.25
const SENSITIVITY_MAX := 3.0
const SUBTITLE_SCALES: Array[float] = [0.85, 1.0, 1.25, 1.5]
const UI_SCALE_META := "lw_ui_scale" ## #1442: a escolha do jogador, na janela: quando ela muda de tamanho a interface se refaz por ela
const NO_SHADOW_META := "lw_no_shadow" ## #575: um sol sem sombra por escolha da cena (o do título): o nível das Opções não a liga
const SUN_DISTANCE_META := "lw_shadow_distance" ## a distância de sombra que a cena deu ao sol (os níveis são frações dela)

var path := DEFAULT_PATH ## os testes apontam para um arquivo próprio
var ui_scale := 1.0
var volume := 0.5 ## 0..1 (dono: estava alto demais)
var sfx_volume := 0.6 ## 0..1: efeitos do jogo (passos, golpes, portas), no barramento SFX (#232)
var music_volume := 0.6 ## 0..1: a música do jogo, no barramento Music (#540)
var shake := true ## tremor leve da câmera no golpe e no pouso forte (#232)
var reduce_flash := false ## #692: efeitos de poder sem clarão, sem tremor e sem empurrão de câmera
var speed_lines := 1.0 ## #1164: 0..1: as linhas de vento da corrida extrema
var speed_view := 1.0 ## #1164: 0..1: o quanto a corrida extrema abre o campo de visão, aproxima e inclina a câmera
var loose_bodies := true ## #1192: quem um impacto derruba cai com o corpo solto; desligado, a pose de queda simples
var fight_focus := true ## #929: a interface do jogador se recolhe sozinha na luta
var full_card := false ## #1189: a ficha do corpo inteira o tempo todo (F2); sem isso ela se recolhe em repouso
var lessons := {} ## #1189: quantas vezes cada tecla da faixa de dicas foi usada (key_lessons.gd)
var fullscreen := false
var vsync := true
var language := "pt_BR" ## #1373: um dos `Lang.CHOICES`
var language_chosen := false ## #1373: o jogador já escolheu; sem isso vale o idioma do sistema e o jogo pergunta uma vez
var tips_done := false ## as dicas dos primeiros passos já foram vistas (ou puladas)
var has_played := false ## já entrou em algum mundo: o Continuar faz sentido
var played_worlds: PackedStringArray = [] ## #225: os mundos (worldId) em que o jogador já entrou; o mundo inicial da API só vira Continuar se estiver aqui
var last_body := {} ## #273: o corpo da última sessão por mundo ({nome do mundo: id do NPC}); o Continuar o devolve sem escolher de novo
var world_bodies := {} ## #1442: {worldId: {npc, chosen}}: o corpo da última sessão pelo número do mundo (o nome muda); `chosen`: possuía outra pessoa tendo personagem próprio
var guide_seen: PackedStringArray = [] ## #238: mundos em que o guia da primeira posse já foi visto (ou dispensado)
var resolution := DEFAULT_RESOLUTION ## #574: tamanho da janela fora da tela cheia
var shadows := SHADOW_HIGH ## #574: índice em SHADOW_NAMES
var space := Space.HIGH ## #689: índice em Space.NAMES (detalhe da vista do espaço)
var effects := {} ## #1320: nível por efeito (`Levels.EFFECTS`), só o que difere da fábrica
var view_reach := Reach.NORMAL ## #1616: índice em `Reach.NAMES`: até onde a cidade aparece inteira
var render_scale := 1.0 ## #574: escala da imagem 3D
var scene_scale := 1.0 ## #575: fator da cena em curso sobre a escolha do jogador (o fundo do título desenha menor); nunca é gravado
var mouse_sensitivity := 1.0 ## #574: multiplica a velocidade do olhar da câmera
var zoom_sensitivity := 1.0 ## #1376: o passo do zoom, da rua ao espaço
var invert_y := false ## #574
var subtitle_scale := 1.0 ## #574: tamanho das falas da conversa
var bindings := {} ## #574: id da ação -> tecla, só as trocadas (PlayPrefs.ACTIONS)
var pad_bindings := {} ## #1308: id da ação -> botão do controle, só os trocados (PlayPrefs.PAD)
var tap_dodge := false ## #1308: dois toques numa direção também esquivam
var bindings_before := {} ## #1308: as trocas como estavam antes do esquema novo: nunca se perdem
var retired_told := {} ## #1308: tecla aposentada -> quantas vezes já se disse onde aquilo está
const RETIRED_TIMES := 3
const KEYS_VERSION := 4 ## #1361: 2 = R usa os poderes, F concentra, e o golpe e a guarda são do mouse; #1308: 3 = E, Tab e Esc; #1504: 4 = a roda é do zoom
var tap_ms := PlayPrefs.TAP_MS ## #1361: a janela dos dois toques da corrida
var run_toggles := false ## #1361: alternar a corrida em vez de segurar
var _keys_from := KEYS_VERSION ## o esquema com que este arquivo foi gravado
var keys_changed := false ## #1361: quem já jogava com as teclas de antes ainda não foi avisado
var _applied_resolution := Vector2i.ZERO ## a janela só muda de tamanho quando a escolha muda (o volume não mexe na janela)
var _applied_shadows := -1 ## idem: as luzes só são revistas quando o nível muda


## Sem caminho: o do jogador (`user://settings.cfg`) ou, em execução de desenvolvimento, o da pasta isolada (#587).
static func load_from(p_path: String = ""):
	if p_path == "":
		p_path = UserDir.file("settings.cfg")
	var settings = load("res://Scenes/menu/game_settings.gd").new()
	settings.path = p_path
	var file := ConfigFile.new()
	if file.load(p_path) != OK:
		return settings
	settings.ui_scale = clampf(float(file.get_value("view", "ui_scale", 1.0)), 0.75, 1.6)
	settings.volume = clampf(float(file.get_value("sound", "volume", 0.5)), 0.0, 1.0)
	settings.music_volume = clampf(float(file.get_value("sound", "music_volume", 0.6)), 0.0, 1.0)
	settings.sfx_volume = clampf(float(file.get_value("sound", "sfx_volume", 0.6)), 0.0, 1.0)
	settings.shake = bool(file.get_value("view", "shake", true))
	settings.speed_lines = clampf(float(file.get_value("view", "speed_lines", 1.0)), 0.0, 1.0)
	settings.speed_view = clampf(float(file.get_value("view", "speed_view", 1.0)), 0.0, 1.0)
	settings.loose_bodies = bool(file.get_value("view", "loose_bodies", true))
	settings.reduce_flash = bool(file.get_value("view", "reduce_flash", false))
	settings.fight_focus = bool(file.get_value("view", "fight_focus", true))
	settings.full_card = bool(file.get_value("view", "full_card", false))
	var lessons_read = file.get_value("progress", "lessons", {})
	settings.lessons = lessons_read if lessons_read is Dictionary else {}
	settings.fullscreen = bool(file.get_value("view", "fullscreen", false))
	settings.vsync = bool(file.get_value("view", "vsync", true))
	settings.language = String(file.get_value("general", "language", "pt_BR"))
	settings.language_chosen = bool(file.get_value("general", "language_chosen", false))
	settings.tips_done = bool(file.get_value("progress", "tips_done", false))
	settings.has_played = bool(file.get_value("progress", "has_played", false))
	settings.played_worlds = PackedStringArray(file.get_value("progress", "played_worlds", PackedStringArray()))
	settings.guide_seen = PackedStringArray(file.get_value("progress", "guide_seen", PackedStringArray()))
	var bodies = file.get_value("progress", "last_body", {})
	settings.last_body = bodies if bodies is Dictionary else {}
	var by_world = file.get_value("progress", "world_bodies", {})
	settings.world_bodies = by_world if by_world is Dictionary else {}
	var size = file.get_value("view", "resolution", DEFAULT_RESOLUTION)
	settings.resolution = size if size is Vector2i and size.x >= 640 and size.y >= 360 else DEFAULT_RESOLUTION
	settings.shadows = clampi(int(file.get_value("view", "shadows", SHADOW_HIGH)), 0, SHADOW_HIGH)
	settings.space = clampi(int(file.get_value("view", "space", Space.HIGH)), 0, Space.HIGH)
	var chosen = file.get_value("view", "effects", {})
	settings.effects = chosen if chosen is Dictionary else {}
	settings.view_reach = clampi(int(file.get_value("view", "view_reach", Reach.NORMAL)), 0, Reach.NAMES.size() - 1)
	settings.render_scale = clampf(float(file.get_value("view", "render_scale", 1.0)), 0.5, 1.0)
	settings.mouse_sensitivity = clampf(float(file.get_value("controls", "mouse_sensitivity", 1.0)), SENSITIVITY_MIN, SENSITIVITY_MAX)
	settings.zoom_sensitivity = clampf(float(file.get_value("controls", "zoom_sensitivity", 1.0)), SENSITIVITY_MIN, SENSITIVITY_MAX)
	settings.invert_y = bool(file.get_value("controls", "invert_y", false))
	settings.subtitle_scale = clampf(float(file.get_value("controls", "subtitle_scale", 1.0)), SUBTITLE_SCALES[0], SUBTITLE_SCALES[-1])
	var keys = file.get_value("controls", "bindings", {})
	settings.bindings = PlayPrefs.sanitize(PlayPrefs.off_time(keys)) if keys is Dictionary else {}
	var pad = file.get_value("controls", "pad_bindings", {})
	settings.pad_bindings = PlayPrefs.sanitize(pad, true) if pad is Dictionary else {}
	settings.tap_dodge = bool(file.get_value("controls", "tap_dodge", false))
	var told = file.get_value("progress", "retired_told", {})
	settings.retired_told = told if told is Dictionary else {}
	settings.tap_ms = clampi(int(file.get_value("controls", "tap_ms", PlayPrefs.TAP_MS)), PlayPrefs.TAP_MIN, PlayPrefs.TAP_MAX)
	settings.run_toggles = bool(file.get_value("controls", "run_toggles", false))
	settings._keys_from = int(file.get_value("controls", "keys_version", 1))
	settings.keys_changed = settings.has_played and settings._keys_from < KEYS_VERSION
	var before = file.get_value("controls", "bindings_before", keys if settings._keys_from < KEYS_VERSION else {})
	settings.bindings_before = before if before is Dictionary else {}
	return settings


func save() -> void:
	var file := ConfigFile.new()
	file.set_value("view", "ui_scale", ui_scale)
	file.set_value("view", "fullscreen", fullscreen)
	file.set_value("view", "vsync", vsync)
	file.set_value("sound", "volume", volume)
	file.set_value("sound", "sfx_volume", sfx_volume)
	file.set_value("sound", "music_volume", music_volume)
	file.set_value("view", "shake", shake)
	file.set_value("view", "speed_lines", speed_lines)
	file.set_value("view", "speed_view", speed_view)
	file.set_value("view", "loose_bodies", loose_bodies)
	file.set_value("view", "reduce_flash", reduce_flash)
	file.set_value("view", "fight_focus", fight_focus)
	file.set_value("view", "full_card", full_card)
	file.set_value("progress", "lessons", lessons)
	file.set_value("general", "language", language)
	file.set_value("general", "language_chosen", language_chosen)
	file.set_value("progress", "tips_done", tips_done)
	file.set_value("progress", "has_played", has_played)
	file.set_value("progress", "played_worlds", played_worlds)
	file.set_value("progress", "guide_seen", guide_seen)
	file.set_value("progress", "last_body", last_body)
	file.set_value("progress", "world_bodies", world_bodies)
	file.set_value("view", "resolution", resolution)
	file.set_value("view", "shadows", shadows)
	file.set_value("view", "space", space)
	file.set_value("view", "effects", effects)
	file.set_value("view", "view_reach", view_reach)
	file.set_value("view", "render_scale", render_scale)
	file.set_value("controls", "mouse_sensitivity", mouse_sensitivity)
	file.set_value("controls", "zoom_sensitivity", zoom_sensitivity)
	file.set_value("controls", "invert_y", invert_y)
	file.set_value("controls", "subtitle_scale", subtitle_scale)
	file.set_value("controls", "bindings", bindings)
	file.set_value("controls", "tap_ms", tap_ms)
	file.set_value("controls", "run_toggles", run_toggles)
	file.set_value("controls", "keys_version", _keys_from if keys_changed else KEYS_VERSION)
	file.set_value("controls", "pad_bindings", pad_bindings)
	file.set_value("controls", "tap_dodge", tap_dodge)
	file.set_value("controls", "bindings_before", bindings_before)
	file.set_value("progress", "retired_told", retired_told)
	file.save(path)


## #273: o corpo em que o jogador estava neste mundo (-1: nenhum).
func body_of(world_key: String) -> int:
	return int(last_body.get(world_key, -1)) if world_key != "" else -1


## #1442: {npc, chosen} da última sessão no mundo deste número; {} = nenhum.
func world_body(world_id: String) -> Dictionary:
	var kept = world_bodies.get(world_id) if world_id != "" else null
	return kept if kept is Dictionary and int(kept.get("npc", -1)) >= 0 else {}


func remember_world_body(world_id: String, npc_id: int, chosen: bool) -> void:
	var now := {"npc": npc_id, "chosen": chosen}
	if world_id == "" or npc_id < 0 or world_body(world_id) == now:
		return
	world_bodies[world_id] = now
	save()


## #1361, #1308: o que dizer a quem jogava com as teclas de antes, uma vez só; "" = nada. O esquema de onde ele vem diz o quanto mudou.
func tell_keys() -> String:
	if not keys_changed:
		return ""
	keys_changed = false
	var said := PackedStringArray()
	if _keys_from < 3:
		for lesson in ["strike", "block", "run", "interact", "person_menu", "dodge", "camera"]: # mudaram: a dica delas volta
			lessons.erase(lesson)
		said.append_array([PlayPrefs.fill("{person_menu} abre você: mochila, metas, carreira, vida e ficha."),
			PlayPrefs.fill("{interact} é o que está na sua frente; segurado, mostra tudo, e em casa também comprar e paredes."),
			PlayPrefs.fill("Quem voa: dois toques em {jump} decolam; segurar {jump} sobe e {descend} desce até pousar; dois toques no ar: cair."),
			PlayPrefs.fill("Observando: {watch_act} age na pessoa escolhida, {watch_window} abre o mundo, {watch_layers} as camadas e {watch_next} o próximo acontecimento.")])
	lessons.erase("zoom")
	lessons.erase("slots")
	said.append(PlayPrefs.fill("A roda do mouse agora aproxima e afasta; {slot_1} a {slot_9} escolhem na barra; {run} + roda regula o esforço da corrida por poder."))
	if _keys_from < 2:
		said.append("%s usa o poder escolhido (segure: roda), %s concentra energia. Golpear: segure o botão direito (guarda) e clique. Dois toques em %s: supervelocidade (de novo, desliga)." % [
			PlayPrefs.label("power"), PlayPrefs.label("charge"), PlayPrefs.label("run")])
	for id in bindings:
		if not bindings_before.has(id): # a tecla de fábrica era a que o jogador já tinha posto em outra coisa
			said.append("A sua escolha ficou; «%s» foi para %s." % [PlayPrefs.action_name(id), PlayPrefs.key_name(bindings[id])])
	_keys_from = KEYS_VERSION
	save()
	return "\n".join(said)


## #1308: vale dizer onde foi parar o que esta tecla fazia? Até `limit` vezes por tecla (ou por assunto).
func tell_moved(what: Variant, limit := RETIRED_TIMES) -> bool:
	var times := int(retired_told.get(what, 0))
	if times >= limit:
		return false
	retired_told[what] = times + 1
	save()
	return true


func remember_body(world_key: String, npc_id: int) -> void:
	if world_key == "" or npc_id < 0 or int(last_body.get(world_key, -1)) == npc_id:
		return
	last_body[world_key] = npc_id
	save()


## #238: o guia da primeira posse deste mundo já foi visto? (a chave é do mundo; reabrir fica pela ajuda F1)
func has_seen_guide(key: String) -> bool:
	return guide_seen.has(key)


func mark_guide_seen(key: String) -> void:
	if not guide_seen.has(key):
		guide_seen.append(key)
		save()


## Aplica na janela, no som, na imagem 3D, nas sombras e nos controles. Sem janela de verdade (testes headless) o modo da
## janela, o vsync e o tamanho dela ficam de fora; o resto vale igual.
func apply(tree: SceneTree) -> void:
	PlayPrefs.use(mouse_sensitivity, invert_y, subtitle_scale, bindings, zoom_sensitivity, tap_ms, run_toggles, pad_bindings, tap_dodge)
	Levels.restore(effects)
	Reach.use(view_reach)
	if tree != null and tree.root != null:
		tree.root.set_meta(UI_SCALE_META, ui_scale)
		if not tree.root.size_changed.is_connected(fit_interface):
			tree.root.size_changed.connect(fit_interface)
		fit_interface()
		apply_render_scale(tree.root)
		var shadow_choice := shadows * 2 + Levels.of("penumbra")
		if shadow_choice != _applied_shadows:
			_applied_shadows = shadow_choice
			apply_shadows(tree.root)
	var bus := AudioServer.get_bus_index("Master")
	AudioServer.set_bus_volume_db(bus, linear_to_db(maxf(volume, 0.0001)))
	AudioServer.set_bus_mute(bus, volume <= 0.001)
	apply_sfx()
	var music := Music.ensure_bus() # #540
	AudioServer.set_bus_volume_db(music, linear_to_db(maxf(music_volume, 0.0001)))
	AudioServer.set_bus_mute(music, music_volume <= 0.001)
	if DisplayServer.get_name() == "headless":
		return
	var chosen := not fullscreen and _applied_resolution != Vector2i.ZERO and resolution != _applied_resolution
	if fullscreen or chosen or DisplayServer.window_get_mode() != DisplayServer.WINDOW_MODE_MAXIMIZED: # #1442: mexer no volume encolhia a janela maximizada
		DisplayServer.window_set_mode(DisplayServer.WINDOW_MODE_FULLSCREEN if fullscreen else DisplayServer.WINDOW_MODE_WINDOWED)
	DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_ENABLED if vsync else DisplayServer.VSYNC_DISABLED)
	if not fullscreen and resolution != _applied_resolution:
		_applied_resolution = resolution
		apply_resolution()


## #1442: o tamanho da interface nesta janela: a escolha do jogador vezes o conforto (`Kit.comfort`).
static func fit_interface() -> void:
	var root := (Engine.get_main_loop() as SceneTree).root
	var wanted: float = float(root.get_meta(UI_SCALE_META, 1.0)) * Kit.comfort(root.size)
	if not is_equal_approx(root.content_scale_factor, wanted):
		root.content_scale_factor = wanted


## #1442: a imagem 3D de agora, em pixels (as Opções a dizem).
static func image_in_use(root: Window) -> Vector2i:
	return Vector2i((Vector2(root.size) * root.scaling_3d_scale).round())


## #574: a escala 3D na janela (a interface 2D não muda). FSR 1 abaixo de 100%; a 100%, nada a reamostrar.
func apply_render_scale(viewport: Viewport) -> void:
	var mode := Viewport.SCALING_3D_MODE_FSR if render_scale < 0.999 else Viewport.SCALING_3D_MODE_BILINEAR
	var scale := render_scale * scene_scale
	if not is_equal_approx(viewport.scaling_3d_scale, scale) or viewport.scaling_3d_mode != mode: # sem refazer os buffers à toa (o volume chama apply)
		viewport.scaling_3d_scale = scale
		viewport.scaling_3d_mode = mode


## #574: o nível de sombras: os números globais (atlas e filtro do sol, atlas das luzes de casa na janela) e cada sol que já
## está na cena. O sol que nasce depois (o do mundo) recebe o nível por `apply_light` (o Boot liga).
func apply_shadows(root: Viewport) -> void:
	var level: Dictionary = SHADOW_LEVELS[clampi(shadows, 0, SHADOW_HIGH)]
	var atlas := int(level.get("atlas", -1))
	if atlas < 0:
		atlas = int(ProjectSettings.get_setting("rendering/lights_and_shadows/directional_shadow/size", 4096))
	RenderingServer.directional_shadow_atlas_set_size(atlas, true)
	var soft := int(level.get("soft", -1))
	if soft < 0:
		soft = int(ProjectSettings.get_setting("rendering/lights_and_shadows/directional_shadow/soft_shadow_filter_quality", 2))
	RenderingServer.directional_soft_shadow_filter_set_quality(soft)
	var positional := int(level.get("positional", 0 if level.is_empty() else -1))
	if positional < 0:
		positional = int(ProjectSettings.get_setting("rendering/lights_and_shadows/positional_shadow/atlas_size", 2048))
	root.positional_shadow_atlas_size = positional
	for light in root.find_children("*", "DirectionalLight3D", true, false):
		apply_light(light)


## #574: o sol `light` no nível de sombras de agora. A distância é fração da que a cena deu (guardada na 1ª vez).
func apply_light(light: DirectionalLight3D) -> void:
	if light.has_meta(NO_SHADOW_META):
		return
	if not light.has_meta(SUN_DISTANCE_META):
		light.set_meta(SUN_DISTANCE_META, light.directional_shadow_max_distance)
	var level: Dictionary = SHADOW_LEVELS[clampi(shadows, 0, SHADOW_HIGH)]
	light.shadow_enabled = not level.is_empty()
	light.light_angular_distance = SUN_SIZE if Levels.on("penumbra") and shadows == SHADOW_HIGH else 0.0
	if level.is_empty():
		return
	light.directional_shadow_mode = int(level.mode)
	light.directional_shadow_max_distance = float(light.get_meta(SUN_DISTANCE_META)) * float(level.distance)


## #1320: o nível de um efeito, na hora e guardado.
func set_effect(key: String, level: int) -> void:
	Levels.put(key, level)
	effects = Levels.saved()


## #574: as resoluções que cabem nesta tela (a de agora entra sempre, para não sumir da lista).
func resolutions_for(screen: Vector2i) -> Array[Vector2i]:
	var out: Array[Vector2i] = []
	for size in RESOLUTIONS:
		if screen == Vector2i.ZERO or (size.x <= screen.x and size.y <= screen.y) or size == resolution:
			out.append(size)
	return out


## #574: a janela no tamanho escolhido, no centro da tela em que está.
func apply_resolution() -> void:
	var screen := DisplayServer.window_get_current_screen()
	var area := DisplayServer.screen_get_usable_rect(screen)
	var size := Vector2i(mini(resolution.x, area.size.x), mini(resolution.y, area.size.y))
	if DisplayServer.window_get_size() != size:
		DisplayServer.window_set_size(size)
		DisplayServer.window_set_position(area.position + (area.size - size) / 2)


## #232: volume dos efeitos no barramento SFX (criado pelo Feedback; sem ele, nada a fazer).
func apply_sfx() -> void:
	var sfx := AudioServer.get_bus_index("SFX")
	if sfx >= 0:
		AudioServer.set_bus_volume_db(sfx, linear_to_db(maxf(sfx_volume, 0.0001)))
		AudioServer.set_bus_mute(sfx, sfx_volume <= 0.001)
