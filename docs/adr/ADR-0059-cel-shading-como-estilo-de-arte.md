# ADR-0059: Cel shading (toon) como estilo de arte do jogo

- **Status**: proposto (protótipo funcional desligado por padrão; o dono decide pelas capturas)
- **Data**: 2026-12-07
- **Decisores**: dono (sugestão em #327: "cellshading para o artstyle talvez"), agente de implementação

## Contexto
A arte do cliente Godot é 100% procedural (#254, #266, #306): caixas chanfradas, cápsulas, texturas geradas e luz física
(Lambert/Burley, ACES, SSAO, sombra das luminárias). O dono sugeriu avaliar cel shading. Restrições: nenhuma regressão de
FPS (`stress:500`), o cliente não inventa estado, e o resto do código mexe nos materiais em runtime (cor da camisa, parede
translúcida, cúpula acesa, `look:tex`), então trocar o tipo do material quebraria quem guarda a referência.

## Decisão
Protótipo em `client/godot/Scenes/render/toon_style.gd`, ligado em runtime pelo passo de dev `look:toon=0|1` (padrão
DESLIGADO), para comparar na mesma sessão:
- **Rampa e brilho**: o próprio `StandardMaterial3D` muda para `DIFFUSE_TOON` + `SPECULAR_TOON` (borda dura pela
  rugosidade da paleta). Duas faixas (luz/sombra) e o brilho duro como terceiro tom. O material não é trocado: desligar
  devolve cada valor guardado no meta do material. O que entra na árvore com o toon ligado converte no quadro seguinte.
- **Sombra com cor**: o lado sem luz recebe só o ambiente, que `DayCycle` tinge pela paleta (`ambient_tint`/`ambient_gain`);
  o sol desce pela altura dele (`sun_by_height`), porque a faixa clara não tem o cosseno e o chão estouraria de manhã.
- **Contorno**: pós-processo por profundidade e normal (quad de tela cheia, Forward+), custo fixo por pixel e não por NPC;
  a silhueta é cheia, a quina interna mais leve e some antes com a distância; na câmera ortogonal a borda é em unidades.
  A casca invertida (`next_pass`) existe só para medir (`look:outline=hull`).
- **Texturas e efeitos**: as texturas procedurais (#306) viram cor chapada com ruído leve (emenda e rejunte ficam como
  traço); vapor e fumaça ganham borda dura (alpha scissor). Luz, janelas, sombra e animações (#315) não mudam.
- **Paleta por período** (`PALETTES`): só a moderna (sandbox); outras épocas entram se o estilo for aprovado.

## Alternativas consideradas
- **ShaderMaterial toon próprio em todo material** (3 faixas, rampa em textura) — mais controle, mas exige que todo
  renderizador crie material por uma fábrica única; quem hoje muda o `StandardMaterial3D` em runtime quebraria. Fica como
  passo 2 se aprovado.
- **`material_overlay` multiplicativo com a rampa** — 3 faixas sem trocar material, mas uma passada transparente a mais
  por instância e conflito com a parede translúcida.
- **Casca invertida como contorno padrão** — medida (ver Consequências): paga por malha, abre na quina de caixa sem
  normal suavizada e não pega a quina interna.

## Consequências
- **Positivas**: liga e desliga sem recarregar; nada do motor muda. Custo (RTX 3050, sem vsync, máquina dividida; README do
  cliente): `stress:500` medianas base 94,9 / desligado 86,6 / `post` 90,2 / `hull` 77,0 FPS (ruído 44–103); na mesma
  sessão o contorno `post` ficou no ruído (+0,0 ms no par mais limpo) e a casca `hull` +0,55 ms e +44% de objetos
  desenhados (1815 → 2616) — por isso o pós-processo é o padrão.
- **Capturas** (não versionadas): dia no interior e na rua, noite com a luz acesa pelo motor e rua à noite, com e sem toon.
- **Negativas / trade-offs**: duas faixas, não três; o contorno por pós-processo pega pedras da calçada (tracejado leve);
  o corpo translúcido do jogador em 3ª pessoa não tem silhueta (não escreve profundidade).
- **Follow-ups**: se aprovado, ligar por padrão, levar a paleta ao dado do período, avaliar a rampa de 3 faixas (fábrica
  única de material) e um ajuste nas opções; se recusado, remover `toon_style.gd` e os ganchos do `DayCycle`.
