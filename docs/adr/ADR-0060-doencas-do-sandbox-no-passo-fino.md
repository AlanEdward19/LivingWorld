# ADR-0060: doenças do sandbox como catálogo do passo fino, não como extensão do OutbreakSystem

- **Status**: Proposto (2026-12-07, issue #321, épico #246)
- **Data**: 2026-12-07
- **Decisores**: dono do projeto (regra: "uma pessoa realista tomaria essa decisão?"); implementação por agente

## Contexto
O motor já tem doença de época (`DiseaseProfile` + `OutbreakSystem`, AD-137, [disease.md](../domain/disease.md)):
diária, de vila, com Poisson sobre a população, surtos de fora e letalidade por idade. O sandbox (#246) é outra
escala: um casal e os vizinhos vividos minuto a minuto. A doença precisa nascer do contato que o passo fino já
tem (a visita, a conversa, o turno, a compra), ser sentida no corpo pelo gancho dos sintomas (#320, ADR-0056) e
mudar decisões do dia (ficar em casa, faltar avisando, comprar remédio, ir ao médico, não visitar).

## Decisão
1. **Catálogo próprio do passo fino**: bloco `Illness` do catálogo da casa (`IllnessRules`, `IllnessProfile`).
   Reusa os conceitos do `DiseaseProfile` (incubação sorteada, contágio antes e depois do sintoma, imunidade,
   sazonalidade por mês, casos do ambiente por idade), não o tipo nem o sistema.
2. **O corpo sente pelo gancho da #320**: cada perfil aponta para uma causa de episódio de `Symptoms`;
   `BodySymptoms.Start` começa o episódio no fim da incubação, com pico e duração escalados pela gravidade sorteada.
   Deitar, faltar avisando e render menos continuam sendo dos sintomas, não da doença.
3. **Contágio no evento de contato**, nunca por tick: conversa, visita recebida, turno junto no mesmo empregador,
   compra com quem atende; sob o mesmo teto, um contato por hora e só de quem contagia. Cada contato tem o
   seu sorteio (`OneShot` com a chave do contato). O ambiente sorteia uma vez por dia por pessoa.
4. **Livro no mundo** (`world.Illness`, nulo sem caso): casos, imunidades, idas (loja, médico) e a conta.
5. **Médico fora do mapa** (como o turno): o posto de saúde é dado (preço, horário, atestado), sem prédio novo.

## Alternativas consideradas
- **Estender o `OutbreakSystem`/`DiseaseProfile`**: é diário e de vila; ligá-lo ao contato do passo fino mudaria
  o hash do mundo de hora cheia e os goldens de 100 anos, e traria letalidade que o sandbox não quer agora.
- **Doença como necessidade nova** (barra): a doença não decai, ela vem de algo e passa (ADR-0056).
- **Contágio por proximidade a cada tick**: custo por NPC-tick e não determinístico em Δ variável.
- **Prédio do posto no mapa**: muda ids e o cliente; fica para quando houver profissão de médico.

## Consequências
- **Positivas**: sem o bloco nada roda (o mundo de hora cheia segue byte a byte); custo só no evento de contato
  e na passada horária de quem já tem o corpo do catálogo; o jogador e o NPC sob a mesma regra.
- **Negativas / trade-offs**: dois modelos de doença no motor (época e sandbox); as taxas são calibração inicial;
  o posto não tem médico de verdade (é preço e horário); a loja não repõe o remédio.
- **Follow-ups**: unificar os perfis quando a vila de época ganhar passo fino; reposição do estoque da loja;
  ordem do jogador para ir ao médico; letalidade e complicação; sintomas na ficha.
