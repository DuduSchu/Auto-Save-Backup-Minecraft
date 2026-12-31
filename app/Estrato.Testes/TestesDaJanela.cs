using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>
/// Abre a janela de verdade, sem tela, com mundos fictícios. Com ESTRATO_CAPTURAS=pasta, grava as imagens.
/// </summary>
public sealed partial class TestesDaJanela : IDisposable
{
    static readonly HeadlessUnitTestSession Sessao = HeadlessUnitTestSession.StartNew(typeof(Montagem));
    readonly Fabrica f = new();
    public void Dispose() => f.Dispose();

    public static class Montagem
    {
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Aplicativo>().UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }

    sealed class SemJogo : ISonda
    {
        public bool JogoAberto() => false;
        public bool LauncherAberto(Ajustes ajustes) => false;
    }

    Central Central()
    {
        f.Ajustes.Configurado = true;
        var dados = Path.Combine(f.Raiz, "dados");
        f.Ajustes.Gravar(Path.Combine(dados, "ajustes.json"));
        return new Central(dados) { Sonda = new SemJogo() };
    }

    // Terreno com forma de exploração: uma área em volta do começo e uma viagem comprida
    static void Explorar(string pasta, uint data, int semente, double raio)
    {
        foreach (var velho in Directory.GetFiles(Path.Combine(pasta, "region"))) File.Delete(velho);
        for (var rx = -3; rx <= 4; rx++)
            for (var rz = -2; rz <= 2; rz++)
            {
                bool Existe(int i)
                {
                    double x = rx * 32 + i % 32, z = rz * 32 + i / 32, d = Math.Sqrt(x * x + z * z), a = Math.Atan2(z, x);
                    return d < raio * (1 + .35 * Math.Sin(a * 3 + 1) + .2 * Math.Sin(a * 7)) || (x > 0 && x < raio * 2.6 && Math.Abs(z - 14 * Math.Sin(x / 17)) < 7);
                }
                if (Enumerable.Range(0, 1024).Any(Existe))
                    File.WriteAllBytes(Path.Combine(pasta, "region", $"r.{rx}.{rz}.mca"), Fabrica.Regiao(semente + rx * 10 + rz, data, Existe));
            }
    }

    static async Task Esperar(Window janela, Func<bool> pronto)
    {
        for (var i = 0; i < 200 && !pronto(); i++) await Task.Delay(50);
        if (!pronto()) Fotografar(janela, "falhou");
        Assert.True(pronto(), "a tela não ficou pronta a tempo: " + string.Join(" | ", Textos(janela)));
        await Task.Delay(250);
    }

    static void Fotografar(Window janela, string nome)
    {
        if (Environment.GetEnvironmentVariable("ESTRATO_CAPTURAS") is { Length: > 0 }) janela.SetRenderScaling(2);
        var quadro = janela.CaptureRenderedFrame();
        Assert.NotNull(quadro);
        if (Environment.GetEnvironmentVariable("ESTRATO_CAPTURAS") is { Length: > 0 } pasta)
        {
            Directory.CreateDirectory(pasta);
            using var arquivo = File.Create(Path.Combine(pasta, nome + ".png"));
            quadro.Save(arquivo, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
    }

    static List<string> Textos(Control c) => [.. c.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")];
    static Button Botao(Control c, string texto) => c.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == texto && b.IsEffectivelyVisible);
    static void Clicar(Button b) => b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public Task Os_dois_icones_vao_dentro_do_programa() => Sessao.Dispatch<bool>(() =>
    {
        Assert.NotNull(Aplicativo.Icone);
        Assert.NotNull(Aplicativo.IconeDourado);
        return Task.FromResult(true);
    }, CancellationToken.None);

    [Fact]
    public Task Percorre_as_telas() => Sessao.Dispatch<bool>(async () =>
    {
        // Cinco dias de cópias, uma mudança de versão e um mundo que foi apagado
        var mundo = f.Mundo("Consolidado", "1.21.10", 4556, 0);
        var testes = f.Mundo("Testes", regioes: 1);
        var antigo = f.Mundo("Ilha perdida", regioes: 1);
        var dias = new[] { 9, 6, 4, 2, 1 };
        var feitos = new[] { "story/iron_tools", "story/mine_diamond", "story/enter_the_nether", "nether/find_fortress", "adventure/trade", "story/enchant_item" };
        var horas = new[] { 87, 89.6, 94.3, 95.1, 98.4 };
        for (var i = 0; i < dias.Length; i++)
        {
            Fabrica.Progresso(mundo, horas[i], i / 2, feitos[..(new[] { 1, 1, 3, 3, 6 }[i])]);
            Explorar(mundo, (uint)(1000 + i), i, 26 + i * 3);
            if (i == 2) Fabrica.Level(mundo, "Consolidado", "1.21.11", 4671);
            new Protecao(f.Ajustes).Copiar(Motivo.Fechamento, 60, $"s{i}", i == 4 ? null : mundo);
            var nova = f.Copias().First(c => c.Data.Date == DateTime.Today);
            Fabrica.Envelhecer(nova, DateTime.Today.AddDays(-dias[i]).AddHours(18 + i % 4).AddMinutes(i * 13 + 5));
            if (i == 2)   // a cópia fixada pela atualização guarda a nota pelo nome do arquivo
            {
                var fixada = f.Copias().First(c => c.Fixada);
                Deposito.Procurar(f.Destino, mundo)!.Anotar(fixada.Nome, "Última cópia antes de atualizar para 1.21.11");
            }
        }
        Directory.Delete(antigo, true);
        Fabrica.Jogar(testes, 3);
        Explorar(mundo, 1004, 4, 38);
        Fabrica.Progresso(mundo, 99.1, 2, feitos);
        foreach (var r in Directory.GetFiles(Path.Combine(mundo, "region"), "r.[01].*.mca".Replace("[01]", "1")))
            File.WriteAllBytes(r, Fabrica.Regiao(9, 3000, i => i % 32 < 20 || i / 32 > 9));

        var central = Central();
        var janela = new JanelaPrincipal(central);
        janela.Show();
        await Esperar(janela, () => Textos(janela).Any(t => t.Contains("mudaram desde esta cópia")));
        Fotografar(janela, "mundo");
        Assert.Contains("Consolidado", Textos(janela));
        Assert.Contains("Saiu do jogo, cópia guardada", Textos(janela));
        // Cada camada conta o que foi jogado nela, e a do topo, o que ainda não tem cópia
        foreach (var t in new[] { "42 min de jogo sem cópia", "3 h 18 min, 3 conquistas, 1 morte", "Fixada, 2 h 36 min de jogo", "87 h de jogo até aqui",
            "Neste período, você achou uma fortaleza do Nether, encantou um item e negociou com um aldeão." }) Assert.Contains(t, Textos(janela));

        // Copiar agora
        var antes = f.Copias().Count;
        Clicar(Botao(janela, "Copiar agora"));
        await Esperar(janela, () => !central.Ocupado && f.Copias().Any(c => c.Data.Date == DateTime.Today));
        await Esperar(janela, () => Textos(janela).Any(t => t.StartsWith("Hoje")));

        // Voltar para uma cópia pede confirmação e guarda o mundo atual
        Clicar(Botao(janela, "Voltar para esta cópia"));
        await Esperar(janela, () => Textos(janela).Contains("Voltar para esta cópia?"));
        Fotografar(janela, "voltar");
        Clicar(Botao(janela, "Voltar"));
        await Esperar(janela, () => Textos(janela).Contains("Pronto, pode jogar"));
        Assert.NotNull(Restauracao.UltimoGuardado(mundo));
        Clicar(Botao(janela, "Entendi"));
        await Esperar(janela, () => Textos(janela).Any(t => t.StartsWith("O mundo que você trocou")));
        Fotografar(janela, "restaurado");

        // Conferir e fixar
        Clicar(Botao(janela, "Conferir"));
        await Esperar(janela, () => Textos(janela).Contains("A cópia está íntegra"));
        Clicar(Botao(janela, "Entendi"));
        Clicar(Botao(janela, "Fixar"));
        await Esperar(janela, () => f.Copias()[0].Fixada && !central.Ocupado);

        janela.Ir("diario");
        await Esperar(janela, () => Textos(janela).Any(t => t.StartsWith("Consolidado: voltou")));
        Fotografar(janela, "diario");
        janela.Height = 1150;
        janela.Ir("ajustes");
        await Task.Delay(200);
        Fotografar(janela, "ajustes");
        janela.Close();
        return true;   // sem devolver algo, o Dispatch não esperaria o teste terminar
    }, CancellationToken.None);

    sealed class ComJogo : ISonda
    {
        public bool Jogo = true;
        public bool JogoAberto() => Jogo;
        public bool LauncherAberto(Ajustes ajustes) => false;
    }

    [Fact]
    public Task Deu_ruim_abre_a_pergunta_na_copia_fixada_mesmo_com_outra_copia_em_andamento() => Sessao.Dispatch<bool>(async () =>
    {
        var mundo = f.Mundo();
        f.Mundo("Testes", regioes: 1);
        var bom = Fabrica.Foto(mundo);
        f.Copiar();
        Fabrica.Envelhecer(f.Copias()[0], DateTime.Today.AddDays(-1).AddHours(20));
        Central();
        var sonda = new ComJogo();
        var central = new Central(Path.Combine(f.Raiz, "dados")) { Sonda = sonda };
        var janela = new JanelaPrincipal(central);
        janela.Show();
        await Esperar(janela, () => Textos(janela).Any(t => t.StartsWith("Cabem mais ") && t.EndsWith(" camadas como a mais nova no disco das cópias.") || OperatingSystem.IsWindows() && t.Contains("como a mais nova no disco ")));
        Fotografar(janela, "fundo-da-mina");
        Assert.DoesNotContain(janela.GetVisualDescendants().OfType<Button>(), b => b.Content as string == "Deu ruim!" && b.IsEffectivelyVisible);   // só com o jogo aberto

        Socorro? oferta = null;
        central.Socorreu += s => oferta = s;
        using (new FileStream(Path.Combine(mundo, "session.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) await central.DeuRuim();
        Fabrica.Jogar(mundo, 8);   // o estrago
        sonda.Jogo = false;
        central.OferecerSocorro();
        _ = janela.OferecerVolta(oferta!);
        await Esperar(janela, () => Textos(janela).Contains("Voltar para esta cópia?"));
        Fotografar(janela, "deu-ruim");
        Assert.Contains(Textos(janela), t => t.StartsWith("Você avisou que algo deu ruim em Consolidado. O mundo volta a ser como era ontem às 20:00."));
        var copiando = central.Copiar(Motivo.Fechamento, 60, "a");   // a cópia automática começa enquanto a pessoa lê
        Clicar(Botao(janela, "Voltar"));
        await Esperar(janela, () => Textos(janela).Contains("Pronto, pode jogar"));
        await copiando;
        Assert.Equal(bom, Fabrica.Foto(mundo));
        Assert.NotNull(Restauracao.UltimoGuardado(mundo));
        Clicar(Botao(janela, "Entendi"));

        // Uma segunda pergunta do mesmo mundo fica no lugar da primeira, e o Enter de quem escrevia uma nota não troca o mundo
        Fabrica.Jogar(mundo, 9);
        await central.Copiar(Motivo.Manual);
        await janela.Atualizar();
        List<RadioButton> Camadas() => [.. janela.GetVisualDescendants().OfType<RadioButton>().Where(b => b.Classes.Contains("camada"))];
        await Esperar(janela, () => Camadas().Count == f.Copias().Count);
        Assert.False(Camadas()[0].IsChecked);   // continua na cópia fixada, e não na mais nova
        Clicar(Camadas()[0]);
        janela.UpdateLayout();
        TextBox Nota() => janela.GetVisualDescendants().OfType<TextBox>().Single(t => t.MaxLength == 120);
        Nota().Focus();
        Nota().Text = "pela metade";
        var hoje = Fabrica.Foto(mundo);
        _ = janela.OferecerVolta(oferta!);
        await Esperar(janela, () => Textos(janela).Contains("Voltar para esta cópia?"));
        _ = janela.OferecerVolta(oferta!);
        await Task.Delay(300);
        await Esperar(janela, () => Textos(janela).Contains("Voltar para esta cópia?"));
        janela.KeyPressQwerty(Avalonia.Input.PhysicalKey.Enter, Avalonia.Input.RawInputModifiers.None);
        janela.KeyReleaseQwerty(Avalonia.Input.PhysicalKey.Enter, Avalonia.Input.RawInputModifiers.None);
        await Esperar(janela, () => !Textos(janela).Contains("Voltar para esta cópia?"));
        await Task.Delay(300);
        Assert.DoesNotContain("Voltar para esta cópia?", Textos(janela));   // era uma pergunta só
        Assert.Equal(hoje, Fabrica.Foto(mundo));
        await Esperar(janela, () => f.Copias().Any(c => c.Nota == "pela metade"));

        // A cópia sumiu nesse meio-tempo: explica em vez de travar
        _ = janela.OferecerVolta(oferta! with { Copia = "2020-01-01_10-00-00.zip" });
        await Esperar(janela, () => Textos(janela).Contains("Não achei a cópia que fixei"));
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Mundo_sem_o_arquivo_principal_explica_e_volta() => Sessao.Dispatch<bool>(async () =>
    {
        var mundo = f.Mundo("Consolidado", "1.21.10", 4556);
        f.Copiar();
        File.Delete(Path.Combine(mundo, "level.dat"));
        var central = Central();
        var janela = new JanelaPrincipal(central);
        janela.Show();
        await Esperar(janela, () => Textos(janela).Contains("O arquivo principal sumiu"));
        Assert.Contains("Sem o arquivo principal", Textos(janela));
        Fotografar(janela, "quebrado");

        // A cópia automática segue e avisa uma vez só
        var avisos = new List<string>();
        central.Avisos.Avisou += (titulo, texto, importante) => avisos.Add($"{titulo}|{importante}|{texto}");
        await central.Copiar(Motivo.Fechamento, 60, "a");
        await central.Copiar(Motivo.Fechamento, 60, "b");
        Assert.StartsWith("Consolidado|True|O arquivo principal deste mundo (level.dat) sumiu", Assert.Single(avisos));

        // Quem não quer mais o mundo consegue parar o aviso, e as cópias ficam
        await Esperar(janela, () => !central.Ocupado);
        Clicar(Botao(janela, "Parar de proteger"));
        await Esperar(janela, () => Textos(janela).Contains("Parar de proteger este mundo?"));
        Clicar(janela.GetVisualDescendants().OfType<Button>().Last(b => b.Content as string == "Parar de proteger"));
        await Esperar(janela, () => Textos(janela).Contains("Fora da cópia automática"));
        Assert.Empty(Acervo.Quebrados(central.Ajustes));
        Assert.Single(f.Copias());

        Clicar(Botao(janela, "Voltar para esta cópia"));
        await Esperar(janela, () => Textos(janela).Contains("Voltar para esta cópia?"));
        Clicar(Botao(janela, "Voltar"));
        await Esperar(janela, () => Textos(janela).Contains("Pronto, pode jogar"));
        Assert.True(File.Exists(Path.Combine(mundo, "level.dat")));
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Voltar_para_uma_versao_antiga_diz_com_qual_abrir() => Sessao.Dispatch<bool>(async () =>
    {
        var mundo = f.Mundo("Consolidado", "1.21.10", 4556);
        Fabrica.Progresso(mundo, 10);
        f.Copiar();
        Fabrica.Level(mundo, "Consolidado", "1.21.11", 4671);
        Fabrica.Progresso(mundo, 12.5, 1);
        var janela = new JanelaPrincipal(Central());
        janela.Show();
        await Esperar(janela, () => janela.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "Voltar para esta cópia"));
        Clicar(Botao(janela, "Voltar para esta cópia"));
        await Esperar(janela, () => Textos(janela).Any(t => t.Contains("Você deixa para trás 2 h 30 min de jogo. O que você tem hoje não é apagado")));
        Clicar(Botao(janela, "Voltar"));
        await Esperar(janela, () => Textos(janela).Any(t => t.Contains("No launcher, escolha a 1.21.10 antes de abrir")));
        Fotografar(janela, "versao");
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Disco_desligado_nao_diz_que_nao_ha_copias() => Sessao.Dispatch<bool>(async () =>
    {
        var mundo = f.Mundo();
        var central = Central();
        var janela = new JanelaPrincipal(central);
        janela.Show();
        await Esperar(janela, () => Textos(janela).Contains("Nenhuma camada ainda"));
        // Fora do Windows não há letras de disco: monta a tela com o mundo já nesse estado
        janela.Content = new TelaDoMundo(central, janela, new("Consolidado", mundo, Protecoes.SemDisco, Mundos.LerFicha(mundo), [], true), null);
        await Task.Delay(100);
        Assert.Contains("O disco das cópias está desligado", Textos(janela));
        Assert.DoesNotContain("Nenhuma camada ainda", Textos(janela));
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Aviso_comum_nao_esconde_o_importante() => Sessao.Dispatch(() =>
    {
        AvisoFlutuante Mostrar(string titulo, bool importante) => AvisoFlutuante.Mostrar(titulo, "texto", importante, () => { });
        var importante = Mostrar("O mundo encolheu", true);
        var comum = Mostrar("Nova camada guardada", false);
        var outro = Mostrar("Cópias em dia", false);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();   // sem espera: o aviso comum se fecha sozinho em 7 s
        Assert.Equal((true, false, true), (importante.IsVisible, comum.IsVisible, outro.IsVisible));   // comum só dá lugar a comum
        Assert.True(outro.Position.Y < importante.Position.Y, "o novo fica acima, sem cobrir");
        var repetido = Mostrar("O mundo encolheu", true);
        Assert.Equal((false, true), (importante.IsVisible, repetido.IsVisible));   // o mesmo aviso não se acumula
        outro.Close();

        // O problema passou: só o aviso dele sai. E muitos não saem da tela: ficam os mais novos
        var falha = Mostrar("A cópia não foi feita", true);
        AvisoFlutuante.Fechar("A cópia não foi feita");
        Assert.Equal((true, false), (repetido.IsVisible, falha.IsVisible));
        var muitos = Enumerable.Range(1, 6).Select(i => Mostrar($"Aviso {i}", true)).ToList();
        Assert.False(repetido.IsVisible);
        Assert.Equal([false, false, true, true, true, true], muitos.Select(a => a.IsVisible));
        foreach (var a in muitos) a.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public async Task Nuvem_que_comeca_a_falhar_avisa_uma_vez()
    {
        var mundo = f.Mundo();
        var bloqueio = Path.Combine(f.Raiz, "nuvem");
        File.WriteAllText(bloqueio, "");   // um arquivo onde deveria haver uma pasta: gravar ali não funciona
        f.Ajustes.DestinoExtra = Path.Combine(bloqueio, "Backups");
        var central = Central();
        var (avisos, resolvidos) = (new List<string>(), new List<string>());
        central.Avisos.Avisou += (titulo, _, importante) => { if (importante) avisos.Add(titulo); };
        central.Avisos.Resolveu += resolvidos.Add;
        var r = await central.Copiar(Motivo.Fechamento, 60, "a");
        Assert.NotEqual("", r[0].FalhaExtra);
        Assert.Contains("Na nuvem: ", Avisos.Resumir(r));
        Assert.Empty(avisos);   // ao ligar o PC, a nuvem pode só estar demorando
        Fabrica.Jogar(mundo, 8);
        await central.Copiar(Motivo.Fechamento, 60, "a");
        await central.Copiar(Motivo.Fechamento, 60, "a");
        Assert.Equal(["A nuvem ficou sem a cópia"], avisos);

        // Voltou a funcionar: o aviso sai da tela. Falhou de novo: outro aviso
        File.Delete(bloqueio);
        Assert.Equal("", (await central.Copiar(Motivo.Fechamento, 60, "c"))[0].FalhaExtra);
        Assert.Equal(["A nuvem ficou sem a cópia"], resolvidos);
        Directory.Delete(bloqueio, true);
        File.WriteAllText(bloqueio, "");
        Fabrica.Jogar(mundo, 9);
        await central.Copiar(Motivo.Fechamento, 60, "d");
        await central.Copiar(Motivo.Fechamento, 60, "d");
        Assert.Equal(2, avisos.Count);
    }

    [Fact]
    public async Task Falha_de_cada_mundo_avisa_uma_vez_ate_se_resolver()
    {
        var mundos = new[] { f.Mundo("Mundo 1"), f.Mundo("Mundo 2") };
        f.Mundo("Bom");
        var central = Central();
        // Um arquivo com o nome da pasta de cópias do mundo: criar a pasta não funciona
        void Bloquear() { Directory.CreateDirectory(f.Destino); foreach (var m in mundos) File.WriteAllText(Path.Combine(f.Destino, Path.GetFileName(m)), ""); }
        var (avisos, resolvidos) = (new List<string>(), new List<string>());
        central.Avisos.Avisou += (_, texto, importante) => { if (importante) avisos.Add(texto); };
        central.Avisos.Resolveu += resolvidos.Add;
        Bloquear();
        for (var i = 0; i < 3; i++) await central.Copiar(Motivo.Fechamento, 60, "a");   // "Bom" dá certo, e isso não faz os outros avisarem de novo
        Assert.Equal(["Mundo 1", "Mundo 2"], avisos.Select(a => a[..7]).Order());   // nomes que só diferem no número

        foreach (var m in mundos) File.Delete(Path.Combine(f.Destino, Path.GetFileName(m)));
        await central.Copiar(Motivo.Fechamento, 60, "b");
        Assert.Equal(["A cópia não foi feita"], resolvidos.Where(t => t.StartsWith("A cópia")));

        // O destino inteiro some, volta sem nada novo para copiar e some de novo: avisa nas duas vezes
        var ajustes = central.Ajustes.Clonar();
        void Destino(string d) { var a = ajustes.Clonar(); a.Destino = d; a.Gravar(Path.Combine(f.Raiz, "dados", "ajustes.json")); central.Salvar(a); }
        File.WriteAllText(Path.Combine(f.Raiz, "nada"), "");
        avisos.Clear();
        for (var i = 0; i < 2; i++)
        {
            Destino(Path.Combine(f.Raiz, "nada", "x"));
            await Assert.ThrowsAnyAsync<Exception>(() => central.Copiar(Motivo.Fechamento, 60, "c"));
            Destino(f.Destino);
            Assert.All(await central.Copiar(Motivo.Fechamento, 60, "c"), r => Assert.Equal(Situacao.Igual, r.Situacao));
        }
        Assert.Equal(2, avisos.Count);
    }

    [Fact]
    public void Restauracao_que_nao_deu_para_desfazer_avisa()
    {
        f.Mundo();
        var trabalho = Directory.CreateDirectory(Path.Combine(f.Raiz, "jogo", Restauracao.PastaDeTrabalho)).FullName;
        File.WriteAllText(Path.Combine(trabalho, "em_andamento.json"), "{ cortado");
        f.Ajustes.CopiaAutomatica = false;
        var central = Central();
        var avisos = new List<string>();
        central.Avisos.Avisou += (titulo, _, importante) => avisos.Add($"{titulo} {importante}");
        central.Vigiar();
        Assert.Equal(["Restauração interrompida True"], avisos);
    }

    [Fact]
    public Task Mundo_fora_da_protecao_nao_promete_copia() => Sessao.Dispatch<bool>(async () =>
    {
        f.Ajustes.TirarDaProtecao(f.Mundo());
        var janela = new JanelaPrincipal(Central());
        janela.Show();
        await Esperar(janela, () => Textos(janela).Any(t => t.StartsWith("Este mundo está fora da cópia automática.")));
        janela.Close();
        Assert.StartsWith("Não achei nenhum mundo", Avisos.Resumir([]));
        return true;
    }, CancellationToken.None);

    // Aperta e solta o botão do mouse sobre um controle, como uma pessoa faria
    static async Task Apertar(Window janela, Control alvo, int milissegundos = 40)
    {
        var ponto = alvo.TranslatePoint(new Point(alvo.Bounds.Width / 2, alvo.Bounds.Height / 2), janela)!.Value;
        janela.MouseMove(ponto);
        janela.MouseDown(ponto, MouseButton.Left);
        await Task.Delay(milissegundos);
        janela.MouseUp(ponto, MouseButton.Left);
        await Task.Delay(60);
    }

    async Task<(JanelaPrincipal, Central)> AbrirAjustes()
    {
        f.Mundo();
        var central = Central();
        var janela = new JanelaPrincipal(central) { Height = 1200 };
        janela.Show();
        await Task.Delay(400);
        janela.Ir("ajustes");
        await Task.Delay(200);
        return (janela, central);
    }

    [Fact]
    public Task Cada_clique_no_numero_anda_exatamente_um() => Sessao.Dispatch<bool>(async () =>
    {
        var (janela, central) = await AbrirAjustes();
        var campo = janela.GetVisualDescendants().OfType<CampoDeNumero>().First();
        var (menos, mais) = (Botao(campo, "−"), Botao(campo, "+"));
        for (var esperado = 9; esperado >= 0; esperado--)
        {
            await Apertar(janela, menos, esperado % 3 == 0 ? 700 : 40);   // segurar o botão também anda só 1
            Assert.Equal(esperado, campo.Valor);
            Assert.Equal(esperado, central.Ajustes.MinutosMinimos);
        }
        await Apertar(janela, menos);
        Assert.Equal(0, campo.Valor);   // não passa do mínimo
        for (var esperado = 1; esperado <= 12; esperado++) { await Apertar(janela, mais); Assert.Equal(esperado, campo.Valor); }

        // Rolar a página com o mouse sobre o campo não muda o valor
        var texto = campo.GetVisualDescendants().OfType<TextBox>().Single();
        await Apertar(janela, texto);
        janela.MouseWheel(texto.TranslatePoint(new Point(5, 5), janela)!.Value, new Vector(0, 1));
        Assert.Equal(12, campo.Valor);

        // Digitar, inclusive com vírgula; texto sem sentido volta ao que era
        texto.Text = "2,5"; janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(2.5, central.Ajustes.MinutosMinimos);
        await Apertar(janela, mais); Assert.Equal(3, campo.Valor);
        texto.Text = "abc"; janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal("3", texto.Text);
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Ajustes_nunca_aparecem_repetidos() => Sessao.Dispatch<bool>(async () =>
    {
        var (janela, central) = await AbrirAjustes();
        void Conferir()
        {
            var t = Textos(janela.GetVisualDescendants().OfType<TelaDeAjustes>().Single());
            foreach (var titulo in new[] { "Ajustes", "Quando copiar", "Onde guardar", "Backup em nuvem", "O que copiar", "Minecraft Launcher" })
                Assert.Equal(1, t.Count(x => x == titulo));
        }
        Conferir();
        // Um número digitado e ainda não gravado, seguido de cliques que refazem a tela: era assim que ela se repetia
        for (var i = 0; i < 4; i++)
        {
            var texto = janela.GetVisualDescendants().OfType<TextBox>().First();
            await Apertar(janela, texto);
            texto.Text = (20 + i).ToString();
            var launcher = janela.GetVisualDescendants().OfType<ToggleSwitch>().First(c => Avalonia.Automation.AutomationProperties.GetName(c) == "Minecraft Launcher");
            launcher.IsChecked = !launcher.IsChecked;
            await Task.Delay(80);
            Conferir();
            Assert.Equal(20 + i, central.Ajustes.MinutosMinimos);
        }

        // Nuvem que não está no computador: explica e não muda nada
        var dropbox = janela.GetVisualDescendants().OfType<RadioButton>().First(b => Equals(b.Tag, "Dropbox"));
        Clicar(dropbox);
        await Esperar(janela, () => Textos(janela).Contains("Não achei o Dropbox neste computador"));
        Clicar(Botao(janela, "Entendi"));
        await Task.Delay(80);
        Assert.False(dropbox.IsChecked);
        Assert.Equal("", central.Ajustes.DestinoExtra);
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Nota_e_fixar_no_mesmo_clique() => Sessao.Dispatch<bool>(async () =>
    {
        f.Mundo(); f.Copiar();
        var central = Central();
        var janela = new JanelaPrincipal(central);
        janela.Show();
        await Esperar(janela, () => janela.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "Fixar"));
        var nota = janela.GetVisualDescendants().OfType<TextBox>().Single(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Nota da cópia");
        await Apertar(janela, nota);
        nota.Text = "antes da ponte";
        await Apertar(janela, Botao(janela, "Fixar"));   // sair do campo grava a nota; o clique não pode se perder
        await Esperar(janela, () => !central.Ocupado && f.Copias()[0].Fixada);
        Assert.Equal("antes da ponte", f.Copias()[0].Nota);
        Assert.DoesNotContain("Um momento", Textos(janela));
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Diminuir_o_limite_avisa_e_excluir_confirma() => Sessao.Dispatch<bool>(async () =>
    {
        var mundo = f.Mundo();
        foreach (var dias in new[] { 40, 3, 2, 1 })
        {
            Fabrica.Jogar(mundo, dias);
            f.Copiar();
            Fabrica.Envelhecer(f.Copias().First(c => c.Data.Date == DateTime.Today), DateTime.Today.AddDays(-dias).AddHours(12));
        }
        var (janela, central) = await AbrirAjustes();
        TelaDeAjustes Tela() => janela.GetVisualDescendants().OfType<TelaDeAjustes>().Single();
        CampoDeNumero Campo() => Tela().GetVisualDescendants().OfType<CampoDeNumero>().ElementAt(2);
        bool Pergunta(string t) => Textos(janela).Contains(t);

        // 5 para 2 em três cliques: uma pergunta só, e cancelar volta ao 5
        for (var i = 0; i < 3; i++) await Apertar(janela, Botao(Campo(), "−"));
        await Esperar(janela, () => Pergunta("2 cópias vão ser apagadas"));
        Assert.Equal(5, central.Ajustes.DiasGuardados);
        Fotografar(janela, "limite");
        Clicar(Botao(janela, "Cancelar"));
        // A tela é refeita ao cancelar: espera o campo novo ficar pronto, por mais ocupado que o computador esteja
        await Esperar(janela, () => !Pergunta("2 cópias vão ser apagadas") && Campo().Valor == 5 && Campo().GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible));
        Assert.Equal(5, central.Ajustes.DiasGuardados);

        // Aceitar grava, mas não apaga na hora
        for (var i = 0; i < 2; i++) await Apertar(janela, Botao(Campo(), "−"));
        await Esperar(janela, () => Pergunta("1 cópia vai ser apagada"));
        Clicar(Botao(janela, "Mudar o limite"));
        await Esperar(janela, () => central.Ajustes.DiasGuardados == 3);
        Assert.Equal(4, f.Copias().Count);
        // Aumentar não pergunta nada
        await Apertar(janela, Botao(Campo(), "+"));
        await Esperar(janela, () => central.Ajustes.DiasGuardados == 4);

        // Limite por tempo: também avisa e mostra o campo dos dias
        ToggleSwitch Tempo() => Tela().GetVisualDescendants().OfType<ToggleSwitch>().First(c => Avalonia.Automation.AutomationProperties.GetName(c) == "Apagar também pelo tempo");
        Tempo().IsChecked = true;
        await Esperar(janela, () => Pergunta("1 cópia vai ser apagada"));
        Clicar(Botao(janela, "Cancelar"));
        await Esperar(janela, () => !Pergunta("1 cópia vai ser apagada") && Tempo().IsChecked == false);
        Tempo().IsChecked = true;
        await Esperar(janela, () => Pergunta("1 cópia vai ser apagada"));
        Clicar(Botao(janela, "Mudar o limite"));
        await Esperar(janela, () => central.Ajustes.DiasDeIdade == 30 && Textos(Tela()).Contains("Apagar as cópias com mais de"));
        Fotografar(janela, "tempo");

        // Excluir: cancelar mantém, confirmar tira só aquela
        janela.Ir("mundo");
        await Esperar(janela, () => janela.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "Excluir"));
        var alvo = f.Copias()[0].Nome;
        Clicar(Botao(janela, "Excluir"));
        await Esperar(janela, () => Pergunta("Excluir esta cópia?"));
        Fotografar(janela, "excluir");
        janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); janela.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);   // Enter cai em Cancelar
        await Task.Delay(100);
        Assert.Equal(4, f.Copias().Count);
        Assert.False(Pergunta("Excluir esta cópia?"));
        Clicar(Botao(janela, "Excluir"));
        await Esperar(janela, () => Pergunta("Excluir esta cópia?"));
        Clicar(janela.GetVisualDescendants().OfType<Button>().Last(b => b.Content as string == "Excluir"));
        await Esperar(janela, () => !central.Ocupado && f.Copias().Count == 3);
        Assert.DoesNotContain(f.Copias(), c => c.Nome == alvo);
        Assert.DoesNotContain(alvo, File.ReadAllText(Path.Combine(f.Destino, "LISTA DE COPIAS.txt")));
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Escolher_entre_uma_por_dia_e_todas_do_dia() => Sessao.Dispatch<bool>(async () =>
    {
        var mundo = f.Mundo();
        f.Ajustes.GuardarTodas = true;
        for (var i = 1; i <= 3; i++)
        {
            Fabrica.Jogar(mundo, i);
            f.Copiar();
            Fabrica.Envelhecer(f.Copias().First(c => c.Data.Date == DateTime.Today), DateTime.Today.AddDays(-1).AddHours(9 + i));
        }
        f.Ajustes.GuardarTodas = false;
        f.Ajustes.DestinoExtra = Path.Combine(f.Raiz, "nuvem");
        var (janela, central) = await AbrirAjustes();
        TelaDeAjustes Tela() => janela.GetVisualDescendants().OfType<TelaDeAjustes>().Single();
        RadioButton Opcao(string t) => Tela().GetVisualDescendants().OfType<RadioButton>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == $"Cópias do mesmo dia: {t}");
        bool Mostra(string t) => Textos(Tela()).Contains(t);
        const string Pergunta = "2 cópias vão ser apagadas", NaNuvem = "Na nuvem fica uma cópia por dia, para não encher a sua conta.";
        void Clica(string t) { var b = Opcao(t); b.IsChecked = true; Clicar(b); }

        // Quem atualiza continua com uma por dia, e a tela não mostra o que não vale
        Assert.True(Opcao("Uma por dia").IsChecked);
        Assert.False(Mostra("Guardar as últimas"));
        Fotografar(janela, "uma-por-dia");

        // Guardar mais não pergunta nada
        Clica("Todas do dia");
        await Esperar(janela, () => central.Ajustes.GuardarTodas && Mostra("Guardar as últimas"));
        Assert.DoesNotContain(Pergunta, Textos(janela));
        Assert.True(Opcao("Todas do dia").IsChecked);
        Assert.True(Tela().GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == NaNuvem).IsVisible);
        Fotografar(janela, "todas-do-dia");

        // O número de cópias muda sozinho, sem mexer no de dias
        await Apertar(janela, Botao(Tela().GetVisualDescendants().OfType<CampoDeNumero>().ElementAt(2), "+"));
        await Esperar(janela, () => central.Ajustes.CopiasGuardadas == 11);
        Assert.Equal((5, 3), (central.Ajustes.DiasGuardados, central.Ajustes.DiasNoExtra));

        // Voltar a uma por dia mostra o que sai; cancelar deixa como estava
        Clica("Uma por dia");
        await Esperar(janela, () => Textos(janela).Contains(Pergunta));
        Fotografar(janela, "voltar-a-uma-por-dia");
        Clicar(Botao(janela, "Cancelar"));
        await Esperar(janela, () => !Textos(janela).Contains(Pergunta) && Opcao("Todas do dia").IsChecked == true);
        Assert.True(central.Ajustes.GuardarTodas);
        Clica("Uma por dia");
        await Esperar(janela, () => Textos(janela).Contains(Pergunta));
        Clicar(Botao(janela, "Guardar uma por dia"));
        await Esperar(janela, () => !central.Ajustes.GuardarTodas && !Mostra("Guardar as últimas"));
        Assert.Equal(3, f.Copias().Count);   // só sai na próxima cópia
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Primeira_abertura_e_aviso() => Sessao.Dispatch<bool>(async () =>
    {
        var janela = new JanelaPrincipal(new Central(Path.Combine(f.Raiz, "vazio")) { Sonda = new SemJogo() });
        janela.Show();
        await Task.Delay(300);
        Assert.Contains("Proteger meus mundos", janela.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string));
        Fotografar(janela, "boas-vindas");
        janela.Close();
        var aviso = new AvisoFlutuante("Nova camada guardada", "Consolidado. Cópia conferida, 519 MB.", false, () => { });
        aviso.Show();
        Fotografar(aviso, "aviso");   // sem espera: o aviso comum se fecha em 7 s, e com o PC ocupado uma espera curta passa disso
        aviso.Close();
        return true;   // sem devolver algo, o Dispatch não esperaria o teste terminar
    }, CancellationToken.None);

    [Fact]
    public Task Conferir_marca_a_copia_estragada() => Sessao.Dispatch<bool>(async () =>
    {
        var mundo = f.Mundo();
        f.Copiar();
        Fabrica.Envelhecer(f.Copias()[0], DateTime.Today.AddDays(-2).AddHours(19));
        Fabrica.Jogar(mundo, 8);
        f.Copiar();
        var central = Central();
        var avisos = new List<string>();
        central.Avisos.Avisou += (_, texto, importante) => { if (importante) lock (avisos) avisos.Add(texto); };
        var janela = new JanelaPrincipal(central);
        janela.Show();
        await Esperar(janela, () => Textos(janela).Any(t => t.StartsWith("Hoje")));
        Clicar(Botao(janela, "Conferir"));
        await Esperar(janela, () => Textos(janela).Contains("A cópia está íntegra"));
        Clicar(Botao(janela, "Entendi"));
        await Esperar(janela, () => Textos(janela).Any(t => t.Contains("conferida hoje")) && Textos(janela).Any(t => t.Contains("chunks explorados")));   // o mapa já soltou o arquivo
        Fotografar(janela, "conferida");

        var arquivo = f.Copias()[0].Arquivo;
        var dados = File.ReadAllBytes(arquivo);
        for (var i = 0; i < 64; i++) dados[dados.Length / 2 + i] ^= 0x5A;
        File.WriteAllBytes(arquivo, dados);
        Clicar(Botao(janela, "Conferir"));
        await Esperar(janela, () => Textos(janela).Contains("Esta cópia está estragada"));
        Fotografar(janela, "estragada-aviso");
        Clicar(Botao(janela, "Entendi"));
        await Esperar(janela, () => Textos(janela).Contains("A última cópia estragou") && Textos(janela).Contains("Estragada"));
        Fotografar(janela, "estragada");

        // Pela ronda, um estrago novo vira um aviso importante, e o já conhecido não se repete
        Acervo.AnotarConferencia(central.Ajustes, Deposito.Procurar(f.Destino, mundo)!, f.Copias()[0], "");
        Fabrica.Envelhecer(f.Copias()[0], DateTime.Today.AddDays(-5));
        var ronda = new Ronda(central.Dados, () => central.Ajustes, () => true, () => TimeSpan.FromHours(1), new Adiantado());
        await Task.Run(() => central.Rondar(ronda));
        Assert.Contains("continua valendo", Assert.Single(avisos));
        janela.Close();
        return true;
    }, default);

    // Um relógio em que o programa parece aberto há horas
    sealed class Adiantado : TimeProvider
    {
        long _voltas;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => _voltas += 7200;
    }

    [Fact]
    public Task Reencontro_oferece_uma_vez_e_traz_tudo() => Sessao.Dispatch<bool>(async () =>
    {
        var perdido = f.Mundo("Ilha perdida");
        f.Mundo();
        f.Copiar();
        var foto = Fabrica.Foto(perdido);
        Directory.Delete(perdido, true);
        var central = Central();
        var janela = new JanelaPrincipal(central);
        janela.Show();
        await Esperar(janela, () => Textos(janela).Contains("Saiu do jogo, cópia guardada"));

        // "Agora não" deixa tudo como está
        var oferta = janela.OferecerReencontro();
        await Esperar(janela, () => Textos(janela).Contains("Trazer seu mundo de volta?"));
        Fotografar(janela, "reencontro");
        Clicar(Botao(janela, "Agora não"));
        await oferta;
        Assert.False(Directory.Exists(perdido));

        oferta = janela.OferecerReencontro();
        await Esperar(janela, () => Textos(janela).Contains("Trazer seu mundo de volta?"));
        Clicar(Botao(janela, "Trazer de volta"));
        await Esperar(janela, () => Textos(janela).Contains("De volta na pasta do jogo: Ilha perdida."));
        Clicar(Botao(janela, "Entendi"));
        await oferta;
        Assert.Equal(foto, Fabrica.Foto(perdido));

        // Nada falta: nenhuma pergunta
        await janela.OferecerReencontro();
        Assert.DoesNotContain("Trazer seu mundo de volta?", Textos(janela));

        // Cópias de outro usuário do Windows, com um mundo de mesmo nome aqui: pede outro nome e não troca nada
        central.Ajustes.Perfil = f.Raiz;
        File.WriteAllText(Path.Combine(f.Destino, "Ilha perdida", "origem.json"), System.Text.Json.JsonSerializer.Serialize(
            new { origem = @"C:\Users\Estrato Antigo\jogo\saves\Ilha perdida", antigas = new[] { perdido } }));
        await janela.Atualizar();
        var linha = janela.GetVisualDescendants().OfType<RadioButton>().First(b => b.Tag as string == @"C:\Users\Estrato Antigo\jogo\saves\Ilha perdida");
        linha.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Esperar(janela, () => janela.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "Trazer o mundo de volta"));
        Clicar(Botao(janela, "Trazer o mundo de volta"));
        await Esperar(janela, () => Textos(janela).Contains("Que nome dar ao novo mundo?"));
        Fotografar(janela, "reencontro-ocupado");
        Clicar(Botao(janela, "Criar mundo"));
        await Esperar(janela, () => Textos(janela).Contains("Mundo criado"));
        Assert.Equal(foto, Fabrica.Foto(perdido));
        Assert.Contains(central.Ajustes.MundosFora, m => m.StartsWith(perdido + " (cópia de"));
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Abrir_como_outro_mundo_pede_o_nome() => Sessao.Dispatch<bool>(async () =>
    {
        f.Mundo();
        f.Copiar();
        var central = Central();
        var janela = new JanelaPrincipal(central);
        janela.Show();
        bool Pergunta() => Textos(janela).Contains("Que nome dar ao novo mundo?");
        TextBox Campo() => janela.GetVisualDescendants().OfType<TextBox>().First(c => Avalonia.Automation.AutomationProperties.GetName(c) == "Nome do mundo");
        void Tecla(PhysicalKey k) { janela.KeyPressQwerty(k, RawInputModifiers.None); janela.KeyReleaseQwerty(k, RawInputModifiers.None); }
        async Task AbrirPergunta() { Clicar(Botao(janela, "Abrir como outro mundo")); await Esperar(janela, Pergunta); }
        await Esperar(janela, () => janela.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "Abrir como outro mundo"));

        // A sugestão já vem selecionada: digitar troca o nome inteiro. Esc desiste sem criar nada
        await AbrirPergunta();
        Assert.StartsWith("Consolidado (cópia de ", Campo().Text);
        Assert.True(Campo().IsFocused);
        Fotografar(janela, "nome");
        Tecla(PhysicalKey.Escape);
        await Task.Delay(200);
        Assert.False(Pergunta());
        Assert.Single(Directory.GetDirectories(f.Saves));

        await AbrirPergunta();
        janela.KeyTextInput("consolidado");
        await Task.Delay(100);
        Assert.Equal("consolidado", Campo().Text);
        Assert.False(Botao(janela, "Criar mundo").IsEnabled);
        Assert.Contains(Textos(janela), t => t.StartsWith("Já existe um mundo"));
        Fotografar(janela, "nome-usado");
        Tecla(PhysicalKey.Enter);   // com o nome recusado, Enter não faz nada
        await Task.Delay(100);
        Assert.True(Pergunta());

        janela.KeyTextInput(" da vila");
        await Task.Delay(100);
        Tecla(PhysicalKey.Enter);
        await Esperar(janela, () => Textos(janela).Contains("Mundo criado"));
        Fotografar(janela, "nome-criado");
        var novo = Path.Combine(f.Saves, "consolidado da vila");
        Assert.Equal("consolidado da vila", Mundos.LerFicha(novo).Titulo);
        Assert.Contains(novo, central.Ajustes.MundosFora);
        Clicar(Botao(janela, "Entendi"));
        await Esperar(janela, () => Textos(janela).Contains("consolidado da vila"));
        janela.Close();
        return true;
    }, default);
}
