# Épocas do catálogo (#183)

Uma época é um arquivo em `scenarios/periods/` com nome (`Presentation.Name`) e o bloco `Epoch`. Pôr outra no Mundo livre é pôr o arquivo (`Presentation.Menu` muda o lugar, [packs.md](packs.md)): o motor e o
cliente não conhecem nenhuma pelo nome.

## O período que se diz inteiro (`"Epoch": {}`)
Sem o bloco, o que o período não declara é o padrão do motor, que é o de uma aldeia agrícola. Com ele, a carga recusa o arquivo se faltar qualquer
módulo que muda de uma época para outra, e diz qual falta e o que ele decide. A lista está em `Scenarios/Epochs.cs`: cartão, nomes, tábua de vida,
reprodução, família, uniões, resguardo, costume do casamento, nomes herdados, crime, furto, doença, clima, ritmo do dia, economia, posse, partilha
e giro da moeda, trabalho por dia, salário e preço que reagem, falta de comida, safra, água natural, invenção, técnica descoberta, técnica já
sabida, traçado, cidades, cômodos e mobília. A época que não tem um deles o diz: `"Tenure": { "Enabled": false }`. Um campo que ninguém lê também é recusado, com o caminho dele.

Blocos que passaram a poder ser declarados (ausentes = o padrão de sempre; `Scenarios/PeriodCustoms.cs`):

| Bloco | Decide |
|---|---|
| `Family` | risco do parto e do recém-nascido, namoro, enxoval |
| `Unions` | separação, luto, tabu de parentesco, intimidade |
| `Crime` | violência, quem julga, pena, corte e guarda (`Court`), herança |
| `Invention`, `CropYear` | além de `Enabled`, os números de cada regra |
| `Known` | técnicas que o mundo já sabe no primeiro dia: `[{"Category": "paving", "Axes": [7, 7, 5]}]`. Valem `paving` (rua), `well` (poço), `fertility-control` e `building:<parte>` (a casa, #218); outra é recusada |
| `Reproduction.Contraception.PostponeUntilAgeYears` | até que idade quem tem contraceptivo adia o primeiro filho (0 = não adia) |

## As duas épocas de partida
- **Acampamento** (`acampamento.json`): coleta, caça e pedra. 80 pessoas, ninguém planta, ninguém manda, a casa e a terra não têm dono, tudo ainda por inventar.
- **Bairro** (`bairro.json`): hoje. 100 pessoas, rua, poço, casa e contracepção já sabidos (as casas do primeiro dia já são feitas assim, umas mais gastas que outras), casa com dono e aluguel, filho tarde e pouco, justiça sem castigo no corpo.

Os números de cada arquivo foram escolhidos e acertados até a demografia cair na faixa publicada. A faixa sai da fonte, nunca do que o mundo deu
(`tests/baselines/epoch-demography.json`; teste `EpochDemographyTests`, 20 sementes × 100 anos).

| | Esperança de vida | Primeiro filho | Nascimentos por mil |
|---|---|---|---|
| Acampamento | 21 a 37 anos [1] | 17 a 20 anos [2] | 37 a 56 [3] |
| Bairro | 70 a 84 anos [4] | 26 a 30 anos [5] | 9,7 a 17,8 [6] |

1. Gurven e Kaplan 2007, *Longevity Among Hunter-Gatherers*
   ([PDF](https://gurven.anth.ucsb.edu/sites/secure.lsit.ucsb.edu.anth.d7_gurven/files/sitefiles/papers/GurvenKaplan2007pdr.pdf)). O recém-nascido e a
   fecundidade: Gurven e Gomes 2017 ([PDF](https://gurven.anth.ucsb.edu/sites/secure.lsit.ucsb.edu.anth.d7_gurven/files/sitefiles/papers/gurvengomes2017.pdf)):
   27% morrem no primeiro ano e a mulher tem 6,1 filhos, em média.
2. !Kung, 18,8 anos: Konner, *Hunter-Gatherer Infancy and Childhood*
   ([PDF](https://www.melvinkonner.com/wp-content/uploads/2009/02/Hunter-Gatherer-Childhood-2016.pdf)); Ache, 17,5.
3. Hadza, 46,7 por mil: Blurton Jones e outros 1992 ([resumo](https://www.researchgate.net/publication/21712810_Demography_of_the_Hadza_an_increasing_and_high_density_population_of_Savanna_foragers)).
   É uma população só: 20% de folga para cada lado, escolhidos.
4. ONU, *World Population Prospects 2024* ([PDF](https://population.un.org/WPP/Publications/Files/WPP2024_Key-Messages.pdf)): média mundial de 73,3.
5. OCDE, *Society at a Glance 2024* ([página](https://www.oecd.org/en/publications/society-at-a-glance-2024_918d8db3-en/full-report/fertility_748a5055.html)): 26,4 em 2000 a 29,5 em 2022.
6. Banco Mundial, 2024: [OCDE](https://fred.stlouisfed.org/data/SPDYNCBRTINOED) 9,7; [mundo](https://fred.stlouisfed.org/data/SPDYNCBRTINWLD) 16,3;
   [renda baixa e média](https://fred.stlouisfed.org/data/SPDYNCBRTINLMY) 17,8.

No bairro, quem dá à luz para de trabalhar por 98 dias, com ou sem outro adulto em casa: 14 semanas é a licença de boa parte dos países que
ratificaram a convenção da OIT ([lista](https://en.wikipedia.org/wiki/Maternity_Protection_Convention,_2000)). O acampamento segue o padrão do motor: não achamos medida.

## O que ainda não muda com a época
- No acampamento ainda corre moeda e banca: o motor não tem economia de partilha.
- A roupa das pessoas no cliente segue o guarda-roupa que existe; não há um de pele e fibra.
- Os arquivos `prehistoric`, `modern`, `futuristic`, `creatures` e `medieval` seguem sendo cenários de teste, fora do menu.
