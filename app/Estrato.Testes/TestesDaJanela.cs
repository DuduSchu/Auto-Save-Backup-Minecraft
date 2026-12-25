using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>
/// Abre a janela de verdade, sem tela, com mundos fictícios. Com ESTRATO_CAPTURAS=pasta, grava as imagens.
/// </summary>
public sealed class TestesDaJanela : IDisposable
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
    public Task Percorre_as_telas() => Sessao.Dispatch<bool>(async () =>
    {
        // Cinco dias de cópias, uma mudança de versão e um mundo que foi apagado
        var mundo = f.Mundo("Consolidado", "1.21.10", 4556, 0);
        var testes = f.Mundo("Testes", regioes: 1);
        var antigo = f.Mundo("Ilha perdida", regioes: 1);
        var dias = new[] { 9, 6, 4, 2, 1 };
        for (var i = 0; i < dias.Length; i++)
        {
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
        foreach (var r in Directory.GetFiles(Path.Combine(mundo, "region"), "r.[01].*.mca".Replace("[01]", "1")))
            File.WriteAllBytes(r, Fabrica.Regiao(9, 3000, i => i % 32 < 20 || i / 32 > 9));

        var central = Central();
        var janela = new JanelaPrincipal(central);
        janela.Show();
        await Esperar(janela, () => Textos(janela).Any(t => t.Contains("mudaram desde esta cópia")));
        Fotografar(janela, "mundo");
        Assert.Contains("Consolidado", Textos(janela));
        Assert.Contains("Saiu do jogo, cópia guardada", Textos(janela));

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
        janela.Ir("ajustes");
        await Task.Delay(200);
        Fotografar(janela, "ajustes");
        janela.Close();
        return true;   // sem devolver algo, o Dispatch não esperaria o teste terminar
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
        await Task.Delay(200);
        Fotografar(aviso, "aviso");
        aviso.Close();
        return true;   // sem devolver algo, o Dispatch não esperaria o teste terminar
    }, CancellationToken.None);
}
