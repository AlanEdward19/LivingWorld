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
- Filhos de outro pai entre os nascidos de casadas: 0,7% no mundo medido. Fonte: 1,6% na média dos Países Baixos em 500 anos, perto de
  1% entre lavradores e artesãos e 0,5% no campo menos povoado (Larmuseau e outros 2019). O dado já caía na faixa: não mudou.

## Filhos de parentes (`InbreedingVitalityLoss`)
- A vitalidade da criança cai `240 × F`, com F o coeficiente de endogamia pela genealogia (primos: 1/16 → 15 pontos). Com o peso da
  vitalidade na mortalidade (0,4 por 50 pontos), a perda é de 12% de risco a mais até a idade adulta: perto de 3,5 a 4,4 pontos
  a mais de mortos antes de crescer.
- Fontes: 3,5% a mais entre filhos de primos (Bittles e Black 2010); 4,4% (Bittles e Neel 1994). O coeficiente é a conta inversa.

## Largar a família sem outra cidade
Sem outro povoado, quem abandona a casa procura teto na mesma vila: um parente; senão, quem mais gosta dele e tem casa (o amante
inclusive). Sem ninguém, segue só e sem teto, como antes. Com outro povoado, vai embora para ele, como antes.

## Fundar outra vila
- A cidade-filha nasce só com gente que a sustente: `FoundingFamilies` casas com casal ou crescidos dos dois sexos e `FoundingPeople`
  pessoas (escolha, sem fonte: três famílias dividem a lavoura e dão par aos filhos).
- Cada casa do aglomerado decide se vai (laço com quem fica, o que perde de comida e emprego). Se as que vão não bastam, a vila não
  nasce; quem fica segue na cidade-mãe, com a casa onde está.

## Medida
Tabela e pareados na entrega da #173; irmãos criados separados têm faixa em `tests/baselines/siblings-apart.json`.
