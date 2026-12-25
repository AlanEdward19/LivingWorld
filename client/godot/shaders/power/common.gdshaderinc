// #692: o vocabulário comum dos efeitos de poder. Um material por programa, compartilhado; o que muda de um efeito para o outro vai por
// instância (sem material novo por efeito). Saída pré-multiplicada: a luz soma e a cobertura tampa, então lê bem de dia e de noite.
instance uniform vec4 c0 : source_color = vec4(0.5, 0.8, 1.0, 1.0); // principal
instance uniform vec4 c1 : source_color = vec4(0.2, 0.4, 1.0, 1.0); // borda
instance uniform vec4 c2 : source_color = vec4(1.0); // detalhe: raios, fagulhas, núcleo
instance uniform vec4 fx = vec4(0.0, 0.0, 1.0, 1.0); // idade (s), progresso 0..1, presença 0..1, brilho
instance uniform vec4 misc = vec4(0.3, 0.4, 0.0, 1.0); // largura (u), ruído 0..1, semente 0..1, tamanho
instance uniform vec4 p0 = vec4(0.0); // próprio de cada programa
instance uniform vec4 p1 = vec4(0.0);
uniform sampler2D noise_tex : repeat_enable, filter_linear_mipmap; // r fumaça, g cristas, b células, a grão

float hash1(float n) { return fract(sin(n * 127.1) * 43758.5453); }
vec4 noise4(vec2 p) { return texture(noise_tex, p); }

// Para onde está a câmera, visto de um ponto do mundo (na isométrica é sempre a mesma direção).
vec3 to_camera(mat4 inv_view, mat4 proj, vec3 world) {
	return proj[3][3] > 0.5 ? normalize(inv_view[2].xyz) : normalize(inv_view[3].xyz - world);
}

// Fita entre dois pontos sempre de lado para a câmera.
vec3 ribbon_side(vec3 axis, vec3 view) {
	vec3 side = cross(axis, view);
	float len = length(side);
	return len < 0.001 ? vec3(1.0, 0.0, 0.0) : side / len;
}

// Do frio ao quente: borda, principal, quase branco. Acima de 1 o brilho da cena faz o halo.
vec3 heat(float h) {
	vec3 col = mix(c1.rgb, c0.rgb, smoothstep(0.0, 0.55, h));
	return mix(col, mix(c0.rgb, vec3(1.0), 0.62), smoothstep(0.72, 1.0, h));
}

// 0..1: some macio onde a peça chega perto do que já está desenhado (chão, parede, corpo), em vez de ser cortada por ele numa linha.
float soft_touch(float raw, vec2 screen, mat4 inv_proj, float z, float reach) {
	#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
	raw = raw * 2.0 - 1.0; // no OpenGL a profundidade da tela vai de -1 a 1: sem isto a nuvem sumia
	#endif
	vec4 back = inv_proj * vec4(screen * 2.0 - 1.0, raw, 1.0);
	return smoothstep(0.0, reach, z - back.z / back.w);
}
