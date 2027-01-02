# Fotos e vídeo do README e do site

Cada linha é uma vaga: troque o arquivo **com o mesmo nome e proporção**, e ele muda no README e no site. Depois rode
`bash scripts/site.sh`. Fotos são tiradas dentro do jogo, sem montagem. Limites: foto até 250 KB, animação até 3 MB, WebP.

| Arquivo | Tamanho | O que mostrar | Onde |
|---|---|---|---|
| `descent.webp` | 880×495, animado | um zoom só, do multiverso às lavouras | README, site |
| `fire.webp`, `house-fire.webp` | 880×495 animado; 1600×900 | a casa em chamas e os vizinhos; a foto serve a quem desliga animação | README, site |
| `owl-glide.webp`, `owl-towers.webp` | 880×495 animado; 1600×900 | o Corujão plana; a foto serve a quem desliga animação | README, site |
| `ten-bodies.webp` | 880×495, animado | o relógio do Nuno troca de corpo | README |
| `site-hero.webp`, `colliding-universes.webp` | 2560×1072; 1600×900 | a mesma cena do céu rachado: nunca as duas na mesma página | topo do site; README, wiki |
| `village-day.webp`, `home-night.webp`, `grave.webp` | 1600×900 | gente de dia, a casa por dentro, o túmulo com nome | README, site |
| `hidden-street.webp`, `magic-school.webp`, `lighthouse.webp`, `globe.webp` | 1600×900 | lugares que pedem para entrar | README, site |
| `world-embers.webp`, `world-hours.webp`, `world-threads.webp`, `world-sunset.webp` | 16:9, de 1040 a 1600 | um herói de cada mundo com poderes; a última só pequena | README, site |
| `neighbor.webp`, `speedster.webp` | 1600×900 | o vizinho do herói; quem corre, nunca o destaque | README, site |
| `newspaper-{en,pt}.webp`, `phone-{en,pt}.webp` | recorte da janela | só onde o texto dá para ler, na língua da página | wiki |
| `planet.webp`, `black-hole.webp`, `origin-escape.webp` | 1200×675; a última 1600×900 | o planeta, o buraco negro, a fuga da nave | README, site |

Cada legenda deixa uma pergunta ou um risco no ar. Nunca uma vista vazia.

**Vídeo com som**: o README do GitHub só toca animação WebP. No site cabe um MP4 (até 15 MB) aqui nesta pasta, com
`<video src="media:trailer.mp4" controls width="1280" height="720"></video>` em `site/content/{en,pt}/index.html`.

**Desenhos**: `logo-*.svg` e `cover-*.svg` (capa do README). A prévia de compartilhamento é `site/static/og.jpg` (1200×630); a do
próprio repositório se envia à mão, em Settings › General › Social preview, com o mesmo arquivo.
