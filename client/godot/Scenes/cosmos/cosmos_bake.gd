extends SubViewport
## #689: um desenho caro feito UMA vez numa textura, uma faixa por quadro: a placa de entrada não para no quadro em que a vista abre.

var material := ShaderMaterial.new()
var strips := 1
var _left := 0 ## faixas que faltam
var _window := Control.new() ## a faixa de agora; o desenho inteiro fica parado atrás dela (as coordenadas não mudam)
var _rect := ColorRect.new()


func setup(shader: Shader, side: Vector2i, noise: Texture3D, in_strips: int) -> void:
	strips = in_strips
	disable_3d = true
	transparent_bg = true
	render_target_clear_mode = SubViewport.CLEAR_MODE_NEVER
	render_target_update_mode = SubViewport.UPDATE_DISABLED
	material.shader = shader
	material.set_shader_parameter("noise_tex", noise)
	_rect.material = material
	_window.clip_contents = true
	_window.add_child(_rect)
	add_child(_window)
	resize(side)


func resize(side: Vector2i) -> void:
	size = side
	_rect.size = side


func start() -> void:
	_left = strips


func busy() -> bool:
	return _left > 0


## Uma faixa. Devolve se ainda há mais.
func step() -> bool:
	if _left <= 0:
		return false
	var from := size.y * (strips - _left) / strips
	var to := size.y * (strips - _left + 1) / strips
	_window.position = Vector2(0.0, from)
	_window.size = Vector2(size.x, to - from)
	_rect.position = Vector2(0.0, -from)
	render_target_update_mode = SubViewport.UPDATE_ONCE
	_left -= 1
	return _left > 0
