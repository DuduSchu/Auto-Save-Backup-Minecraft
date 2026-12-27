using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Estrato.Core;
using static Estrato.Tema;

namespace Estrato;

/// <summary>Um mundo: à esquerda, as cópias em camadas; à direita, a camada escolhida e o mapa.</summary>
public sealed partial class TelaDoMundo : UserControl
{
    readonly Central _central;
    readonly JanelaPrincipal _janela;
    readonly ItemDaLista _item;
    readonly ContentControl _detalhe = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    readonly DesenhoDoMapa _mapa = new();
    readonly TextBlock _legenda = T("", 14, Apagado);
    Dimensao _dimensao;
    Task _anotando = Task.CompletedTask;
    CancellationTokenSource _lendo = new();

    public string Pasta => _item.Pasta;
    /// <summary>A camada escolhida; nada se for a mais nova, para a tela acompanhar quando surgir outra.</summary>
    public string? Lembrar => Escolhida == _item.Copias.FirstOrDefault()?.Nome ? null : Escolhida;
    string? Escolhida { get; set; }

    public TelaDoMundo(Central central, JanelaPrincipal janela, ItemDaLista item, string? escolhida, Lugar? marcado = null)
    {
        (_central, _janela, _item) = (central, janela, item);
        Escolhida = item.Copias.Any(c => c.Nome == escolhida) ? escolhida : item.Copias.FirstOrDefault()?.Nome;
        _dimensao = marcado?.Dimensao ?? Dimensao.Superficie;

        var corpo = item.Copias.Count == 0 ? SemCopias() : new Grid
        {
            ColumnDefinitions = new("340,*"), ColumnSpacing = 28,
            Children = { new ScrollViewer { Content = Camadas() }, new ScrollViewer { Content = Coluna(18, _detalhe, QuadroDoMapa()).Margem(0, 0, 14, 0) }.Em(1) },
        };
        Content = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 22, Margin = new Thickness(28, 24, 28, 20), Children = { Cabecalho(), corpo.Em(0, 1) } };
        if (item.Copias.Count > 0) { MostrarDetalhe(); _ = LerMapa(); if (marcado is { } lugar) _ = Marcar(lugar); }
        DetachedFromVisualTree += (_, _) => { _lendo.Cancel(); _comparando.Cancel(); };
    }

    bool Existe => _item.Protecao != Protecoes.Apagado;

    Control Cabecalho()
    {
        var f = _item.Ficha;
        var fatos = new List<string>();
        if (f.Hardcore) fatos.Add("Hardcore"); else if (f.Modo != "") fatos.Add(f.Modo);
        if (f.Versao != "") fatos.Add($"versão {f.Versao}");
        if (f.Dia is { } dia) fatos.Add($"dia {dia:N0} no mundo");
        if (f.HorasJogadas is { } h) fatos.Add(h >= 1 ? $"{h:N0} h jogadas" : "menos de 1 h jogada");
        if (f.UltimaVez is { } u) fatos.Add($"jogado por último {NaFrase(u)}");
        if (_item.Titulo != _item.Nome) fatos.Add($"pasta {_item.Nome}");
        var problema = _item.Protecao switch
        {
            Protecoes.Apagado => "Este mundo não está mais na pasta do jogo. Escolha uma cópia para trazê-lo de volta.",
            Protecoes.Quebrado => "O arquivo principal deste mundo (level.dat) sumiu, e o Minecraft não o mostra mais. Escolha uma cópia para voltar.",
            _ => "",
        };

        var figura = Figura(_item, 64);
        figura.VerticalAlignment = VerticalAlignment.Top;
        var copiar = Botao("Copiar agora", CopiarAgora, "copiar").Em(2);
        copiar.VerticalAlignment = VerticalAlignment.Top;
        copiar.IsVisible = _item.NoJogo;
        var desistir = Botao("Parar de proteger", PararDeProteger).Em(2);   // sem isto, o aviso voltaria sempre, porque o mundo não aparece em Ajustes
        desistir.VerticalAlignment = VerticalAlignment.Top;
        desistir.IsVisible = _item.Protecao == Protecoes.Quebrado;
        return new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 18, Children = { figura, Coluna(2, Titulo(_item.Titulo, 34), problema == "" ? T(string.Join(", ", fatos), 15, Apagado) : T(problema, 15, Perigo)).Em(1), copiar, desistir } };
    }

    Control SemCopias()
    {
        var c = _item.Protecao == Protecoes.SemDisco
            ? Coluna(10, Titulo("O disco das cópias está desligado", 24),
                T($"As cópias ficam em {_central.Ajustes.Destino}. Conecte o disco, ou abra o aplicativo da nuvem se for ela, para vê-las aqui.", 16, Apagado))
            : _item.Protecao == Protecoes.Fora
            ? Coluna(10, Titulo("Nenhuma camada ainda", 24),
                T("Este mundo está fora da cópia automática. Para guardar uma cópia dele, clique em Copiar agora. Para copiar sempre, ligue-o em Ajustes.", 16, Apagado))
            : Coluna(10, Titulo("Nenhuma camada ainda", 24),
                T("A primeira cópia deste mundo é feita quando você fechar o jogo e o launcher. Se preferir, faça agora. Ela será um arquivo .zip dentro de uma pasta com o nome do mundo.", 16, Apagado));
        (c.MaxWidth, c.HorizontalAlignment) = (520, HorizontalAlignment.Left);
        return c;
    }

    async Task PararDeProteger()
    {
        if (!await _janela.Perguntar("Parar de proteger este mundo?", "O Estrato deixa de avisar sobre ele. As cópias continuam guardadas, e você ainda pode voltar para uma delas. Se voltar, ligue o mundo de novo em Ajustes.", "Parar de proteger", "")) return;
        await _janela.Tentar("Não consegui mudar", () =>
        {
            var novos = _central.Ajustes.Clonar();
            novos.TirarDaProtecao(_item.Pasta);
            _central.Salvar(novos);
            return Task.CompletedTask;
        });
    }

    async Task CopiarAgora() => await _janela.Tentar("A cópia não foi feita", async () =>
    {
        var r = (await _central.Copiar(Motivo.Manual, soEste: _item.Pasta)).Single();
        if (r.Situacao == Situacao.Falhou) throw new Falha(r.Texto);
        if (r.Situacao == Situacao.Igual) await _janela.Avisar("Já está em dia", "Nada mudou neste mundo desde a última cópia.");
        if (r.FalhaExtra != "") await _janela.Avisar("A nuvem ficou sem a cópia", $"A cópia principal está pronta e conferida. {r.FalhaExtra}");
    });

    // ---------- As camadas ----------

    Control Camadas()
    {
        var lista = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        lista.Children.Add(Faixa(new Camada(null), 46, TituloDaFaixa(Existe ? "Agora" : "Vazio"), TextoDaFaixa(DesdeAUltima())));
        for (var i = 0; i < _item.Copias.Count; i++)
        {
            var c = _item.Copias[i];
            // A espessura conta o tempo até a cópia anterior: dias sem cópia deixam uma camada mais grossa
            var dias = i + 1 < _item.Copias.Count ? (c.Data - _item.Copias[i + 1].Data).TotalDays : 1;
            var altura = 58 + Math.Clamp(dias, 0, 14) * 4;
            var (extra, cor) = Etiqueta(i);
            var (camada, textoDaFaixa) = (new Camada(c), TextoDaFaixa(extra, cor));
            var tituloDaFaixa = TituloDaFaixa(Quando(c.Data));
            var b = new RadioButton
            {
                GroupName = "camadas", IsChecked = c.Nome == Escolhida,
                Content = Faixa(camada, altura, tituloDaFaixa, textoDaFaixa),
            }.Descrito($"Cópia de {Quando(c.Data)}. {extra}");
            b.Classes.Add("linha");
            b.Classes.Add("camada");
            b.Click += (_, _) => { Escolhida = c.Nome; MostrarDetalhe(); _ = LerMapa(); };
            _faixas.Add((c, b, camada, tituloDaFaixa, textoDaFaixa));
            lista.Children.Add(b);
        }
        lista.Children.Add(T("O cobre envelhece com a data da cópia. Quanto mais grossa a camada, mais tempo ela cobre. Ao lado, o que você jogou desde a anterior.", 13, Apagado).Margem(0, 14, 0, 0));
        return lista;
    }

    static TextBlock TituloDaFaixa(string texto) => new() { Text = texto, FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Texto };
    static TextBlock TextoDaFaixa(string texto, IBrush? cor = null) =>
        new() { Text = texto, FontSize = 13, Foreground = cor ?? Apagado, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };

    static Control Faixa(Camada camada, double altura, TextBlock titulo, TextBlock texto)
    {
        (camada.Height, camada.Width) = (altura, 120);
        var textos = Coluna(1, titulo, texto).Em(1);
        textos.VerticalAlignment = VerticalAlignment.Center;
        return new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 14, Children = { camada, textos } };
    }

    (string, IBrush?) Etiqueta(int i)
    {
        var c = _item.Copias[i];
        if (c.Problema != "") return ("Não pôde ser lida", Perigo);
        if (c.Estragada != "") return ("Estragada", Perigo);
        // Sem as estatísticas do jogo não há o que contar, e o tamanho fica no lugar
        var historia = Vivido(i) is { } v ? (v.Curta == "" ? "menos de 1 min" : v.Curta)
            : c.Momento is { } m && Anterior(i) is null ? (m.Horas < 1 ? "menos de 1 h de jogo até aqui" : $"{m.Horas:N0} h de jogo até aqui")
            : Arquivos.Tamanho(c.Tamanho);
        return c.Manifesto.suspeita ? ($"Suspeita, {historia}", Ouro) : c.Fixada ? ($"Fixada, {historia}", Ouro) : (historia, null);
    }

    Momento? Anterior(int i) => _item.Copias.Skip(i + 1).FirstOrDefault(c => c.Momento is not null)?.Momento;
    /// <summary>O que a pessoa jogou entre a cópia anterior e esta.</summary>
    Passagem? Vivido(int i) => _item.Copias[i].Momento?.Desde(Anterior(i));

    // A faixa do topo: quanto se perderia se o mundo sumisse agora
    string DesdeAUltima()
    {
        if (!Existe) return "O mundo saiu do jogo";
        if (_item.Protecao == Protecoes.Quebrado) return "Sem o arquivo principal";
        if (_item.Protecao == Protecoes.Fora || _item.Ficha.Momento?.Desde(_item.Copias[0].Momento) is not { } v) return "O mundo como está no jogo";
        return v.Jogo.TotalMinutes < 1 ? "Nada jogado desde a cópia" : $"{v.Tempo} de jogo sem cópia";
    }

    // ---------- A camada escolhida ----------

    Copia? Copia => _item.Copias.FirstOrDefault(c => c.Nome == Escolhida);

    void MostrarDetalhe()
    {
        if (Copia is not { } c) return;
        var origem = c.Manifesto.motivo switch
        {
            "fechamento" => "Feita sozinha, depois que o jogo fechou",
            "inicializacao" => "Feita ao ligar o PC",
            "manual" => "Feita a pedido",
            _ => "",
        };
        var fatos = string.Join(", ", new[] { origem, c.Manifesto.versao == "" ? "" : $"versão {c.Manifesto.versao}", Arquivos.Tamanho(c.Tamanho),
            c.Conferida is { } vista && c.Estragada == "" ? $"conferida {NaFrase(vista)}" : "" }.Where(t => t != ""));
        var alerta = c.Problema != "" ? $"Esta cópia não pôde ser lida. {c.Problema}"
            : c.Estragada != "" ? $"Estragada: ao reler esta cópia, o conteúdo não bateu com o original. O disco pode estar com defeito. {(_item.Copias.Any(x => x.Boa) ? "Use outra cópia." : _item.NoJogo ? "Clique em Copiar agora para fazer outra." : "Não a exclua: não há outra cópia boa deste mundo.")}"
            : !c.Manifesto.suspeita ? ""
            : c.Manifesto.motivo == "inicializacao" ? "Suspeita: a sessão anterior não terminou direito, talvez por queda de luz. Prefira uma cópia mais antiga, se puder."
            : "Suspeita: o mundo já parecia danificado quando esta cópia foi feita. Prefira uma mais antiga.";

        var feitos = Vivido(_item.Copias.IndexOf(c))?.Feitos ?? "";

        var voltar = Botao(Existe ? "Voltar para esta cópia" : "Trazer o mundo de volta", () => Voltar(c), "voltar");
        var novo = Botao("Abrir como outro mundo", () => ComoNovo(c));
        ToolTip.SetTip(novo, "Cria um mundo separado a partir da cópia, com o nome que você escolher. O atual não muda.");
        var conferir = Botao("Conferir", () => Conferir(c));
        ToolTip.SetTip(conferir, "Relê a cópia inteira no disco e compara com o original");
        var fixar = Botao(c.Fixada ? "Soltar" : "Fixar", async () =>
        {
            await _anotando;   // a nota que estava sendo escrita é gravada antes
            await _janela.Tentar("Não consegui mudar a cópia", () => _central.Marcar(_item, c, fixar: !c.Fixada));
        });
        ToolTip.SetTip(fixar, c.Fixada ? "A cópia volta a seguir a regra dos dias" : "Uma cópia fixada nunca é apagada pela limpeza");
        voltar.IsEnabled = novo.IsEnabled = conferir.IsEnabled = c.Problema == "";

        var nota = new TextBox { Text = c.Nota, PlaceholderText = "Escreva uma nota, como \"antes de mexer na redstone\"", MaxLength = 120 }.Descrito("Nota da cópia");
        var gravada = c.Nota;
        Task Anotar()
        {
            var texto = (nota.Text ?? "").Trim();
            if (texto == gravada) return Task.CompletedTask;
            gravada = texto;
            var i = _item.Copias.FindIndex(x => x.Nome == c.Nome);
            if (i >= 0) _item.Copias[i] = _item.Copias[i] with { Nota = texto };
            // Se houver uma cópia em andamento, a nota espera a vez dela
            return _anotando = _janela.Tentar("Não consegui gravar a nota", () => _central.Marcar(_item, c, nota: texto), mesmoOcupado: true);
        }
        nota.LostFocus += async (_, _) => await Anotar();
        nota.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) await Anotar(); };

        _detalhe.Content = Coluna(14,
            Coluna(4, T(Quando(c.Data), 24, forte: true), T(fatos, 15, Apagado),
                feitos == "" ? null : T($"Neste período, você {feitos}.", 15, Texto),
                T($"Arquivo .zip: {c.Arquivo}", 13, Apagado), alerta == "" ? null : T(alerta, 15, c.Problema != "" || c.Estragada != "" ? Perigo : Ouro)),
            Quebra(voltar, novo, fixar, conferir, Botao("Mostrar na pasta", () => Aplicativo.MostrarNaPasta(c.Arquivo)), Botao("Excluir", () => Excluir(c))),
            nota,
            Guardado());
    }

    // Depois de uma restauração, o mundo que estava no lugar continua guardado e pode voltar
    Control? Guardado()
    {
        if (Restauracao.UltimoGuardado(_item.Pasta) is not { } g) return null;
        var desfazer = Botao("Desfazer", async () =>
        {
            if (await _janela.Perguntar("Desfazer a restauração?", $"Volta o mundo que você trocou {NaFrase(g.Quando)}. O atual fica guardado no lugar dele.", "Desfazer", "voltar"))
                await _janela.Tentar("Não consegui desfazer", () => _central.Voltar(_item.Pasta, g.Pasta));
        }).Em(1);
        return Caixa(new Grid
        {
            ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 10,
            Children =
            {
                T($"O mundo que você trocou {NaFrase(g.Quando)} está guardado e ocupa espaço até você apagar a pasta.", 14, Apagado),
                desfazer, Botao("Abrir pasta", () => Aplicativo.Abrir(Path.GetDirectoryName(g.Pasta)!)).Em(2),
            },
        }, 14);
    }

    async Task Voltar(Copia c)
    {
        // Mundo de outra instalação do Windows, e aqui já há um com o mesmo nome: volta com outro nome, sem trocar nada
        var ocupado = false;
        var ajustes = _central.Ajustes;
        if (!Existe && !await _janela.Tentar("O mundo não foi trazido", async () => ocupado = await Task.Run(() => Reencontro.NomeOcupado(c.Arquivo, ajustes)))) return;
        if (ocupado) { await ComoNovo(c, $"Já existe outro mundo chamado {_item.Nome} aqui, e ele não será trocado. Dê outro nome a este. "); return; }
        var perda = _item.Ficha.Momento?.Desde(c.Momento)?.Perda ?? "";
        var texto = Existe
            ? $"O mundo volta a ser como era {NaFrase(c.Data)}. {(perda == "" ? "" : $"Você deixa para trás {perda}. ")}O que você tem hoje não é apagado: fica guardado e dá para desfazer."
            : $"O mundo volta para o jogo como era {NaFrase(c.Data)}.";
        if (c.Estragada != "") texto += "\n\nEsta cópia não passou na conferência e pode não abrir. Se houver outra, prefira a outra. Se ela não puder ser usada, o mundo de hoje não é trocado.";
        else if (c.Manifesto.suspeita) texto += "\n\nEsta cópia está marcada como suspeita. Se houver outra, prefira a outra.";
        if (!await _janela.Perguntar(Existe ? "Voltar para esta cópia?" : "Trazer o mundo de volta?", texto, Existe ? "Voltar" : "Trazer de volta", "voltar")) return;
        await _janela.Tentar("O mundo não foi trocado", async () =>
        {
            var guardado = await _central.Restaurar(c, _item.Nome);
            var pronto = guardado is null ? "O mundo está de volta na pasta do jogo." : "O mundo foi trocado pela cópia. O que estava lá ficou guardado, e o botão Desfazer o traz de volta.";
            var versao = c.Manifesto.versao;
            if (Existe && versao != "" && c.Manifesto.versao_dos_dados < _item.Ficha.VersaoDosDados)
                pronto += $"\n\nEsta cópia é da versão {versao}, mais antiga que a do mundo trocado. No launcher, escolha a {versao} antes de abrir. Em uma versão mais nova, o jogo atualiza o mundo outra vez.";
            await _janela.Avisar("Pronto, pode jogar", pronto);
        });
    }

    async Task Excluir(Copia c)
    {
        await _anotando;
        var texto = $"A cópia de {DiaEHora(c.Data)} vai para a Lixeira do Windows e só libera espaço quando você esvaziar a Lixeira. O mundo do jogo não muda.";
        if (c.Fixada) texto += "\n\nEsta cópia está fixada.";
        if (c.Boa && !_item.Copias.Any(x => x.Boa && x.Nome != c.Nome))
            texto += "\n\nAtenção: esta é a única cópia boa deste mundo." + (Existe ? "" : " Como ele não está mais no jogo, sem ela não há como trazê-lo de volta.");
        else if (_item.NoJogo && c.Nome == _item.Copias[0].Nome) texto += "\n\nEla é a mais nova. O Estrato fará outra na próxima vez que copiar este mundo.";
        if (_central.Ajustes.DestinoExtra != "") texto += "\n\nSe houver uma igual na nuvem, ela continua lá.";
        if (await _janela.Perguntar("Excluir esta cópia?", texto, "Excluir", "perigo"))
            await _janela.Tentar("A cópia não foi excluída", () => _central.Excluir(_item, c));
    }

    async Task ComoNovo(Copia c, string antes = "") => await _janela.Tentar("O mundo novo não foi criado", async () =>
    {
        var ajustes = _central.Ajustes;
        var usados = await Task.Run(() => Restauracao.NomesUsados(Restauracao.PastaDosMundos(c.Arquivo, ajustes), ajustes));
        var escolhido = await _janela.PedirNome("Que nome dar ao novo mundo?",
            $"{antes}Ele será criado como era {NaFrase(c.Data)}. O nome vale para a lista de mundos do Minecraft e para a pasta em saves. O mundo atual não muda.",
            Restauracao.SugerirNome(_item.Nome, c.Data, usados), Restauracao.MaximoDoNome, "Criar mundo", n => Restauracao.ProblemaNoNome(n, usados));
        if (escolhido is null) return;
        var nome = await _central.AbrirComoNovo(c, escolhido);
        await _janela.Avisar("Mundo criado", $"Ele aparece no Minecraft como {nome}.\n\nO Estrato não copia este mundo sozinho. Se for jogar nele, ligue a cópia automática em Ajustes.");
    });

    async Task Conferir(Copia c) => await _janela.Tentar("Não consegui conferir agora", async () =>
    {
        var problema = await _central.Conferir(_item, c);
        if (problema != "") await _janela.Avisar("Esta cópia está estragada", "Reli os arquivos dela, e o conteúdo não bateu com o original. O disco das cópias pode estar com defeito, então confira também as outras. O motivo técnico está no Diário.");
        else await _janela.Avisar("A cópia está íntegra", "Reli todos os arquivos dela e o conteúdo é igual ao do mundo original no momento da cópia.");
    });

    // ---------- O mapa ----------

    Control QuadroDoMapa()
    {
        var abas = Linha(4);
        foreach (var (d, nome) in new[] { (Dimensao.Superficie, "Superfície"), (Dimensao.Nether, "Nether"), (Dimensao.End, "End") })
        {
            var b = new RadioButton { GroupName = "dimensao", Content = T(nome, 14), IsChecked = d == _dimensao }.Descrito(nome);
            b.Classes.Add("linha");
            b.Click += (_, _) => { if (d == _dimensao) return; _dimensao = d; Desmarcar(); _ = LerMapa(); };
            abas.Children.Add(b);
        }
        _mapa.Height = 250;
        return Caixa(Coluna(12, new Grid { ColumnDefinitions = new("*,Auto"), Children = { Titulo("Terreno explorado", 20), abas.Em(1) } }, _mapa, _legenda, EscolhaDoLugar()), 18, Lateral);
    }

    async Task LerMapa()
    {
        _lendo.Cancel();
        var lendo = _lendo = new CancellationTokenSource();
        var (copia, dimensao) = (Copia, _dimensao);
        try
        {
            var (agora, antes) = await Task.Run(() =>
            {
                var antes = copia is { Problema: "" } ? Mapa.DaCopia(copia.Arquivo, dimensao, lendo.Token) : null;
                return (Existe ? Mapa.DoMundo(_item.Pasta, dimensao, lendo.Token) : antes ?? new Mapa(), antes);
            }, lendo.Token);
            if (lendo.IsCancellationRequested) return;
            _mapa.Mostrar(agora, antes, dimensao);
            _mapa.IsVisible = agora.Regioes.Count > 0;
            var mudados = antes is null ? 0 : Mapa.Mudados(agora, antes);
            _legenda.Text = agora.Chunks == 0 ? "Nada explorado aqui."
                : $"{agora.Chunks:N0} chunks explorados. " + (mudados == 0 ? "Nenhum mudou desde esta cópia." : $"Em cobre, os {mudados:N0} que mudaram desde esta cópia.");
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (Falha.Prevista(e) || e is InvalidDataException)
        {
            _mapa.IsVisible = false;
            _legenda.Text = "Não consegui ler o terreno agora. Se o jogo estiver aberto, feche e tente de novo.";
        }
    }
}
