# ADR-0095: O morador de fundo é uma conta fechada, fora do agregado da cidade

- **Status**: aceito
- **Data**: 2027-01-02
- **Decisores**: dono do projeto (pedido da #257); fatia 1 aprovada em 2027-01-02

## Contexto
A Campina do Poente tem 325 pessoas completas em 7 cidades. Num dia em passo fino (`StreetCensusReport`), Goteira (72 moradores) teve em média
0,6 pessoa andando às 10 h e às 18 h. A causa é aritmética: 109 idas vistas no dia, de 3,7 min cada, dão menos de meia pessoa na rua por vez.
Consertar os cargos que somem do mapa leva isso a 148 idas; não enche a rua. Uma pessoa completa custa de 120 a 190 µs e 16 kB por hora de mundo:
dez vezes mais gente custaria dez vezes mais. O agregado (`AggregatePopulationPool`, `PoolNpcIds`, `PoolFamilies`, `MaterializationProfile`) já dá
nome, família, idade e soma conservada, mas a gente dele não aparece, não gasta e não vê nada.

## Decisão
Três camadas, e a pessoa pertence a uma só de cada vez:
- **A, completa**: `Npc`, como hoje.
- **B, morador de fundo**: um id de uma faixa reservada (`City.Background`). O dia dele é função pura de (semente, id, dia): casa, serviço e idas.
- **C, só número**: a cidade longe avança em passos de um mês por faixa de idade e ofício (fatia seguinte).

1. **Fora do `AggregatePopulationPool`.** O agregado antigo entra em `CityPopulationQuery.Population`, que dá o tamanho da cidade, a obra e a
   emigração: enchê-lo mudaria o dia das pessoas completas. A faixa fica à parte (primeiro id, quantos, quem saiu, bolsa comum) e só as telas a somam.
2. **Olhar não muda o mundo.** A tabela de idas do dia é cache derivado, feita quando alguém pergunta. Só a contagem, as exceções e a bolsa vão no save.
3. **O cliente recebe a ida, não a posição**: rota, saída e chegada uma vez (`BackgroundProjector`). O teto de desenho (`crowd_cap.gd`) é só do cliente.
4. **Promoção move, nunca cria** (`BackgroundPromotion`). Falar, golpear ou abrir a ficha traz a pessoa na célula em que foi vista, com a parte dela da
   bolsa. Ela não volta a ser de fundo, e por ter casa não emigra por falta de moradia da conta antiga.
5. **Consumidor causal.** A bolsa gasta no comércio e recebe salário (`BackgroundEconomySystem`); o furto planejado tira dela, e quem passa perto testemunha.
6. **O carro é tráfego de passagem** (`BackgroundTraffic`), de uma ponta da cidade à outra pelo centro: sem dono nem vaga. O intervalo proibido entre cada par de
   itinerários sai uma vez só; nenhum carro de passagem atravessa outro, e o carro das casas os conta como conta os vizinhos.
7. **Ligado por dado** (`Cities[].Background`). Sem o bloco, nada roda e o hash é o de antes. Nesta fatia só há adultos de fundo.

## Alternativas consideradas
- **Mais pessoas completas**: 1.500 por cidade levariam a hora de mundo de 40 ms para perto de 1 s.
- **Figurante sorteado no cliente**: dois jogadores veriam gente diferente, e ninguém ali poderia testemunhar, comprar ou ser conhecido.
- **Estado pequeno por morador, andado por tick**: barato por pessoa, mas o custo cresce com a população do mundo, não com o que se olha.
- **Campo de fluxo (só densidade por rua)**: bom para a camada C; não dá pessoa a quem perguntar o nome.

## Consequências
- **Positivas**: o custo segue as cidades perguntadas, não a população. O passo para o planeta é a camada C.
- **Negativas**: duas descrições de rotina (a completa e a de fundo). Quem é de fundo não aprende, não adoece e não muda de emprego. Carro largado fora da
  vaga não desvia o tráfego de passagem. Chegado o capital de giro das lojas, o gasto volta todo em salário e o efeito na economia para de crescer.
- **Follow-ups**: crianças de fundo (só escola, brincadeira e família); a camada C; o tráfego de passagem entre cidades que se veem.
