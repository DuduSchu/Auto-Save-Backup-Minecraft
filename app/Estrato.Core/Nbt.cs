using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Estrato.Core;

/// <summary>Leitor do NBT, o formato em que o Minecraft guarda os dados do mundo. Só lê, nunca grava.</summary>
public static class Nbt
{
    const int LimiteDeBytes = 256 << 20;   // um arquivo estragado não pode ocupar toda a memória

    /// <summary>Lê um arquivo .dat (comprimido com gzip). Dá InvalidDataException se estiver estragado.</summary>
    public static Dictionary<string, object> Ler(Stream comprimido)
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
        var leitor = new Leitor(memoria.GetBuffer().AsMemory(0, (int)memoria.Length));
        if (leitor.Byte() != 10) throw new InvalidDataException("NBT sem a raiz esperada");
        leitor.Texto();
        return leitor.Grupo(0);
    }

    sealed class Leitor(ReadOnlyMemory<byte> dados)
    {
        int _pos;

        ReadOnlySpan<byte> Pegar(int n)
        {
            if (n < 0 || n > dados.Length - _pos) throw new InvalidDataException("NBT cortado");
            var parte = dados.Span.Slice(_pos, n);
            _pos += n;
            return parte;
        }

        public byte Byte() => Pegar(1)[0];
        public string Texto() => Encoding.UTF8.GetString(Pegar(BinaryPrimitives.ReadUInt16BigEndian(Pegar(2))));
        int Inteiro() => BinaryPrimitives.ReadInt32BigEndian(Pegar(4));

        public Dictionary<string, object> Grupo(int nivel)
        {
            if (nivel > 512) throw new InvalidDataException("NBT com níveis demais");
            var itens = new Dictionary<string, object>();
            for (byte tipo; (tipo = Byte()) != 0;)
            {
                var nome = Texto();
                itens[nome] = Valor(tipo, nivel);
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
