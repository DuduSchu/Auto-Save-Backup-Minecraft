using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Estrato.Core;

namespace Estrato;

public sealed class Aplicativo : Application
{
    public static readonly CultureInfo Brasil = new("pt-BR");
    static Central? s_central;
    static InstanciaUnica? s_unica;
    static bool s_escondido;

    JanelaPrincipal? _janela;
    IClassicDesktopStyleApplicationLifetime? _vida;
    bool _avisouQueFica;

    public static void Preparar(Central central, InstanciaUnica? unica, bool escondido) => (s_central, s_unica, s_escondido) = (central, unica, escondido);

    public static WindowIcon Icone => new(AssetLoader.Open(new Uri("avares://Estrato/Icone.png")));

    public static WindowIcon IconeDourado => new(AssetLoader.Open(new Uri("avares://Estrato/IconeDourado.png")));

    public override void Initialize()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentCulture = Brasil;
        Name = "Estrato";
        RequestedThemeVariant = ThemeVariant.Dark;
        Resources["ContentControlThemeFontFamily"] = Tema.Leitura;
        Styles.Add(new FluentTheme
        {
            Palettes = { [ThemeVariant.Dark] = new ColorPaletteResources { Accent = Tema.CorDaIdade(99), RegionColor = Avalonia.Media.Color.Parse("#25272E") } },
        });
        var base_ = new Uri("avares://Estrato/");
        Styles.Add(new StyleInclude(base_) { Source = new Uri("avares://Estrato/Estilos.axaml") });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime vida && s_central is { } central)
        {
            _vida = vida;
            // Um erro inesperado em um botão não pode fechar o programa e parar a cópia automática
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                e.Handled = true;
                central.Diario.Anotar(Diario.Tipo.Erro, $"Erro inesperado na janela; a cópia automática continua ligada. {e.Exception.Message}");
            };
            central.Avisos.Avisou += (titulo, texto, importante) => Dispatcher.UIThread.Post(() => AvisoFlutuante.Mostrar(titulo, texto, importante, Mostrar));
            central.Avisos.Resolveu += titulo => Dispatcher.UIThread.Post(() => AvisoFlutuante.Fechar(titulo));
            central.Socorreu += s => Dispatcher.UIThread.Post(() => { Mostrar(); _ = _janela!.OferecerVolta(s); });
            CriarBandeja(central);
            s_unica?.Escutar(() => Dispatcher.UIThread.Post(Mostrar), () => Dispatcher.UIThread.Post(() => _ = Sair(central)));
            if (!s_escondido || !central.Ajustes.Configurado) Mostrar();
            central.Vigiar();
        }
        base.OnFrameworkInitializationCompleted();
    }

    void Mostrar()
    {
        if (_janela is null)
        {
            _janela = new JanelaPrincipal(s_central!);
            _janela.Closing += (_, e) =>
            {
                if (e.CloseReason is WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown) return;
                var fica = s_central!.Ajustes is { Configurado: true, CopiaAutomatica: true };
                if (!fica) { e.Cancel = s_central.Ocupado; _ = Sair(s_central); return; }
                if (_avisouQueFica) return;
                _avisouQueFica = true;
                AvisoFlutuante.Mostrar("O Estrato continua vigiando", "Ele fica ao lado do relógio e copia quando o jogo fechar.", false, Mostrar);
            };
            _janela.Closed += (_, _) => _janela = null;   // fechada, a janela não ocupa memória
        }
        _janela.Show();
        if (_janela.WindowState == WindowState.Minimized) _janela.WindowState = WindowState.Normal;
        _janela.Activate();
    }

    void CriarBandeja(Central central)
    {
        NativeMenuItem Item(string texto, Action acao) { var i = new NativeMenuItem(texto); i.Click += (_, _) => acao(); return i; }
        var situacao = new NativeMenuItem("Estrato") { IsEnabled = false };
        var bandeja = new TrayIcon
        {
            Icon = Icone, ToolTipText = "Estrato",
            Menu =
            [
                situacao,
                new NativeMenuItemSeparator(),
                Item("Abrir o Estrato", Mostrar),
                Item("Copiar todos os mundos agora", async () =>
                {
                    try { central.Avisos.Responder(await central.Copiar(Motivo.Manual)); }
                    catch (OperationCanceledException) { }
                    catch (Exception e) when (Falha.Prevista(e)) { central.Avisos.Responder(e); }
                }),
                Item("Deu ruim! Fixar a última cópia boa", () => _ = DeuRuim(central)),
                new NativeMenuItemSeparator(),
                Item("Sair e parar a cópia automática", () => _ = Sair(central)),
            ],
        };
        bandeja.Clicked += (_, _) => Mostrar();
        TrayIcon.SetIcons(this, [bandeja]);
        var (cobre, ouro, dourado) = (Icone, IconeDourado, false);
        new SinalDaBandeja(central, (falta, texto) => Dispatcher.UIThread.Post(() =>
        {
            if (falta != dourado) bandeja.Icon = (dourado = falta) ? ouro : cobre;
            bandeja.ToolTipText = texto;
            situacao.Header = texto.Replace("_", "__");   // um "_" sozinho viraria tecla de atalho
        })).Comecar();
    }

    /// <summary>Com o jogo na frente, a resposta vem em um aviso, e não em uma pergunta dentro da janela.</summary>
    public static async Task DeuRuim(Central central)
    {
        try
        {
            var s = await central.DeuRuim();
            central.Avisos.Avisar("Cópia fixada", $"{s.Nome}: a cópia de {Tema.DiaEHora(s.Data)} não será apagada. Quando você fechar o jogo, pergunto se quer voltar para ela.", false);
        }
        catch (Exception e) when (Falha.Prevista(e)) { central.Avisos.Avisar("Nenhuma cópia foi fixada", e.Message); }
    }

    // Se houver uma cópia ou restauração em andamento, espera terminar antes de fechar
    async Task Sair(Central central)
    {
        while (central.Ocupado) await Task.Delay(300);
        _vida?.Shutdown();
    }

    public static void Abrir(string caminho)
    {
        try { Process.Start(new ProcessStartInfo(caminho) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { }
    }

    public static void MostrarNaPasta(string arquivo)
    {
        if (OperatingSystem.IsWindows()) Process.Start("explorer.exe", $"/select,\"{arquivo}\"");
        else Abrir(Path.GetDirectoryName(arquivo)!);
    }
}
