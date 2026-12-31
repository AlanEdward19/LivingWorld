extends RefCounted
## #1361: a árvore que fica entre a câmera e quem se joga se abre (`leaf_material.gd`, `bark_material.gd`), como a parede: em volta do olho e no
## caminho até o corpo. `lw_arm` é a distância da câmera ao corpo na 3ª pessoa (`camera_rig.gd`); 0 = nada se abre. A sombra dela não muda.

const NAME := &"lw_arm"
const CHUNK := """
global uniform float lw_arm;
float veil_at(vec3 at) { // `at` no espaço da câmera: 0 aberto, 1 inteiro
	if (-at.z > lw_arm - 0.25) return 1.0;
	return min(smoothstep(0.55, 1.15, length(at.xy)), smoothstep(1.4, 2.6, length(at)));
}
bool veiled(vec3 at, vec2 pixel) {
	return veil_at(at) < 0.02 + 0.96 * fract(52.9829189 * fract(dot(pixel, vec2(0.06711056, 0.00583715))));
}
"""
const CUT := """	if (lw_arm > 0.0 && PROJECTION_MATRIX[3][3] < 0.5 && veiled(VERTEX, FRAGCOORD.xy)) discard;
"""
const STEP := 0.05 ## menos que isto não vale contar à placa

static var _told := 0.0


static func tell(arm: float) -> void:
	if absf(arm - _told) > STEP or arm == 0.0 and _told != 0.0:
		_told = arm
		RenderingServer.global_shader_parameter_set(NAME, arm)


static func told() -> float:
	return _told
