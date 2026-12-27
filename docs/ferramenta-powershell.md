# Ferramenta em PowerShell

> Esta é a versão anterior, sem janela. Quem está começando deve usar o [Estrato](../README.md), que faz o mesmo e mais, e aproveita as cópias daqui.

Copia os seus mundos (saves) de **Minecraft Java no Windows** automaticamente **depois que você fecha o jogo e o launcher**. Se um mundo se perder por erro, queda de luz, exclusão acidental ou atualização, você volta para uma cópia recente.

- **Seu mundo não é alterado pela cópia:** o programa só lê os arquivos.
- **Toda cópia é conferida** antes de ser considerada pronta.
- **Não precisa instalar nada:** usa o PowerShell, que já vem no Windows.
- **Não funciona com o Minecraft Bedrock.**

> ⚠️ **Versão nova.** Os testes automáticos usam mundos fictícios; falta testar com o jogo de verdade. Até você confirmar que funciona no seu PC, mantenha também uma [cópia manual](#cópia-manual-plano-b).

## 1. Instalar

1. Na [página do projeto](https://github.com/DuduSchu/Auto-Save-Backup-Minecraft), clique em **Code > Download ZIP**.
2. Clique com o botão direito no arquivo baixado e escolha **Extrair Tudo**.
3. Coloque a pasta em um lugar definitivo, como `Documentos\BackupMinecraft`.
4. **Feche o Minecraft** e dê dois cliques em **`COMECE-AQUI.bat`**.
   - Se o Windows mostrar um aviso de proteção, clique em **Mais informações > Executar assim mesmo**. Ele aparece porque o arquivo veio da internet.
5. Espere aparecer **TUDO PRONTO**.

Esse arquivo cria a configuração e a pasta das cópias, faz a primeira cópia e liga a cópia automática. Não precisa ser administrador. Use-o de novo se atualizar o programa ou mudar a pasta de lugar.

**Para confirmar que funciona:** entre em um mundo, feche o jogo **e o launcher**, espere cerca de 1 minuto e abra `status-monitor.bat`. Deve aparecer **Cópia concluída (fechamento)** ou, se a sessão foi curta, **Nenhuma cópia nova**.

## 2. Configurar (opcional)

Só mexa se quiser mudar algo. Abra o `config.ini` no Bloco de Notas, ajuste, salve e abra `ligar-monitor.bat` para valer.

| Opção | Para que serve | Valor do modelo |
|---|---|---|
| `pastas_dos_saves` | Onde ficam os mundos | Pasta padrão do Minecraft Java |
| `destino` | Onde guardar as cópias | `E:\Backups Minecraft` |
| `copias_para_guardar` | De quantos dias guardar cópia, para cada mundo | `5` |
| `minutos_minimos` | Sessões mais curtas não geram cópia automática | `10` |
| `mudanca_minima_mb` | Mudanças menores, em MB, não geram cópia automática | `1` |
| `espera_launcher_minutos` | Quanto esperar o launcher fechar (`0` = o tempo que for) | `0` |
| `destino_extra` | Segundo lugar para a cópia mais nova (opcional) | Desativado |
| `copias_no_extra` | De quantos dias guardar cópia no segundo lugar | `3` |

### Quando uma cópia é feita

- **Uma por dia:** a cópia nova substitui a anterior do mesmo dia, só depois de conferida. Isso vale também para a cópia manual.
- **Dias sem jogar não contam:** com `5`, ficam os 5 últimos dias em que houve cópia.
- **Nada se perde por ter sido pulado:** os minutos e as mudanças se somam até a próxima cópia.
- **O 1 MB mede o que mudou por dentro dos arquivos**, porque o Minecraft pode regravar um arquivo sem mudar o tamanho dele.
- **`fazer-backup.bat` ignora os mínimos:** copia sempre que algo mudou.

**Atenção:** ao passar do limite, o programa apaga as cópias mais antigas que ele mesmo fez. Use uma pasta só para ele, separada das cópias feitas à mão. Em um PC onde o Estrato já foi configurado, ele não apaga nada: quem cuida das cópias antigas é o Estrato.

**Modpacks do CurseForge (opcional):** ficam de fora, porque podem ser muito pesados. Para incluí-los, apague o `;` da linha `; %USERPROFILE%\curseforge...` e mantenha os espaços do começo. Desativar de novo não apaga as cópias já feitas, mas só dá para restaurá-las com a linha ativa.

**Google Drive (opcional):** instale o aplicativo Google Drive para computador. Depois, apague o `;` do início da linha `destino_extra` e confira a letra do disco e o nome da pasta.

## 3. Onde ficam as cópias

```text
E:\Backups Minecraft
├── LISTA DE COPIAS.txt
└── nome do mundo
    ├── 2026-12-23_21-10-05.zip
    └── 2026-12-24_19-39-45.zip
```

- **O nome é ano-mês-dia_hora-minuto-segundo.** Começando pelo ano, a ordem por nome é também a ordem das datas.
- **`LISTA DE COPIAS.txt`** mostra tudo da mais nova para a mais antiga, no formato `24/12/2026 às 19:39:45`. O programa a atualiza sozinho.
- **Não renomeie os arquivos `.zip`:** o programa usa o nome para saber a data.

## 4. A cópia automática

Um pequeno programa, o **monitor**, fica em segundo plano e percebe quando o jogo fecha. Sem ele, seria preciso abrir `fazer-backup.bat` toda vez. Ele inicia com o Windows e também faz uma cópia nesse momento, para o caso de ter faltado luz com o jogo aberto. Essa cópia não apaga nenhuma antiga.

| Arquivo | Para que serve |
|---|---|
| `fazer-backup.bat` | Faz uma cópia agora |
| `status-monitor.bat` | Mostra se a cópia automática está ligada e o que ela fez |
| `ligar-monitor.bat` | Liga de novo, ou aplica mudanças do `config.ini` |
| `desligar-monitor.bat` | Desliga; as cópias já feitas continuam guardadas |

Mais detalhes em [docs/monitor.md](monitor.md).

## 5. Restaurar um mundo

1. **Feche o Minecraft.**
2. Dê dois cliques em `restaurar-save.bat`.
3. Digite o número da cópia desejada. A mais nova aparece primeiro. Para desistir, aperte Enter sem digitar nada.
4. Confira o mundo mostrado e digite `RESTAURAR`, em maiúsculas.
5. Abra o jogo e veja se está tudo certo.

- **O mundo atual não é apagado.** Ele vai para a pasta `restauracao_de_saves`, ao lado da pasta `saves`. Ela ocupa espaço até você apagá-la.
- **Cópia marcada como SUSPEITA:** foi feita ao ligar o PC ou de um mundo que parecia danificado. Prefira outra, se houver.

## Se algo der errado

| Mensagem ou situação | O que fazer |
|---|---|
| **Não achei a configuração** | Falta o `config.exemplo.ini` na pasta. Baixe o programa de novo. |
| **Minhas mudanças no `config.ini` não valem** | Confira se o nome é `config.ini`, e não `config.ini.ini` ou `config.ini.txt`. |
| **Esperando o launcher do Minecraft fechar** | Feche o launcher. Se o PC for desligado antes, a cópia é feita ao ligar de novo. |
| **O disco do destino não está disponível** | Conecte o HD externo ou pendrive e confira a letra dele no `config.ini`. |
| **O mundo está aberto ou sendo gravado** | Feche o jogo, espere um pouco e tente de novo. |
| **Falta espaço no destino** | Libere espaço ou diminua `copias_para_guardar`. |
| **A cópia automática não aconteceu** | Abra `status-monitor.bat` e leia as últimas linhas. Com o disco desconectado, o monitor continua tentando sozinho. |

## Cuidados importantes

- **Guarde as cópias em outro disco.** Se a cópia ficar no mesmo disco do jogo e ele falhar, você perde os dois.
- **Teste uma restauração de vez em quando,** de preferência com um mundo sem importância.
- **Nunca envie saves para este repositório.** Ele é **público**: qualquer pessoa pode ver e baixar o que estiver aqui, e apagar depois não garante que ninguém copiou.

## Cópia manual (plano B)

**Copiar:**

1. Feche o Minecraft.
2. Aperte `Windows + R`, cole `%APPDATA%\.minecraft\saves` e aperte Enter.
3. Copie a **pasta inteira** do mundo para outro disco e ponha a data no nome, por exemplo `MeuMundo_2026-12-24`.

**Restaurar:**

1. Feche o Minecraft.
2. Mova o mundo atual para fora da pasta `saves`, sem apagar.
3. Copie o backup para dentro de `saves` e devolva o nome original, sem a data.
