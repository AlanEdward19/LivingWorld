#!/usr/bin/env bash
# #694: a cena curta (10 a 15 s) de cada mundo de poder (docs/domain/hero-packs.md). Imprime o texto do `--steps`; grava quem chama o Godot.
# Uso: godot --path client/godot -- --steps "$(bash scripts/hero-packs-steps.sh <período>)"
# Tudo passa pelo motor, como o jogador faria: `power:<id>` usa o poder, `form:<id>` assume a forma, `key:SPACE` sobe no voo.
set -euo pipefail
world="${1:?diga o período: vale-da-brasa, bairro-das-horas, altos-do-varal, campina-do-poente ou noite-do-berco}"
case "$world" in
  vale-da-brasa) market="Armazém do Vale"
    show="key:F=2;form:brasa-acesa;wait:1.4;power:disparo-de-brasa;wait:0.9;power:feixe-da-aurora;wait:3.2;power:voo-de-brasa;key:SPACE=2;orbit:70,2.5" ;;
  bairro-das-horas) market="Mercado da Hora Certa"
    show="form:barro-antigo;wait:1.4;power:punho-de-barro;wait:1.6;form:lume-errante;wait:1.2;power:bola-de-lume;wait:1.2;form:trovao-oco;wait:1.2;power:trovoada;wait:1.8;form:asa-de-ardosia;wait:1.2;power:voo-de-ardosia;key:SPACE=2;orbit:50,1.5" ;;
  altos-do-varal) market="Mercado do Varal"
    show="form:traje-de-telhado;wait:1.2;power:salto-de-telhado;wait:2.6;power:balanco-no-fio;wait:2.6;orbit:90,0.6;power:balanco-no-fio;wait:2.6;power:novelo-de-impacto;wait:1.2;orbit:60,1.5" ;;
  campina-do-poente) market="Venda de Miudópolis"
    show="orbit:40,1;power:olhar-de-brasa;wait:1.8;power:sopro-de-inverno;wait:1.6;form:manto-do-poente;wait:1.4;power:voo-do-poente;key:SPACE=3;orbit:100,3" ;;
  noite-do-berco) market="Venda de Miudópolis"
    show="skip:18;orbit:60,3" ;; # a primeira noite: o berço cai e a vila vai olhar
  *) echo "período desconhecido: $world" >&2; exit 2 ;;
esac
printf '%s' "menu;wait:2;new;wait:2;period:$world;worldseed:694;step:4;createplay;wait:3;player:0;wait:1;guide:close;skip:0.4;clickgo:place=$market;closeall;cam:third;wait:1;rec:$world,1;$show;snap:$world|O melhor do mundo em uma cena;cut;quit"
