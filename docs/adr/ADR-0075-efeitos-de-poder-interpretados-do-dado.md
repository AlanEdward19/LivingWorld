# ADR-0075: Efeitos, formas, sons e HUD de poder interpretados do dado no cliente

- **Status**: proposto
- **Data**: 2026-12-23
- **Decisores**: dono do projeto, agente da #692

## Contexto
O épico #687 pede mundos de herói em que cada poder tem visual, som e sensação próprios sem nada fixo no código. O motor
(#693, ADR-0073) só diz **o que acontece** (`power {formId, charge, energy, casts[]}`) e o pacote (#106) diz **como parece**
(`Presentation.effects[]` e `forms[]`). Faltava quem desenhasse isso, com 50 efeitos à vista sem perder o piso de FPS (ADR-0047).

## Decisão
1. O cliente **interpreta** o bloco: um desenho por `kind` (12), parametrizado por cor, largura, escala, brilho, turbulência, luz e
   duração. Nenhum `if` por nome de poder, forma ou pacote. Efeito novo é só dado.
2. Tudo é **shader, malha gerada e síntese de som**. Sem textura, modelo nem amostra de terceiros.
3. Um só `PowerLayer` por mundo, com **orçamento declarado**: 64 efeitos, 200 desenhos, 8 luzes. Nós são reaproveitados; quem passa do
   orçamento desenha menos peças (nunca zero), o mais longe da câmera sai primeiro e o do jogador nunca. Sem efeito vivo, `set_process(false)`: custo zero.
4. O movimento sai na placa (deslocamento no shader); a CPU só escreve relógio e pontas por efeito.
5. A **forma** veste o corpo de sempre por cima (`PowerBody`), sem trocar o nó: roupa, cabelo, pele, olhos, tamanho e peças; ao sair, o
   corpo volta ao que o motor diz. Poses de poder são alvos de mão, pé e quadril resolvidos por IK, com a sola medida contra o chão.
6. Brilho e luz do dado **saturam** (joelho suave): dado forte não lava a tela. A opção Reduzir clarões corta tremor, zoom e clarão.
7. O motor manda na hora e no lugar: disparo, golpe, arco e fio seguem os instantes e pontos dele. Desenho e parede não se cruzam: o corpo é
   afastado e dobrado só no desenho (`PowerRoom`), sem mudar a posição do motor.
8. Bloco ausente = nada nasce: nem camada, nem painel, nem tecla.

## Alternativas consideradas
- `GPUParticles3D` por efeito: um sistema por peça estoura os desenhos com 50 efeitos e não é reaproveitável entre tipos.
- Cena `.tscn` por poder: volta a prender o efeito ao código e ao nome.
- Sons gravados: exigem licença e não acompanham o dado (`baseHz`, `sweep`).

## Consequências
- **Positivas**: um pacote novo tem aparência e som sem tocar no cliente; o custo máximo é conhecido antes de rodar.
- **Negativas / trade-offs**: o repertório de desenho é o dos 12 tipos; a primeira vez de cada som gera a onda numa thread.
- **Follow-ups**: poder em quem está dentro de um prédio (#722).
