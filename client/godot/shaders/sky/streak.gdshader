// #904: os riscos de uma chuva de meteoros: todos num desenho só, na abóbada em volta de quem olha. UV2.x = qual risco.
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, ambient_light_disabled, skip_vertex_transform;
uniform vec4 from[10]; // xyz = onde começa (direção), w = andamento 0..1; negativo = vaga livre
uniform vec4 to[10]; // xyz = onde acaba, w = brilho
uniform float presence = 1.0;
varying vec2 v_uv;
varying float v_bright;
const float FAR_U = 345.0;

void vertex() {
	int i = int(UV2.x + 0.5);
	float p = from[i].w;
	float lead = smoothstep(0.0, 1.0, min(p * 1.25, 1.0));
	float tail = max(lead - 0.55, smoothstep(0.35, 1.0, p));
	vec3 dir = normalize(mix(from[i].xyz, to[i].xyz, mix(tail, lead, UV.x)));
	vec3 side = normalize(cross(to[i].xyz - from[i].xyz, dir) + vec3(1e-6));
	float wide = mix(0.0015, 0.0050, to[i].w);
	vec3 world = INV_VIEW_MATRIX[3].xyz + (dir + side * (UV.y * 2.0 - 1.0) * wide) * FAR_U;
	v_uv = UV;
	v_bright = p < 0.0 ? 0.0 : to[i].w * smoothstep(1.0, 0.72, p) * presence;
	VERTEX = p < 0.0 ? vec3(0.0, 0.0, 10.0) : (VIEW_MATRIX * vec4(world, 1.0)).xyz;
}

void fragment() {
	float y = v_uv.y * 2.0 - 1.0;
	float x = v_uv.x;
	float line = exp(-y * y * mix(16.0, 5.0, x)) * pow(x, 1.8) * smoothstep(1.0, 0.975, x);
	ALBEDO = mix(vec3(0.45, 0.95, 0.70), vec3(1.0, 0.96, 0.90), smoothstep(0.35, 0.95, x)) * line * v_bright * 4.5;
}
