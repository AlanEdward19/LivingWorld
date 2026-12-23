shader_type spatial;
render_mode unshaded, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: o chão do planeta por baixo do mapa do jogo. A vista do cosmos já está pronta em cores de tela; aqui ela entra na cena 3D do mapa
// pela conta inversa da revelação do mapa (exposição, ACES, contraste e saturação), e sai na tela como entrou.
// É o quadro no fundo da cena; a faixa rente ao chão, que recebe a sombra das árvores, é `seam.gdshader`.
uniform sampler2D view_tex : repeat_disable, filter_linear;
uniform float show = 1.0; // 0..1: quanto já apareceu por cima do horizonte do jogo
#include "unreveal.gdshaderinc"

void vertex() {
	v_from_rrt = inverse(TO_RRT);
	v_from_odt = inverse(TO_RGB);
	POSITION = vec4(VERTEX.xy, 0.0000001, 1.0);
}

void fragment() {
	ALBEDO = unreveal(textureLod(view_tex, SCREEN_UV, 0.0).rgb);
	ALPHA = show;
}
