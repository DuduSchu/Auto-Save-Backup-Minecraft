# Monitor: cópia automática ao fechar o Minecraft

O monitor fica aberto em segundo plano, sem janela, e chama o `backup.ps1` em dois momentos:

| Quando | O que acontece |
|---|---|
| **O jogo e o launcher fecham** | Espera os arquivos do save ficarem 10 segundos sem gravação e faz a cópia, se a sessão passar dos [mínimos](../README.md#quando-uma-cópia-é-feita). |
| **Você entra no Windows** | Faz uma cópia que **não apaga nenhuma cópia antiga**, porque o save pode ter sido danificado por uma queda de luz. |

Ele só lê a pasta do jogo: nunca altera nem apaga saves ou cópias.

## Como ativar

1. Dê dois cliques em `fazer-backup.bat`. Na primeira vez, ele cria o `config.ini`.
2. Confira se a cópia funcionou.
3. Dê dois cliques em `ligar-monitor.bat`. Deve aparecer **Monitor LIGADO**.
4. Teste: abra o Minecraft, entre em um mundo, feche o jogo e o launcher e espere cerca de 1 minuto.
5. Dê dois cliques em `status-monitor.bat`. O log deve mostrar **Cópia concluída (fechamento)** ou, em sessão curta, **Nenhuma cópia nova**.

Não precisa de administrador. Se mover a pasta do programa, use `ligar-monitor.bat` de novo.

## Como desligar

Dê dois cliques em `desligar-monitor.bat`. Ele também deixa de iniciar com o Windows, e as cópias já feitas continuam guardadas.

## Onde ver o que foi feito

O log fica em `%LOCALAPPDATA%\BackupMinecraft\monitor.log` (cole esse caminho no Explorador de Arquivos).

- **A cópia falhou:** o monitor tenta 3 vezes e depois a cada 30 minutos, por exemplo enquanto o HD externo estiver desconectado.
- **Launcher aberto:** a cópia espera ele fechar. Se o PC for desligado antes, ela é feita ao ligar de novo, como cópia normal.
- **Dois Minecraft abertos:** a cópia só acontece quando os dois fecharem.

## Ajustes opcionais

Acrescente ao fim do `config.ini` só o que quiser mudar e desligue e ligue o monitor. Os valores são em segundos, menos `tentativas`:

```ini
[monitor]
intervalo = 5
tempo_sem_gravacao = 10
espera_maxima = 300
espera_nova_tentativa = 60
tentativas = 3
espera_longa = 1800
```

## Testes

Usam um jogo, um mundo e pastas fictícios:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests\testar-monitor.ps1
```
