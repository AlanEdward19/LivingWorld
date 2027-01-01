# ADR-0093: O idioma mora no cliente, e a frase em português é a chave

- **Status**: aceito
- **Data**: 2026-12-31
- **Decisores**: frente de idiomas (#1373)

## Contexto
O jogo nasceu em português, com milhares de frases no cliente, no servidor e nos cenários, e várias frentes mexem nelas ao mesmo tempo.
O mundo gravado guarda parte desses textos. Trocar cada frase por um código tocaria quase todo arquivo e poderia mudar o hash.

## Decisão
O texto em português continua no código e nos dados e é a própria chave. O cliente tem uma `Translation` do Godot (`lang/phrases.gd`) que recebe
a frase já montada, acha o modelo do catálogo (`%s mora com %s`), traduz o que caiu em cada buraco e devolve a frase no outro idioma.
Os catálogos são JSON em `client/godot/lang/<idioma>/`; o pacote traz os seus em `texts`. O motor e a API seguem em português.

## Alternativas consideradas
- Códigos de texto (`menu.new_world`) no lugar das frases: reescreve os arquivos de todas as frentes e muda o que está nos mundos salvos.
- Traduzir na API pelo idioma do pedido: cada rota precisaria do idioma, e dois jogadores no mesmo mundo podem usar idiomas diferentes.
- Traduzir com IA: a IA só participa da conversa do jogador com um morador.

## Consequências
- **Positivas**: nenhuma frente muda o jeito de escrever; mundo, save e hash não mudam; a troca vale na hora; o save antigo é traduzido também.
- **Negativas / trade-offs**: mudar uma frase em português pede a tradução de novo (o `scripts/i18n.py` acusa); texto desenhado à mão precisa de
  `tr()`; frase nova custa em média menos de 0,1 ms na primeira vez (depois fica guardada).
- **Follow-ups**: a conversa com o morador no idioma escolhido; ligar `--strict` no gate.
