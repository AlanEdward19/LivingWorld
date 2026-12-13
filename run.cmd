@echo off
REM Atalho para ligar so a API (sem abrir o jogo): o mesmo que `bash scripts/play.sh --api-only` no Git Bash.
REM Mesma porta (5214 ou a proxima livre), mesmo token de admin e mesmo api.state do Jogar.cmd (%APPDATA%\LivingWorld).
REM Para jogar, use Jogar.cmd. Precisa do Git for Windows (winget install Git.Git) e do .NET SDK 10.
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
"%LW_BASH%" scripts/play.sh --api-only %*
endlocal
