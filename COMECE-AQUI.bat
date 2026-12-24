@echo off
rem Dois cliques: cria a configuracao, faz a primeira copia e liga a copia automatica.
rem Pode ser usado de novo a qualquer momento, por exemplo depois de atualizar ou mudar a pasta de lugar.
title Backup de saves do Minecraft

rem Aberto de dentro do ZIP, o Windows nao encontra os outros arquivos
if not exist "%~dp0backup.ps1" goto semextrair
if not exist "%~dp0monitor.ps1" goto semextrair

echo Passo 1 de 2: fazendo a primeira copia dos seus mundos...
echo.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0backup.ps1"
set RESULTADO=%errorlevel%
echo.
if "%RESULTADO%"=="2" goto configuracao
if "%RESULTADO%"=="3" goto emuso

echo Passo 2 de 2: ligando a copia automatica...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0monitor.ps1" -Acao Ligar
if errorlevel 1 goto monitor
echo.
if not "%RESULTADO%"=="0" goto parcial
echo TUDO PRONTO. Pode jogar: a copia e feita sozinha depois que o jogo e o launcher fecham.
echo Nao apague nem mude esta pasta de lugar. Se mudar, abra este arquivo de novo.
goto fim

:semextrair
echo Faltam arquivos do programa. Clique com o botao direito no ZIP, escolha "Extrair Tudo"
echo e abra o COMECE-AQUI da pasta extraida.
set RESULTADO=1
goto fim

:configuracao
echo NAO TERMINOU. Resolva o problema mostrado acima e abra este arquivo de novo.
echo As pastas podem ser trocadas no arquivo config.ini, com o Bloco de Notas.
goto fim

:emuso
echo NAO TERMINOU. Feche o Minecraft, espere um pouco e abra este arquivo de novo.
goto fim

:monitor
set RESULTADO=1
echo NAO TERMINOU. A copia automatica nao ligou. Veja a mensagem acima.
goto fim

:parcial
echo ATENCAO: a copia automatica esta ligada, mas algum mundo ficou sem copia.
echo Procure FALHOU ou Aviso nas mensagens acima.

:fim
echo.
pause
exit /b %RESULTADO%
