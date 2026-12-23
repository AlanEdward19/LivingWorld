# ADR-0072: Relevo contínuo e subsolo em camadas no mapa local (bloco opcional `Relief`)

- **Status**: proposto
- **Data**: 2026-12-23
- **Decisores**: dono (épico #687, issue #308), agente

## Contexto
O `MapGenerator` sorteava a altitude de cada célula sozinha (autocorrelação perto de zero): não havia encosta, vale nem rio que
descesse, e o minério não tinha lugar. A tectônica (ADR-0064) diz em que ponto do planeta o mapa está; faltava o chão de 1,5 m por
célula em que a vila vive, e o que há embaixo dele.

## Decisão
1. **Dado opcional.** `Relief` no topo do cenário (`ReliefRules`: serra, vale, erosão, clima do lugar, coberturas; `Subsoil`: rocha,
   solo, minérios, grutas). Validado na borda, com o campo no erro. Sem o bloco, e no mapa autorado, tudo segue byte a byte igual.
2. **Função pura da semente.** `ReliefGenerator` soma serras dobradas, colinas e planaltos, entalha com a água (drenagem por
   prioridade, erosão, talude) e nivela o terraço da vila. `SubsoilGenerator` põe rocha dobrada, falha, granito, veio, gruta e lençol.
   O snapshot guarda só a receita (`MapGeology` por conversor próprio) com a versão da conta (`Generator`); a grade é refeita ao abrir.
   Mudar a conta pede versão nova com a antiga ao lado; `ReliefGoldenTests` trava o hash de cada versão, e versão desconhecida é recusada.
3. **Coberturas por lugar.** Terreno, bioma, recursos e arvoredo saem de declive, altura, umidade, temperatura e lençol, na ordem que o
   cenário declara. Nenhum nome de terreno no motor.
4. **Consumidores.** Mina (poço até o veio, galeria, esgotamento), rota (subida e trilha que contorna), obra e rua (declive máximo),
   lavoura (solo), abrigo (gruta), ferramenta e valor do trabalho (mina esgotada não toma gente).
   O corpo respeita o que a serra tem: poço, monte de rejeito e boca de gruta são chão tomado para posto, rota, passeio, obra e jogador;
   a gruta tem um lugar por pessoa e lotação, e se entra nela pela boca.
5. **Leituras aditivas.** `GET /world/relief`, `/world/mines`, `/world/ground` e `/world/section`.
6. **Cliente.** Alturas num campo estático (`Grid`): zero conta no mundo plano. Chão em blocos de 32 × 32 com níveis de detalhe da
   própria placa e saia nas bordas. O prédio é montado no plano e sobe inteiro ao patamar. Corte e gruta têm câmera própria.
7. **Período de exemplo** "Vale da serra" (`vale-da-serra`), opcional na lista de períodos.

## Alternativas consideradas
- **Voxels** — escavação livre em 3D, mas memória, malha e navegação de outra ordem para um mundo de vila; a coluna por célula responde
  o que os consumidores perguntam.
- **Só ruído fBm** — dá relevo sem rio que chegue à borda nem falha para o minério seguir; o aceite pede geologia.
- **Guardar a grade no save** — centenas de KB por mundo para um dado que a semente refaz em menos de um segundo.
- **Trocar o relevo de todo cenário** — mudaria hashes e goldens sem necessidade; o contrato do épico pede bloco opcional.
- **Uma malha de chão só** — simples, mas a serra ao longe custaria os mesmos triângulos que a de perto.

## Consequências
- **Positivas**: serra, vale, rio e minério com causa; a vila escolhe onde construir; a mina se esgota; o jogador vê o subsolo.
- **Negativas / trade-offs**: relevo estático (não há erosão nem deslizamento no tempo do jogo); a coluna não descreve beiral nem túnel
  sobre túnel; a malha de caminhos deita sobre a encosta e pode tremular em aresta íngreme; o corpo do jogador não entra na gruta
  (só a vista de quem assiste).
- **Follow-ups**: corpo e NPC andando dentro da gruta e da galeria; planície do planeta, chuva e nível do mar pelas #311 e #312;
  terremoto e deslizamento pela #317.

Detalhe: [relief-and-subsoil.md](../domain/relief-and-subsoil.md).
