# Criação e parentesco (`FamilyRules.Kin`)

> Quem cria a criança, o que a família dela herda e ensina, e o que acontece quando alguém larga a casa ou funda outra vila (#173).
> Dado em `KinRules` (`src/LivingWorld.Domain/Population/Family/`), bloco opcional `Kin` do cenário; `"Enabled": false` desliga e o
> mundo volta ao hash de antes. Medição por mecanismo: `LW_KIN=off|-serve|-teach|-social|-inbreeding|-shelter|-founding`.

## Criar-se em outra casa
- O contrato de criado é o do [casamento tardio](late-marriage.md), agora a partir dos 12 anos (`ServeFromAge`). Sai quem a casa não
  sustenta (muitos filhos, pouca comida) para quem precisa de braço; entre casas parecidas, pesam o laço das famílias e a oficina
  própria do dono, que ensina o ofício.
- Quem serve aprende o ofício da casa em que está, com o dono por mestre (`ServiceTeaches`); acabado o contrato, leva a habilidade.
- Fontes: em Londres, 1575–1810, o aprendiz entrava com 17,4 anos em média no começo e 14,7 no fim (Wallis, Webb e Minns 2010,
  22.156 contratos); Laslett fala em sair de casa a partir dos 12. Os 12 anos são o piso dessa faixa.

## O pai que cria (`SocialFather`)
- O vínculo de sangue (`FatherId`) nunca muda. Ao lado dele a pessoa pode ter um pai social: o marido da mãe no nascimento, se o filho
  é de outro (`HusbandIsFather`: o costume europeu presumia pai o marido), ou o padrasto depois de `RearingYearsToBeFather` anos na
  mesma casa.
- Consumidores: herança (`EstateSystem`: do marido presumido pai sempre; do padrasto só com `StepchildrenInherit`), luto e memória
  (`LifeEventIntake`), a pressão pelo ofício do pai (`VocationMechanic`), o acolhimento do órfão, o dote e a volta à casa dos pais.
- Pai que mora em outra casa ainda pesa na escolha do ofício, com parte da força (`AbsentFatherPressure`).
- Filhos de outro pai entre os nascidos de casadas: 0,4% a 0,8% nas medidas do mundo, com 0,5 a 1,6% nas genealogias dos Países Baixos em 500
  anos (Larmuseau e outros 2019).

## Casos extraconjugais (`AffairPerYear`)
Com a regra, a chance por ano de um casado começar um caso cai de 0,05 para **0,02**. Nas pesquisas, 23% dos homens e 12% das mulheres já
tiveram um (Wiederman 1997, Estados Unidos; não há medida de época). A 0,05 a vila dava 34% e 31%; a 0,025, 25% e 21%. Os dois sexos ficam
mais perto um do outro do que na fonte, porque na vila pequena quase todo caso é entre dois casados. A descoberta (metade dos casos) fica
como estava: não há fonte de época para ela.

## Filhos de parentes (`InbreedingVitalityLoss`)
- A vitalidade da criança cai `240 × F`, com F o coeficiente de endogamia pela genealogia (primos: 1/16 → 15 pontos). Com o peso da
  vitalidade na mortalidade (0,4 por 50 pontos), a perda é de 12% de risco a mais até a idade adulta: perto de 3,5 a 4,4 pontos
  a mais de mortos antes de crescer.
- Fontes: 3,5% a mais entre filhos de primos (Bittles e Black 2010); 4,4% (Bittles e Neel 1994). O coeficiente é a conta inversa.

## Largar a família sem outra cidade
Sem outro povoado, quem abandona a casa procura teto na mesma vila: um parente; senão, quem mais gosta dele e tem casa (o amante
inclusive). Sem ninguém, segue só e sem teto, como antes. Com outro povoado, vai embora para ele, como antes.

## Fundar outra vila
- A cidade-filha nasce só com gente que a sustente: `FoundingFamilies` famílias (casal, ou adulto com criança) e `FoundingPeople`
  pessoas (escolha, sem fonte: três famílias dividem a lavoura e dão par aos filhos). O criado não conta: ele volta para a casa dele.
- Conta quem **mora** no aglomerado, esteja em casa ou no trabalho; quem só passa por ali não conta.
- Cada chefe responde uma vez por ano se vai (abertura e ambição contra aversão a risco; os pais que ficariam pesam contra); de
  despensa vazia ninguém sai para começar do zero. As famílias de um mesmo teto seguem a maioria. Se as que vão não bastam, a vila não nasce, e o aglomerado pode tentar de novo no mês seguinte.
- Encostado na mãe, o aglomerado continua parte dela: a vila nova seria unida a ela no mês seguinte.
- Teto onde mora um adulto conduzido por jogador fica com a mãe (#923); teto de onde alguém está preso também fica (#165).

## Medida
Vila padrão, 20 sementes × 100 anos: irmãos criados separados por 12 meses ou mais, 6,2% sem a regra → **35,0%** com ela; nenhuma vila
extinta. Ao lado, as medidas com fonte: 57,0% dos jovens de 15 a 24 anos servindo (Kussmaul 1981: ~60%) e 28,5% das casas com criado
(Laslett 1972: 28,5%). A primeira medida dava 61,8% de irmãos separados porque servia gente demais (78,5% dos jovens, 56,6% das casas).
A faixa do teste está em `tests/baselines/siblings-apart.json`.

Vilas novas em `default.json`, sem a regra → com ela: 100 pessoas, 8 sementes × 10 anos: 10 → **0**; 8 das 10 nunca tiveram ninguém e as outras duas
tiveram um morador. 400 pessoas, 4 × 30 anos: 5 → **0**; uma só teve gente (até 12, 3 no fim). Eram aglomerados de oficinas, não cidades. Num motor
anterior, em que famílias iam morar longe (20 × 10 anos): 157 → 26, nascidas com menos de 12 pessoas 153 → **0**, mundos extintos 4 → **0**.
Fundar de verdade, com famílias que saem por falta de terra, ainda não existe no motor: é a [#1265](https://github.com/AlanEdward19/LivingWorld/issues/1265).
