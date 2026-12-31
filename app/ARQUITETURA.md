# Arquitetura do Estrato

Leia antes de mudar o código. São três projetos:

| Projeto | O que é |
|---|---|
| `Estrato.Core` | O motor: copia, confere, limpa, restaura. Não conhece a janela. |
| `Estrato` | A janela, em Avalonia. Pede ao motor e mostra o resultado. |
| `Estrato.Testes` | Testes dos dois, sempre com mundos fictícios. |

## O caminho de uma cópia

```text
Vigia            percebe que o jogo e o launcher fecharam
  └─ Central         uma operação por vez; anota no Diário e avisa a janela
       └─ Protecao       cuida de cada mundo, na ordem certa
            ├─ RegraDaEspera    sessão curta ou mudança pequena? então pula
            ├─ Deposito.Guardar grava com nome provisório, confere, e só então vira .zip
            │    └─ FormatoDaCopia   grava e relê o zip
            ├─ Sumico           o terreno encolheu ou a pasta tem outro mundo? então fixa a cópia anterior
            ├─ Limpeza          escolhe quais cópias antigas saem
            └─ Espelho          leva para a nuvem a mais nova e as fixadas que faltam lá
  Avisos           recebe o resultado e decide o que a pessoa precisa saber
```

## Palavras usadas no código

| Palavra | Significado |
|---|---|
| **Mundo** | Uma pasta com `level.dat` dentro de uma pasta de saves. |
| **Fonte** | Um lugar onde ficam mundos, como a pasta de um launcher. Pode estar ligada ou desligada. |
| **Destino** | A pasta das cópias. O destino extra é a pasta da nuvem. |
| **Depósito** | A pasta das cópias de um mundo, dentro de um destino. |
| **Cópia** | Um `.zip` pronto e conferido. **Boa** = pôde ser lida, não estragou e não é suspeita. |
| **Condição** | Como a cópia está, da pior para a melhor: ilegível, estragada, danificada, interrompida, boa. As duas do meio são as suspeitas. |
| **Suspeita** | Cópia feita após uma queda de luz ou com o mundo danificado. Nunca faz outra ser apagada. |
| **Fixada** | Cópia na subpasta `Fixadas`, onde a limpeza não chega. |
| **Quebrado** | Mundo que perdeu o `level.dat`: a pasta existe, mas o jogo não o mostra e ninguém o copia. |
| **Fora** | Mundo que a pessoa tirou da cópia automática. |
| **Estragada** | Cópia que passou na conferência ao ser feita, mas não passou depois. O resultado fica em `conferencias.json`, no depósito. Não conta como boa. |
| **Ficha** | Um arquivo pequeno ao lado das cópias (`origem.json`, `estrato.json`, `conferencias.json`...). A leitura diz se foi lida, se falta, se está estragada ou se o disco não respondeu. |
| **Vista** | O que a pessoa estava vendo e escrevendo na tela do mundo: camada, dimensão, lugar, coordenadas e nota. Passa para a tela nova quando ela é refeita. |
| **Ronda** | A releitura de uma cópia antiga por dia, com o PC parado. Depois de 3 dias sem conseguir, roda mesmo com o PC em uso. |
| **Realocado** | Mundo que volta em outro endereço, porque o Windows foi formatado. O depósito é **adotado**: guarda a origem nova e lembra as antigas. |
| **Panorama** | O resumo do ícone ao lado do relógio: tudo guardado ou o que falta. |
| **Momento** | Até onde a pessoa chegou no mundo: tempo de jogo, mortes e conquistas. Vem dos arquivos do jogo, no mundo ou dentro da cópia. |
| **Passagem** | O que aconteceu entre dois momentos, já em palavras. |
| **Socorro** | O pedido feito com o botão "Deu ruim!": a cópia fixada com o jogo aberto, para oferecer quando ele fechar. Fica em `socorro.json`, para sobreviver a uma queda de luz. |
| **Paradeiro** | Onde está o disco das cópias: no lugar, em outra letra, fora, ou com outro disco na letra dele. |
| **Acervo** | Os mundos do jogo junto com todas as cópias, como a janela mostra. |

## Cada regra mora em um lugar só

| Para mudar... | Vá em |
|---|---|
| Quais mundos e pastas entram | `Ajustes` (`EstaFora`, `PastasDeMundos`, `Destinos`) |
| Mudar um ajuste, sem desfazer outra mudança | `Central.Mudar` |
| Trocar de pasta sem perder as cópias que já estão nela | `Ajustes.UsarPastas` |
| O que vai para a nuvem e o que sai de lá | `Espelho` |
| Ler e gravar os arquivos pequenos ao lado das cópias | `Ficha` |
| Como uma cópia está e a cor disso | `Copia.Condicao` e `Tema.CorDa` |
| Quando pular uma cópia automática | `RegraDaEspera` |
| Quais cópias antigas saem | `Limpeza`. "Todas do dia" só acrescenta à regra de uma por dia: nunca apaga algo que ela guardaria |
| Quando o mundo encolheu ou foi trocado | `Sumico`, que perdoa quem acabou de voltar no tempo (`Deposito.Voltou`) |
| O que as camadas contam sobre o jogo | `Momento` e `Passagem` |
| Como uma cópia nova é gravada com segurança | `Deposito.Guardar` |
| O que há dentro do zip | `FormatoDaCopia` |
| Disco desligado ou sem espaço, e quantas cópias ainda cabem | `Discos` |
| Reconhecer o disco das cópias em outra letra | `DiscoDasCopias` (a regra) e `Central.ProcurarDiscos` (a troca) |
| Qual mundo e qual cópia o "Deu ruim!" escolhe | `Socorro` |
| A lista de mundos, fixar, anotar e excluir | `Acervo` |
| Onde um mundo fica neste computador e quais podem voltar | `Reencontro` |
| Ler do disco, e não da memória do Windows | `LeituraDoDisco` |
| Quando e qual cópia a ronda relê, e o que é estrago | `Ronda` |
| Quais cópias têm outra versão de um lugar do mapa | `Lugar` |
| Quando o ícone fica dourado | `Panorama` (a regra) e `SinalDaBandeja` (quando olhar) |
| Quando um aviso aparece, se repete ou some | `Avisos` |
| Quais erros são normais e viram mensagem | `Falha.Prevista` |

## O que não pode mudar

- **O mundo original só é lido.** Só a restauração mexe nele, e antes guarda o atual à parte.
- **Nada vira `.zip` sem ser relido e conferido.** Toda cópia nova passa por `Deposito.Guardar`.
- **O formato do zip é o mesmo da ferramenta em PowerShell.** Um programa lê as cópias do outro, e `TestesDeConvivencia` confere isso no Windows.
- **O reencontro nunca troca um mundo por outro.** Só grava em pasta de mundos conhecida, e com o nome livre.
- **O disco das cópias só muda de endereço com certeza:** o mesmo número de série, cópias na mesma pasta e um único candidato.
- **"Deu ruim!" nunca troca o mundo sozinho.** Só fixa a cópia; voltar passa sempre pela pergunta.
- **Só é estrago se a leitura falhar duas vezes** com o arquivo no lugar e o disco ligado.
- **Não conseguir ler não é o mesmo que estar vazio.** Uma ficha sem resposta não é regravada, e sem as conferências a limpeza não apaga nada.
- **Os nomes no `ajustes.json` ficam como estão**, para uma atualização não perder as escolhas da pessoa.
- **Quem mexe nas cópias pega a `Trava`** do destino antes.
