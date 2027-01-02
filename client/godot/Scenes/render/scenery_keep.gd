extends RefCounted
## #1505: uma camada do bloco `Presentation` (trilhos, rodovias, praças, plantações) só nasce de novo quando o dado dela muda. O bloco é pedido
## outra vez a cada corpo, cidade ou poder novo; refazer tudo custava segundos na entrada e esquecia quem estava sentado no trem.


## A camada que já está no mundo com este mesmo dado; nula se não há, e a de antes, se o dado mudou, sai.
static func same(app, called: String, raw: Variant) -> Node:
	var old: Node = app.world_view.get_node_or_null(called)
	if old == null:
		return null
	if old.has_meta("drawn") and old.get_meta("drawn") == raw:
		return old
	old.name = "Old" + called
	old.queue_free()
	return null


static func part(raw: Variant, key: String) -> Variant:
	return raw.get(key) if raw is Dictionary else null
