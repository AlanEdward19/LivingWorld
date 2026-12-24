extends RefCounted
## #904: o que o céu visto do chão precisa do jogo: relógio, câmera, luz, som e chão. Só lê; o que muda (o clarão, o tremor) é o que o relâmpago
## e os golpes já usam.

const Grid := preload("res://Scenes/grid.gd")
const Look := preload("res://Scenes/render/weather_look.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const Settings := preload("res://Scenes/menu/game_settings.gd")
const Prewarm := preload("res://Scenes/render/prewarm.gd")
const Warm := preload("res://Scenes/sky/sky_warm.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const HOUR_MS := 3.6e6
const ASK_AGAIN_MS := 15000 ## o projeto que não veio só é pedido de novo depois disto

var app
var rate := 0.0 ## horas do mundo por segundo, como o servidor disse por último
var paused := true
var _asked := {} ## id do projeto -> quando (ms de tela) foi pedido


func _init(p_app) -> void:
	app = p_app


func now_ms() -> float:
	return app.day_cycle._tick * HOUR_MS


func daylight() -> float:
	return app.day_cycle.daylight()


func hour() -> float:
	return app.day_cycle.hour


## Quanto do céu a nuvem deixa ver (0..1): a conta das estrelas (`sky_backdrop.gd`).
func clear_sky() -> float:
	return 1.0 - smoothstep(0.55, 0.95, float(app.day_cycle.sky.get("cover", app.day_cycle.CLEAR_COVER)))


## De onde se vê e se ouve: o olho do corpo, ou o meio da vista de cima.
func viewer() -> Vector3:
	return app.rig.target if looks_down() else eye().global_position


## A câmera que está na tela (a do jogo, ou a que um passo de captura pôs).
func eye() -> Camera3D:
	var now: Camera3D = app.get_viewport().get_camera_3d()
	return now if now != null else app.rig.camera


func looks_down() -> bool:
	return eye().projection == Camera3D.PROJECTION_ORTHOGONAL


func indoors() -> bool:
	return app.stage.active


## O mapa na frente da câmera: de lá do espaço não se vê nem se ouve o que acontece na rua.
func on_the_ground() -> bool:
	return app.cosmos == null or not app.cosmos.active() or not app.cosmos.view.host._covered


## A célula da queda para onde a câmera desce do espaço agora; (-1, -1) = nenhuma.
func coming_down() -> Vector2i:
	return app.cosmos.view.spot if app.cosmos != null and app.cosmos.active() else Vector2i(-1, -1)


func ground(at: Vector3) -> Vector3:
	var y: float = app.world_view.ground_at(at)
	return Vector3(at.x, 0.0 if is_nan(y) else y, at.z)


func wind() -> Vector2:
	return Look.wind_push(app.last_weather)


func snow() -> float:
	return Season.snow_cover(app.store.climate)


## A luz que chega a uma fumaça: o sol ou a lua de agora, mais o céu.
func light() -> Color:
	var sun: DirectionalLight3D = app._sun
	var around: Environment = app._environment
	var out := sun.light_color * sun.light_energy * 0.8 + around.ambient_light_color * around.ambient_light_energy * 0.7
	return Color(minf(out.r, 1.2), minf(out.g, 1.2), minf(out.b, 1.2))


func calm() -> bool:
	return app.settings != null and app.settings.reduce_flash


func muted() -> bool:
	return app.ambience == null or app.ambience.muted


func flash(level: float) -> void:
	app.day_cycle.set_flash(level)


func shake(amount: float) -> void:
	app.rig.shake_enabled = app.settings == null or app.settings.shake
	app.rig.add_shake(amount)


## O material de um projeto do motor: {parts, materials}; nulo até ele vir (e então é pedido).
func design(id: int) -> Variant:
	var body: Variant = app.api.cached_design(id)
	if body == null and Time.get_ticks_msec() - int(_asked.get(id, -ASK_AGAIN_MS)) >= ASK_AGAIN_MS:
		_asked[id] = Time.get_ticks_msec()
		app.request_design(id)
	return body


func leavings() -> Dictionary:
	return app.store.leavings


## O que já tocou o chão, para a dica e o clique.
func landed(ids: Dictionary) -> void:
	app.world_view.items.set_landed(ids)


## Deixa prontos os programas, as malhas e os sons da queda, um por quadro folgado, diante da câmera do jogo.
func warm() -> void:
	if FrameCost.unbounded_slices or app.rig == null:
		return
	var holder := Node3D.new()
	var items: Array[Callable] = Warm.steps(holder)
	if items.is_empty():
		holder.free()
		return
	holder.name = "SkyPrewarm"
	holder.position = Vector3(0, -0.5, -4)
	app.rig.camera.add_child(holder)
	Prewarm._drive(holder, items)


func hold() -> Node:
	return app.world_view
