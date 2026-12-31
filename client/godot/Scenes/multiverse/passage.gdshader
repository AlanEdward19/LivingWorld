shader_type canvas_item;
render_mode unshaded;
// #695/#1453: a cor de outro tempo sobre o mundo que corre em volta de quem viaja: o ar se arrasta para as bordas, a imagem envelhece e as barras de
// cinema entram. Lê a tela viva: nada é copiado para a CPU.

uniform sampler2D world : hint_screen_texture, filter_linear, repeat_disable;
uniform float film : hint_range(0.0, 1.0) = 0.0;
uniform float turn = -1.0; // -1 volta no tempo, 1 anda para a frente
uniform float aspect = 1.7778;

void fragment() {
	vec2 p = (SCREEN_UV - 0.5) * vec2(aspect, 1.0);
	float r = length(p);
	vec3 color = texture(world, SCREEN_UV).rgb;
	if (film > 0.0) {
		for (int i = 1; i < 5; i++) {
			color += texture(world, clamp(p * (1.0 - float(i) * 0.012 * film * smoothstep(0.18, 0.85, r)) / vec2(aspect, 1.0) + 0.5, vec2(0.002), vec2(0.998))).rgb;
		}
		color /= 5.0;
	}
	vec3 aged = vec3(dot(color, vec3(0.3, 0.59, 0.11))) * (turn < 0.0 ? vec3(1.08, 0.93, 0.74) : vec3(0.82, 0.97, 1.12));
	color = mix(color, aged, film * 0.38) * (1.0 - film * 0.45 * smoothstep(0.45, 1.05, r));
	color *= 1.0 - step(0.5 - 0.085 * film, abs(p.y));
	COLOR = vec4(color, 1.0);
}
