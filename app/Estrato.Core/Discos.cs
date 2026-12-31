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
        var preciso = Exigido(bytes);
        var livre = new DriveInfo(Raiz(pasta)).AvailableFreeSpace;
        if (livre < preciso) throw new Falha($"Falta espaço {onde}: preciso de {Arquivos.Tamanho(preciso)} e há {Arquivos.Tamanho(livre)} livres.");
    }

    static long Exigido(long bytes) => bytes + Folga;

    /// <summary>O espaço livre no disco desta pasta; nada se não der para saber.</summary>
    public static long? Livre(string pasta)
    {
        if (pasta == "" || pasta.StartsWith(@"\\")) return null;
        try { return new DriveInfo(Raiz(pasta)).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Quantas cópias deste tamanho ainda podem ser feitas. Segue a mesma regra de ExigirEspaco: cada cópia só começa
    /// se couber o mundo inteiro sem compressão, então o disco para de aceitar cópias antes de encher.
    /// </summary>
    public static long Cabem(long livre, long mundo, long copia) =>
        livre < Exigido(mundo) ? 0 : 1 + (livre - Exigido(mundo)) / Math.Max(1, copia);

    /// <summary>"no disco E:", para completar uma frase.</summary>
    public static string NoDisco(string pasta) => Raiz(pasta) is [_, ':', ..] raiz ? $"no disco {raiz[..2]}" : "no disco das cópias";

    /// <summary>
    /// Os discos deste computador que estão ligados, com o número de série de cada um. Ficam de fora os de rede e o do
    /// Google Drive, que é de mentira e tem o mesmo número em qualquer conta.
    /// </summary>
    public static IReadOnlyList<Volume> Volumes()
    {
        var achados = new List<Volume>();
        if (!OperatingSystem.IsWindows()) return achados;
        foreach (var d in DriveInfo.GetDrives())
            try
            {
                if (d.DriveType is not (DriveType.Fixed or DriveType.Removable) || !d.IsReady || Nuvens.PastaDoGoogleDrive(d.Name) is not null) continue;
                if (Serie(d.Name) is { } serie and not 0) achados.Add(new(d.Name, serie.ToString("X8")));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // foi desligado neste instante
        return achados;
    }

    [SupportedOSPlatform("windows")]
    static unsafe uint? Serie(string raiz) => GetVolumeInformationW(raiz, null, 0, out var serie, out _, out _, null, 0) ? serie : null;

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
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern unsafe bool GetVolumeInformationW(string raiz, char* nome, int tamanhoDoNome, out uint serie, out uint maximo, out uint opcoes, char* sistema, int tamanhoDoSistema);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint alca);
}
