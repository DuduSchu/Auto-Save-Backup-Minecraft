using System.Diagnostics;
using System.Reflection;
using System.Runtime.Versioning;
using Avalonia;
using Estrato.Core;

namespace Estrato;

static class Programa
{
    /// <summary>Aberto junto com o Windows: fica só ao lado do relógio, sem janela.</summary>
    public const string SegundoPlano = "--segundo-plano";

    public static Version Versao => Assembly.GetExecutingAssembly().GetName().Version!;

    static string PastaDeDados => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Estrato");

    [STAThread]
    static int Main(string[] argumentos)
    {
        using var unica = OperatingSystem.IsWindows() ? new InstanciaUnica() : null;
        if (OperatingSystem.IsWindows() && unica is not null)
        {
            var atualizar = Instalacao.Instalado && !Arquivos.MesmoCaminho(Environment.ProcessPath!, Instalacao.Programa)
                && Version.TryParse(FileVersionInfo.GetVersionInfo(Instalacao.Programa).FileVersion, out var instalada) && Versao > instalada;
            if (atualizar)
            {
                // A pessoa abriu uma versão mais nova que a instalada: troca e continua por ela
                unica.PedirParaSair();
                if (!unica.Tomar(TimeSpan.FromMinutes(2))) { unica.PedirParaMostrar(); return 0; }   // há uma cópia longa em andamento
                // Se não der para trocar (disco cheio, antivírus), volta a abrir a versão que já funciona
                try { Instalacao.Instalar(Environment.ProcessPath!); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                { new Diario(Path.Combine(PastaDeDados, "diario.log")).Anotar(Diario.Tipo.Erro, $"Não consegui atualizar para a versão {Versao.ToString(3)}. {e.Message}"); }
                unica.Dispose();
                Process.Start(new ProcessStartInfo(Instalacao.Programa) { UseShellExecute = true });
                return 0;
            }
            if (!unica.Tomar(TimeSpan.Zero)) { unica.PedirParaMostrar(); return 0; }
        }
        var central = new Central(PastaDeDados);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            central.Diario.Anotar(Diario.Tipo.Erro, $"O programa fechou por um erro: {(e.ExceptionObject as Exception)?.Message}");
        Aplicativo.Preparar(central, unica, argumentos.Contains(SegundoPlano));
        return AppBuilder.Configure<Aplicativo>().UsePlatformDetect().StartWithClassicDesktopLifetime(argumentos, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
    }
}

/// <summary>Garante um Estrato só por vez. Abrir de novo apenas mostra a janela do que já está aberto.</summary>
public sealed class InstanciaUnica : IDisposable
{
    readonly Mutex _dono = new(false, @"Local\Estrato.Dono");
    readonly EventWaitHandle _mostrar = new(false, EventResetMode.AutoReset, @"Local\Estrato.Mostrar");
    readonly EventWaitHandle _sair = new(false, EventResetMode.AutoReset, @"Local\Estrato.Sair");
    bool _meu;

    public bool Tomar(TimeSpan espera)
    {
        try { _meu = _dono.WaitOne(espera); }
        catch (AbandonedMutexException) { _meu = true; }   // o anterior caiu sem soltar
        if (_meu) { _mostrar.Reset(); _sair.Reset(); }
        return _meu;
    }

    public void PedirParaMostrar() => _mostrar.Set();
    public void PedirParaSair() => _sair.Set();

    public void Escutar(Action mostrar, Action sair) => new Thread(() =>
    {
        try { while (true) if (WaitHandle.WaitAny([_mostrar, _sair]) == 0) mostrar(); else sair(); }
        catch (ObjectDisposedException) { }
    }) { IsBackground = true }.Start();

    public void Dispose()
    {
        if (_meu) { _dono.ReleaseMutex(); _meu = false; }
    }
}
