shader_type canvas_item;
render_mode blend_disabled;
// #689: o disco da galáxia borrado: o gás longe do plano é difuso, e a textura de um SubViewport não tem mipmap.
uniform sampler2D disk_tex : repeat_disable, filter_linear;

void fragment() {
	vec4 sum = vec4(0.0);
	float all = 0.0;
	for (int y = -4; y <= 4; y++) {
		for (int x = -4; x <= 4; x++) {
			vec2 o = vec2(float(x), float(y));
			float w = exp(-dot(o, o) * 0.12);
			vec4 c = texture(disk_tex, UV + o * 0.0062);
			sum += vec4(c.rgb * c.rgb, c.a) * w;
			all += w;
		}
	}
	sum /= all;
	COLOR = vec4(sqrt(sum.rgb), sum.a);
}
