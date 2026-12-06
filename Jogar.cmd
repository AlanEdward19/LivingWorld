@echo off
REM Living World: duplo clique aqui (Windows) para jogar. Liga o mundo, abre o jogo e, ao fechar o jogo, desliga o que ligou.
REM E o mesmo que rodar `bash scripts/play.sh` no Git Bash (o Jogar.command do macOS). Precisa do Git for Windows.
setlocal
cd /d "%~dp0"
set "LW_BASH=%ProgramFiles%\Git\bin\bash.exe"
if not exist "%LW_BASH%" set "LW_BASH=%LocalAppData%\Programs\Git\bin\bash.exe"
if not exist "%LW_BASH%" (
  echo Falta o Git for Windows ^(Git Bash^). Instale com: winget install Git.Git
  pause
  exit /b 1
)
set "LW_PAUSE_ON_ERROR=1"
"%LW_BASH%" scripts/play.sh %*
endlocal
