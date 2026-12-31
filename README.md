# Estrato

**Backup dos seus mundos de Minecraft Java no Windows, camada por camada.** Você fecha o jogo, e o Estrato guarda uma cópia sozinho. Se o mundo se perder por erro, queda de luz, exclusão ou atualização, você volta para o dia que quiser.

![Janela do Estrato com as cópias do mundo em camadas e o mapa do terreno explorado](docs/imagens/mundo.png)

Cada cópia é uma **camada de cobre**: nasce laranja e vai oxidando até o verde com o passar dos dias. Quanto mais grossa a camada, mais tempo ela cobre. Ao lado, o Estrato conta o que você jogou naquele período.

## Começar

1. Baixe o **`Estrato.exe`** na [página de versões](https://github.com/DuduSchu/Auto-Save-Backup-Minecraft/releases/latest) e abra.
   - O Windows pode mostrar um aviso azul, porque o programa é novo e não tem assinatura paga. Clique em **Mais informações > Executar assim mesmo**.
2. Confira a pasta das cópias. Ela é criada sozinha; não é preciso criar nada antes.
3. Clique em **Proteger meus mundos**.

Pronto. Depois disso, pode apagar o arquivo baixado: o programa se instala na sua conta do Windows, sem pedir administrador, e abre junto com o PC, ao lado do relógio.

**Já usava a ferramenta em PowerShell?** Só abra o Estrato. Ele aproveita a configuração e as cópias que você já tem e desliga o monitor antigo. Nenhum arquivo é apagado.

**Já tem o Estrato e quer atualizar?** Baixe o `Estrato.exe` novo na mesma página e abra. Ele troca a versão antiga sozinho e mantém seus ajustes e suas cópias.

## O que ele faz

| Função | Como funciona |
|---|---|
| **Copia sozinho** | Espera o jogo **e** o launcher fecharem e os arquivos pararem de ser gravados. |
| **Confere tudo** | Relê a cópia inteira do disco e compara com o original. Só depois ela substitui a anterior. |
| **Ronda das cópias** | Uma vez por dia, de preferência com o PC parado, relê uma cópia antiga. Se ela estragou, avisa antes de você precisar dela. |
| **Conta a história** | Cada cópia mostra quanto você jogou, as conquistas e as mortes desde a anterior. Antes de voltar no tempo, você vê o que deixa para trás. |
| **Percebe estragos** | Se o mundo ou um pedaço do terreno estiver danificado, avisa e fixa a última cópia boa. |
| **Percebe sumiços** | Se parte do terreno desaparecer, ou outro mundo ocupar a mesma pasta, avisa e fixa a última cópia do que havia antes. |
| **Percebe atualizações** | Quando o mundo muda de versão, fixa a última cópia da versão anterior. |
| **Volta no tempo** | Troca o mundo pela cópia escolhida. O atual não é apagado, e o botão **Desfazer** o traz de volta. |
| **Abre como outro mundo** | Cria um mundo separado a partir da cópia, com o nome que você escolher, para comparar ou pegar algo de volta. |
| **Reencontro** | Formatou o PC? Abra o Estrato, escolha a pasta das cópias, e um clique traz os mundos de volta, mesmo que o usuário do Windows tenha outro nome. |
| **Traz de volta mundo apagado** | Mundos que saíram do jogo, ou que perderam o arquivo principal, continuam na lista, com as cópias. |
| **Mostra o que mudou** | Um mapa do terreno explorado destaca os chunks que mudaram desde a cópia. |
| **Aponte o lugar** | Clique no mapa, ou digite o X e o Z do F3, e veja quais cópias têm outra versão daquele lugar. |
| **Ícone que mostra a situação** | Ao lado do relógio, ele fica cobre com tudo guardado e dourado, com um "!", quando falta algo. Passe o mouse para saber o quê. |
| **Deu ruim!** | Algo deu errado com o jogo aberto? Clique em **Deu ruim!** no Estrato, ou com o botão direito no ícone ao lado do relógio. Ele fixa a última cópia boa e, quando o jogo fechar, pergunta se você quer voltar para ela. |
| **O fundo da mina** | Embaixo da última camada, mostra quantas cópias ainda cabem no disco, e fica dourado quando restam 3 ou menos. |
| **Cadê o disco?** | Se o disco das cópias voltar com outra letra, como F: em vez de E:, o Estrato o reconhece e continua as mesmas cópias. |
| **Fixa e anota** | Uma cópia fixada nunca sai na limpeza. A nota ajuda a lembrar: "antes de mexer na redstone". |
| **Exclui a pedido** | O botão **Excluir** manda uma cópia para a Lixeira do Windows, depois de confirmar. |
| **Backup em nuvem** | Leva a cópia mais nova, e as fixadas que ainda não foram, também para a pasta do Google Drive, OneDrive, Dropbox ou iCloud Drive, ou para outra que você escolher (opcional). |

### Quando uma cópia é feita e quanto tempo fica

- **Uma por dia:** a nova substitui a do mesmo dia. Ficam os 5 últimos dias em que houve cópia; ao passar disso, a mais antiga é apagada.
- **Todas do dia (opcional):** cada sessão deixa a sua cópia, em ordem, sem substituir a anterior. Ficam as 10 últimas de cada mundo, ou outro número, e sempre a última de cada um dos 5 últimos dias em que houve cópia. Assim, um dia com muitas sessões não apaga os anteriores. Ocupa mais espaço. Na nuvem continua uma por dia.
- **Limite de tempo (opcional):** apaga também as cópias com mais de 30 dias, ou outro número. A última cópia boa de cada mundo fica sempre. Vem desligado, e só começa a apagar um dia depois de ligado.
- **Aviso antes de diminuir:** se um limite menor for apagar cópias, o Estrato mostra quais são e pede a confirmação.
- **Sessão com menos de 10 minutos ou mudança menor que 1 MB** não gera cópia, mas soma para a próxima.
- **Depois de uma queda de luz**, guarda o mundo como está, marca a cópia como suspeita e não apaga nenhuma outra.

Tudo isso pode ser mudado em **Ajustes**.

### Launchers

O Minecraft Launcher oficial já vem ligado. Se encontrar CurseForge, Prism Launcher, Modrinth App, ATLauncher, GDLauncher ou FTB App, o Estrato os lista em **Ajustes**, desligados, para você decidir. Outro launcher pode entrar por **Adicionar outra pasta de mundos**. Não funciona com o Minecraft Bedrock.

## Onde ficam as cópias

```text
E:\Backups Minecraft
├── LISTA DE COPIAS.txt
└── nome do mundo
    ├── 2026-12-23_21-10-05.zip      ano-mês-dia_hora-minuto-segundo
    ├── 2026-12-24_19-39-45.zip
    └── Fixadas
        └── 2026-12-01_20-00-00.zip
```

Cada mundo tem uma pasta com o nome dele, e cada cópia é um arquivo `.zip` ali dentro. O mundo do jogo não sai do lugar. São arquivos comuns: mesmo sem o Estrato, dá para abrir e copiar o mundo de dentro. Não renomeie, porque o programa usa o nome para saber a data.

## Cuidados

- **A limpeza automática não usa a Lixeira.** Para garantir uma cópia, clique em **Fixar**. A cópia fixada também fica na nuvem, se já tiver sido enviada para lá, e ocupa espaço até você soltá-la.
- **Se guardar todas as cópias do dia, não volte para uma versão anterior à 1.7.0.** Ela não conhece essa opção e, na cópia seguinte, deixaria só uma por dia.
- **Disco que muda de letra:** o Estrato o reconhece pelo número de série e pelas cópias que já estão nele. Se o disco for formatado ou clonado, escolha a pasta de novo em **Ajustes**. Pastas de rede e o disco do Google Drive não entram nessa busca.
- **Guarde as cópias em outro disco.** O Estrato já sugere um, se houver, e avisa quando as duas coisas estão no mesmo.
- **Depois de voltar no tempo**, o mundo trocado fica em `restauracao_de_saves`, ao lado da pasta `saves`, e ocupa espaço até você apagar.
- **Versão nova:** os testes usam mundos fictícios. Mantenha uma cópia manual até confirmar com o seu jogo.
- **Horas, conquistas e mortes** vêm das estatísticas que o próprio jogo grava no mundo. Se elas não existirem, a camada mostra o tamanho da cópia.
- **Aponte o lugar** compara blocos e baús, não animais nem quadros. O jogo também regrava lugares por onde você só passou, então pode aparecer cópia a mais.
- **Depois de formatar o PC**, o Estrato não troca um mundo que já esteja no jogo. Se houver outro com o mesmo nome, ele pede um nome novo.
- **Backup em nuvem:** o Estrato só grava na pasta do serviço. Quem envia é o aplicativo dele, que precisa estar instalado e com espaço na conta.
- **Privacidade:** o programa não usa internet nem envia nada. Este repositório é **público**: nunca coloque seus saves nele.

## Remover

Em **Ajustes > Remover do Windows**. Suas cópias e seus mundos continuam onde estão.

## Para quem quer mexer no código

O programa fica em [`app`](app), em C# com [Avalonia](https://avaloniaui.net/). Com o [.NET 10](https://dotnet.microsoft.com/download) instalado:

```powershell
dotnet test app/Estrato.Testes                              # roda os testes, só com mundos fictícios
dotnet publish app/Estrato -c Release -r win-x64 -o saida   # cria saida\Estrato.exe
```

O mapa do código, com o que cada parte faz e as palavras usadas nele, está em [ARQUITETURA.md](app/ARQUITETURA.md).

Para lançar uma versão, aumente o número em `app/Directory.Build.props`. Quando a mudança chega à `main`, o GitHub testa e publica o `.exe` sozinho.

A [ferramenta em PowerShell](docs/ferramenta-powershell.md) continua aqui e usa o mesmo formato de cópia.

## Inspirações e créditos

Nenhum código, imagem ou textura de outros projetos foi usado. As ideias vieram de olhar o que a comunidade já faz bem: a limpeza automática que poupa cópias especiais do [Advanced Backups](https://modrinth.com/mod/advanced-backups), a cópia ao fechar o jogo do [MineBackup](https://github.com/Leafuke/MineBackup), os nomes com data do [McBackupper](https://github.com/AntynK/McBackupper) e os mapas de chunks de editores de mundo.

Fontes: [Pixelify Sans](https://github.com/eifetx/Pixelify-Sans) e [Atkinson Hyperlegible](https://www.brailleinstitute.org/freefont/), ambas com licença livre (OFL).

Projeto independente, sem ligação com a Mojang ou a Microsoft. Minecraft é marca da Mojang.
