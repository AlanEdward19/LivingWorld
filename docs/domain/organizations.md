# Organizações (issue #116)

Um primitivo só para todo grupo que dura mais que as pessoas dele: guilda hoje; governo (#117), escola (#122) e facção
depois. O tipo é dado do cenário, nunca `enum`. Sem o bloco `Organizations` o mundo é o de antes, com o mesmo hash.

Código: `src/LivingWorld.Domain/Organizations/` e `src/LivingWorld.Simulation/Organizations/`.

## Ligar

```
"Organizations": {}                          // preset medieval: a guilda de ofício
"Organizations": { "Types": [ { "Id": "confraria", "Name": "confraria do pão", "FoundingMembers": 5, "Succession": "oldest" } ] }
```

`Name` é como o jogador lê o tipo (sem ele, o `Id` em palavras). Campo desconhecido, tipo repetido, faixa inválida ou regra de sucessão que não existe recusam o cenário, citando o campo.

## O que é

Tipo, cidade-sede, ofício (quando o tipo pede um só), fundadores, membros com data de entrada e papel, linha de líderes,
tesouro e reputação. Uma pessoa pode estar em várias. O tesouro nunca fica negativo e moeda só muda de dono. Quem acaba
vira lápide: fica no livro, sem membros nem moeda.

## O mês

1. **Saída**: quem mudou de cidade ou de ofício deixa de ser membro (`OrganizationLeft`).
2. **Cota**: `DuesShare` do que a carteira tem além de `DuesReserveDays` dias do próprio gasto. Quem não tem sobra não paga, e
   ninguém paga mais quando a caixa já cobre `TreasuryTargetDays` dias do gasto de todos.
3. **Reputação**: 50 + quantos pontos os de fora, na cidade-sede, confiam mais (ou menos) nos membros do que nos outros
   moradores que conhecem, sem contar a própria casa. A confiança nasce em zero, então só a comparação diz se o nome é bom; 50 é ser visto
   como qualquer um. Na vila padrão, em 5 anos e 20 sementes, a média das guildas ficou entre 47 e 60 (a confiança crua, 34).
4. **Admissão**: entra quem os membros que o conhecem aprovam (`AdmissionTrust`), com chance maior quando o nome é bom.
5. **Fundação**: `FoundingMembers` pessoas elegíveis em volta de alguém, em confiança mútua de ao menos `FoundingTrust`.
   Uma organização por tipo, cidade e ofício.

A morte não espera o mês: `NpcDeath` tira a pessoa das filiações por índice, sem varrer nada.

## Sucessão e fim

Quando o líder sai, assume outro pela regra do tipo, no mesmo tick: `oldest` (está há mais tempo), `skilled` (mais hábil no
ofício) ou `trusted` (em quem os outros mais confiam). O evento `OrganizationLeaderChanged` tem como causa a morte ou a
saída. Abaixo de `MinMembers` ela se dissolve (`OrganizationDissolved`) e a caixa é repartida entre quem restou; sem
ninguém, vai para a cidade. Se a cidade-sede é absorvida por outra, a organização vai com ela; se lá
já houver uma igual, as duas viram uma, com a gente, a antiguidade e a caixa das duas.

Quem lidera tem papel formal e não volta à população agregada. O **personagem de um jogador** não entra, não funda e não paga
cota sozinho, e só herda a liderança se não houver outro. Quem o conduz escolhe pela roda de interações (`PlayerInteractions.Guild.cs`, #813):
pedir entrada a um membro ao lado (decidem os que o conhecem, com a mesma regra dos moradores, e a recusa diz o motivo), sair, pagar a cota e
perguntar como ela vai (membros, líder, caixa e nome na cidade).

## Quem consome

- **Ajuda mútua**: a casa em aperto com um membro recebe da caixa comum (`Relief`), depois da família e dos vizinhos e
  antes da esmola da cidade. Sai como `AidGiven` com `org-<id>` no lugar de quem ajuda.
- **Contratação**: `HiringWeight` soma o nome da organização ao da pessoa na fila da vaga escassa.
- **Admissão**: a reputação multiplica a chance de alguém querer entrar.
- **Crédito** (`Guarantee`): quando ninguém empresta a um membro sem garantia, a organização responde por ele,
  no lugar da garantia que ele não tem. O pior caso de tudo o que ela avaliza nunca passa de `TreasuryShare` da caixa. Se o
  devedor falha, a caixa paga ao credor, que não guarda mágoa, e o membro perde o lugar enquanto a vila lembrar.
  Se a organização acaba, o credor vem antes dos membros: o pior caso do que ela avaliza fica reservado, e a sobra só é repartida
  quando a última dessas dívidas fecha.
- **Ofício** (`Teaching`): quem tem por mestre um membro aprende o ofício mais rápido, nesta fração a mais.

## Usar de outro sistema

`OrganizationMechanic.Found`, `Admit` e o livro `world.Organizations` (`Find`, `Of(npc)`) servem a qualquer tipo. Uma recusa
devolve o motivo e não toca no mundo. Benefício novo é campo do tipo, lido onde ele age.

## Ler

`GET /organizations?ended=` e `GET /organizations/{id}`: membros, líder, linha de líderes e caixa. No observatório:
`organizations`, `organization_members`, `organization_treasury` e `organizations_past_first_leader`.

## Limites

As magnitudes do preset são suposição declarada. A guilda não fixa preço nem salário.

**Peso na vida das pessoas**, na vila padrão inteira (10 anos, 20 sementes, a mesma gente com e sem guilda;
`OrganizationVillageReport`): a vila é próspera, quase não há fome (0,14 dia por pessoa-ano) nem desemprego, e o socorro e o aval
não mudam nada que se meça. O ensino muda: quem era criança chega ao fim com 4,3 ± 0,3 pontos a mais no ofício (50,3 → 54,6; 20 de
20 sementes). O socorro e o aval pesam quando falta tudo, e é isso que os testes com gente arruinada mostram.

**Um século** (20 sementes, a mesma vila com e sem a guilda completa, média das dez décadas ± erro padrão da diferença;
`OrganizationCenturyReport`):

| | Sem guilda | Com guilda | Diferença |
| --- | --- | --- | --- |
| Vivos na vila | 166,7 | 172,9 | +6,2 ± 1,9 (maior em 15/20) |
| Perícia no ofício | 76,7 | 81,1 | +4,3 ± 0,3 (20/20) |
| Dias de fome crítica por pessoa-ano | 0,44 | 0,50 | +0,06 ± 0,07 |
| Dias sem emprego por pessoa-ano | 33,3 | 37,3 | **+4,0 ± 1,7 (pior em 16/20)** |
| Bolsa | 6.552 | 6.255 | −297 ± 206 |

Toda vila chega ao ano 100 com uma guilda viva, que trocou de líder 6,5 vezes em média (de 3 a 10); nenhuma vila acaba, em nenhum dos
braços. O desemprego um pouco maior vem junto com mais adultos no ofício (+1,9 ± 0,8); a causa não foi isolada.

## Ver também
- [crime-families.md](crime-families.md) — a família do crime · [society.md](society.md) — o contexto coletivo
- [economy.md](economy.md) — a moeda que entra e sai da caixa
- [behavior.md](behavior.md) — de onde vem a confiança entre as pessoas
