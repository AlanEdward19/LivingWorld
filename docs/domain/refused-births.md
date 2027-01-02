# O filho que não se pode ter (#1436)

Continuação de [crime-journeys-and-aftermath.md](crime-journeys-and-aftermath.md). A gestante adulta pode interromper a gestação e, muito mais
raro, um recém-nascido que ninguém acolhe pode não ser deixado viver. O dono decidiu em 31/12/2026 que isso entra no mundo.

**Limites.** Só estado e consequência: nenhum evento, tela, log ou documento diz como. Decide só a adulta de 18 anos ou mais, e cenário abaixo
disso é erro de validação. Quem o jogador conduz nunca decide por esta regra. Menor de 18 e
personagem de jogador não ficam sabendo de um caso destes pelo boato, não denunciam, não julgam, não pagam por ele e não são apontados por engano; pai menor não
entra no registro. O filho ainda pode visitar a mãe presa, como em qualquer pena.

## Onde liga
Bloco `RefusedBirth` de `CrimeRules` (`RefusedBirthRules.cs`). Nulo ou `Enabled: false` = o mundo de antes, com o mesmo hash. É **nulo no
padrão do código** (vila de código, `default.json`, cenários de exemplo) e **ligado em todos os mundos do menu**, por decisão do dono, e no pacote
`epoca-pre-industrial`. Mundo já criado não muda. O costume e o risco são dado da época:

| Mundos | Interromper | Infanticídio | Risco de morte | Pena do infanticídio |
|---|---|---|---|---|
| Aldeias: vila, cidade, metrópole, Vale da serra | vergonha | crime | 0,0052 | forca 0,3; banimento 0,7 |
| Acampamento (ninguém manda) | tolerado | tolerado | 0,0052 | não há corte |
| Hoje: todos os outros do menu | vergonha | crime | 0,000007 | cadeia |

Cada ato tem o seu costume:

| Costume | O que faz |
|---|---|
| `Tolerated` | Ninguém de fora se mete; a vergonha dela é um terço |
| `Shameful` | Corta a chance (0,6); se alguém de fora da casa soube, a fama dela sofre |
| `Crime` | Corta mais (0,35); quem soube vira caso, e pode denunciar ou calar |

## Por quê (`RefusedBirths.Pressure`)
As causas se somam, até 2: fome da casa (0,6), miséria (0,4), cada filho pequeno além do terceiro (0,25), gravidez de violência (0,8), estar
sozinha (0,4), o marido que a rejeitou (0,4) e, depois do parto, a tristeza (0,4). **Sem causa não acontece.** Quem é mais amável resiste mais
(de 1,5 a 0,5). A causa que mais pesou vai no evento.

## Interromper (`PregnancyEnded`)
Dois meses depois de conceber ela sabe e decide, uma vez. Pode não dar certo (0,4) e a criança nasce; pode ferir (0,25; 15 de saúde); pode
matar (0,0052). Se dá certo, o parto marcado é cancelado e o corpo leva o tempo de uma perda natural para voltar a conceber.

## O recém-nascido (`NewbornRefused`)
Um dia depois do parto, com as mesmas causas e chance muito menor. **Havendo casa que a acolha (e amamente), a criança é entregue**
(`UnwantedChild`, `entregue`). Só sem ninguém ela morre. Não conta como homicídio entre pessoas (`Homicide`), para a taxa da época seguir comparável.

## O que fica
- **Nela**: tristeza, vergonha e uma lembrança forte (`LifeEventKind.RefusedBirth`). A morte da criança traz à casa o luto de sempre.
- **No segredo**: cada adulto da casa percebe com chance 0,4. Um conhecido de fora, com 0,03: sempre que some um recém-nascido e, na gestação
  interrompida, só se alguém da casa soube. Não vira fato da história da vila nem boato comum; fato é só o óbito. Se vai à
  corte, o jornal noticia a condenação e a pena como as de qualquer crime, e quem lê fica sabendo.
- **No casamento**: o marido que descobre guarda mágoa (45), a que já pesa na separação.
- **Na corte**: casos `Infanticide` e `EndedPregnancy`, com denúncia, prova e pena de sempre, que podem falhar. Não há vítima que fale, então a prova é
  mais fraca. A gestação interrompida custa multa, que vai para o caixa da cidade; o infanticídio, a pena da tabela acima, sem
  fiança e, onde há corte e cadeia, nunca abaixo dela. Não fica corpo à vista para alguém encontrar: há luto e
  velório, sem cortejo nem túmulo no passo fino.

## Fontes e confiança
| Número | De onde | Confiança |
|---|---|---|
| Morte de quem interrompe, 0,0052 | 520 por 100 mil, interrupções inseguras na África em 2008 (UNFPA). Inclui quem teve hospital: na época pode ter sido mais | média |
| Quantas interrompem | 1 para cada 25 a 35 nascidos vivos, EUA, 1800–1830, por fonte secundária. `EndingChance` foi escolhida para ficar na mesma ordem de grandeza | baixa |
| Infanticídio | Não há taxa confiável: os processos são raros, e Hanlon infere muito mais pela razão entre meninos e meninas, o que é contestado. Aqui é raro por escolha | muito baixa |
| Hoje: morte, 0,000007 | 0,7 por 100 mil interrupções legais, EUA, 1998–2010 (dados do CDC). As chances de falhar e de ferir (0,02) são escolha | alta; escolha |
| Coletores: infanticídio | Cerca de 1% dos nascimentos entre os !Kung (Howell, 1979); outros povos dão de 15% a 40%, por estimativas contestadas | baixa |
| Pesos das causas, percepção, mágoa, pena | Escolha de modelo | — |

UNFPA: https://aa.unfpa.org/sites/default/files/resource-pdf/Safe_Abortion.pdf · CDC: https://pmc.ncbi.nlm.nih.gov/articles/PMC4554338 ·
Howell, citada em https://en.wikipedia.org/wiki/Infanticide · Hanlon: https://compass.onlinelibrary.wiley.com/doi/10.1111/hic3.12361

