# ADR-0066: Pacote distribuível (zip por plataforma, servidor self-contained, dados do usuário, release por tag)

- **Status**: aceito
- **Data**: 2026-12-14
- **Decisores**: Alan Edward (dono), agente da #432

## Contexto
Até a #432 só dava para jogar a partir do repositório clonado, com .NET 10 SDK, Git Bash e o editor do Godot 4.7
(`scripts/play.sh`). O cliente não tinha presets de exportação, o `Contract/local_server.gd` só achava a API num caminho fixo
do repositório e não havia licença nem release. Quem não é desenvolvedor precisa baixar, extrair e abrir com dois cliques.

## Decisão
- **Um zip por plataforma** (`scripts/package.sh <windows|macos|linux>` → `artifacts/package/LivingWorld-<versão>-<plataforma>.zip`):
  pasta `LivingWorld/` com o cliente exportado em release (`client/godot/export_presets.cfg`, sem editor, sem `tests/`,
  `tools/` e `docs/`), `server/<rid>/`, `LICENSE` e `LEIA-ME.txt`.
- **Servidor self-contained por RID** (`dotnet publish -r <rid> --self-contained`, com `scenarios/` ao lado): win-x64,
  linux-x64, e no macOS osx-arm64 **e** osx-x64 (o .NET não gera binário universal; o cliente escolhe pelo processador).
  No macOS o `server/` fica dentro do `.app` (`Contents/Resources/server`; o codesign só aceita código em `Contents/MacOS`),
  porque o macOS pode abrir o `.app` de outro lugar (App Translocation); o `.app` é reassinado ad-hoc depois.
- **Achar o servidor**: `local_server.gd` procura primeiro `<pasta do executável>/server/<rid>/LivingWorld.Api[.exe]`
  (`OS.get_executable_path()`; no macOS `../Resources/server`), com `--contentRoot` na pasta dele; depois o binário de desenvolvimento pelo `dotnet`.
- **Dados do usuário**, os mesmos do `play.sh`: `%APPDATA%\LivingWorld` (Windows), `~/Library/Application Support/LivingWorld`
  (macOS), `$XDG_DATA_HOME` ou `~/.local/share/LivingWorld` (Linux); `LW_DATA_DIR` troca. Atualizar o jogo não toca nos mundos.
- **Desligar ao sair**: como no `play.sh` (salva e encerra só o processo que o jogo ligou). Se o jogo some sem desligar
  (travou, foi morto), a API vê que o `LW_OWNER_PID` não existe mais e para sozinha pelo caminho normal, salvando o mundo.
- **Release na tag**: `.github/workflows/release.yml` monta os três zips num push de tag `v*` (templates oficiais do Godot da
  mesma versão do CI) e os publica numa release do GitHub. Criar a tag é decisão do dono.
- **Licença**: todos os direitos reservados (`LICENSE`), em todo zip.

## Alternativas consideradas
- Exigir o runtime .NET instalado (framework-dependent): zip menor (~40 MB a menos), mas volta a pedir instalação.
- Single-file/trimmed: o trimming quebra EF Core e reflexão do ASP.NET; single-file não reduz o tamanho real. Fica para depois.
- Servidor embutido no Godot (C#/GDExtension): reescreveria o cliente e misturaria o motor com a apresentação (ADR-0022).
- Instalador (MSI/pkg/AppImage): mais um passo e mais uma ferramenta; o zip resolve o primeiro uso.

## Consequências
- **Positivas**: jogar sem SDK, Git nem Godot; o mesmo contrato cliente↔API do desenvolvimento; nenhum processo órfão.
- **Negativas / trade-offs**: zip de ~60 MB (Windows/Linux) e o dobro do servidor no macOS; sem assinatura de código o
  Windows (SmartScreen) e o macOS (Gatekeeper) avisam na primeira abertura (o `LEIA-ME.txt` explica).
- **Follow-ups**: assinatura e notarização (macOS) e Authenticode (Windows) (#471); o ícone saiu na #510
  (`client/godot/icon/`, `scripts/make-icon.sh`, gravado no `.exe` pelo próprio Godot, sem rcedit); validar os zips do CI nas três
  plataformas e o FPS do executável de release (#472). Atualizar é baixar o zip novo (sem atualização automática).
