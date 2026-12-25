using System.Diagnostics;
using System.Runtime.CompilerServices;
using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>O Estrato e a ferramenta em PowerShell usam as mesmas cópias: cada um lê as do outro.</summary>
public sealed class TestesDeConvivencia : IDisposable
{
    readonly Fabrica f = new();
    public void Dispose() => f.Dispose();

    static string? PowerShell => OperatingSystem.IsWindows() ? "powershell.exe" : Environment.GetEnvironmentVariable("ESTRATO_PWSH");
    static string Repositorio([CallerFilePath] string aqui = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(aqui)!, "..", ".."));

    static string Rodar(params string[] argumentos)
    {
        var p = Process.Start(new ProcessStartInfo(PowerShell!, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", .. argumentos])
            { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var erro = p.StandardError.ReadToEndAsync();
        var saida = p.StandardOutput.ReadToEnd() + erro.Result;
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, saida);
        return saida;
    }

    string Config()
    {
        var ini = Path.Combine(f.Raiz, "config.ini");
        File.WriteAllText(ini, $"[backup]\npastas_dos_saves =\n    {f.Saves}\ndestino = {f.Destino}\ncopias_para_guardar = 5\n");
        return ini;
    }

    [Fact]
    public void Um_continua_as_copias_do_outro()
    {
        if (PowerShell is null) return;   // sem PowerShell nesta máquina; no GitHub roda sempre
        var mundo = f.Mundo();
        var ini = Config();
        var original = Fabrica.Foto(mundo);

        // Cópia feita pela ferramenta antiga: o Estrato reconhece, confere e restaura
        Rodar("-File", Path.Combine(Repositorio(), "backup.ps1"), "-Config", ini);
        var antiga = Assert.Single(f.Copias());
        Assert.Equal("1.21.11", antiga.Manifesto.versao);
        Assert.Equal(Situacao.Igual, f.Copiar()[0].Situacao);
        Fabrica.Jogar(mundo, 8);
        new Restauracao(() => false).Restaurar(antiga.Arquivo, f.Ajustes);
        Assert.Equal(original, Fabrica.Foto(mundo));

        // Cópia feita pelo Estrato: a ferramenta antiga reconhece, lista e confere
        Fabrica.Jogar(mundo, 9);
        Deposito.Procurar(f.Destino, mundo)!.Fixar(antiga, true);
        f.Copiar();
        var nova = f.Copias()[0];
        Assert.Contains(nova.Arquivo, Rodar("-File", Path.Combine(Repositorio(), "restaurar.ps1"), "-Config", ini, "-Listar"));
        Rodar("-Command", $". '{Path.Combine(Repositorio(), "restaurar.ps1")}'; [void](Conferir-Copia '{nova.Arquivo}')");
        Assert.Contains("Nada mudou", Rodar("-File", Path.Combine(Repositorio(), "backup.ps1"), "-Config", ini));

        // E a limpeza dela não alcança a cópia fixada
        Fabrica.Jogar(mundo, 10);
        Rodar("-File", Path.Combine(Repositorio(), "backup.ps1"), "-Config", ini);
        Assert.True(File.Exists(f.Copias().Single(c => c.Fixada).Arquivo));
    }
}

/// <summary>O que só existe no Windows.</summary>
public sealed class TestesDoWindows : IDisposable
{
    readonly Fabrica f = new();
    public void Dispose() => f.Dispose();

    [Fact]
    public void Mundo_aberto_no_jogo_nao_e_copiado()
    {
        if (!OperatingSystem.IsWindows()) return;
        var mundo = f.Mundo();
        using var jogo = new FileStream(Path.Combine(mundo, "session.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        jogo.Lock(0, long.MaxValue);   // a mesma trava que o Minecraft usa
        Assert.True(Mundos.Aberto(mundo));
        Assert.True(f.Copiar()[0].EmUso);
        jogo.Unlock(0, long.MaxValue);
        Assert.Equal(Situacao.Copiou, f.Copiar()[0].Situacao);
    }

    [Fact]
    public void Le_a_linha_de_comando_de_um_processo()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 20 127.0.0.1 >nul & rem --gameDir teste") { UseShellExecute = false, CreateNoWindow = true })!;
        try { Assert.Contains("--gameDir", SondaDoWindows.LinhaDeComando(p.Id)); }
        finally { p.Kill(true); }
        Assert.Null(SondaDoWindows.LinhaDeComando(int.MaxValue - 3));
    }

    [Fact]
    public async Task Copia_enquanto_alguem_olha_as_copias()
    {
        var mundo = f.Mundo();
        f.Copiar();
        using var parar = new CancellationTokenSource();
        var leitor = Task.Run(() => { while (!parar.IsCancellationRequested) f.Copias(); });
        for (var i = 1; i <= 4; i++)
        {
            Fabrica.Jogar(mundo, i);
            Assert.Equal(Situacao.Copiou, f.Copiar()[0].Situacao);
            Deposito.Procurar(f.Destino, mundo)!.Anotar(f.Copias()[0].Nome, $"nota {i}");
        }
        parar.Cancel();
        await leitor;
        Assert.Equal("nota 4", Assert.Single(f.Copias()).Nota);
    }

    [Fact]
    public void Discos_nao_da_erro() => Assert.Equal(OperatingSystem.IsWindows(), Discos.MesmoDisco(f.Saves, f.Destino));
}
