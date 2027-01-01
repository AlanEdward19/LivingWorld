# ADR-0078: Ofícios que nascem da prática e o nome que cada povo lhes dá

- **Status**: aceito pela orquestração em 2026-12-24, por delegação do dono relatada no PR #826; ele pode reverter
- **Data**: 2026-12-23
- **Decisores**: orquestração (por delegação do dono), agente da #96

## Contexto
A [ADR-0013](ADR-0013-emergencia-aberta-motor-estrutura-llm-nome.md) diz que o motor cria a estrutura e a LLM só dá o nome. Ofício e habilidade ainda eram catálogo fixo do período: por mais
que uma vila vivesse de um trabalho novo, ele nunca virava ofício, e o autor de um mundo não podia declarar o seu sem mexer no motor.

## Decisão
**O catálogo de ofícios passa a ser do mundo e pode crescer durante a simulação**, por dado do cenário ou por prática repetida que paga.

- **O que é canônico**: a prática de cada pessoa, o ofício nascido (id sorteado do RNG do mundo, lugar, salário, habilidades que junta, quem fundou, onde e
  quando) e o fato de uma cultura ter dado nome a ele. Entra no snapshot e no hash só quando existe.
- **O que não é**: o texto do nome. O motor compõe um sempre, do dado e da regra; outro texto é rótulo de tela, fora do hash e sem leitor no motor.
- **Consequência real, não rótulo**: salário, rendimento, ensino, vocação, vaga e sustento leem o ofício novo como leem os escritos à mão.
- **Trabalho sem lugar** (obra, pesca): não tem vaga nem folha. A hora de quem tem o ofício da obra é paga pelo que rende a mais; quem vive disso não
  emigra por falta de emprego, e continua podendo ser contratado pelo ofício que tinha antes.
- **Esquecer é reversível**: sai do que se escolhe, do lugar e da tabela de salários; se a prática volta, volta o mesmo, com o mesmo id. Id nunca é reusado.

## Escolhas da orquestração, por delegação do dono (reversíveis)
1. O bloco `EmergentTrades` nasce **desligado**; ligar por padrão depende de a corrida de 100 anos passar em 20 sementes.
2. O nome é sempre o composto pela regra ou o que o autor escreveu; a LLM não dá nome (#1458, emenda da [ADR-0013](ADR-0013-emergencia-aberta-motor-estrutura-llm-nome.md)).
3. O contrato novo (campos em `Dynamics`, o bloco e `GET /world/catalog`) é só adição opcional.
4. Este número de ADR.

## Alternativas consideradas
- **Lista de ofícios "futuros" escrita à mão, liberada por ano**: previsível, mas não nasce do que as pessoas viveram; contraria a ADR-0013.
- **A LLM decide que ofícios existem**: dá variedade, mas o mundo deixaria de ser reprodutível e ela escreveria no estado (`rules/llm-boundary.md`).
- **Ofício só como rótulo da pessoa**: barato, sem consumidor causal: dívida, não entrega (`rules/living-world-cohesion.md`).

## Consequências
- **Positivas**: mundos da mesma época divergem no que as pessoas fazem; pacote e criador de mundo declaram ofício próprio sem código.
- **Negativas / trade-offs**: a tela lê `/world/catalog` em vez do catálogo do período; o livro de práticas ocupa memória no mundo com o bloco ligado.
  Na vila padrão quase sempre nasce a mesma junção (lavoura com artesanato); obra e pesca pedem uma causa que dure anos.
- **Follow-ups**: ligar por padrão (item 1); nomes de outras coisas que nascem (#61).
