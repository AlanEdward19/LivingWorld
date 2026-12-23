extends MultiMeshInstance3D
## #912: pedaços do chão que se soltam e sobem onde os dois mundos se tocam. Um desenho só; a placa move tudo (nenhum nó por pedaço), e a
## região é a do contato que o motor manda: fora dela não sobe nada.

const PIECES := 220

const SHADER := """
shader_type spatial;
render_mode skip_vertex_transform, cull_back, shadows_disabled;
uniform vec3 center = vec3(0.0); // em volta de onde se olha: a nuvem de pedaços é a mesma em todo lugar
uniform vec3 zone = vec3(0.0); // x, z e raio do contato
uniform float amount = 0.0;
uniform float clock = 0.0;
uniform vec4 soil : source_color = vec4(0.4, 0.36, 0.3, 1.0);
uniform vec4 rift : source_color = vec4(0.6, 0.35, 1.0, 1.0);
varying float life;
varying float kind;
const float WIDE = 44.0;
const float TALL = 26.0;
mat3 spin(vec3 axis, float angle) {
	float s = sin(angle);
	float c = cos(angle);
	vec3 t = axis * (1.0 - c);
	return mat3(t.x * axis + vec3(c, axis.z * s, -axis.y * s), t.y * axis + vec3(-axis.z * s, c, axis.x * s), t.z * axis + vec3(axis.y * s, -axis.x * s, c));
}
void vertex() {
	vec4 own = INSTANCE_CUSTOM;
	kind = own.x;
	vec2 at = mod(own.zw * WIDE - center.xz + WIDE * 0.5, WIDE) - WIDE * 0.5 + center.xz;
	life = fract(clock * (0.02 + 0.045 * own.y) + own.x);
	float size = step(distance(at, zone.xy), zone.z) * step(fract(own.x * 13.7), amount) * smoothstep(0.0, 0.06, life) * (1.0 - smoothstep(0.7, 1.0, life));
	vec3 shape = vec3(0.12 + 0.3 * own.y, 0.07 + 0.16 * fract(own.x * 7.1), 0.1 + 0.26 * fract(own.y * 5.3)) * size;
	mat3 turn = spin(normalize(vec3(own.y - 0.5, 0.6, own.z - 0.5)), clock * (0.3 + own.y) + own.x * 6.28);
	vec3 where = vec3(at.x, life * life * TALL, at.y) + turn * (VERTEX * shape);
	VERTEX = (VIEW_MATRIX * vec4(where, 1.0)).xyz;
	NORMAL = normalize(mat3(VIEW_MATRIX) * (turn * NORMAL));
}
void fragment() {
	ALBEDO = soil.rgb * (0.6 + 0.7 * fract(kind * 3.7));
	ROUGHNESS = 1.0;
	EMISSION = rift.rgb * smoothstep(0.35, 0.7, life) * 0.5; // quanto mais perto da rachadura, mais da luz dela
}
"""

static var _shader: Shader


func _init() -> void:
	name = "RiftDebris"
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER
	var material := ShaderMaterial.new()
	material.shader = _shader
	material_override = material
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	custom_aabb = AABB(Vector3(-5000, -100, -5000), Vector3(10000, 200, 10000))
	var rng := RandomNumberGenerator.new()
	rng.seed = 912
	var many := MultiMesh.new()
	many.transform_format = MultiMesh.TRANSFORM_3D
	many.use_custom_data = true
	many.mesh = BoxMesh.new()
	many.instance_count = PIECES
	for i in PIECES:
		many.set_instance_transform(i, Transform3D.IDENTITY)
		many.set_instance_custom_data(i, Color(rng.randf(), rng.randf(), rng.randf(), rng.randf()))
	multimesh = many
	visible = false
