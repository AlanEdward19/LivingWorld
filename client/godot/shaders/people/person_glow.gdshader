shader_type spatial;
// O mesmo material com a luz atravessando a pele (custa uma passada a mais na tela: só quando o nível de qualidade pedir).
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;
#define SKIN_GLOW
#include "person.gdshaderinc"
