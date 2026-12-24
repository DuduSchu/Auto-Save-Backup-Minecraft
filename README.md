# Backup de saves do Minecraft

Copia os seus mundos (saves) de **Minecraft Java no Windows** automaticamente **toda vez que você fecha o jogo**. Se um mundo se perder por erro, queda de luz, exclusão acidental ou atualização, você volta para uma cópia recente.

- **Seu mundo não é alterado pela cópia:** o programa só lê os arquivos.
- **Toda cópia é conferida** antes de ser considerada pronta.
- **Não precisa instalar nada:** usa o PowerShell, que já vem no Windows.
- **Não funciona com o Minecraft Bedrock.**

> ⚠️ **Versão nova.** Os testes automáticos usam mundos fictícios; falta testar com o jogo de verdade. Até você confirmar que funciona no seu PC, mantenha também uma [cópia manual](#cópia-manual-plano-b).

## 1. Instalar

1. Nesta página, clique em **Code > Download ZIP**.
2. Clique com o botão direito no arquivo baixado e escolha **Extrair Tudo**.
3. Coloque a pasta em um lugar definitivo, como `Documentos\BackupMinecraft`. Se ela mudar de lugar depois, será preciso ativar de novo.

## 2. Configurar

1. Na pasta do programa, copie o arquivo `config.exemplo.ini` e dê à cópia o nome `config.ini`.
   - Se o Windows mostra só `config.exemplo`, sem o `.ini`, renomeie a cópia para `config`, também sem o `.ini`.
2. Abra o `config.ini` no Bloco de Notas, confira as opções e salve:

| Opção | Para que serve | Valor do modelo |
|---|---|---|
| `pastas_dos_saves` | Onde ficam os mundos | Pasta padrão do Minecraft Java e modpacks do CurseForge |
| `destino` | Onde guardar as cópias | `E:\Backups Minecraft` |
| `copias_para_guardar` | Quantas cópias boas manter de cada mundo | `10` |
| `destino_extra` | Segundo lugar para a cópia mais nova (opcional) | Desativado |
| `copias_no_extra` | Quantas cópias boas manter no segundo lugar | `3` |

**Atenção:** ao passar do limite, o programa apaga as cópias mais antigas que ele mesmo fez. Use uma pasta só para ele, separada das cópias feitas à mão.

**Google Drive (opcional):** instale o aplicativo Google Drive para computador. Depois, apague o `;` do início da linha `destino_extra` e confira a letra do disco e o nome da pasta.

## 3. Testar uma cópia

1. **Feche o Minecraft.**
2. Dê dois cliques em `fazer-backup.bat`.
3. Procure a mensagem **Cópia conferida** em cada mundo.

As cópias ficam em `destino\nome do mundo\data_hora.zip`. Se nada mudou desde a última, o programa avisa e não cria outra.

## 4. Ativar a cópia automática

1. Dê dois cliques em `ligar-monitor.bat` e espere aparecer **Monitor LIGADO**. Não precisa ser administrador.
2. Abra o Minecraft, entre em um mundo, feche o jogo e espere cerca de 1 minuto.
3. Dê dois cliques em `status-monitor.bat`. Deve aparecer **Cópia concluída (fechamento)**.

O monitor passa a iniciar com o Windows e também faz uma cópia nesse momento, para o caso de ter faltado luz com o jogo aberto. Essa cópia não apaga nenhuma antiga.

Para desativar, dê dois cliques em `desligar-monitor.bat`. As cópias já feitas continuam guardadas. Mais detalhes em [docs/monitor.md](docs/monitor.md).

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
| **Não achei a configuração** | Refaça o passo 2 e confira se o nome é `config.ini`, e não `config.ini.ini` ou `config.ini.txt`. |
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
