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
            └─ Limpeza          escolhe quais cópias antigas saem
```

## Palavras usadas no código

| Palavra | Significado |
|---|---|
| **Mundo** | Uma pasta com `level.dat` dentro de uma pasta de saves. |
| **Fonte** | Um lugar onde ficam mundos, como a pasta de um launcher. Pode estar ligada ou desligada. |
| **Destino** | A pasta das cópias. O destino extra é a pasta da nuvem. |
| **Depósito** | A pasta das cópias de um mundo, dentro de um destino. |
| **Cópia** | Um `.zip` pronto e conferido. **Boa** = pôde ser lida e não é suspeita. |
| **Suspeita** | Cópia feita após uma queda de luz ou com o mundo danificado. Nunca faz outra ser apagada. |
| **Fixada** | Cópia na subpasta `Fixadas`, onde a limpeza não chega. |
| **Quebrado** | Mundo que perdeu o `level.dat`: a pasta existe, mas o jogo não o mostra e ninguém o copia. |
| **Fora** | Mundo que a pessoa tirou da cópia automática. |
| **Momento** | Até onde a pessoa chegou no mundo: tempo de jogo, mortes e conquistas. Vem dos arquivos do jogo, no mundo ou dentro da cópia. |
| **Passagem** | O que aconteceu entre dois momentos, já em palavras. |
| **Acervo** | Os mundos do jogo junto com todas as cópias, como a janela mostra. |

## Cada regra mora em um lugar só

| Para mudar... | Vá em |
|---|---|
| Quais mundos e pastas entram | `Ajustes` (`EstaFora`, `PastasDeMundos`, `Destinos`) |
| Quando pular uma cópia automática | `RegraDaEspera` |
| Quais cópias antigas saem | `Limpeza` |
| Quando o mundo encolheu ou foi trocado | `Sumico`, que perdoa quem acabou de voltar no tempo (`Deposito.Voltou`) |
| O que as camadas contam sobre o jogo | `Momento` e `Passagem` |
| Como uma cópia nova é gravada com segurança | `Deposito.Guardar` |
| O que há dentro do zip | `FormatoDaCopia` |
| Disco desligado ou sem espaço | `Discos` |
| A lista de mundos, fixar, anotar e excluir | `Acervo` |
| Quando um aviso aparece, se repete ou some | `Central` (`AvisarFalha`, `Resolver`, `ContarDaNuvem`) |
| Quais erros são normais e viram mensagem | `Falha.Prevista` |

## O que não pode mudar

- **O mundo original só é lido.** Só a restauração mexe nele, e antes guarda o atual à parte.
- **Nada vira `.zip` sem ser relido e conferido.** Toda cópia nova passa por `Deposito.Guardar`.
- **O formato do zip é o mesmo da ferramenta em PowerShell.** Um programa lê as cópias do outro, e `TestesDeConvivencia` confere isso no Windows.
- **Os nomes no `ajustes.json` ficam como estão**, para uma atualização não perder as escolhas da pessoa.
- **Quem mexe nas cópias pega a `Trava`** do destino antes.
