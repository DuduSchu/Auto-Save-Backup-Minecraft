using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Estrato.Core;
using static Estrato.Tema;

namespace Estrato;

public sealed class TelaDeAjustes : UserControl
{
    readonly Central _central;
    readonly JanelaPrincipal _janela;
    readonly ScrollViewer _rolagem = new();

    public TelaDeAjustes(Central central, JanelaPrincipal janela)
    {
        (_central, _janela) = (central, janela);
        Content = _rolagem;
        Montar();
    }

    /// <summary>
    /// Grava a mudança na hora. Se for inválida, explica e mostra de novo o que valia.
    /// A tela só é refeita quando a mudança acrescenta ou tira itens dela.
    /// </summary>
    Task<bool> Mudar(Action<Ajustes> mudar, bool refazer = false) => Mudar(() => Task.FromResult(mudar), refazer);

    async Task<bool> Mudar(Func<Task<Action<Ajustes>>> preparar, bool refazer = false)
    {
        var deu = await _janela.Tentar("Esta mudança não foi feita", async () => _central.Mudar(await preparar(), validar: true),
            mesmoOcupado: true);   // a cópia em andamento segue com os ajustes de quando começou
        if (!deu || refazer) Montar();
        return deu;
    }

    /// <summary>Como Mudar, mas antes mostra as cópias que passariam a sair e pede a confirmação.</summary>
    async Task MudarLimite(Action<Ajustes> mudar, bool refazer = false, string sim = "Mudar o limite")
    {
        var (antes, depois) = (_central.Ajustes, _central.Ajustes.Clonar());
        mudar(depois);
        List<Saida> saidas = [];
        var deu = await _janela.Tentar("Esta mudança não foi feita", async () => saidas = await Task.Run(() => Limpeza.Prever(antes, depois, DateTime.Now)), mesmoOcupado: true);
        if (deu && saidas.Count > 0)
        {
            const int Mostrar = 6;
            var lista = string.Join("\n", saidas.Take(Mostrar).Select(s => $"•  {s.Mundo}, {Quando(s.Copia.Data).ToLower(Aplicativo.Brasil)}{(s.NaNuvem ? " (na nuvem)" : "")}"));
            if (saidas.Count > Mostrar) lista += $"\n•  e mais {saidas.Count - Mostrar}";
            deu = await _janela.Perguntar(saidas.Count == 1 ? "1 cópia vai ser apagada" : $"{saidas.Count} cópias vão ser apagadas",
                $"{lista}\n\nO que passa do novo limite sai na próxima limpeza, sem ir para a Lixeira. Para manter uma cópia, cancele e use o botão Fixar na tela do mundo.", sim, "perigo");
        }
        if (deu) await Mudar(mudar, refazer); else Montar();   // cancelou: volta a mostrar o que valia
    }

    // Se a tela foi refeita antes de o número ser entregue, mostra o valor novo na tela atual
    CampoDeNumero Dias(string antes, string depois, int valor, int maximo, Action<Ajustes, int> mudar)
    {
        CampoDeNumero? campo = null;
        return campo = new CampoDeNumero(antes, depois, valor, 1, maximo, async v =>
        {
            await MudarLimite(x => mudar(x, (int)v));
            if (campo!.Parent?.Parent is not StackPanel tela || _rolagem.Content != tela) Montar();
        }, esperar: true);
    }

    // Monta tudo à parte e troca de uma vez: se for chamada de novo no meio, nada aparece repetido
    void Montar()
    {
        var a = _central.Ajustes;
        var tela = Coluna(30, Titulo("Ajustes", 34), CopiaAutomatica(a), OndeGuardar(a), BackupEmNuvem(a), OQueCopiar(a), Sobre());
        (tela.MaxWidth, tela.HorizontalAlignment, tela.Margin) = (720, HorizontalAlignment.Left, new Thickness(28, 24, 28, 28));
        _rolagem.Content = tela;
    }

    Control CopiaAutomatica(Ajustes a) => Parte("Quando copiar", "O que for pulado por estas regras não se perde: soma para a próxima sessão.",
        Chave("Copiar sozinho quando o jogo fechar", a.CopiaAutomatica, v => Mudar(x => x.CopiaAutomatica = v)),
        Chave("Esperar o launcher fechar também", a.EsperarLauncher, v => Mudar(x => x.EsperarLauncher = v)),
        OperatingSystem.IsWindows() ? Chave("Abrir junto com o Windows", Instalacao.IniciaComWindows(), IniciarComWindows) : null,
        new CampoDeNumero("Pular sessões com menos de", "minutos", a.MinutosMinimos, 0, 600, v => Mudar(x => x.MinutosMinimos = v)),
        new CampoDeNumero("Pular se mudou menos de", "MB", a.MudancaMinimaMB, 0, 1000, v => Mudar(x => x.MudancaMinimaMB = v)));

    async Task IniciarComWindows(bool ligar)
    {
        var deu = await _janela.Tentar("Esta mudança não foi feita", () =>
        {
            if (!OperatingSystem.IsWindows()) return Task.CompletedTask;
            if (ligar && !Instalacao.Instalado) Instalacao.Instalar(Environment.ProcessPath!);   // a pasta do programa foi apagada
            Instalacao.IniciarComWindows(ligar);
            return Task.CompletedTask;
        }, mesmoOcupado: true);
        if (!deu) Montar();
    }

    Control OndeGuardar(Ajustes a) => Parte("Onde guardar", "Cada cópia é um arquivo .zip, guardado em uma pasta com o nome do mundo. O mundo do jogo não é movido nem alterado.",
        new Grid
        {
            ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12,
            Children = { Coluna(0, T("Pasta das cópias", 15), Caminho(a.Destino)), Botao("Trocar", TrocarDestino).Em(1) },
        },
        QuantasPorDia(a),
        !a.GuardarTodas ? null : Dias("Guardar as últimas", "cópias de cada mundo", a.CopiasGuardadas, 999, (x, v) => x.CopiasGuardadas = v),
        !a.GuardarTodas ? null : T("Cada sessão deixa a sua cópia, em ordem, sem substituir a anterior. Ao passar do número, a mais antiga é apagada. Ocupa mais espaço.", 14, Apagado),
        Dias(a.GuardarTodas ? "Manter também a última cópia dos últimos" : "Guardar os últimos", "dias com cópia", a.DiasGuardados, 365, (x, v) => x.DiasGuardados = v),
        T(a.GuardarTodas ? "Assim, um dia com muitas sessões não apaga os dias anteriores, mesmo que passe um pouco do número de cópias."
            : "Fica uma cópia por dia, a mais nova. Ao passar do número, a mais antiga é apagada.", 14, Apagado),
        Chave("Apagar também pelo tempo", a.DiasDeIdade > 0, v => MudarLimite(x => x.DiasDeIdade = v ? 30 : 0, refazer: true)),
        a.DiasDeIdade == 0 ? null : Dias("Apagar as cópias com mais de", "dias", a.DiasDeIdade, 3650, (x, v) => x.DiasDeIdade = v),
        a.DiasDeIdade == 0 ? null : T("Vale para todos os mundos, também na nuvem. A última cópia boa de cada um fica sempre.", 14, Apagado),
        T("As cópias fixadas nunca saem sozinhas, nem da nuvem.", 14, Apagado));

    // Os dois jeitos de guardar ficam à vista, e só um vale por vez
    Control QuantasPorDia(Ajustes a)
    {
        var opcoes = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        foreach (var (texto, todas) in new[] { ("Uma por dia", false), ("Todas do dia", true) })
        {
            var b = new RadioButton { GroupName = "por dia", IsChecked = a.GuardarTodas == todas, Content = T(texto, 15) }.Descrito($"Cópias do mesmo dia: {texto}");
            b.Classes.Add("linha");
            b.Classes.Add("opcao");
            b.Click += async (_, _) =>
            {
                if (_central.Ajustes.GuardarTodas != todas) await MudarLimite(x => x.GuardarTodas = todas, refazer: true, sim: todas ? "Guardar todas" : "Guardar uma por dia");
            };
            opcoes.Children.Add(b);
        }
        return Coluna(6, T("Quando você joga mais de uma vez no mesmo dia, guardar", 15), opcoes);
    }

    async Task TrocarDestino()
    {
        var atual = _central.Ajustes.Destino;
        if (await _janela.EscolherPasta("Onde guardar as cópias") is not { } nova || Arquivos.MesmoCaminho(nova, atual)) return;
        if (await _janela.Perguntar("Trocar a pasta das cópias?", $"As próximas cópias vão para {nova}. As que já existem continuam em {atual} e só voltam a aparecer aqui se você escolher aquela pasta de novo.", "Trocar"))
            if (await Mudar(() => Task.Run(() => Ajustes.UsarPastas(destino: nova)), refazer: true)) await _janela.OferecerReencontro();
    }

    Control BackupEmNuvem(Ajustes a)
    {
        var dias = Dias("Na nuvem, guardar os últimos", "dias com cópia", a.DiasNoExtra, 365, (x, v) => x.DiasNoExtra = v);
        var umaPorDia = T("Na nuvem fica uma cópia por dia, para não encher a sua conta.", 14, Apagado);
        void Mostrar(string pasta) => (dias.IsVisible, umaPorDia.IsVisible) = (pasta != "", pasta != "" && a.GuardarTodas);
        Mostrar(a.DestinoExtra);
        return Parte("Backup em nuvem", "Uma segunda cópia, fora do computador.",
            new EscolhaDaNuvem(_janela, a.DestinoExtra, async pasta =>
            {
                var antes = _central.Ajustes.DiasNoExtra;
                var deu = await Mudar(() => Task.Run(() => Ajustes.UsarPastas(nuvem: pasta)));
                if (deu) Mostrar(pasta);
                if (deu && antes != _central.Ajustes.DiasNoExtra) Montar();   // a pasta já tinha mais dias: mostra o número novo
                return deu;
            }), dias, umaPorDia);
    }

    // Cada launcher com os mundos dele logo abaixo
    Control OQueCopiar(Ajustes a)
    {
        var itens = new List<Control>();
        // Um launcher pode ter mais de uma pasta; aparece uma vez só. Pastas avulsas aparecem uma a uma.
        foreach (var grupo in a.Fontes.GroupBy(f => f.Nome == Launchers.PastaAvulsa ? f.Caminho : f.Nome))
        {
            var caminhos = grupo.Select(f => f.Caminho).ToHashSet();
            var ligado = grupo.Any(f => f.Ativa);
            var chave = Chave(grupo.First().Nome, ligado, v => Mudar(x => { foreach (var f in x.Fontes.Where(f => caminhos.Contains(f.Caminho))) f.Ativa = v; }, refazer: true));
            var parte = Coluna(6, chave);
            foreach (var f in grupo)
            {
                var achou = Arquivos.Expandir(f.Caminho).Count > 0;
                if (!achou && grupo.Any(g => Arquivos.Expandir(g.Caminho).Count > 0)) continue;   // o launcher usa outra das pastas conhecidas
                parte.Children.Add(Caminho(Environment.ExpandEnvironmentVariables(f.Caminho) + (achou ? "" : " (pasta não encontrada)")).Margem(54, -6, 0, 0));
            }
            if (ligado) foreach (var m in MundosDe([.. grupo])) parte.Children.Add(ChaveDoMundo(a, m).Margem(54, 0, 0, 0));
            if (grupo.First().Nome == Launchers.PastaAvulsa)
                parte.Children.Add(Linha(0, Botao("Tirar da lista", () => Mudar(x => x.Fontes.RemoveAll(f => caminhos.Contains(f.Caminho)), refazer: true))).Margem(54, 0, 0, 0));
            itens.Add(parte);
        }
        itens.Add(Linha(0, Botao("Adicionar outra pasta de mundos", AdicionarFonte)));
        return Parte("O que copiar", "Desligar um launcher ou um mundo para a cópia automática dele. As cópias já feitas continuam guardadas.", [.. itens]);
    }

    static List<Mundo> MundosDe(List<Fonte> fontes)
    {
        try { return Mundos.Listar(new Ajustes { Fontes = fontes }); }
        catch (Exception e) when (Falha.Prevista(e)) { return []; }
    }

    Control ChaveDoMundo(Ajustes a, Mundo m) => Chave(m.Nome, !a.EstaFora(m.Pasta), v => Mudar(x =>
    {
        if (v) x.PorNaProtecao(m.Pasta); else x.TirarDaProtecao(m.Pasta);
    }));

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
        }, refazer: true);
    }

    Control Sobre() => Parte($"Estrato {Programa.Versao.ToString(3)}", "O Estrato não usa internet nem envia nada. Projeto independente, sem ligação com a Mojang ou a Microsoft.",
        Quebra(Botao("Página do projeto", () => Aplicativo.Abrir("https://github.com/DuduSchu/Auto-Save-Backup-Minecraft")),
            Botao("Pasta do programa", () => Aplicativo.Abrir(_central.Dados)),
            OperatingSystem.IsWindows() ? Botao("Remover do Windows", Remover) : null));

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    async Task Remover()
    {
        if (!await _janela.Perguntar("Remover o Estrato do Windows?", "A cópia automática para, e o programa deixa de abrir com o PC. Suas cópias e seus mundos continuam onde estão.", "Remover")) return;
        await _janela.Tentar("Não consegui remover", [System.Runtime.Versioning.SupportedOSPlatform("windows")] async () =>
        {
            Instalacao.Remover();
            _central.Mudar(a => a.CopiaAutomatica = false);
            Montar();
            await _janela.Avisar("Removido", $"Para terminar, feche o Estrato e apague a pasta {Path.GetDirectoryName(Instalacao.Programa)}. Ela contém só o programa.");
            Aplicativo.Abrir(Path.GetDirectoryName(Instalacao.Programa)!);
        });
    }

    // ---------- Peças ----------

    static Control Parte(string titulo, string texto, params Control?[] itens) =>
        Coluna(10, [Coluna(2, Titulo(titulo, 22), T(texto, 14, Apagado)), .. itens]);

    static TextBlock Caminho(string caminho) => new() { Text = caminho, FontSize = 13, Foreground = Apagado, TextTrimming = TextTrimming.PrefixCharacterEllipsis };

    static Control Chave(string texto, bool ligada, Func<bool, Task> mudou)
    {
        var c = new ToggleSwitch { IsChecked = ligada }.Descrito(texto);
        c.IsCheckedChanged += async (_, _) => await mudou(c.IsChecked == true);
        var t = T(texto, 15).Em(1);
        t.VerticalAlignment = VerticalAlignment.Center;
        return new Grid { ColumnDefinitions = new("54,*"), Children = { c, t } };
    }
}
