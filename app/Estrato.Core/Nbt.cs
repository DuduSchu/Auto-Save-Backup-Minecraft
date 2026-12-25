using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Estrato.Core;

/// <summary>Leitor do NBT, o formato em que o Minecraft guarda os dados do mundo. A única coisa que sabe mudar é o título.</summary>
public static class Nbt
{
    const int LimiteDeBytes = 256 << 20;   // um arquivo estragado não pode ocupar toda a memória

    /// <summary>Lê um arquivo .dat (comprimido com gzip). Dá InvalidDataException se estiver estragado.</summary>
    public static Dictionary<string, object> Ler(Stream comprimido) => Abrir(comprimido).Raiz;

    /// <summary>Devolve o level.dat com outro título (LevelName) e todo o resto igual, byte a byte. Nulo se ele não tiver título.</summary>
    public static byte[]? ComTitulo(Stream comprimido, string titulo)
    {
        var (_, dados, onde) = Abrir(comprimido);
        if (onde is not { } o) return null;
        var texto = Codificar(titulo);
        if (texto.Length > ushort.MaxValue) throw new InvalidDataException("Título grande demais");
        using var saida = new MemoryStream();
        using (var gzip = new GZipStream(saida, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(dados.Span[..o.Inicio]);
            gzip.Write([(byte)(texto.Length >> 8), (byte)texto.Length]);
            gzip.Write(texto);
            gzip.Write(dados.Span[o.Fim..]);
        }
        return saida.ToArray();
    }

    static (Dictionary<string, object> Raiz, ReadOnlyMemory<byte> Dados, (int Inicio, int Fim)? Titulo) Abrir(Stream comprimido)
    {
        using var memoria = new MemoryStream();
        using (var gzip = new GZipStream(comprimido, CompressionMode.Decompress, leaveOpen: true))
        {
            var bloco = new byte[1 << 16];
            for (int n; (n = gzip.Read(bloco)) > 0;)
            {
                if (memoria.Length + n > LimiteDeBytes) throw new InvalidDataException("NBT grande demais");
                memoria.Write(bloco, 0, n);
            }
        }
        var dados = memoria.GetBuffer().AsMemory(0, (int)memoria.Length);
        var leitor = new Leitor(dados);
        if (leitor.Byte() != 10) throw new InvalidDataException("NBT sem a raiz esperada");
        leitor.Texto();
        return (leitor.Grupo(0), dados, leitor.Titulo);
    }

    // O Java grava emojis como dois pedaços de 3 bytes, e o jogo não abre o arquivo se receber o UTF-8 comum
    static byte[] Codificar(string texto)
    {
        var bytes = new List<byte>();
        foreach (var c in texto)
            if (c is > '\0' and < '\x80') bytes.Add((byte)c);
            else if (c < 0x800) bytes.AddRange([(byte)(0xC0 | c >> 6), (byte)(0x80 | c & 0x3F)]);
            else bytes.AddRange([(byte)(0xE0 | c >> 12), (byte)(0x80 | c >> 6 & 0x3F), (byte)(0x80 | c & 0x3F)]);
        return [.. bytes];
    }

    static string Decodificar(ReadOnlySpan<byte> b)
    {
        if (b.IndexOf((byte)0xED) < 0) return Encoding.UTF8.GetString(b);   // sem emojis é igual ao UTF-8 comum
        var texto = new StringBuilder();
        for (var i = 0; i < b.Length;)
            if (b[i] == 0xED && i + 2 < b.Length) { texto.Append((char)((b[i] & 0xF) << 12 | (b[i + 1] & 0x3F) << 6 | b[i + 2] & 0x3F)); i += 3; }
            else
            {
                var n = b[i..].IndexOf((byte)0xED) is var p and > 0 ? p : b.Length - i;
                texto.Append(Encoding.UTF8.GetString(b.Slice(i, n)));
                i += n;
            }
        return texto.ToString();
    }

    sealed class Leitor(ReadOnlyMemory<byte> dados)
    {
        int _pos;
        bool _noData;

        /// <summary>Onde está o texto de Data/LevelName, com os 2 bytes do tamanho.</summary>
        public (int Inicio, int Fim)? Titulo { get; private set; }

        ReadOnlySpan<byte> Pegar(int n)
        {
            if (n < 0 || n > dados.Length - _pos) throw new InvalidDataException("NBT cortado");
            var parte = dados.Span.Slice(_pos, n);
            _pos += n;
            return parte;
        }

        public byte Byte() => Pegar(1)[0];
        public string Texto() => Decodificar(Pegar(BinaryPrimitives.ReadUInt16BigEndian(Pegar(2))));
        int Inteiro() => BinaryPrimitives.ReadInt32BigEndian(Pegar(4));

        public Dictionary<string, object> Grupo(int nivel)
        {
            if (nivel > 512) throw new InvalidDataException("NBT com níveis demais");
            var itens = new Dictionary<string, object>();
            for (byte tipo; (tipo = Byte()) != 0;)
            {
                var nome = Texto();
                if (nivel == 0) _noData = nome == "Data";
                var inicio = _pos;
                itens[nome] = Valor(tipo, nivel);
                if (nivel == 1 && _noData && tipo == 8 && nome == "LevelName") Titulo = (inicio, _pos);
            }
            return itens;
        }

        object Valor(byte tipo, int nivel) => tipo switch
        {
            1 => (long)(sbyte)Byte(),
            2 => (long)BinaryPrimitives.ReadInt16BigEndian(Pegar(2)),
            3 => (long)Inteiro(),
            4 => BinaryPrimitives.ReadInt64BigEndian(Pegar(8)),
            5 => (double)BinaryPrimitives.ReadSingleBigEndian(Pegar(4)),
            6 => BinaryPrimitives.ReadDoubleBigEndian(Pegar(8)),
            7 => Pular(Inteiro(), 1),
            8 => Texto(),
            9 => Lista(nivel + 1),
            10 => Grupo(nivel + 1),
            11 => Pular(Inteiro(), 4),
            12 => Pular(Inteiro(), 8),
            _ => throw new InvalidDataException("NBT com tipo desconhecido"),
        };

        // Os vetores (blocos, mapas) não interessam aqui: só avança
        object Pular(int quantidade, int tamanho)
        {
            var total = (long)quantidade * tamanho;
            if (quantidade < 0 || total > int.MaxValue) throw new InvalidDataException("NBT cortado");
            Pegar((int)total);
            return quantidade;
        }

        List<object> Lista(int nivel)
        {
            if (nivel > 512) throw new InvalidDataException("NBT com níveis demais");
            var tipo = Byte();
            var quantidade = Inteiro();
            var itens = new List<object>();
            if (tipo == 0) return itens;
            for (var i = 0; i < quantidade; i++) itens.Add(Valor(tipo, nivel));
            return itens;
        }
    }
}
