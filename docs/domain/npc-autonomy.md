# O que surgiu nas vilas do sandbox (#1554)

## Sem intervenção após criar o cenário

Rode `bash scripts/observe-autonomy.sh 15 8` e abra `artifacts/autonomy.json`.
As seeds 1–8 rodam em pares, vila compacta e custos de deslocamento regionais.
O teste habilita ofícios, nomes, linhagens, revisão adaptativa e ensino em casa.
O acervo de projetos e o livro de ofícios começam vazios. O teste avança o relógio
sem entregar projetos, disparar necessidades ou ordenar ações. O campo survivors
conta todos os vivos no fim, inclusive quem nasceu durante a rodada.

- Nas 16 vilas apareceu a mesma combinação de práticas (`place:1|skills:0+7`).
  Ao fim, 534 pessoas tinham nível positivo na nova habilidade e 283 exerciam
  o ofício. Há aquisição e especialização, com pouca diversidade neste cenário.
- Foram registrados 78 nomes culturais. São identificadores e tokens usados pelo
  motor. Na vila compacta 1, o NPC 97 nomeou o ofício 1882233 na hora 64.080.
- Houve 51 invenções de transporte manual e 17 de veículos de carga terrestres.
  Seis mapas regionais tiveram veículos, contra zero compactos. Houve 21.212
  viagens de carga com veículos. Na região 1 o NPC 84 inventou o projeto
  788421805 com duas peças na hora 4.672. Houve ainda uma invenção aquática.
- Os mecanismos combinam componentes, propriedades e funções que o motor avalia.
  A descoberta de uma composição nova não cria uma lei física ou função inédita.

## Limites observados

Nenhuma fundação nem nova linhagem apareceu nesses 15 anos. Os testes dirigidos
de SettlementFoundingSystemTests cobrem fundação e transferência sob condições
específicas. Parte das condições ainda usa valores constantes (#1557).
LineageTests compara 20 pares ao longo de 600 anos com e sem isolamento,
parâmetros acelerados e sustento controlado. A divergência de linhagens
é distinta da invenção de espécies. A revisão de previsões também não demonstra
formulação de hipóteses (#1555) ou simulação do próprio mundo (#1556).

## Aprendizado em vilas novas

O [protocolo de seleção](brain-evolution.md) usa anos de 360 dias. Learned conta
pessoas da coorte inicial com algum ganho cerebral diferente de zero no fim.
SkillGrowth compara o melhor nível individual antes e depois. O erro é a média
absoluta por ação já conhecida, antes de atualizar a previsão. A composição das
ações varia conforme a política. A métrica não isola a qualidade do preditor.

No piloto de 16 gerações (101–110 e 111–120), o candidato ganhou em 7/10 vilas.
A pontuação reservada passou de 138.545.563 para 138.821.071, os sobreviventes
de 952 para 955, o erro de 25,481 para 25,460 e Learned de 479 para 554.
O candidato usou taxa 0,07, janela 32, influência 0,03 e piso 0,35, sem revisão
adaptativa. Ligá-la sozinha elevou o erro para 26,048. O piloto usou mutação
de raio fixo, antes de ampliar a busca em caso de estagnação.

Na repetição de 32 gerações (301–316 e 317–332), 90 configurações disputaram
o treino. A soma subiu de 219.975.855 para 220.070.209. Na validação tivemos
os resultados abaixo. Vitórias comparam cada vila com a mesma seed no padrão.

| Política | Pontos | Vitórias | Sobreviventes | Erro | Learned |
|---|---:|---:|---:|---:|---:|
| Padrão | 222.005.751 | — | 1.521 | 25,163 | 724 |
| Melhor do treino | 221.432.061 | 7 | 1.509 | 25,057 | 272 |
| Aprovada no piloto | 221.283.052 | 7 | 1.495 | 25,224 | 892 |
| Só revisão adaptativa | 222.159.123 | 12 | 1.524 | 25,360 | 700 |
| Só ensino em casa | 222.090.766 | 4 | 1.523 | 25,198 | 727 |

O relatório manteve o padrão. Houve 759 expectativas ensinadas em casa.
Responder mais rapidamente a uma reversão persistente funcionou no teste dirigido,
mas também pode ampliar ruído. Mais mudanças de ganho ou gerações de busca
não asseguram generalização, nem demonstram melhora contínua da inteligência.
