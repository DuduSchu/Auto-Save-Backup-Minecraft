using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Estrato.Core;

/// <summary>Perguntas sobre os discos: está ligado, tem espaço, é o mesmo?</summary>
public static class Discos
{
    const long Folga = 50L << 20;   // sobra mínima, para não encher o disco até o fim

    static string Raiz(string pasta) => Path.GetPathRoot(Path.GetFullPath(pasta))!;

    /// <summary>O disco desta pasta está disponível agora? A pasta em si pode ainda não existir.</summary>
    public static bool Ligado(string pasta) => Directory.Exists(Raiz(pasta));

    public static void ExigirLigado(string pasta, TipoDeFalha tipo = TipoDeFalha.Geral)
    {
        if (!Ligado(pasta))
            throw new Falha($"O disco {Raiz(pasta)} não está disponível. Se for externo, conecte-o; se for da nuvem, abra o aplicativo dela.", tipo);
    }

    /// <param name="onde">Completa a frase "Falta espaço ...", como "no disco do jogo".</param>
    public static void ExigirEspaco(string pasta, long bytes, string onde)
    {
        if (pasta.StartsWith(@"\\")) return;   // pasta de rede: o Windows não informa por aqui
        var preciso = bytes + Folga;
        var livre = new DriveInfo(Raiz(pasta)).AvailableFreeSpace;
        if (livre < preciso) throw new Falha($"Falta espaço {onde}: preciso de {Arquivos.Tamanho(preciso)} e há {Arquivos.Tamanho(livre)} livres.");
    }

    /// <summary>As duas pastas estão no mesmo disco físico? Se ele falhar, perdem-se o mundo e a cópia.</summary>
    public static bool MesmoDisco(string a, string b)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var (ra, rb) = (Raiz(a), Raiz(b));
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
