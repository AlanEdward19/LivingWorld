// #1361: a silhueta de quem corre demais, feita de peças: a cor vem gravada no vértice (speed_body.gd). O desenho está em body.gdshaderinc.
shader_type spatial;
render_mode cull_disabled, shadows_disabled, specular_disabled;
#define HOW INSTANCE_CUSTOM
#define PAINT COLOR.rgb
#include "body.gdshaderinc"
