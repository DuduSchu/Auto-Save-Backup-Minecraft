using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Estrato.Core;
using static Estrato.Tema;

namespace Estrato;

public sealed class JanelaPrincipal : Window
{
    readonly Central _central;
    readonly StackPanel _mundos = new() { Spacing = 2 };
    readonly ContentControl _tela = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    readonly Panel _sobre = new() { IsVisible = false, Background = new SolidColorBrush(Color.Parse("#CC15161A")) };
    readonly Border _andamento = new() { IsVisible = false, Background = Painel, Padding = new Thickness(20, 12) };
    readonly TextBlock _etapa = T("", 14);
    readonly ProgressBar _barra = new() { MinHeight = 8, Height = 8, CornerRadius = new CornerRadius(0), Foreground = Cobre, Background = Lateral };
    readonly TextBlock _estado = T("", 14, Apagado);
    readonly Button _jaCopia, _deuRuim;
    readonly DispatcherTimer _relogio = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Action _mudou, _diario;
    readonly Action<Progresso?> _andou;
    string? _escolhido;      // pasta do mundo na tela
    string _onde = "mundo";  // mundo, diario ou ajustes
    int _rodada;
    string _mostrado = "";   // o que a lista e a tela mostram agora, para só refazer se algo mudou

    public JanelaPrincipal(Central central)
    {
        _central = central;
        (Title, Width, Height, MinWidth, MinHeight, Background, Icon, FontFamily, FontSize) =
            ("Estrato", 1180, 780, 940, 620, Fundo, Aplicativo.Icone, Leitura, 15);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _jaCopia = Botao("Copiar sem esperar", () => _central.Vigia?.TentarAgora());

        _deuRuim = Botao("Deu ruim!", () => Aplicativo.DeuRuim(_central));
        ToolTip.SetTip(_deuRuim, "Fixa a última cópia boa do mundo aberto e, quando o jogo fechar, pergunta se você quer voltar para ela");

        _andamento.Child = new Grid
        {
            ColumnDefinitions = new("*,Auto"), ColumnSpacing = 20,
            Children = { Coluna(6, _etapa, _barra), Botao("Cancelar", _central.Cancelar).Em(1) },
        };
        Remontar();

        _mudou = () => Dispatcher.UIThread.Post(() => _ = Atualizar());
        _andou = p => Dispatcher.UIThread.Post(() => MostrarAndamento(p));
        _diario = () => Dispatcher.UIThread.Post(() => { if (_onde == "diario") _tela.Content = TelaDoDiario.Criar(_central); });
        _central.Mudou += _mudou;
        _central.Andou += _andou;
        _central.Diario.Mudou += _diario;
        _relogio.Tick += (_, _) => MostrarEstado();
        _relogio.Start();
        Activated += (_, _) => { if (_central.Ajustes.Configurado && !_central.Ocupado) _ = Atualizar(); };
        Closed += (_, _) =>
        {
            _relogio.Stop();
            _central.Mudou -= _mudou;
            _central.Andou -= _andou;
            _central.Diario.Mudou -= _diario;
        };
    }

    public void Remontar()
    {
        if (!_central.Ajustes.Configurado)
        {
            Content = new Panel { Children = { new TelaDeBoasVindas(_central, this), _sobre } };
            return;
        }
        if (Content is Panel antigo) antigo.Children.Clear();
        _mostrado = "";
        Button Menu(string texto, string onde) => Botao(texto, () => Ir(onde));
        var lateral = new DockPanel { Margin = new Thickness(14, 16) };
        var baixo = Coluna(12,
            Coluna(8, _estado, _jaCopia, _deuRuim),
            Linha(8, Menu("Diário", "diario"), Menu("Ajustes", "ajustes")));
        DockPanel.SetDock(baixo, Dock.Bottom);
        var marca = Titulo("Estrato", 26).Margem(8, 0, 0, 14);
        DockPanel.SetDock(marca, Dock.Top);
        lateral.Children.AddRange([marca, baixo, new ScrollViewer { Content = _mundos, Margin = new Thickness(0, 0, 0, 14) }]);

        var direita = new DockPanel().Em(1);
        DockPanel.SetDock(_andamento, Dock.Bottom);
        direita.Children.AddRange([_andamento, _tela]);
        Content = new Panel
        {
            Children =
            {
                new Grid { ColumnDefinitions = new("272,*"), Children = { new Border { Background = Lateral, Child = lateral }, direita } },
                _sobre,
            },
        };
        MostrarEstado();
        _ = Atualizar();
    }

    public void Ir(string onde)
    {
        _onde = onde;
        foreach (var b in _mundos.Children.OfType<RadioButton>()) b.IsChecked = onde == "mundo" && Equals(b.Tag, _escolhido);
        if (onde == "diario") _tela.Content = TelaDoDiario.Criar(_central);
        else if (onde == "ajustes") _tela.Content = new TelaDeAjustes(_central, this);
        else { _mostrado = ""; _ = Atualizar(); }
    }

    public async Task Atualizar()
    {
        if (!_central.Ajustes.Configurado) return;
        var rodada = ++_rodada;
        List<ItemDaLista> itens;
        try { itens = await _central.Listar(); }
        catch (Exception e) when (Falha.Prevista(e)) { if (_onde == "mundo") _tela.Content = Vazio("Não consegui ler os mundos", e.Message); return; }
        if (rodada != _rodada) return;   // já há uma leitura mais nova
        var retrato = Retrato(itens);
        if (retrato == _mostrado && (_onde != "mundo" || _tela.Content is TelaDoMundo))
        {
            if (_onde == "mundo") _ = ((TelaDoMundo)_tela.Content!).MedirFundo();   // o espaço no disco muda mesmo sem cópia nova
            return;
        }
        _mostrado = retrato;
        // O mundo que voltou depois de formatar o PC pode ter mudado de pasta: continua nele, pelo nome
        if (!itens.Any(i => i.Pasta == _escolhido))
            _escolhido = (itens.FirstOrDefault(i => _escolhido is not null && i.Pasta.Split('\\', '/')[^1] == _escolhido.Split('\\', '/')[^1]) ?? itens.FirstOrDefault())?.Pasta;

        _mundos.Children.Clear();
        foreach (var item in itens)
        {
            var (texto, cor) = Situacao(item);
            var b = new RadioButton
            {
                GroupName = "mundos", Tag = item.Pasta, IsChecked = _onde == "mundo" && item.Pasta == _escolhido,
                Content = new Grid
                {
                    ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12,
                    Children =
                    {
                        Figura(item, 40),
                        Coluna(0, new TextBlock { Text = item.Titulo, FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Texto, TextTrimming = TextTrimming.CharacterEllipsis },
                            new TextBlock { Text = texto, FontSize = 13, Foreground = cor, TextTrimming = TextTrimming.CharacterEllipsis }).Em(1),
                    },
                },
            }.Descrito($"{item.Titulo}, {texto}");
            b.Classes.Add("linha");
            b.Click += (_, _) => { _escolhido = item.Pasta; _onde = "mundo"; MostrarMundo(item); _ = Atualizar(); };
            _mundos.Children.Add(b);
        }
        if (_onde != "mundo") return;
        if (itens.FirstOrDefault(i => i.Pasta == _escolhido) is { } atual) MostrarMundo(atual);
        else if (!Discos.Ligado(_central.Ajustes.Destino))
            _tela.Content = Vazio("O disco das cópias está desligado", $"Não há mundos no jogo, e as cópias ficam em {_central.Ajustes.Destino}. Conecte o disco para vê-las aqui.");
        else _tela.Content = Vazio("Nenhum mundo por aqui ainda", "Crie um mundo no Minecraft ou, em Ajustes, ligue a pasta de outro launcher.",
            Botao("Abrir ajustes", () => Ir("ajustes")));
    }

    static string Retrato(List<ItemDaLista> itens) => string.Join('\n', itens.Select(i =>
        $"{DateTime.Today:d}|{i.Pasta}|{i.Protecao}|{i.NoJogo}|{i.Ficha}|{Restauracao.UltimoGuardado(i.Pasta)}|{string.Join(';', i.Copias.Select(c => c.ToString()))}"));

    TelaDoMundo MostrarMundo(ItemDaLista item, string? camada = null)
    {
        var antiga = _tela.Content as TelaDoMundo;
        if (camada is not null) antiga?.GuardarNota(camada);   // a pessoa vai ser levada para outra camada no meio do que escrevia
        var vista = antiga?.Pasta == item.Pasta ? antiga.Entregar() : null;
        var nova = new TelaDoMundo(_central, this, item, vista, camada);
        _tela.Content = nova;
        return nova;
    }

    readonly Dictionary<string, CancellationTokenSource> _ofertas = new(StringComparer.OrdinalIgnoreCase);   // a última pergunta de cada mundo

    /// <summary>O jogo fechou depois de um "Deu ruim!": abre o mundo na cópia fixada e pergunta se é para voltar.</summary>
    public async Task OferecerVolta(Socorro s)
    {
        // Se a pergunta anterior deste mundo ainda está sem resposta, a nova fica no lugar dela
        if (_ofertas.TryGetValue(s.Mundo, out var anterior)) anterior.Cancel();
        var desistir = _ofertas[s.Mundo] = new();
        List<ItemDaLista> itens = [];
        if (!await Tentar("Não consegui olhar as cópias", async () => itens = await _central.Listar(), mesmoOcupado: true)) return;
        var item = itens.FirstOrDefault(i => Arquivos.MesmoCaminho(i.Pasta, s.Mundo));
        if (item?.Copias.FirstOrDefault(c => c.Nome == s.Copia && c.Legivel) is not { } copia)
        {
            await Avisar("Não achei a cópia que fixei", $"Era a de {DiaEHora(s.Data)}, do mundo {s.Nome}. Se o disco das cópias estiver desligado, conecte-o e escolha a cópia na tela do mundo.");
            return;
        }
        _escolhido = item.Pasta;
        var tela = MostrarMundo(item, copia.Nome);
        Ir("mundo");
        await tela.Voltar(copia, $"Você avisou que algo deu ruim em {item.Titulo}. ", mesmoOcupado: true, desistir.Token);   // a cópia automática pode começar enquanto a pessoa lê
    }

    static (string, IBrush) Situacao(ItemDaLista i) => i.Protecao switch
    {
        Protecoes.Protegido when i.Copias[0].Condicao == Condicao.Ilegivel => ("A última cópia não pôde ser lida", Perigo),
        Protecoes.Protegido when i.Copias[0].Condicao == Condicao.Estragada => ("A última cópia estragou", Perigo),
        Protecoes.Protegido => ($"Cópia de {DiaEHora(i.Copias[0].Data)}", CorDa(i.Copias[0]) ?? Apagado),
        Protecoes.SemCopia => ("Ainda sem cópia", Ouro),
        Protecoes.SemDisco => ("Disco das cópias desligado", Ouro),
        Protecoes.Quebrado => ("O arquivo principal sumiu", Perigo),
        Protecoes.Apagado => ("Saiu do jogo, cópia guardada", Perigo),
        _ => ("Fora da cópia automática", Apagado),
    };

    static Control Vazio(string titulo, string texto, Control? acao = null)
    {
        var c = Coluna(12, Titulo(titulo, 26), T(texto, 16, Apagado), acao);
        (c.MaxWidth, c.VerticalAlignment, c.HorizontalAlignment) = (460, VerticalAlignment.Center, HorizontalAlignment.Center);
        return c;
    }

    void MostrarEstado()
    {
        var a = _central.Ajustes;
        var estado = _central.Vigia?.Estado ?? Estado.Vigiando;
        _estado.Text = !a.CopiaAutomatica ? "A cópia automática está desligada. Ligue em Ajustes." : estado switch
        {
            Estado.Jogando => "Minecraft aberto. A cópia vem quando você fechar.",
            Estado.EsperandoLauncher => "Jogo fechado. Copio assim que o launcher fechar também.",
            Estado.EsperandoArquivos => "Esperando o jogo terminar de gravar.",
            Estado.Copiando => "Fazendo a cópia.",
            Estado.TentandoDeNovo => "A última tentativa não deu certo. Vou tentar de novo sozinho.",
            _ => "Vigiando. Pode jogar, a cópia é feita quando você fechar.",
        };
        _deuRuim.IsVisible = a.CopiaAutomatica && estado == Estado.Jogando;
        _jaCopia.IsVisible = a.CopiaAutomatica && estado is Estado.EsperandoLauncher or Estado.TentandoDeNovo;
    }

    void MostrarAndamento(Progresso? p)
    {
        _andamento.IsVisible = p is not null;
        if (p is null) return;
        _etapa.Text = p.Total > 0 ? $"{p.Mundo}: {p.Etapa.ToLower(Aplicativo.Brasil)} {Arquivos.Tamanho(p.Feito)} de {Arquivos.Tamanho(p.Total)}" : $"{p.Mundo}: {p.Etapa.ToLower(Aplicativo.Brasil)}";
        _barra.IsIndeterminate = p.Total == 0;
        _barra.Value = p.Fracao * 100;
    }

    // ---------- Perguntas e avisos por cima da janela ----------

    /// <summary>Pergunta com um botão de confirmar e outro de cancelar. Esc cancela.</summary>
    /// <param name="inesperada">Aparece sem a pessoa ter clicado em nada: o Enter de quem estava digitando não pode confirmar.</param>
    /// <param name="desistir">Fecha a pergunta sem resposta, como se a pessoa cancelasse.</param>
    public Task<bool> Perguntar(string titulo, string texto, string confirmar, string classe = "copiar", bool inesperada = false, CancellationToken desistir = default) =>
        Cartao(titulo, texto, confirmar, classe, "Cancelar", focarNao: inesperada, desistir: desistir);

    public Task Avisar(string titulo, string texto) => Cartao(titulo, texto, "Entendi", "", null);

    /// <summary>Pede um nome, já com uma sugestão. O problema aparece enquanto a pessoa digita. Devolve nada se ela cancelar.</summary>
    public async Task<string?> PedirNome(string titulo, string texto, string sugestao, int maximo, string confirmar, Func<string, string?> problema)
    {
        var campo = new TextBox { Text = sugestao, MaxLength = maximo }.Descrito("Nome do mundo");
        var aviso = T("", 14, Perigo);
        string Nome() => (campo.Text ?? "").Trim();
        return await Cartao(titulo, texto, confirmar, "copiar", "Cancelar", Coluna(6, campo, aviso), campo, sim =>
        {
            void Rever() { aviso.Text = problema(Nome()) ?? ""; aviso.IsVisible = aviso.Text != ""; sim.IsEnabled = !aviso.IsVisible; }
            campo.TextChanged += (_, _) => Rever();
            campo.AttachedToVisualTree += (_, _) => campo.SelectAll();   // digitar já troca a sugestão
            sim.IsDefault = true;
            Rever();
        }) ? Nome() : null;
    }

    /// <summary>
    /// Se a pasta das cópias tem mundos que não estão no jogo, oferece trazê-los com um clique. Um resumo só, no fim.
    /// </summary>
    public async Task OferecerReencontro()
    {
        List<Perdido> perdidos = [];
        var ajustes = _central.Ajustes;
        if (!await Tentar("Não consegui olhar as cópias", async () => perdidos = await Task.Run(() => Reencontro.Procurar(ajustes)), mesmoOcupado: true)) return;
        var voltam = perdidos.Where(p => p.Motivo == "").ToList();
        if (voltam.Count == 0) return;
        const int Mostrar = 8;
        var lista = string.Join("\n", voltam.Take(Mostrar).Select(p => $"•  {p.Nome}, como era {NaFrase(p.Melhor!.Data)}"
            + (p.Preterida is { } n ? $". Há uma cópia mais nova, de {DiaEHora(n.Data)}, mas {(n.Suspeita ? "suspeita" : "com problema")}. Ela continua na tela do mundo" : "")));
        if (voltam.Count > Mostrar) lista += $"\n•  e mais {voltam.Count - Mostrar}";
        if (!await Cartao(voltam.Count == 1 ? "Trazer seu mundo de volta?" : "Trazer seus mundos de volta?",
            $"{(voltam.Count == 1 ? "Este mundo tem cópia e não está" : "Estes mundos têm cópia e não estão")} no jogo:\n\n{lista}\n\nNada que já está no jogo muda. Se preferir, deixe para depois: as cópias continuam guardadas.",
            "Trazer de volta", "voltar", "Agora não")) return;

        List<Volta> voltas = [];
        if (!await Tentar("Os mundos não voltaram", async () => voltas = await _central.Reencontrar(), mesmoOcupado: true)) return;
        var (vieram, fora) = (voltas.Where(v => v.Problema == "").Select(v => v.Nome).ToList(), voltas.Where(v => v.Problema != "").ToList());
        var texto = vieram.Count == 0 ? "" : $"De volta na pasta do jogo: {string.Join(", ", vieram)}.";
        if (fora.Count > 0)
            texto += $"{(texto == "" ? "" : "\n\n")}Não {(fora.Count == 1 ? "voltou" : "voltaram")}, e as cópias continuam guardadas:\n{string.Join("\n", fora.Take(Mostrar).Select(v => $"•  {v.Nome}: {v.Problema}"))}";
        if (fora.Count > Mostrar) texto += $"\n•  e mais {fora.Count - Mostrar}, que estão no Diário";
        await Avisar(fora.Count == 0 ? "Pronto, pode jogar" : vieram.Count == 0 ? "Os mundos não voltaram" : "Nem todos os mundos voltaram", texto);
    }

    readonly SemaphoreSlim _umCartao = new(1);   // dois avisos ao mesmo tempo aparecem um depois do outro

    async Task<bool> Cartao(string titulo, string texto, string sim, string classe, string? nao, Control? extra = null, Control? foco = null, Action<Button>? preparar = null,
        bool focarNao = false, CancellationToken desistir = default)
    {
        try { await _umCartao.WaitAsync(desistir); }
        catch (OperationCanceledException) { return false; }
        try { return await MostrarCartao(titulo, texto, sim, classe, nao, extra, foco, preparar, focarNao || classe == "perigo", desistir); }
        finally { _umCartao.Release(); }
    }

    Task<bool> MostrarCartao(string titulo, string texto, string sim, string classe, string? nao, Control? extra, Control? foco, Action<Button>? preparar, bool focarNao, CancellationToken desistir)
    {
        var resposta = new TaskCompletionSource<bool>();
        void Fechar(bool r)
        {
            if (resposta.Task.IsCompleted) return;   // já respondido: o que está na tela agora é outro cartão
            _sobre.IsVisible = false;
            _sobre.Children.Clear();
            resposta.TrySetResult(r);
        }
        var bSim = Botao(sim, () => Fechar(true), classe);
        var bNao = nao is null ? null : Botao(nao, () => Fechar(false));
        (nao is null ? bSim : bNao!).IsCancel = true;
        var botoes = Linha(10, bNao, bSim);
        botoes.HorizontalAlignment = HorizontalAlignment.Right;
        var caixa = Caixa(Coluna(14, Titulo(titulo, 24), T(texto, 15), extra, botoes), 26);
        (caixa.MaxWidth, caixa.VerticalAlignment, caixa.HorizontalAlignment) = (520, VerticalAlignment.Center, HorizontalAlignment.Center);
        preparar?.Invoke(bSim);
        _sobre.Children.Clear();
        _sobre.Children.Add(caixa);
        _sobre.IsVisible = true;
        var primeiro = foco ?? (focarNao ? bNao! : bSim);   // Enter sem querer não pode apagar nem trocar nada
        primeiro.AttachedToVisualTree += (_, _) => primeiro.Focus();
        primeiro.Focus();
        desistir.Register(() => Fechar(false));   // quem desiste é sempre a própria janela
        return resposta.Task;
    }

    /// <summary>Roda uma ação e, se der errado, explica o motivo.</summary>
    public async Task<bool> Tentar(string falhou, Func<Task> acao, bool mesmoOcupado = false)
    {
        if (_central.Ocupado && !mesmoOcupado) { await Avisar("Um momento", "Já há uma cópia ou restauração em andamento. Espere terminar e tente de novo."); return false; }
        try { await acao(); return true; }
        catch (OperationCanceledException) { return false; }
        catch (Exception e) when (Falha.Prevista(e) || e is InvalidDataException) { await Avisar(falhou, e.Message); return false; }
    }

    public async Task<string?> EscolherPasta(string titulo)
    {
        var r = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = titulo });
        return r.Count > 0 ? r[0].TryGetLocalPath() : null;
    }
}
