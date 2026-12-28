shader_type spatial;
// #1188: mechas de cabelo e barba. COLOR: tom da mecha, vão, da raiz à ponta, camada.
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx, depth_draw_opaque;
instance uniform vec4 hair_tone : source_color, instance_index(1) = vec4(0.2, 0.13, 0.09, 0.0);
uniform sampler2D strands : repeat_enable, filter_linear_mipmap_anisotropic;

void fragment() {
	vec4 s = texture(strands, UV);
	float d = length(fwidth(UV * 512.0));
	ALPHA = COLOR.a < 0.02 ? 1.0 : s.a * (1.0 + clamp(d - 1.0, 0.0, 6.0) * 0.18); // de longe a mecha não afina
	ALPHA_SCISSOR_THRESHOLD = 0.42;
	ALPHA_ANTIALIASING_EDGE = 0.3;
	vec3 c = hair_tone.rgb * (0.60 + 0.95 * s.r) * (0.90 + 0.20 * COLOR.r);
	c *= mix(0.86, 1.08, COLOR.b);
	c = mix(c, vec3(dot(c, vec3(0.33))) * 1.25, hair_tone.a * step(0.55, s.r) * 0.35);
	vec3 n = FRONT_FACING ? NORMAL : -NORMAL;
	NORMAL = normalize(n);
	ALBEDO = c * mix(0.30, 1.0, COLOR.g);
	AO = COLOR.g; AO_LIGHT_AFFECT = 0.25;
	ROUGHNESS = 0.46 + 0.16 * (1.0 - s.r); SPECULAR = 0.34;
	BACKLIGHT = c * 0.25;
}
