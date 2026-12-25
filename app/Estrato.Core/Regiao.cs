using System.Buffers.Binary;

namespace Estrato.Core;

/// <summary>
/// Arquivo de região (r.X.Z.mca): guarda 32 x 32 chunks. Os primeiros 8 KB dizem onde está
/// cada chunk e quando ele foi gravado, o que basta para desenhar o mapa e achar danos.
/// </summary>
public static class Regiao
{
    public const int Lado = 32, Chunks = Lado * Lado, Setor = 4096, Cabecalho = 2 * Setor;

    /// <summary>Quando cada chunk foi gravado (segundos desde 1970); 0 = chunk não existe.</summary>
    public static uint[] LerDatas(ReadOnlySpan<byte> cabecalho)
    {
        var datas = new uint[Chunks];
        if (cabecalho.Length < Cabecalho) return datas;
        for (var i = 0; i < Chunks; i++)
            if (BinaryPrimitives.ReadUInt32BigEndian(cabecalho[(i * 4)..]) != 0)
                datas[i] = Math.Max(1, BinaryPrimitives.ReadUInt32BigEndian(cabecalho[(Setor + i * 4)..]));
        return datas;
    }

    /// <summary>Conta os chunks que o jogo não conseguiria ler: fora do arquivo, zerados ou com tamanho impossível.</summary>
    public static int ContarDanos(ReadOnlySpan<byte> arquivo)
    {
        if (arquivo.Length == 0) return 0;                 // o jogo às vezes deixa a região vazia
        if (arquivo.Length < Cabecalho) return 1;          // cortado antes do fim do índice
        var danos = 0;
        for (var i = 0; i < Chunks; i++)
        {
            var local = BinaryPrimitives.ReadUInt32BigEndian(arquivo[(i * 4)..]);
            if (local == 0) continue;
            long inicio = (local >> 8) * (long)Setor;
            var espaco = (local & 0xFF) * Setor;
            if (inicio < Cabecalho || espaco == 0 || inicio + 5 > arquivo.Length) { danos++; continue; }
            var tamanho = BinaryPrimitives.ReadInt32BigEndian(arquivo[(int)inicio..]);
            var compressao = arquivo[(int)inicio + 4] & 0x7F;   // o bit mais alto indica chunk em arquivo à parte (.mcc)
            if (tamanho < 1 || tamanho + 4L > espaco || inicio + 4 + tamanho > arquivo.Length
                || compressao is not (1 or 2 or 3 or 4 or 127)) danos++;
        }
        return danos;
    }

    public static bool EhRegiao(string nome) => nome.EndsWith(".mca", StringComparison.OrdinalIgnoreCase);

    /// <summary>Lê X e Z do nome r.X.Z.mca.</summary>
    public static (int X, int Z)? Posicao(string nome)
    {
        var p = Path.GetFileName(nome).Split('.');
        return p.Length == 4 && p[0] == "r" && int.TryParse(p[1], out var x) && int.TryParse(p[2], out var z) ? (x, z) : null;
    }
}

public enum Dimensao { Superficie, Nether, End }

/// <summary>Onde ficam os arquivos de cada dimensão: antes e depois da mudança feita no Minecraft 26.1.</summary>
public static class Dimensoes
{
    static readonly (Dimensao D, string[] Pastas)[] Lugares =
    [
        (Dimensao.Superficie, ["region/", "dimensions/minecraft/overworld/region/"]),
        (Dimensao.Nether, ["DIM-1/region/", "dimensions/minecraft/the_nether/region/"]),
        (Dimensao.End, ["DIM1/region/", "dimensions/minecraft/the_end/region/"]),
    ];

    /// <summary>De qual dimensão é este arquivo de terreno; nada se não for terreno do jogo original.</summary>
    public static Dimensao? De(string relativo)
    {
        if (!Regiao.EhRegiao(relativo)) return null;
        foreach (var (d, pastas) in Lugares)
            foreach (var p in pastas)
                if (relativo.StartsWith(p, StringComparison.Ordinal) && relativo.IndexOf('/', p.Length) < 0) return d;
        return null;
    }

    public static IEnumerable<string> Pastas(Dimensao d) => Lugares.First(l => l.D == d).Pastas;
}
