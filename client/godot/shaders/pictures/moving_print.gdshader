shader_type canvas_item;
#include "moving_picture.gdshaderinc"

void fragment() {
	COLOR = vec4(pic_color(UV, TIME), 1.0);
}
