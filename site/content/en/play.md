title: Your first hour
nav: How to play
desc: Download the game, create a small village, meet someone who lives there and step into their life.
---
## Download

[Get the latest build](https://github.com/AlanEdward19/LivingWorld/releases/latest) for Windows, Linux or macOS and unzip it. The world server comes inside and starts and stops with the game, so there is nothing else to install.

The build is not signed yet, so your system may warn you the first time:

- **Windows:** open `LivingWorld.exe`. If SmartScreen appears, choose **More info** and then **Run anyway**.
- **macOS:** move `LivingWorld.app` to Applications and try to open it. If macOS blocks it, right-click the app and choose **Open**, or allow it in **System Settings › Privacy & Security**.
- **Linux:** open `LivingWorld.x86_64`, or run `./LivingWorld.x86_64` in a terminal.

To update, download the new zip. Your worlds are stored outside the game folder and stay where they are.

### What is still rough

- The first time you enter a world, the picture can freeze for about three seconds.
- The interface is in Portuguese only.
- NPCs with super speed still walk to visits and shops, and nobody runs up walls or across water yet.

## Run from source

You only need this to follow development or change the game. Install:

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Godot 4.7](https://godotengine.org/download)
- [Git](https://git-scm.com/). On Windows, Git for Windows also brings the Git Bash that the launcher uses.

Then get the code and open the game:

```
git clone https://github.com/AlanEdward19/LivingWorld
cd LivingWorld
bash scripts/play.sh
```

Prefer to double-click? Use `Jogar.cmd` on Windows or `Jogar.command` on macOS, both in the project folder. The first run takes about a minute, because it compiles the world server. Closing the game also shuts that server down.

### If Godot is not found

The launcher looks in the usual places. If your Godot lives somewhere else, set `GODOT_BIN` to the full path of the executable and open the launcher again:

```
# Windows (cmd)
set GODOT_BIN=C:\path\to\Godot_v4.7-stable_win64.exe
# macOS and Linux
export GODOT_BIN=/path/to/Godot
```

## Create a world

The interface is in Portuguese for now, so the button names below come with a translation.

1. Choose **Novo mundo** (new world).
2. Pick a place. **Vila pequena** (small village) starts with 40 people, few enough to know by name. **Vila** has 150 and **Cidade** has 400.
3. Give it a name and a seed. The same seed always produces the same world.
4. Look over the plan and the summary, then create it. **Surpreenda-me** (surprise me) fills in the choices for you.

For a faster start, **Sandbox: casal** on the title screen opens a couple in a suburban house. You control either of them while the other lives on their own.

## Watch for a while

You begin above the village, as an observer. Before touching anything:

- Drag with the right mouse button to move and use the wheel to zoom.
- Press **N** to jump to the latest event, or **V** to let the camera follow events by itself.
- Click a person to open their sheet: family, home, work and recent history.
- Press **B** to see the decisions they made and what weighed on each one.
- Press **1** to **5** to change the speed of time, and **0** to pause.

## Become someone

With a person selected, press **I**. You are now in their body, in third person.

- Walk with **WASD** and look around with the mouse.
- Aim at something and press **E** to use it. Hold **E** to see every option.
- Eat, drink and sleep. The card on the screen shows the most urgent need.
- Press **J** for goals and diary, **O** for the career, and **I** for the backpack.
- Press **P** for the character menu, which is also where you leave the character.

![A character walking down a village street while neighbors work the soil](media:street.webp "Walking a village street in someone else's life.")

There is an important difference in how you leave. If you took over a person who already lived there, they pick their life back up. If you created your own character, that character leaves the world, and the people close to them notice the absence.

## Things to try next

- Double-click a building to go inside.
- Scroll out past the edge of the map until you reach space. **Esc** brings you home.
- Talk to someone with **T**. They may refuse if they are busy or do not like you.
- Start one of the [worlds with powers](page:wiki/powers).
- [Build a world of your own](page:create).

All the keys are on the [controls page](page:controls), and **F1** shows them inside the game.
