<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/media/cover-dark.svg"><img alt="Living World. Seven doorways, each opening onto a different world: a camp, a village, a castle, a universe, a city, a forest and another planet" src="docs/media/cover-light.svg" width="100%"></picture></p><h2 align="center">Any world. Any universe. Endless possibilities.</h2><p align="center"><b>If you can describe a world, you can switch it on.</b> A stone-age camp. A medieval valley. A city where one person can fly. A town on a planet you designed.</p><p align="center">Living World is a persistent life and society simulator with a 3D game client. People are born, work, fall in love, hold grudges and die in it, and it all keeps going whether you are watching or not. Watch from the stars, or become any one of them.</p>
<p align="center"><a href="https://github.com/AlanEdward19/LivingWorld/releases/latest"><b>Download</b></a> · <a href="#new-in-v020">What's new</a> · <a href="#play">Play</a> · <a href="#build-your-own-world">Build a world</a> · <a href="#how-it-works">How it works</a> · <a href="#whats-next">What's next</a> · <a href="docs/README.md">Docs</a> · <a href="CONTRIBUTING.md">Contributing</a></p><p align="center"><a href="https://github.com/AlanEdward19/LivingWorld/actions/workflows/ci.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/AlanEdward19/LivingWorld/ci.yml?branch=main&style=flat-square&label=CI"></a> <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-2f4577?style=flat-square"> <img alt="Godot 4.7" src="https://img.shields.io/badge/Godot-4.7-4f86b8?style=flat-square"> <img alt="Simulation: deterministic" src="https://img.shields.io/badge/simulation-deterministic-dd8d62?style=flat-square"> <img alt="LLM: optional" src="https://img.shields.io/badge/LLM-optional-a4553a?style=flat-square"></p><!-- Photo and video slots, sizes and shot list: docs/media/README.md. Replace a file under the same name and it changes here and on the site. -->
<p align="center"><img alt="One continuous camera move: linked universes, a galaxy, a solar system with a comet, a planet, then farmland around a town" src="docs/media/descent.webp" width="100%"><br><sub>From the multiverse to the fields around one town, in a single zoom. Captured in the game.</sub></p>

## New in v0.2.0
- **Six worlds to step into.** Career mode puts you in someone's body, with their family, their secret and their gift: a hidden school of magic, a cradle that falls from the sky, a young man from another planet.
- **A modern life.** Two big cities, a phone for messages, bills, jobs and places to rent, careers with ranks, and cars that stay on the street. There is a village by the sea, too. In the young man's world, a bullet train links three cities with wide avenues, and two dark cities lie down the road.
- **People who remember.** They ask for help with a real need, react when someone is hit, and carry their dead to a grave with a name. In four worlds, what they see can end up in the newspaper, even a masked hero's name.
- **Make your own powers.** Say what it does, watch it happen, try it yourself, then give it to anyone.
- **Years in seconds.** Ask for a year per second and the world runs as close to that as your computer can manage, or skip ahead to a date, a wedding or an epidemic and read what happened on the way.
- **Winter and fire.** In new villages and cities, homes need firewood and warm clothes. A lamp, lightning or a grudge can burn a house down while neighbors line up with buckets, and you can join them.
- **In English and Portuguese, on a keyboard or a gamepad,** with maps, a shortcut bar and a full home builder. [Everything new](https://alanedward19.github.io/LivingWorld/whats-new/) · [release notes](docs/release-notes/v0.2.0.md). The download button always gives the last published version.

## From the multiverse to a front door
Scroll out from a street and you reach the planet, then its star, the galaxy, and the other universes. Scroll back in and someone is still working the same field, in light that follows the hour and the weather, under drifting cloud shadows, until the lamps come on. The sky is not a backdrop: day length, year, seasons and tides are computed from the planet's size, tilt, orbit and moon. Change the numbers and you change the harvest.

| <img alt="A planet with clouds, a night side and an aurora near the pole" src="docs/media/planet.webp"> | <img alt="A black hole with a glowing accretion disk" src="docs/media/black-hole.webp"> |
|:---:|:---:|
| <sub>The planet a town lives on, with its own weather and aurora.</sub> | <sub>A black hole in the same universe. The galaxy grows from the world's seed.</sub> |
| <img alt="An orange sky and a low sun over a village street, with lit windows and people between the houses" src="docs/media/town-dusk.webp"> | <img alt="A blue river reflecting trees, with timber-framed houses on the bank above it" src="docs/media/river.webp"> |
| <sub>The same sky, seen from a village street.</sub> | <sub>The river below the houses.</sub> |

<p align="center"><img alt="The sky splits into glowing violet cracks and another universe's city towers hang through them, above a village house" src="docs/media/colliding-universes.webp" width="100%"><br><sub>Two universes can collide, and the street sees it first. Turn on <i>Timelines</i> in a new world.</sub></p>

## People, not props
Everyone has a body, needs, a temperament, a family, a job and a memory. They learn trades, earn wages, pay rent, marry, pass on their genes and grow old. Each one has a face, a build and hair of their own, drawn from the same seed as the rest of the world. Towns grow, shrink and found new towns. When the last witness dies, the facts turn into stories, and every retelling bends them a little more.

<p align="center"><img alt="People walking and working along a street of timber-framed houses while clouds move above" src="docs/media/town-day.webp" width="100%"><br><sub>An ordinary day in town. Nobody here is following a script. Captured in the game.</sub></p>

| <img alt="A woman in green, an old man leaning on a tool and a white-haired woman in front of a stone house" src="docs/media/people-close.webp"> | <img alt="A red-haired person and a white-haired person, both in straw hats, between wooden houses" src="docs/media/people-close-2.webp"> | <img alt="Three people with tools under a dark starry sky, with a lamp and a lit window nearby" src="docs/media/night-street.webp"> |
|:---:|:---:|:---:|
| <sub>Neighbors, each with a life of their own.</sub> | <sub>Click anyone to meet them, or become them.</sub> | <sub>The lamps are lit, and there is still work to do.</sub> |

## Powers are just data
<p align="center"><img alt="A small golden ship with a child inside flees a planet breaking apart in fire" src="docs/media/origin-escape.webp" width="100%"><br><sub>A world ends. One child gets out.</sub></p>

| <img alt="The ship burning through the upper atmosphere above clouds and continents" src="docs/media/origin-fall.webp"> | <img alt="Two people outside a farmhouse at sunset point at a bright streak in the sky" src="docs/media/origin-farm.webp"> |
|:---:|:---:|
| <sub>Falling toward someone else's sky.</sub> | <sub>Two people look up at the right moment.</sub> |

An origin, a gift, a weakness, a town that has to live with it. The four worlds below run on the same engine as the quiet medieval village. Their heroes, rivals, weaknesses and frightened neighbors come from JSON files. There is no code for any of them. The same generic rules cover flight, heat, speed, a thread that swings and a body that changes shape, for you and for everyone else.

| <img alt="A red-haired fighter firing a blinding beam of energy" src="docs/media/world-embers.webp"> | <img alt="A figure wrapped in teal flames on a city square while neighbors watch" src="docs/media/world-hours.webp"> |
|:---:|:---:|
| <sub><b>Ember Z.</b> Caio charges energy and earns four forms.</sub> | <sub><b>Nuno 12.</b> Twelve bodies: his grandfather's watch lends him each one for three minutes.</sub> |
| <img alt="A young woman shooting a white thread across a paved square" src="docs/media/world-threads.webp"> | <img alt="A man in a straw hat with a golden aura firing heat from his eyes" src="docs/media/world-sunset.webp"> |
| <sub><b>The Incredible Web Girl.</b> Lívia has a light body, a strong thread, and a shiver before danger.</sub> | <sub><b>League of Supers.</b> Elias came from another planet: raised by a family here, built for another gravity.</sub> |
| <img alt="A fair-haired runner crossing a paved square with thin glowing lines trailing behind" src="docs/media/speedster.webp"> | <a href="#build-your-own-world"><b>Yours?</b></a> |
| <sub><b>A runner.</b> So fast that the world slows down around him.</sub> | <sub>Describe it in a file, like the others.</sub> |

## Build your own world
Start from a prehistoric, medieval, modern, futuristic or creature setting, then change the map, the people, the prices, the powers, the planet or the sky. This is Elias's heat vision, above, straight from [`filho-do-poente/pack.json`](scenarios/packs/filho-do-poente/pack.json):

```json
{
  "Id": "olhar-de-brasa", "Source": "sangue de Kriptar", "Mode": "Active", "Reliability": "Guaranteed",
  "Effects": ["combat.beam:calor:70:26"], "Costs": ["energy.spend:12"],
  "IntrinsicVulnerabilities": ["caco-do-poente:3", "caco-de-cinza:2", "caco-de-aurora:1", "caco-de-geada:1", "caco-de-ouro:1", "caco-de-breu:1"], "Manifestations": ["força que não é daqui"],
  "Cast": {"EffectId": "olhar-feixe", "WindupMs": 250, "DurationMs": 900, "CooldownMs": 1500},
  "Energy": {"Max": 1, "MasteryPerUse": 1}
}
```

It has a cost, a cooldown, practice that improves it, six kinds of stone that affect him, and a visible sign the town can react to. Packs combine the effects the engine already knows; a brand-new kind of effect still needs code. A complete fifth world, ready to paste, is in [hero-packs.md](docs/domain/hero-packs.md), and the file format is in [packs.md](docs/domain/packs.md).

## How it works
<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/media/engine-diagram-dark.svg"><img alt="World data enters a deterministic engine, the only part that writes the world. The Godot client sends orders and shows the result. An optional language model proposes words that the engine checks, and cannot write to the world." src="docs/media/engine-diagram-light.svg" width="100%"></picture></p>

- **Same seed, same world.** Run the same scenario for the same time and you get a byte-identical world, checked by hash. The baseline is 100 people in a village for 100 years.
- **Everything has a cause.** Prices, marriages, migrations and new towns come out of the simulation, and an event log records why. Nobody writes the plot.
- **You can open a mind.** Pick a person and see what they noticed, how they weighed it and what they chose.
- **The language model only talks.** Connect one and people answer in their own words, from what they know. Leave it out and they still talk. Either way, [it never writes to the world](rules/llm-boundary.md).

## Play
**[Download the latest build](https://github.com/AlanEdward19/LivingWorld/releases/latest)** for Windows, Linux or macOS. Unzip it and open the game. The world server is inside and starts by itself, so there is nothing else to install. Your worlds are stored outside the game folder and stay there when you update.

The build is not signed yet, so your system warns you the first time. **Windows:** open `LivingWorld.exe`, then choose *More info* and *Run anyway*. **macOS:** move `LivingWorld.app` to Applications and try to open it. If macOS blocks it, right-click the app and choose *Open*, or allow it in *System Settings › Privacy & Security*. **Linux:** run `LivingWorld.x86_64`.

Click a person to meet them, press **E** to become them, **Tab** for who you are and **?** for the controls that apply now. More: [first run](client/godot/README.md), [controls](client/godot/docs/controles.md), [server and AI conversations](docs/server.md).

**Run it from source.** Install the [.NET 10 SDK](https://dotnet.microsoft.com/download), [Godot 4.7](https://godotengine.org/download) and, on Windows, [Git](https://git-scm.com/) (for Git Bash).

```bash
git clone https://github.com/AlanEdward19/LivingWorld && cd LivingWorld && bash scripts/play.sh
```
Or double-click `Jogar.cmd` on Windows, `Jogar.command` on macOS. Changing the code? `bash scripts/verify.sh` is the gate and must exit 0; every other command is in [scripts](scripts/README.md).

## What's next
- **Bigger collisions.** Watch the other planet close in from every view, down to the street ([#1182](https://github.com/AlanEdward19/LivingWorld/issues/1182)), and let the right person hold it back with their own hands ([#1184](https://github.com/AlanEdward19/LivingWorld/issues/1184)).
- **More ways through time.** Today a power or an object can open a passage, with a cost and a risk. A machine you build and a rift in the world come next ([#1168](https://github.com/AlanEdward19/LivingWorld/issues/1168)).
- **Deeper civilizations.** Peoples that change across the ages, with their politics, religion and technology ([#333](https://github.com/AlanEdward19/LivingWorld/issues/333)).
- **Rough edges in this build.** The first time you enter a world the picture can freeze for about three seconds ([#1389](https://github.com/AlanEdward19/LivingWorld/issues/1389)).

Phases and acceptance criteria live in the [ROADMAP](ROADMAP.md). Images are captured in the game. The powered worlds and the farmhouse scene were captured before the current character models.

## Contributing
Issues and pull requests are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md), open an issue before a big idea, and report vulnerabilities privately ([SECURITY.md](SECURITY.md)). Internal docs are written in Portuguese: [domain](docs/README.md) · [decisions](docs/adr/) · [engine rules](rules/) · [scripts](scripts/README.md) · [AI agents](AGENTS.md).

## License
All rights reserved ([LICENSE](LICENSE)). The code is public to read; copying, modifying or distributing it requires written permission from the author.
