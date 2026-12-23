# Física do cosmos: os números e as fontes (#688, ADR-0067)

Tudo é dado (`StellarRules`, `GalaxyRules`, `PlanetaryRules`); aqui está de onde vem cada padrão. Trocar o dado troca o universo, sem
código. Cenário com campo desconhecido ou fora do limite é recusado com o caminho dele (`Cosmos.Galaxy.RadiusLy`).

## Estrelas
| O quê | Padrão | Fonte |
|---|---|---|
| Massa ao nascer | dN/dM ∝ M^−1,3 até 0,5 M☉, M^−2,3 até 120 | Kroupa 2001 |
| Luminosidade | 0,23·M^2,3 (<0,43), M^4 (<2), 1,4·M^3,5 (<55), 32.000·M | Salaris e Cassisi 2005; Duric 2004 |
| Raio | M^0,8 até 1 M☉, M^0,57 acima | Demircan e Kahraman 1991 (arredondado) |
| Temperatura | T☉·(L/R²)^¼ | Stefan–Boltzmann |
| Classe | O ≥ 30.000 K, B 10.000, A 7.500, F 6.000, G 5.200, K 3.700, M | Harvard |
| Vida | 10 Ga · M/L; gigante por mais 10% dela | sequência principal do Sol |
| Fim | até 8 M☉ anã branca de 0,109·M + 0,394; até 20 nêutrons de 1,4; acima, buraco negro de 0,3·M | Kalirai et al. 2008; Heger et al. 2003 |
| Anã branca | 0,0106 R☉ · M^−⅓; 8.500 K · idade^−0,33 | relação massa–raio de Chandrasekhar; Mestel 1952 |
| Buraco negro | horizonte 2GM/c²; fótons 1,5; sombra 2,598; órbita estável 3 horizontes | Schwarzschild |
| Disco | pico 0,488·(3GMṁ/8πσr³)^¼; luz = 10% de ṁc² | Shakura e Sunyaev 1973 |

A idade é sorteada uniforme até 10 Ga: quem já passou da vida é gigante ou resto. Só anã, nêutron e buraco negro sem companheira: não há
sistema binário.

## Galáxia
Disco exponencial (escala 8.500 al, altura 980 al, raio 52.000 al) mais bojo exponencial (2.000 al), quatro braços em espiral
logarítmica de 12,8°, ancorado em 0,004 estrela/al³ na distância do Sol (26.700 al): Bland-Hawthorn e Gerhard 2016; RECONS para a densidade
local; Vallée 2017 para os braços. Centro: 4,15 milhões M☉ (GRAVITY 2019). O setor tem teto (4.000 estrelas), que só o bojo encosta.
Estimativa: 1,6 × 10¹¹ estrelas, todas endereçáveis; memória só a das que se pede.

## Planetas, luas e corpos menores
- Órbitas em progressão (razão 1,35 a 2,1) a partir de 0,05–0,5 UA; média de 5 planetas: ordem de grandeza da amostra do Kepler.
- Linha do gelo 2,7 UA·√L (Hayashi 1981): gigante só nasce fora, salvo 1% de Júpiter quente (Wright et al. 2012).
- Zona habitável 0,95–1,67 UA·√L (Kasting 1993, limite interno; Kopparapu 2013, externo).
- Raio do rochoso ∝ M^0,27 (Chen e Kipping 2017: 0,28); luas dentro de 0,4 do raio de Hill; anéis dentro do limite de Roche.
- Rotação presa à órbita para rochoso perto da estrela e para toda lua.
- Atmosfera: o corpo só segura o gás se o escape passa de 9× a velocidade térmica; altura de escala RT/(μg); camadas em alturas de
  escala com o perfil da atmosfera padrão da Terra (12, 50, 85, 600, 10.000 km). Estufa ∝ p^⅓ (ajuste a Terra, Marte e Vênus).
- Temperatura de equilíbrio 278,3 K·((1−A)·S)^¼ com albedo 0,3.

## O Sistema Solar do cenário, medido
`HomeSystemTests` compara com a NASA (Planetary Fact Sheet): Terra, Lua e Marte com período, distância e gravidade a **até 1%**; também Júpiter, Io e
Titã. A maior aproximação de Marte (27/8/2003) sai a 55,76 milhões de km com até 1% de erro. A lua usa a órbita média (nodo de 18,6 anos, perigeu de 8,85),
sem as perturbações do Sol (evecção e variação, até ~1,9° na longitude): é daí a tolerância dos eclipses.

## Conta determinística
Nada de `Math.Sin/Exp/Log/Pow` (variam por plataforma): seno e cosseno de `DeterministicMath` e, em `CosmosMath`, exponencial e
logaritmo por série curta com redução exata, arco-tangente por série. Só + − × ÷ e raiz, então o mesmo universo em toda máquina.

## Custo
Setor mais denso (no teto, 4.000 estrelas): ~1 ms (aceite: 5 ms). Um milhão de estrelas percorridas com menos de 50 MB alocados.

## O sorteio contra o que se observa
Gigantes de 30 a 6.000 Terras por 100 estrelas, em 1.000 de 0,8 a 1,2 massa solar: 18 entre 2 e 8 UA e 7 entre 8 e 32 UA. A California Legacy Survey
mede cerca de 14 e 9 ([Fulton et al. 2021](https://arxiv.org/abs/2105.11584)). Cinturão de gelo: 58%. Herschel vê disco em 17% das estrelas F a K,
mas só os mais brilhantes, e o de Kuiper fica perto da mediana ([Sibthorpe et al. 2018](https://arxiv.org/abs/1803.00072)). Cinturão de asteroides: 8%; não há medida de
quantas estrelas têm um. As taxas ficam como estão: a maioria das casas sorteadas não tem gigante, e por isso os mundos do menu declaram o seu sistema.

O centro da galáxia não tem disco fino, como Sgr A*: cai pouco gás (5 a 10 bilionésimos de Sol por ano) e ele quase não brilha
([EHT 2022](https://discovery.ucl.ac.uk/id/eprint/10149326/)). Disco brilhante aparece em buraco negro de estrela: uns 9 a menos de 160 anos-luz de casa.
