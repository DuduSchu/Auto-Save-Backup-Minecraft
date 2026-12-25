using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Estrato.Core;
using static Estrato.Tema;

namespace Estrato;

/// <summary>O que o programa fez, em ordem de tempo.</summary>
public static class TelaDoDiario
{
    public static Control Criar(Central central)
    {
        var lista = Coluna(0);
        DateTime dia = default;
        foreach (var l in central.Diario.Ler())
        {
            if (l.Quando.Date != dia)
            {
                dia = l.Quando.Date;
                lista.Children.Add(Titulo(Quando(l.Quando).Split(',')[0], 20).Margem(0, 18, 0, 6));
            }
            var cor = l.Tipo switch { Diario.Tipo.Copia => Cobre, Diario.Tipo.Aviso => Ouro, Diario.Tipo.Erro => Perigo, _ => Realce };
            lista.Children.Add(new Grid
            {
                ColumnDefinitions = new("Auto,56,*"), Margin = new Thickness(0, 5),
                Children =
                {
                    new Border { Background = cor, Width = 10, Height = 10, Margin = new Thickness(0, 6, 12, 0), VerticalAlignment = VerticalAlignment.Top },
                    T($"{l.Quando:HH:mm}", 14, Apagado).Em(1), T(l.Texto, 15).Em(2),
                },
            });
        }
        if (lista.Children.Count == 0) lista.Children.Add(T("Ainda não aconteceu nada. As cópias e os avisos aparecem aqui.", 16, Apagado).Margem(0, 12, 0, 0));
        lista.MaxWidth = 760;
        lista.HorizontalAlignment = HorizontalAlignment.Left;
        return new ScrollViewer { Content = Coluna(0, Titulo("Diário", 34), lista).Margem(28, 24, 28, 20) };
    }
}

/// <summary>Primeira abertura: mostra o que foi encontrado e começa com um clique.</summary>
public sealed class TelaDeBoasVindas : UserControl
{
    readonly Central _central;
    readonly JanelaPrincipal _janela;
    readonly Ajustes _a;
    readonly TextBlock _destino = T("", 16, forte: true), _alerta = T("", 14, Ouro);
    readonly CheckBox _nuvem = new();
    readonly string? _pastaDaNuvem;

    public TelaDeBoasVindas(Central central, JanelaPrincipal janela)
    {
        (_central, _janela) = (central, janela);
        string? antiga = null;
        try { antiga = FerramentaAntiga.AcharConfig(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _a = antiga is null ? new Ajustes() : Ajustes.DoConfigIni(antiga);
        Launchers.Completar(_a);
        if (_a.Destino == "") _a.Destino = Launchers.SugerirDestino(_a.Fontes[0].Caminho);
        _pastaDaNuvem = _a.DestinoExtra != "" ? _a.DestinoExtra : Launchers.SugerirNuvem();

        List<Mundo> mundos;
        try { mundos = Mundos.Listar(_a); } catch (Exception e) when (e is Falha or IOException or UnauthorizedAccessException) { mundos = []; }
        var achei = mundos.Count switch
        {
            0 => "Ainda não achei mundos na pasta padrão do Minecraft Java. Assim que você criar um, ele entra na proteção.",
            1 => $"Achei 1 mundo: {mundos[0].Nome}.",
            <= 6 => $"Achei {mundos.Count} mundos: {string.Join(", ", mundos.Select(m => m.Nome))}.",
            _ => $"Achei {mundos.Count} mundos, entre eles {string.Join(", ", mundos.Take(5).Select(m => m.Nome))}.",
        };
        var outros = _a.Fontes.Where(f => !f.Ativa).Select(f => f.Nome).Distinct().ToList();
        if (outros.Count > 0) achei += $" Também há mundos de {string.Join(" e ", outros)}, que ficam de fora até você ligar em Ajustes.";

        _nuvem.Content = T($"Levar também a cópia mais nova para {_pastaDaNuvem}", 15);
        _nuvem.IsVisible = _pastaDaNuvem is not null;
        _nuvem.IsChecked = _a.DestinoExtra != "";

        var ligada = OperatingSystem.IsWindows() && FerramentaAntiga.Ligada;
        var conteudo = Coluna(22,
            Coluna(6, Titulo("Seus mundos, camada por camada", 36),
                T("O Estrato guarda uma cópia do seu mundo cada vez que você termina de jogar. Se algo der errado, você volta para o dia que quiser.", 17, Apagado)),
            Parte("Mundos", T(achei, 16)),
            Parte("Onde guardar as cópias", Linha(14, _destino, Botao("Trocar", Trocar)), _alerta, _nuvem),
            antiga is null && !ligada ? null : Parte("Ferramenta anterior", T(
                (antiga is null ? "" : "Aproveitei a configuração dela, e as cópias já feitas continuam valendo. ") + "O Estrato assume a cópia automática e desliga o monitor antigo. Nenhum arquivo dela é apagado.", 16)),
            Coluna(10, Botao("Proteger meus mundos", Comecar, "copiar"),
                T("O programa se instala na sua conta do Windows, sem pedir administrador, e abre junto com o PC. Dá para mudar tudo em Ajustes.", 14, Apagado)));
        conteudo.MaxWidth = 640;
        conteudo.Margin = new Thickness(48, 40);
        // À esquerda, um corte de terreno com as idades do cobre
        var corte = new StackPanel { Background = Lateral, ClipToBounds = true };
        corte.Children.Add(new Camada(null) { Height = 90 });
        for (var i = 0; i < 9; i++)
        {
            var data = DateTime.Now.AddDays(-i * 1.4);
            corte.Children.Add(new Camada(new Copia { Arquivo = $"{i}.zip", Data = data, Fixada = i == 4 }) { Height = 70 + Acaso(9, i, 0) * 60 });
        }
        Content = new Grid { ColumnDefinitions = new("240,*"), Children = { corte, new ScrollViewer { Content = conteudo }.Em(1) } };
        MostrarDestino();
    }

    static Control Parte(string titulo, params Control[] itens) => Coluna(8, [Titulo(titulo, 21), .. itens]);

    void MostrarDestino()
    {
        _destino.Text = _a.Destino;
        var mesmo = Discos.MesmoDisco(_a.Destino, Environment.ExpandEnvironmentVariables(_a.Fontes[0].Caminho));
        _alerta.Text = "Esta pasta fica no mesmo disco do jogo. Se o disco falhar, perdem-se o mundo e as cópias. Se tiver outro disco, prefira ele.";
        _alerta.IsVisible = mesmo;
    }

    async Task Trocar()
    {
        if (await _janela.EscolherPasta("Onde guardar as cópias") is not { } pasta) return;
        _a.Destino = pasta;
        MostrarDestino();
    }

    async Task Comecar()
    {
        IsEnabled = false;
        var deu = await _janela.Tentar("Ainda não deu para começar", async () =>
        {
            _a.DestinoExtra = _nuvem.IsChecked == true ? _pastaDaNuvem! : "";
            _a.Validar();
            await Task.Run(() =>
            {
                Directory.CreateDirectory(_a.Destino);
                if (!OperatingSystem.IsWindows()) return;
                Instalacao.Instalar(Environment.ProcessPath!);
                Instalacao.IniciarComWindows(true);
                FerramentaAntiga.Desligar();
            });
            _a.Configurado = true;
            _central.Salvar(_a);
        });
        IsEnabled = true;
        if (!deu) return;
        _janela.Remontar();
        await _janela.Tentar("A primeira cópia não foi feita", async () =>
        {
            var r = await _central.Copiar(Motivo.Manual);
            if (r.FirstOrDefault(x => x.Situacao == Situacao.Falhou) is { } f) throw new Falha($"{f.Mundo.Nome}: {f.Texto}");
        });
    }
}

public sealed class TelaDeAjustes : UserControl
{
    readonly Central _central;
    readonly JanelaPrincipal _janela;
    readonly StackPanel _conteudo = Coluna(30);

    public TelaDeAjustes(Central central, JanelaPrincipal janela)
    {
        (_central, _janela) = (central, janela);
        _conteudo.MaxWidth = 720;
        _conteudo.HorizontalAlignment = HorizontalAlignment.Left;
        _conteudo.Margin = new Thickness(28, 24, 28, 28);
        Content = new ScrollViewer { Content = _conteudo };
        Montar();
    }

    // Cada mudança vale na hora. Se for inválida, explica e volta ao que era.
    async Task Mudar(Action<Ajustes> mudar)
    {
        var novos = _central.Ajustes.Clonar();
        mudar(novos);
        await _janela.Tentar("Esta mudança não foi feita", () => { novos.Validar(); _central.Salvar(novos); return Task.CompletedTask; });
        Montar();
    }

    void Montar()
    {
        var a = _central.Ajustes;
        _conteudo.Children.Clear();
        _conteudo.Children.Add(Titulo("Ajustes", 34));

        // Quando copiar
        var automatica = Chave("Copiar sozinho quando o jogo fechar", a.CopiaAutomatica, v => Mudar(x => x.CopiaAutomatica = v));
        var launcher = Chave("Esperar o launcher fechar também", a.EsperarLauncher, v => Mudar(x => x.EsperarLauncher = v));
        var iniciar = OperatingSystem.IsWindows() ? Chave("Abrir junto com o Windows", Instalacao.IniciaComWindows(), v =>
        {
            if (OperatingSystem.IsWindows()) Instalacao.IniciarComWindows(v);
            return Task.CompletedTask;
        }) : null;
        _conteudo.Children.Add(Parte("Quando copiar", "O que for pulado por estas regras não se perde: soma para a próxima sessão.",
            automatica, launcher, iniciar,
            Numero("Pular sessões com menos de", "minutos", a.MinutosMinimos, 0, 600, v => Mudar(x => x.MinutosMinimos = v)),
            Numero("Pular se mudou menos de", "MB", a.MudancaMinimaMB, 0, 1000, v => Mudar(x => x.MudancaMinimaMB = v))));

        // Onde guardar
        var extra = a.DestinoExtra == "" ? null : Numero("Na segunda pasta, guardar os últimos", "dias com cópia", a.DiasNoExtra, 1, 365, v => Mudar(x => x.DiasNoExtra = (int)v));
        _conteudo.Children.Add(Parte("Onde e quanto guardar", "Fica uma cópia por dia, a mais nova. As fixadas não entram na conta.",
            Pasta("Pasta das cópias", a.Destino, async () =>
            {
                if (await _janela.EscolherPasta("Onde guardar as cópias") is not { } p || Arquivos.MesmoCaminho(p, a.Destino)) return;
                if (await _janela.Perguntar("Trocar a pasta das cópias?", $"As próximas cópias vão para {p}. As que já existem continuam em {a.Destino} e só voltam a aparecer aqui se você escolher aquela pasta de novo.", "Trocar"))
                    await Mudar(x => x.Destino = p);
            }),
            Numero("Guardar os últimos", "dias com cópia", a.DiasGuardados, 1, 365, v => Mudar(x => x.DiasGuardados = (int)v)),
            Pasta("Segunda pasta, como a do Google Drive", a.DestinoExtra == "" ? "Não usada" : a.DestinoExtra,
                async () => { if (await _janela.EscolherPasta("Segunda pasta para as cópias") is { } p) await Mudar(x => x.DestinoExtra = p); },
                a.DestinoExtra == "" ? null : () => Mudar(x => x.DestinoExtra = "")),
            extra));

        // De onde copiar
        var fontes = a.Fontes.Select((f, i) =>
        {
            var quantos = Arquivos.Expandir(f.Caminho).Count;
            var detalhe = quantos == 0 ? $"{f.Caminho} (pasta não encontrada)" : f.Caminho;
            var chave = Chave(f.Nome, f.Ativa, v => Mudar(x => x.Fontes[i].Ativa = v));
            return (Control)Coluna(0, chave, new TextBlock { Text = detalhe, FontSize = 13, Foreground = Apagado, TextTrimming = TextTrimming.PrefixCharacterEllipsis }.Margem(54, 0, 0, 4));
        });
        _conteudo.Children.Add(Parte("De quais launchers", "Desligar um launcher não apaga as cópias dele.",
            [.. fontes, Linha(0, Botao("Adicionar outra pasta de mundos", AdicionarFonte))]));

        // Mundos fora
        var mundos = Mundos.Listar(a);
        if (mundos.Count > 0)
            _conteudo.Children.Add(Parte("Quais mundos", "Os desligados não entram na cópia automática, mas dá para copiar a pedido.", [.. mundos.Select(m =>
                Chave(m.Nome, !a.MundosFora.Any(f => Arquivos.MesmoCaminho(f, m.Pasta)), v => Mudar(x =>
                {
                    x.MundosFora.RemoveAll(f => Arquivos.MesmoCaminho(f, m.Pasta));
                    if (!v) x.MundosFora.Add(m.Pasta);
                })))]));

        _conteudo.Children.Add(Parte($"Estrato {Programa.Versao.ToString(3)}", "Não usa internet nem envia nada. Projeto independente, sem ligação com a Mojang ou a Microsoft.",
            Quebra(Botao("Página do projeto", () => Aplicativo.Abrir("https://github.com/DuduSchu/Auto-Save-Backup-Minecraft")),
                Botao("Pasta do programa", () => Aplicativo.Abrir(_central.Dados)),
                OperatingSystem.IsWindows() ? Botao("Remover do Windows", Remover) : null)));
    }

    async Task AdicionarFonte()
    {
        if (await _janela.EscolherPasta("Pasta de mundos (saves)") is not { } p) return;
        // Quem escolher a pasta do jogo ou de um mundo quase sempre quer a pasta "saves"
        if (Directory.Exists(Path.Combine(p, "saves"))) p = Path.Combine(p, "saves");
        else if (File.Exists(Path.Combine(p, "level.dat"))) p = Path.GetDirectoryName(p)!;
        await Mudar(x =>
        {
            if (x.Fontes.FirstOrDefault(f => Arquivos.MesmoCaminho(Environment.ExpandEnvironmentVariables(f.Caminho), p)) is { } ja) ja.Ativa = true;
            else x.Fontes.Add(new Fonte { Nome = Launchers.NomeDe(p), Caminho = p, Ativa = true });
        });
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    async Task Remover()
    {
        if (!await _janela.Perguntar("Remover o Estrato do Windows?", "A cópia automática para, e o programa deixa de abrir com o PC. Suas cópias e seus mundos continuam onde estão.", "Remover")) return;
        await _janela.Tentar("Não consegui remover", [System.Runtime.Versioning.SupportedOSPlatform("windows")] async () =>
        {
            Instalacao.Remover();
            var novos = _central.Ajustes.Clonar();
            novos.CopiaAutomatica = false;
            _central.Salvar(novos);
            await _janela.Avisar("Removido", $"Para terminar, feche o Estrato e apague a pasta {Path.GetDirectoryName(Instalacao.Programa)}. Ela contém só o programa.");
            Aplicativo.Abrir(Path.GetDirectoryName(Instalacao.Programa)!);
        });
    }

    // ---------- Peças ----------

    static Control Parte(string titulo, string texto, params Control?[] itens) =>
        Coluna(10, [Coluna(2, Titulo(titulo, 22), T(texto, 14, Apagado)), .. itens]);

    static Control Chave(string texto, bool ligada, Func<bool, Task> mudou)
    {
        var c = new ToggleSwitch { IsChecked = ligada }.Descrito(texto);
        c.IsCheckedChanged += async (_, _) => await mudou(c.IsChecked == true);
        var t = T(texto, 15).Em(1);
        t.VerticalAlignment = VerticalAlignment.Center;
        return new Grid { ColumnDefinitions = new("54,*"), Children = { c, t } };
    }

    static Control Numero(string antes, string depois, double valor, double minimo, double maximo, Func<double, Task> mudou)
    {
        var n = new NumericUpDown { Value = (decimal)valor, Minimum = (decimal)minimo, Maximum = (decimal)maximo, Increment = 1, FormatString = "0.##", Width = 130 }.Descrito($"{antes} ({depois})");
        n.LostFocus += async (_, _) => { if (n.Value is { } v && (double)v != valor) await mudou((double)v); };
        n.Spinned += (_, _) => n.Focus();
        n.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter && n.Value is { } v && (double)v != valor) await mudou((double)v); };
        var (a, d) = (T(antes, 15), T(depois, 15));
        a.VerticalAlignment = d.VerticalAlignment = VerticalAlignment.Center;
        return Linha(10, a, n, d);
    }

    static Control Pasta(string nome, string caminho, Func<Task> trocar, Func<Task>? tirar = null) => new Grid
    {
        ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12,
        Children =
        {
            Coluna(0, T(nome, 15), new TextBlock { Text = caminho, FontSize = 13, Foreground = Apagado, TextTrimming = TextTrimming.PrefixCharacterEllipsis }),
            Linha(8, tirar is null ? null : Botao("Parar de usar", tirar), Botao(caminho == "Não usada" ? "Escolher" : "Trocar", trocar)).Em(1),
        },
    };
}
