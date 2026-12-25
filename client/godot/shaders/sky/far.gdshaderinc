// #904: o que está a quilômetros cabe na câmera do jogo (que enxerga 400 u): o ponto vem para perto pela mesma linha de visão, sem trocar a
// ordem de quem está na frente. `k` = quanto encolheu. Na isométrica as linhas são paralelas e nada muda de lugar na tela.
const float NEAR_U = 240.0;
vec3 pull(vec3 world, bool flat_view, vec3 eye, out float k) {
	vec3 v = world - eye;
	float r = length(v);
	k = 1.0;
	if (flat_view || r <= NEAR_U) {
		return world;
	}
	k = (NEAR_U + 110.0 * (1.0 - exp(-(r - NEAR_U) / 9000.0))) / r;
	return eye + v * k;
}
vec3 kept(vec3 view) { // na isométrica, o que passa por trás da câmera segue desenhado: a profundidade não muda o lugar na tela
	return vec3(view.xy, clamp(view.z, -390.0, -0.5));
}
