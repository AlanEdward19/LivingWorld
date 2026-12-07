extends Node
## #327 (avaliação; ADR-0059, proposta): estilo de arte cel shading (toon) que liga e desliga em runtime, DESLIGADO por padrão
## (passo de dev `look:toon=0|1`). Só apresentação: muda o jeito de iluminar os materiais que já existem, nunca o estado.
## - Rampa: o mesmo StandardMaterial3D passa a `DIFFUSE_TOON` (luz e sombra em faixas de borda dura, a borda pela rugosidade
##   da paleta) e `SPECULAR_TOON` (brilho duro). Mudar o modo NO material, e não trocá-lo por um ShaderMaterial, mantém o que o
##   resto do cliente faz com ele (cor da camisa, parede translúcida, `look:tex`, cúpula acesa, animações da #315).
## - Sombra com cor: o lado sem luz só recebe a luz ambiente, que o ciclo do dia tinge pela paleta (`ambient_tint`).
## - Contorno: `post` = pós-processo por profundidade e normal num quad de tela cheia (custo fixo por pixel, não por NPC);
##   `hull` = casca invertida (`next_pass`: uma passada a mais por malha), só para medir; `off` sem contorno.
## - Texturas procedurais (#306) viram cor chapada com ruído leve (`SurfaceTextures.toon`); emenda e rejunte ficam como traço.
## - Efeitos de partícula (vapor, fumaça): borda dura (alpha scissor): o puff encolhe ao sumir em vez de esmaecer.

const SurfaceTextures := preload("res://Scenes/render/surface_textures.gd")

const META := "toon_original"
const OUTLINES := ["post", "hull", "off"]

## Paleta por período (começa pelo sandbox moderno). `band`: rugosidade = largura da borda luz/sombra; `specular`: fator do
## brilho; `shadow`/`ambient`: cor e ganho da luz ambiente (a cor da sombra); `sun`: ganho do sol (vezes a altura dele: a
## faixa clara não tem cosseno); `ink`: cor e opacidade do traço; `width` em pixels; `depth_edge`/`normal_edge`: limiares da
## silhueta e da quina; `inner`: peso da quina; `fade_*`: distância em que o traço some; `flat`: quanto do contraste da
## textura fica; `saturation`/`ao`: ajuste do ambiente; `fx_cut`: corte do alpha das partículas.
const PALETTES := {
	"modern": {
		"band": 0.08, "specular": 0.7, "shadow": Color(0.88, 0.86, 1.0), "ambient": 1.05, "sun": 1.0,
		"ink": Color(0.13, 0.10, 0.16, 0.9), "width": 1.5, "depth_edge": 0.05, "normal_edge": 0.6, "inner": 0.55, "fade_near": 70.0, "fade_far": 200.0,
		"flat": 0.3, "saturation": 1.05, "ao": 0.45, "fx_cut": 0.45,
	},
}
const PERIOD_PALETTE := {} ## id do período → paleta; sem entrada vale a moderna (as outras épocas entram se o dono aprovar)

var enabled := false
var outline := "post"
var palette: Dictionary = PALETTES.modern
var environment: Environment
var day_cycle: Node
var root: Node ## de onde varrer os materiais (padrão: a raiz da árvore)

var _materials: Array = [] ## WeakRef dos materiais convertidos (para desfazer)
var _queue: Array = [] ## nós que entraram na árvore com o toon ligado: convertidos no próximo quadro (já com material)
var _environment_original: Dictionary = {}
var _quad: MeshInstance3D
var _hull: ShaderMaterial


func _ready() -> void:
	set_process(false)


## Liga (ou desliga) o estilo inteiro; `period_id` escolhe a paleta. Desligar devolve cada material e o ambiente como eram.
func set_enabled(on: bool, period_id: String = "") -> void:
	if on == enabled:
		return
	enabled = on
	if on:
		palette = PALETTES[PERIOD_PALETTE.get(period_id, "modern")]
		_apply_environment(true)
		_sweep(root if root != null else get_tree().root)
		get_tree().node_added.connect(_on_node_added)
	else:
		get_tree().node_added.disconnect(_on_node_added)
		_queue.clear()
		for ref in _materials:
			var material = ref.get_ref()
			if material != null:
				_restore(material)
		_materials.clear()
		_apply_environment(false)
	_sync_outline()
	set_process(on)


## `post`, `hull` ou `off`; vale já (com o toon ligado) e na próxima vez que ligar.
func set_outline(mode: String) -> void:
	if mode not in OUTLINES:
		mode = "off"
	if mode == outline:
		return
	outline = mode
	for ref in _materials:
		var material = ref.get_ref()
		if material != null:
			_hull_pass(material)
	_sync_outline()


func converted_count() -> int:
	return _materials.filter(func(ref): return ref.get_ref() != null).size()


func outline_visible() -> bool:
	return _quad != null and _quad.visible


func _process(_delta: float) -> void:
	if _queue.is_empty():
		return
	var nodes := _queue
	_queue = []
	for node in nodes:
		if is_instance_valid(node) and node.is_inside_tree():
			for material in materials_of(node):
				_convert(material)


func _on_node_added(node: Node) -> void:
	if node is GeometryInstance3D:
		_queue.append(node)


func _sweep(from: Node) -> void:
	for material in materials_of(from):
		_convert(material)
	for child in from.get_children():
		_sweep(child)


## Os materiais que desenham este nó: o de sobreposição do nó, os das superfícies e os da malha (MeshInstance3D,
## MultiMeshInstance3D, partículas). Os do `material_overlay` ficam como estão.
static func materials_of(node: Node) -> Array:
	var out: Array = []
	if not node is GeometryInstance3D:
		return out
	if (node as GeometryInstance3D).material_override != null:
		out.append((node as GeometryInstance3D).material_override)
	var meshes: Array = []
	if node is MeshInstance3D:
		for i in node.get_surface_override_material_count():
			if node.get_surface_override_material(i) != null:
				out.append(node.get_surface_override_material(i))
		meshes.append(node.mesh)
	elif node is MultiMeshInstance3D and node.multimesh != null:
		meshes.append(node.multimesh.mesh)
	elif node is CPUParticles3D:
		meshes.append(node.mesh)
	elif node is GPUParticles3D:
		for i in node.draw_passes:
			meshes.append(node.get_draw_pass_mesh(i))
	for mesh in meshes:
		if mesh is Mesh:
			for s in mesh.get_surface_count():
				if mesh.surface_get_material(s) != null:
					out.append(mesh.surface_get_material(s))
	return out


func _convert(material: Material) -> void:
	if not material is BaseMaterial3D or material.has_meta(META):
		return
	var m := material as BaseMaterial3D
	if m.shading_mode == BaseMaterial3D.SHADING_MODE_UNSHADED:
		if m.billboard_mode == BaseMaterial3D.BILLBOARD_PARTICLES and m.transparency == BaseMaterial3D.TRANSPARENCY_ALPHA:
			m.set_meta(META, {"transparency": m.transparency, "cut": m.alpha_scissor_threshold})
			m.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA_SCISSOR
			m.alpha_scissor_threshold = float(palette.fx_cut)
			_materials.append(weakref(m))
		return # sem luz (céu, marcadores, telas): nada a fazer
	var flat: Texture2D = SurfaceTextures.toon(m.albedo_texture, float(palette.flat)) if m.albedo_texture != null else null
	m.set_meta(META, {"diffuse": m.diffuse_mode, "specular": m.specular_mode, "roughness": m.roughness,
		"spec": m.metallic_specular, "tex": m.albedo_texture, "flat": flat})
	m.diffuse_mode = BaseMaterial3D.DIFFUSE_TOON
	m.specular_mode = BaseMaterial3D.SPECULAR_TOON
	m.roughness = float(palette.band)
	m.metallic_specular = m.metallic_specular * float(palette.specular)
	if flat != null:
		m.albedo_texture = flat
	_hull_pass(m)
	_materials.append(weakref(m))
	if _materials.size() % 1024 == 0: # sessão longa: some com o que já foi liberado
		_materials = _materials.filter(func(ref): return ref.get_ref() != null)


func _restore(m: BaseMaterial3D) -> void:
	var original: Dictionary = m.get_meta(META)
	m.remove_meta(META)
	if original.has("cut"):
		m.transparency = original.transparency
		m.alpha_scissor_threshold = original.cut
		return
	m.diffuse_mode = original.diffuse
	m.specular_mode = original.specular
	m.roughness = original.roughness
	m.metallic_specular = original.spec
	if original.flat != null and m.albedo_texture == original.flat: # `look:tex=0` no meio: fica sem textura
		m.albedo_texture = original.tex
	if _hull != null and m.next_pass == _hull:
		m.next_pass = null


## A casca invertida vai como `next_pass` só no material opaco que ainda não tem outra passada.
func _hull_pass(m: BaseMaterial3D) -> void:
	if not m.has_meta(META) or m.get_meta(META).has("cut"):
		return
	var want := enabled and outline == "hull" and m.transparency == BaseMaterial3D.TRANSPARENCY_DISABLED
	if want and m.next_pass == null:
		m.next_pass = _hull_material()
	elif not want and _hull != null and m.next_pass == _hull:
		m.next_pass = null


func _apply_environment(on: bool) -> void:
	if day_cycle != null:
		day_cycle.ambient_tint = palette.shadow if on else Color(1, 1, 1)
		day_cycle.ambient_gain = float(palette.ambient) if on else 1.0
		day_cycle.sun_gain = float(palette.sun) if on else 1.0
		day_cycle.sun_by_height = on
		if day_cycle.has_method("_apply"):
			day_cycle._apply()
	if environment == null:
		return
	if on:
		_environment_original = {"ssao": environment.ssao_intensity, "adjust": environment.adjustment_enabled,
			"saturation": environment.adjustment_saturation}
		environment.ssao_intensity *= float(palette.ao) # a sombra de contato macia brigaria com as faixas duras
		environment.adjustment_enabled = true
		environment.adjustment_saturation = float(palette.saturation)
	elif not _environment_original.is_empty():
		environment.ssao_intensity = _environment_original.ssao
		environment.adjustment_enabled = _environment_original.adjust
		environment.adjustment_saturation = _environment_original.saturation


func _sync_outline() -> void:
	var want := enabled and outline == "post"
	if want and _quad == null:
		_quad = _post_quad()
		add_child(_quad)
	if _quad != null:
		_quad.visible = want
		var material := _quad.material_override as ShaderMaterial
		material.set_shader_parameter("ink", palette.ink)
		for key in ["width", "depth_edge", "normal_edge", "inner", "fade_near", "fade_far"]:
			material.set_shader_parameter(key, float(palette[key]))


## Quad de tela cheia (o vértice vai direto ao clip space), nunca cortado pela câmera e sem sombra. Prioridade mínima: desenha
## antes dos outros transparentes, então a parede translúcida e o vapor ficam por cima do traço, como do resto.
func _post_quad() -> MeshInstance3D:
	var quad := MeshInstance3D.new()
	quad.name = "ToonOutline"
	var mesh := QuadMesh.new()
	mesh.size = Vector2(2, 2)
	quad.mesh = mesh
	quad.extra_cull_margin = 16384.0
	quad.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var shader := Shader.new()
	shader.code = POST_SHADER
	var material := ShaderMaterial.new()
	material.shader = shader
	material.render_priority = Material.RENDER_PRIORITY_MIN
	quad.material_override = material
	return quad


func _hull_material() -> ShaderMaterial:
	if _hull == null:
		var shader := Shader.new()
		shader.code = HULL_SHADER
		_hull = ShaderMaterial.new()
		_hull.shader = shader
	_hull.set_shader_parameter("ink", palette.ink)
	return _hull


const POST_SHADER := """
shader_type spatial;
render_mode unshaded, fog_disabled, depth_draw_never, depth_test_disabled, cull_disabled, shadows_disabled;

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
uniform sampler2D normal_tex : hint_normal_roughness_texture, filter_nearest, repeat_disable;
uniform vec4 ink : source_color = vec4(0.13, 0.10, 0.16, 0.9);
uniform float width = 1.0;
uniform float depth_edge = 0.05;
uniform float normal_edge = 0.45;
uniform float fade_near = 30.0;
uniform float fade_far = 90.0;
uniform float inner = 0.55; // a quina de dentro é mais leve que a silhueta
uniform float ortho_depth = 8.0; // na câmera ortogonal, a borda de profundidade = depth_edge × isto (unidades)

void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

vec3 view_pos(vec2 uv, mat4 inv_projection) {
	vec4 view = inv_projection * vec4(uv * 2.0 - 1.0, texture(depth_tex, uv).r, 1.0);
	return view.xyz / view.w;
}

vec3 view_normal(vec2 uv) {
	return normalize(texture(normal_tex, uv).xyz * 2.0 - 1.0);
}

void fragment() {
	vec2 px = width / VIEWPORT_SIZE;
	vec3 center = view_pos(SCREEN_UV, INV_PROJECTION_MATRIX);
	float dc = -center.z;
	vec3 nc = view_normal(SCREEN_UV);
	// câmera de cima (ortogonal): a distância não muda o tamanho; a borda é em unidades (`ortho_depth`) e nada some de longe
	bool ortho = PROJECTION_MATRIX[3][3] > 0.5;
	float scale = ortho ? ortho_depth : dc;
	// de lado (chão visto rasante) a profundidade cresce depressa de um pixel ao outro: o limite sobe com isso
	float facing = max(abs(dot(nc, ortho ? vec3(0.0, 0.0, 1.0) : normalize(-center))), 0.2);
	float depth_hit = 0.0;
	float normal_hit = 0.0;
	vec2 dirs[4] = vec2[](vec2(1.0, 0.0), vec2(-1.0, 0.0), vec2(0.0, 1.0), vec2(0.0, -1.0));
	for (int i = 0; i < 4; i++) {
		vec2 uv = SCREEN_UV + dirs[i] * px;
		float d = -view_pos(uv, INV_PROJECTION_MATRIX).z;
		depth_hit = max(depth_hit, (d - dc) / scale); // o vizinho mais longe: este pixel é a borda do objeto da frente
		normal_hit = max(normal_hit, 1.0 - dot(nc, view_normal(uv)));
	}
	float far_fade = ortho ? 1.0 : 1.0 - smoothstep(fade_near, fade_far, dc);
	float near_fade = ortho ? 1.0 : 1.0 - smoothstep(fade_near * 0.4, fade_far * 0.4, dc);
	// a quina (normal) é mais leve e some antes da silhueta (profundidade): de longe as pedras da calçada viravam tracejado
	float edge = max(smoothstep(depth_edge / facing, 2.0 * depth_edge / facing, depth_hit) * far_fade,
		smoothstep(normal_edge, normal_edge + 0.2, normal_hit) * inner * near_fade);
	ALBEDO = ink.rgb;
	ALPHA = edge * ink.a;
}
"""

const HULL_SHADER := """
shader_type spatial;
render_mode unshaded, cull_front, shadows_disabled, fog_disabled;

uniform vec4 ink : source_color = vec4(0.13, 0.10, 0.16, 1.0);
uniform float width = 0.012;

void vertex() {
	VERTEX += NORMAL * width;
}

void fragment() {
	ALBEDO = ink.rgb;
}
"""
