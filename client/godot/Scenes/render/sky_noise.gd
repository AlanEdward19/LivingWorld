extends RefCounted
## O ruído largo do céu, do chão e da névoa: 128×128, repete sem emenda, com mipmaps, sempre o mesmo (semente fixa do #540).

const Shared := preload("res://Scenes/render/shared_make.gd")


static func texture() -> ImageTexture:
	return Shared.once("sky_noise", func() -> ImageTexture:
		var source := FastNoiseLite.new()
		source.seed = 540
		source.noise_type = FastNoiseLite.TYPE_SIMPLEX_SMOOTH
		source.frequency = 0.028
		source.fractal_octaves = 4
		var image := source.get_seamless_image(128, 128)
		image.generate_mipmaps()
		return ImageTexture.create_from_image(image))
