# docs/ — contexto de domínio (para HUMANOS)

Regras para a IA moram em `rules/`. Aqui é o **porquê** do domínio: os modelos que os sistemas implementam. O `AGENTS.md` só aponta para cá.

> **Progressive loading**: abra **só** o doc que a tarefa exige. Não leia a pasta inteira.

## Quick reference — quando ler cada doc
| Você vai mexer em… | Leia |
|---|---|
| Relógio do mundo, ticks, agendamento de eventos | [time-and-ticks.md](domain/time-and-ticks.md) |
| Tempo em milissegundos, Δ variável, contrato v2 (ADR-0050) | [time-in-milliseconds.md](domain/time-in-milliseconds.md) |
| Tempo real com jogador, ritmo por mundo, passo fino dos NPCs, dormir e acelerar (AD-197c) | [real-time-rhythm.md](domain/real-time-rhythm.md); dias, meses e anos por segundo (#1466): [long-time.md](domain/long-time.md), e «avançar até»: [advance-until.md](domain/advance-until.md) |
| Combate do jogador (alcance, recarga, esquiva, bloqueio; #234) e andar (rumo mantido, reconciliação, máscara de chão; #248) | [player-combat.md](domain/player-combat.md) · [player-walk.md](domain/player-walk.md) |
| Impulso único (golpe, estouro, batida, vento), corpo lançado e solto, corrida extrema e o tempo de quem corre (#1191, #1192, #1163, #1164) | [impact-and-speed.md](domain/impact-and-speed.md); o abalo depois do golpe e o corpo de quem morre, até o túmulo (#1188, #1460, #1461): [blow-and-burial.md](domain/blow-and-burial.md); o teto e os pontos fracos de quem corre (#1361): [speed-limits.md](domain/speed-limits.md); estrondo, alguém nos braços, além do limite e armadilhas: [speed-consequences.md](domain/speed-consequences.md) |
| Personagem próprio sai do mundo e volta sem envelhecer; vida tomada retoma a vida; espectador; volta tardia (#63); quem decide pela pessoa, avisos, propostas e pedidos (#1187, #955); o que quem possui alcança da mente da pessoa (#209, #1462) | [player-life.md](domain/player-life.md), [player-choices.md](domain/player-choices.md), [possession-mind.md](domain/possession-mind.md) |
| Mar, bichos e flora por dado: praia e costão, lugar e atividade do bicho por hora, plantas de chão (#1427) | [nature-by-data.md](domain/nature-by-data.md) |
| Casa de verdade: parede em aresta, cômodos por função como catálogo do cenário, portas e móveis no cômodo certo (#226) | [house-rooms.md](domain/house-rooms.md) |
| Necessidades e objetos da casa como dado: catálogo embutido, usos que andam até a peça, fila, parceiro que se cuida (#255) | [needs-and-objects.md](domain/needs-and-objects.md) |
| Interações sociais como catálogo em dados: aceitação por termos, efeitos, par que lembra, iniciativa dos NPCs, relação visível (#259) | [social-interactions.md](domain/social-interactions.md) |
| Humor: momentos com causa e duração, emoção dominante, aspirações e desejos como catálogo; efeitos na aceitação, nos usos e na iniciativa (#262) | [moods-and-aspirations.md](domain/moods-and-aspirations.md) |
| Comprar, posicionar e construir: catálogo de móveis em dados, loja do bairro, beleza do cômodo, parede, porta, ampliar e pintar (#264); erguer a peça pesada com ajudante (#503) | [buy-and-build.md](domain/buy-and-build.md), [lift-helper.md](domain/lift-helper.md); janela, telhado, andar, cômodo pronto, desfazer e a conta (#1365): [build-mode.md](domain/build-mode.md) |
| Sintomas no corpo (náusea, febre, tontura, dor, fraqueza) com curva no tempo e desmaio de verdade, com quem acode (#320) | [symptoms.md](domain/symptoms.md) |
| Roupa como estado: guarda-roupa, troca por motivo, cesto, lavar e varal, comprar a peça gasta (#316) | [clothes.md](domain/clothes.md) |
| Roupa de hoje por peça: lojas de verdade, uniforme por ofício, provar, comprar, devolver, montar conjunto (#1534) | [fashion.md](domain/fashion.md) |
| O agasalho e a roupa em camadas: por cima na porta, pendurado em casa, calor somado; vestir para sair: o pijama fica em casa, a espera e o posto ao ar livre (#359, #361, #375, #376); deitar de pijama (o do cesto, a vez no guarda-roupa), o frio do destino em toda saída, lavar a peça que vai faltar (#384, #388, #389) | [clothes-layers.md](domain/clothes-layers.md), [clothes-bed-and-exits.md](domain/clothes-bed-and-exits.md) |
| Comida que estraga (validade por lugar de guarda, geladeira sem luz), quem cheira e joga fora, intoxicação e vômito (#322); tipos de comida e desejos/aversões da gestante (#420): [pregnancy-cravings.md](domain/pregnancy-cravings.md); validade, saciedade, dieta e a lista pelo gosto (#505): [food-nutrition.md](domain/food-nutrition.md) | [food-spoilage.md](domain/food-spoilage.md) |
| Móveis que gastam e quebram pelo uso: vida em horas, efeito no uso, conserto pago e troca (#424) | [furniture-wear.md](domain/furniture-wear.md) |
| Quem conserta é uma pessoa: o morador que sabe compra só a peça; sem ele, o ofício chamado vai até a casa (#427) | [repair-by-person.md](domain/repair-by-person.md) |
| A freguesia de fora do mapa: a oficina do marceneiro faz as encomendas de outros bairros e o eletricista atende chamados de fora, pagos pela economia de fora (#498, #491); de onde vem o caixa do escritório e da escola (#694) | [outside-trade.md](domain/outside-trade.md), [service-income.md](domain/service-income.md); os seis ofícios dos mundos de herói (#1426): [hero-trades.md](domain/hero-trades.md); o posto reposto e a prefeitura que ajusta o imposto pela reserva: [city-budget.md](domain/city-budget.md) |
| Compras da casa: despensa curta, lista, ida ao mercado, freezer, entrega, fornecedor e aposentadoria (#298, #328) | [groceries.md](domain/groceries.md) |
| O aperto de dinheiro: o básico barato, o fiado na venda e o pedido de ajuda a quem tem laço, pagos na renda (#360) | [money-shortfall.md](domain/money-shortfall.md) |
| O orçamento até a próxima renda: a comida até lá na reserva dos desejos e da roupa, a mistura de fresco e básico no balcão, a poupança da renda fixa (#350) | [income-budget.md](domain/income-budget.md) |
| Doenças do sandbox no corpo: contágio no contato, falta com atestado, remédio da loja, médico (#321) | [illness.md](domain/illness.md) |
| O plano do dia de quem decide sozinho: hábitos de refeição por pessoa, antecipação do turno e compra com motivo (#277) | [day-plan.md](domain/day-plan.md) |
| Passatempos pelo caráter (arrumar, cozinhar com capricho, plantas) e saídas de casa (caminhada, praça, olhar a loja) (#297) | [pastimes-and-outings.md](domain/pastimes-and-outings.md) |
| Portas abertas, fechadas e trancadas como estado; o barulho pela porta e os passos (#325) | [doors-and-footsteps.md](domain/doors-and-footsteps.md) |
| Vizinhos de verdade, visitas decididas pelo motor (campainha, receber, mandar embora, ir visitar) e ampliar a casa com anexo (#272) | [neighbors-and-visits.md](domain/neighbors-and-visits.md) |
| Carreiras e contas da casa como dado: turno fora do mapa, desempenho, promoção, salário do empregador, contas que vencem e cortam (#263); jornal do mundo (#1566, [press.md](domain/press.md)); celular, aluguel e quarto de pensão (#1366, #941); cidades grandes prontas (#1367) | [careers-and-bills.md](domain/careers-and-bills.md) · [phone-and-renting.md](domain/phone-and-renting.md) · [modern-cities.md](domain/modern-cities.md) · [transit.md](domain/transit.md) |
| Sandbox do casal: período em dados, tamanho da casa no cenário, troca de corpo sem sumir (#252) | [sandbox.md](domain/sandbox.md) · [campaigns.md](domain/campaigns.md) (Modo carreira: como escrever uma campanha) |
| Acabamento visual do sandbox: luz, materiais procedurais, efeitos de uso pelo motor (`inUse`), rumo do carro (#306) | [sandbox-look.md](domain/sandbox-look.md) |
| Animação de cada uso da casa (sentar, deitar, banheira, mãos no móvel), casal na cama, corpo caído e quem acode (#315) | [use-animations.md](domain/use-animations.md) |
| Metas que nascem do mundo, habilidades que sobem com o uso e diário do jogador (#235) | [player-goals.md](domain/player-goals.md) · [favors.md](domain/favors.md) (pedidos e história) |
| Extração: a madeira sai aos poucos de uma árvore que é estado finito do mundo; jogador e NPC usam a mesma fonte (#243) | [extraction.md](domain/extraction.md) |
| Quanto detalhe simular por região, agregação, materialização de NPC | [simulation-lod.md](domain/simulation-lod.md) |
| Identidade, atributos, necessidades, habilidades; a personalidade que amadurece e muda com a vida (#150); as necessidades de dentro como dado (#147) | [npc.md](domain/npc.md) · [personality.md](domain/personality.md) · [inner-needs.md](domain/inner-needs.md) |
| Decisão do NPC no dia a dia (utility AI, rotina); vieses (#163); o que cada um quer da vida (#148); folga, festa, costume e turno pela luz (#149) | [behavior.md](domain/behavior.md) · [decision-biases.md](domain/decision-biases.md) · [life-aspirations.md](domain/life-aspirations.md) · [social-calendar.md](domain/social-calendar.md) |
| Doença de época, contágio, doente de cama, causas de morte | [disease.md](domain/disease.md) |
| Relações, casamento, reprodução, hereditariedade, genoma | [genetics-and-family.md](domain/genetics-and-family.md) |
| Hormônios, puberdade, ciclo, sexo fora da união, doença genética, contracepção | [hormones-and-reproduction.md](domain/hormones-and-reproduction.md) |
| Freio preventivo: casar e 1º filho por meios, ajuda da família, esmola racionada, emigração | [population-pressure.md](domain/population-pressure.md) |
| Terra finita, braços que a terra paga, ceifa da vila toda | [land-and-harvest.md](domain/land-and-harvest.md) |
| Furto, briga, homicídio, boato, denúncia, julgamento, punição, herança | [crime-and-justice.md](domain/crime-and-justice.md) · famílias do crime, [crime-families.md](domain/crime-families.md) |
| Memória operacional/episódica/semântica/social, compactação, crenças | [memory.md](domain/memory.md) |
| Recursos, produção, empregos, salários, preços, comércio | [economy.md](domain/economy.md) |
| Cidades, edifícios, crescimento, migração, fundação de assentamentos | [cities.md](domain/cities.md) |
| Ruas, lotes, quintal, caminho e superfície de rua (AD-173) | [city-layout.md](domain/city-layout.md) · análise: cidade moderna gerada, [generated-modern-city.md](domain/generated-modern-city.md) · a cara de cada bairro, [city-districts.md](domain/city-districts.md) |
| Toda construção é obra: casa, oficina, jornal que disputa a mão (AD-184) | [build-works.md](domain/build-works.md) |
| Material de verdade no canteiro e o dia perdido pelo tempo (AD-194) | [work-material.md](domain/work-material.md) |
| Bairro denso: sujeira da casa, higiene na doença, como cada um vê o bairro, onde morar (AD-192) | [dense-quarter.md](domain/dense-quarter.md) |
| Depois do turno: casa, largo, conhecido, passeio; moradores em células distintas; "na cidade · na rua" (#242) | [after-work-outings.md](domain/after-work-outings.md) |
| Custo dos despertares de NPC: fração sem efeito com catraca, tabela "antes → depois", o que os dados decidiram (#152) | [wake-cost.md](domain/wake-cost.md) |
| Onde cada trabalhador fica ao trabalhar: posto, campo da lavoura, canteiro por lavrador, lotação por célula (#223, #253) | [work-stands.md](domain/work-stands.md) |
| O ritmo pessoal do mundo grande: acordar, turno do lugar, cama e companhia pelo estado, sem tabela de horas (#282); em 1× no minuto e a rua perto de casa (#594); a refeição, a ceia, o sono da criança e o cuidado de quem depende | [self-care.md](domain/self-care.md), [large-world-rhythm.md](domain/large-world-rhythm.md), [street-through-the-hour.md](domain/street-through-the-hour.md) |
| A viagem no passo de hora cheia: tempo real do caminho, chegada no mesmo tick, pose de quem viaja horas (#353) | [hourly-travel.md](domain/hourly-travel.md) |
| Mapa, regiões, biomas, terreno, camadas de visualização | [world-map.md](domain/world-map.md) |
| Estações, temperatura, tempo do dia (chuva, neve, lama, seca, luz) e o que ele muda | [climate.md](domain/climate.md) |
| Event log, linha do tempo, dinastias, crônicas | [history.md](domain/history.md) |
| Degradação do passado, relatos, livros, mito, cânone limitado | [historical-memory.md](domain/historical-memory.md) |
| Montagem de contexto, prompt, DTO de saída, validação; o Claude pela conta do jogador (erros, gasto, benchmark) | [llm-contract.md](domain/llm-contract.md), [llm-claude.md](domain/llm-claude.md) |
| Subir um servidor e ligar a sua conta Claude pelo jogo | [server.md](server.md) |
| Cultura, conhecimento, tecnologia, política | [society.md](domain/society.md) |
| Invenção por composição física: materiais, design, avaliador, difusão | [invention.md](domain/invention.md) |
| Espólio de quem morre longe de casa: busca pela casa, furto, estrago | [leavings.md](domain/leavings.md) |
| O que o cliente vê de cada escopo e a ficha genérica (`/entities`): projeção do observável | [observable-projection.md](domain/observable-projection.md) · as frases dos acontecimentos (#1465): [event-sentences.md](domain/event-sentences.md) |
| Cérebro legível com ganhos herdados e aprendidos (experimento atrás de flag) | [brain.md](domain/brain.md) |
| O que o cliente Godot ainda não recebe do servidor (etapa 2 do ADR-0047) | [cliente-lacunas-etapa-2.md](cliente-lacunas-etapa-2.md) |

### Escopo extra — spec, bloqueado até a Fase 8 fechar
| Você vai mexer em… | Leia |
|---|---|
| Mutantes, magos, poderes, custo e falha de potência; herança (genótipo, Mendel, penetrância, custo) | [powers.md](domain/powers.md) · [powers-genetics.md](domain/powers-genetics.md) · [mercy.md](domain/mercy.md) (quem ganha poupa?) · [power-elements.md](domain/power-elements.md) (gelo, queimadura, membro, câmera lenta) · [power-mastery.md](domain/power-mastery.md) (níveis e treino) · [power-catalog.md](domain/power-catalog.md) (dar a qualquer pessoa) · [power-study.md](domain/power-study.md) (estudar: feitiço, aula, segredo, poção) · [power-society.md](domain/power-society.md) (casas, provas, conselho, maldições, dinheiro) · [power-arcana.md](domain/power-arcana.md) (o mundo mágico sorteado: rua, escolas, trem) · [double-life.md](domain/double-life.md) · [drawn-roads.md](domain/drawn-roads.md) (rodovia, placa, plantação) · [railways.md](domain/railways.md) (trem) · [power-hidden-life.md](domain/power-hidden-life.md) (quem vive só lá, economia, oficinas, feras, chaves andantes, jornada, fotos que se mexem) · [emergencies.md](domain/emergencies.md) · [films.md](domain/films.md) (abertura por dado) · [furnished-places.md](domain/furnished-places.md) (mobília, posto, elevador) · [lifting-cars.md](domain/lifting-cars.md) |
| Deuses, culto, economia de crença, cisma | [divinity-and-belief.md](domain/divinity-and-belief.md) |
| Viagem no tempo, ramificação, âncora e colapso de branch | [timelines.md](domain/timelines.md) |
| Planeta e lua como dado: calendário, luz do dia, estação, luar e maré (#309) | [planet-astronomy.md](domain/planet-astronomy.md) |
| Placas tectônicas: relevo de continente, terra e mar, vulcão, sismo e rocha (#310) | [planet-tectonics.md](domain/planet-tectonics.md) |
| Sistema estelar, órbitas, contato alienígena, colônias | [cosmos.md](domain/cosmos.md) |

## Decisões de arquitetura
Uma decisão por arquivo em [adr/](adr/). Nova dependência ou escolha estrutural → novo ADR.

## Roadmap
Fases e critérios de aceite: [`../ROADMAP.md`](../ROADMAP.md) → `roadmap/phase-NN-*.md`.

## Os 12 princípios do projeto
1. O mundo continua sem o jogador. 2. A LLM não simula o cotidiano. 3. A simulação é a fonte da verdade. 4. NPCs têm conhecimento limitado. 5. Eventos geram consequências. 6. A história é emergente.
7. A escala determina o nível de detalhe. 8. O sistema suporta milhares de habitantes. 9. Jogadores influenciam, não controlam. 10. A arquitetura permite web, Unreal e outros clientes. 11. Sistemas simples produzem comportamento complexo. 12. A LLM enriquece a experiência, não sustenta a simulação.
