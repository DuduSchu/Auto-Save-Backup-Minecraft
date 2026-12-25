using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Estrato.Core;

/// <summary>Descobre se o Minecraft Java e os launchers estão abertos.</summary>
public sealed partial class SondaDoWindows : ISonda
{
    Dictionary<int, bool> _vistos = [];   // processo -> é o jogo? (evita consultar de novo a cada volta)
    readonly Lock _um = new();

    // O jogo roda como javaw.exe, igual a outros programas Java; a linha de comando diferencia
    [GeneratedRegex(@"--gameDir|net\.minecraft|org\.prismlauncher|org\.multimc|modrinth", RegexOptions.IgnoreCase)]
    private static partial Regex Jogo();

    public static bool PareceJogo(string? linhaDeComando) =>
        // Sem permissão para ler, trata como jogo: esperar à toa não faz mal; copiar um mundo aberto, sim
        string.IsNullOrEmpty(linhaDeComando) || Jogo().IsMatch(linhaDeComando);

    public bool JogoAberto()
    {
        lock (_um)
        {
            var atuais = new Dictionary<int, bool>();
            foreach (var nome in new[] { "javaw", "java" })
                foreach (var p in Process.GetProcessesByName(nome))
                    using (p)
                        atuais[p.Id] = _vistos.TryGetValue(p.Id, out var era) ? era
                            : PareceJogo(OperatingSystem.IsWindows() ? LinhaDeComando(p.Id) : null);
            _vistos = atuais;
            return atuais.ContainsValue(true);
        }
    }

    public bool LauncherAberto(Ajustes ajustes) => Launchers.ProcessosParaEsperar(ajustes).Any(nome =>
    {
        var achados = Process.GetProcessesByName(nome);
        foreach (var p in achados) p.Dispose();
        return achados.Length > 0;
    });

    /// <summary>ATENÇÃO: a linha contém o token de login do jogo. Nunca gravar nem mostrar!</summary>
    [SupportedOSPlatform("windows")]
    public static unsafe string? LinhaDeComando(int id)
    {
        var processo = OpenProcess(0x1000, false, id);   // só consulta, sem poder alterar
        if (processo == 0) return null;
        try
        {
            NtQueryInformationProcess(processo, 60, null, 0, out var tamanho);
            if (tamanho is <= 0 or > 1 << 20) return null;
            var dados = new byte[tamanho];
            fixed (byte* p = dados)
            {
                if (NtQueryInformationProcess(processo, 60, p, tamanho, out _) != 0) return null;
                var bytes = *(ushort*)p;                 // UNICODE_STRING: tamanho e endereço do texto
                return new string(*(char**)(p + nint.Size), 0, bytes / 2);
            }
        }
        finally { CloseHandle(processo); }
    }

    [DllImport("kernel32.dll")] static extern nint OpenProcess(uint acesso, bool herdar, int id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint alca);
    [DllImport("ntdll.dll")] static extern unsafe int NtQueryInformationProcess(nint processo, int classe, byte* dados, int tamanho, out int preciso);
}

/// <summary>Instalação simples, sem administrador: copia o programa, inicia com o Windows e cria o atalho.</summary>
[SupportedOSPlatform("windows")]
public static class Instalacao
{
    const string ChaveIniciar = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static string Pasta => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Estrato");
    public static string Programa => Path.Combine(Pasta, "Estrato.exe");
    static string Atalho => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Estrato.lnk");

    public static bool Instalado => File.Exists(Programa);

    /// <summary>Copia o programa para um lugar fixo. Assim a pessoa pode apagar o arquivo que baixou.</summary>
    public static void Instalar(string origem)
    {
        if (!Arquivos.MesmoCaminho(origem, Programa))
        {
            Directory.CreateDirectory(Pasta);
            var novo = Programa + ".novo";
            File.Copy(origem, novo, true);
            for (var i = 1; ; i++)   // a versão anterior pode levar um instante para fechar
                try { File.Move(novo, Programa, true); break; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 20) { Thread.Sleep(500); }
        }
        CriarAtalho(Atalho, Programa, "Backup dos mundos de Minecraft");
    }

    public static void IniciarComWindows(bool ligar)
    {
        using var chave = Registry.CurrentUser.CreateSubKey(ChaveIniciar);
        if (ligar) chave.SetValue("Estrato", $"\"{Programa}\" --segundo-plano"); else chave.DeleteValue("Estrato", false);
    }

    public static bool IniciaComWindows()
    {
        using var chave = Registry.CurrentUser.OpenSubKey(ChaveIniciar);
        return chave?.GetValue("Estrato") is not null;
    }

    /// <summary>Tira o início automático e o atalho. As cópias e os ajustes continuam onde estão.</summary>
    public static void Remover()
    {
        IniciarComWindows(false);
        File.Delete(Atalho);
    }

    static void CriarAtalho(string atalho, string programa, string descricao)
    {
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(programa);
        link.SetWorkingDirectory(Path.GetDirectoryName(programa)!);
        link.SetDescription(descricao);
        ((IPersistFile)link).Save(atalho, true);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink;

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arquivo, int tamanho, nint dados, uint opcoes);
        void GetIDList(out nint lista);
        void SetIDList(nint lista);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder nome, int tamanho);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string nome);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pasta, int tamanho);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pasta);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder argumentos, int tamanho);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string argumentos);
        void GetHotkey(out short tecla);
        void SetHotkey(short tecla);
        void GetShowCmd(out int modo);
        void SetShowCmd(int modo);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder icone, int tamanho, out int indice);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string icone, int indice);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string caminho, uint reservado);
        void Resolve(nint janela, uint opcoes);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string arquivo);
    }
}

/// <summary>A ferramenta anterior deste projeto, em PowerShell: aproveita a configuração e assume o lugar do monitor.</summary>
public static partial class FerramentaAntiga
{
    static string Atalho => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Backup Minecraft - Monitor.lnk");
    static string Dados => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BackupMinecraft");

    [GeneratedRegex("-Config \"([^\"]+)\"")]
    private static partial Regex OpcaoConfig();

    /// <summary>O config.ini em uso, lido do atalho que inicia o monitor antigo com o Windows.</summary>
    public static string? AcharConfig(string? atalho = null)
    {
        atalho ??= Atalho;
        if (!File.Exists(atalho)) return null;
        var bytes = File.ReadAllBytes(atalho);
        // O texto dentro do atalho usa 2 bytes por letra e pode começar em posição par ou ímpar
        foreach (var inicio in new[] { 0, 1 })
            if (OpcaoConfig().Match(Encoding.Unicode.GetString(bytes, inicio, bytes.Length - inicio)) is { Success: true } m && File.Exists(m.Groups[1].Value))
                return m.Groups[1].Value;
        return null;
    }

    public static bool Ligada => File.Exists(Atalho) || EmExecucao();

    static bool EmExecucao()
    {
        var trava = Path.Combine(Dados, "monitor.lock");
        if (!File.Exists(trava)) return false;
        try { using var f = new FileStream(trava, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return false; }
        catch (IOException) { return true; }
    }

    /// <summary>Desliga o monitor antigo do mesmo jeito que o desligar-monitor.bat. Nada mais é apagado.</summary>
    public static void Desligar()
    {
        File.Delete(Atalho);
        if (EmExecucao()) File.WriteAllText(Path.Combine(Dados, "parar"), "parar");
    }
}

public static class Discos
{
    /// <summary>As duas pastas estão no mesmo disco físico? Se ele falhar, perdem-se o mundo e a cópia.</summary>
    public static bool MesmoDisco(string a, string b)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var (ra, rb) = (Path.GetPathRoot(Path.GetFullPath(a))!, Path.GetPathRoot(Path.GetFullPath(b))!);
        return Arquivos.MesmoCaminho(ra, rb) || Numero(ra) is { } n && n == Numero(rb);
    }

    [SupportedOSPlatform("windows")]
    static unsafe int? Numero(string raiz)
    {
        if (raiz.Length < 2 || raiz[1] != ':') return null;
        var volume = CreateFileW($@"\\.\{raiz[..2]}", 0, 3, 0, 3, 0, 0);   // acesso 0: só pergunta, não abre os dados
        if (volume == -1) return null;
        try
        {
            var dados = stackalloc int[64];
            return DeviceIoControl(volume, 0x560000, null, 0, dados, 256, out _, 0) && dados[0] > 0 ? dados[2] : null;
        }
        finally { CloseHandle(volume); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern nint CreateFileW(string nome, uint acesso, uint partilha, nint seguranca, uint modo, uint opcoes, nint modelo);
    [DllImport("kernel32.dll")]
    static extern unsafe bool DeviceIoControl(nint alca, uint codigo, void* entrada, int tamanho, void* saida, int tamanhoSaida, out int bytes, nint espera);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint alca);
}
