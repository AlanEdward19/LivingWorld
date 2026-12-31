# A vida em capítulos

A campanha de um personagem (#1435) é um bloco de dado: `Players.Campaign`, no pacote do herói ou no período. O motor não conhece história nenhuma;
ele lê o que já aconteceu e diz em que capítulo a pessoa está. Nada roda por tick e nenhum acontecimento nasce daqui.
O mundo só guarda, na hora da ordem, quantas vezes o jogador fez o que um objetivo conta (`CampaignDeeds`): reabrir não perde e outro mundo não vê.

## O dado

```json
"Players": { "Campaign": {
  "Bearer": "corpo-de-brasa",
  "Chapters": [
    { "Id": "a-outra-linhagem", "Name": "A outra linhagem", "Text": "Há quem guarde o mesmo fogo.", "Needed": 1, "Goals": [
      { "Id": "conhece", "Text": "Descubra quem é: {who}", "Counts": "knows:jato-de-cinza", "Where": "carrier:jato-de-cinza" },
      { "Id": "luta", "Text": "Lute corpo a corpo", "Counts": "did:Strike" }] }] } }
```

- **De quem é a história:** da primeira pessoa do mundo e de quem portar o poder `Bearer`. Assim, um personagem feito no criador com ele tem os mesmos capítulos.
- **`Needed`:** quantos objetivos fecham o capítulo; sem ele, todos os que o mundo permite.
- **`Times`:** quantas vezes (1 se faltar).

| `Counts` | O que conta |
|---|---|
| `mastery` | pontos de domínio do poder |
| `forms` · `form:<id>` | formas que sabe · se sabe esta |
| `power:<id>` · `knows:<id>` | se porta o poder · quantas pessoas que ela conhece o portam |
| `age` | anos de vida |
| `event:<A>\|<B>` | fatos da biografia (`WorldEventKind`), só os que pesam o bastante para entrar nela |
| `did:<a>\|<b>` | ordens aceitas do jogador a este corpo: o comando (`Strike`, `Form`), a ação (`work`) ou o verbo (`talk`, `lift`) |
| `tried:<comando>` | quantas coisas diferentes pediu assim (`tried:Form`: corpos vestidos) |

`Where` aponta onde aquilo está agora, no formato do passo das metas: `carrier:<poder>` (a pessoa viva mais perto que o porta; `{who}` vira o nome dela)
ou `source:<emissor>` (o lugar). Se o mundo não tem ninguém assim, o objetivo sai do capítulo em vez de prendê-lo.

## Sair do caminho

O que se faz fora da ordem conta quando o capítulo chega. Não há prazo, falha nem castigo. O mundo segue igual para quem ignora a história.
Um mundo salvo antes da campanha abre sem capítulos. Objetivo de namoro ou casamento não aparece para quem tem menos de 18 anos.
Um fato que se desfaz (perder o poder, esquecer alguém) pode reabrir um capítulo.

## Na tela

`GET /players/{id}/campaign` devolve `at` e `chapters`; dos capítulos por vir, só o nome. `client/godot/Scenes/campaign_book.gd` mostra o cartaz
quando o capítulo muda e a lista no alto da aba "Metas".

## Conferir

`bash scripts/test.sh --filter HeroCampaign1435` e `bash scripts/client-test.sh --files test_campaign_book`.
