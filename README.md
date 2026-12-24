# Backup de saves do Minecraft

Ferramenta para copiar o seu mundo (save) de Minecraft automaticamente **toda vez que você fecha o jogo**. Se o mundo se perder por erro, queda de luz, exclusão acidental ou atualização, você volta para uma cópia recente.

> ⚠️ **Projeto em construção.** Ainda não há programa para instalar neste repositório. Enquanto isso, proteja seu mundo com a [cópia manual](#proteja-seu-mundo-hoje-cópia-manual).

## O que já funciona

| Recurso | Situação |
|---|---|
| Guia de cópia e restauração manual | ✅ Disponível (esta página) |
| Programa que copia o save | 🕒 Planejado |
| Cópia automática ao fechar o jogo | 🕒 Planejado |
| Restauração pela ferramenta | 🕒 Planejado |

## Proteja seu mundo hoje: cópia manual

Este passo a passo é para Windows e não exige instalar nada.

### 1. Encontre a pasta dos mundos

Aperte `Windows + R`, cole o caminho da sua edição e aperte Enter:

| Edição | Caminho |
|---|---|
| **Java** (local padrão) | `%APPDATA%\.minecraft\saves` |
| **Bedrock** 1.21.120 ou mais nova | `%APPDATA%\Minecraft Bedrock\Users` |
| **Bedrock** anterior à 1.21.120 | `%LOCALAPPDATA%\Packages\Microsoft.MinecraftUWP_8wekyb3d8bbwe\LocalState\games\com.mojang\minecraftWorlds` |

- **Bedrock 1.21.120 ou mais nova:** abra a pasta com nome de números e siga por `games\com.mojang\minecraftWorlds`. Se houver mais de uma pasta com números, confira todas.
- **Java com outro launcher ou perfil personalizado:** os mundos podem estar em outro lugar. No jogo, selecione o mundo e use **Editar > Abrir pasta do mundo**.

Cada mundo é uma pasta. No Java, ela costuma ter o nome do mundo. No Bedrock, o nome é um código, e o arquivo `levelname.txt` dentro dela mostra o nome do mundo.

### 2. Faça a cópia

1. **Feche o Minecraft.** Copiar com o jogo aberto pode gerar uma cópia estragada.
2. Copie a **pasta inteira** do mundo, não só alguns arquivos.
3. Cole em **outro disco**, como um pendrive ou HD externo.
4. Coloque a data no nome da cópia, por exemplo `MeuMundo_2026-12-24`.

### 3. Restaure uma cópia

1. **Feche o Minecraft.**
2. Na pasta dos mundos, **mova o mundo atual para fora dela**, por exemplo para uma pasta na Área de Trabalho. Não apague: ele é sua garantia se a cópia tiver problema.
3. **Copie** (não mova) o backup para a pasta dos mundos.
4. Deixe a pasta restaurada com o mesmo nome que o mundo tinha antes, sem a data.
5. Abra o jogo e confira o mundo. Só depois decida o que fazer com a versão antiga.

## Como a ferramenta vai funcionar (planejado)

**Nada desta seção existe ainda.** As instruções exatas entram aqui quando cada parte ficar pronta.

| Etapa | O que está previsto |
|---|---|
| **Instalar** | Baixar a ferramenta deste repositório e seguir um passo a passo. |
| **Configurar** | Informar a pasta dos mundos, onde guardar as cópias e quantas manter. |
| **Ativar** | Deixar a ferramenta atenta ao fechamento do jogo para copiar sozinha. Também está prevista uma cópia ao ligar o PC, para os casos de queda de luz. |
| **Restaurar** | Escolher uma cópia e voltar para ela, guardando antes o mundo atual. |

## Cuidados importantes

- **Guarde as cópias em outro disco.** Se a cópia ficar no mesmo disco do jogo e ele falhar, você perde os dois.
- **Mantenha mais de uma cópia.** Se o mundo já estava com problema na última, você ainda tem as anteriores.
- **Teste uma cópia de vez em quando.** Backup que nunca foi testado pode falhar quando você precisar.
- **Nunca envie saves para este repositório.** Ele é **público**: qualquer pessoa pode ver e baixar o que estiver aqui, e apagar depois não garante que ninguém copiou.
