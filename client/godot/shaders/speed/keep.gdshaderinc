// #1361: quem joga corre de costas para a câmera, e o rastro dele fica entre os dois: o que passaria na frente do corpo se abre, e o corpo é o ponto mais nítido da tela.
uniform vec4 keep = vec4(0.0); // o meio do corpo, no mundo, e 1 se é o de quem joga

float clear_of(vec3 at, vec3 who) { // os dois no espaço da câmera
	if (keep.w < 0.5) {
		return 1.0;
	}
	vec3 ray = normalize(at);
	vec3 off = (who - ray * dot(who, ray)) * vec3(1.0, 0.55, 1.0); // o corpo é mais alto que largo
	return mix(1.0, smoothstep(0.30, 0.75, length(off)), step(length(at), length(who) - 0.05));
}
