using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using System.Text;

namespace Estrato.Core;

/// <summary>
/// Escreve um .zip comum. Existe para comprimir vários arquivos ao mesmo tempo: o do .NET só faz um por vez.
/// O resultado é sempre conferido depois, pelo leitor de zip do próprio .NET.
/// </summary>
public sealed class EscritorDeZip(Stream saida) : IDisposable
{
    /// <summary>Um arquivo já comprimido, pronto para gravar.</summary>
    public sealed record Pronto(MemoryStream Dados, uint Crc, long Original);

    sealed record Entrada(byte[] Nome, uint Data, uint Crc, long Comprimido, long Original, long Inicio, bool Pasta);

    const uint No32 = 0xFFFFFFFF;   // "o valor de verdade está no campo de 64 bits"
    readonly List<Entrada> _entradas = [];

    public static Pronto Comprimir(ReadOnlySpan<byte> dados)
    {
        var memoria = new MemoryStream(dados.Length / 2 + 64);
        using (var d = new DeflateStream(memoria, CompressionLevel.Fastest, leaveOpen: true)) d.Write(dados);
        return new(memoria, Crc32.HashToUInt32(dados), dados.Length);
    }

    public void Pasta(string nome) => Gravar(nome, DateTime.Now, new(new MemoryStream(), 0, 0), pasta: true);
    public void Texto(string nome, string texto) => Gravar(nome, DateTime.Now, Comprimir(Encoding.UTF8.GetBytes(texto)));

    public void Gravar(string nome, DateTime data, Pronto p, bool pasta = false)
    {
        var e = new Entrada(Encoding.UTF8.GetBytes(nome), DataDoZip(data), p.Crc, p.Dados.Length, p.Original, saida.Position, pasta);
        Cabecalho(e, com64: false);
        saida.Write(p.Dados.GetBuffer(), 0, (int)p.Dados.Length);
        _entradas.Add(e);
    }

    /// <summary>Arquivo grande demais para a memória: comprime direto na saída e volta para preencher os tamanhos.</summary>
    public void GravarAosPoucos(string nome, DateTime data, Func<Action<ReadOnlyMemory<byte>>, long> copiar)
    {
        var e = new Entrada(Encoding.UTF8.GetBytes(nome), DataDoZip(data), 0, 0, 0, saida.Position, false);
        Cabecalho(e, com64: true);
        var comeco = saida.Position;
        var crc = new Crc32();
        long original;
        using (var d = new DeflateStream(saida, CompressionLevel.Fastest, leaveOpen: true))
            original = copiar(b => { crc.Append(b.Span); d.Write(b.Span); });
        var fim = saida.Position;
        e = e with { Crc = crc.GetCurrentHashAsUInt32(), Original = original, Comprimido = fim - comeco };
        saida.Position = e.Inicio;
        Cabecalho(e, com64: true);
        saida.Position = fim;
        _entradas.Add(e);
    }

    // Cabeçalho que vem antes de cada arquivo
    void Cabecalho(Entrada e, bool com64)
    {
        var b = new BufferDeBytes();
        b.U32(0x04034B50).U16(com64 ? 45 : 20).U16(0x0800).U16(e.Pasta ? 0 : 8).U32(e.Data).U32(e.Crc)
            .U32(com64 ? No32 : (uint)e.Comprimido).U32(com64 ? No32 : (uint)e.Original).U16(e.Nome.Length).U16(com64 ? 20 : 0).Bytes(e.Nome);
        if (com64) b.U16(1).U16(16).U64(e.Original).U64(e.Comprimido);
        saida.Write(b.Tudo);
    }

    /// <summary>Grava o índice no fim do zip. Sem ele o arquivo não abre.</summary>
    public void Dispose()
    {
        var inicio = saida.Position;
        foreach (var e in _entradas)
        {
            var extra = new BufferDeBytes();
            uint Curto(long v) { if (v < No32) return (uint)v; extra.U64(v); return No32; }
            var (original, comprimido, posicao) = (Curto(e.Original), Curto(e.Comprimido), Curto(e.Inicio));
            var tem = extra.Tudo.Length;
            var b = new BufferDeBytes();
            b.U32(0x02014B50).U16(45).U16(tem > 0 ? 45 : 20).U16(0x0800).U16(e.Pasta ? 0 : 8).U32(e.Data).U32(e.Crc).U32(comprimido).U32(original)
                .U16(e.Nome.Length).U16(tem > 0 ? tem + 4 : 0).U16(0).U16(0).U16(0).U32(e.Pasta ? 0x10u : 0).U32(posicao).Bytes(e.Nome);
            if (tem > 0) b.U16(1).U16(tem).Bytes(extra.Tudo);
            saida.Write(b.Tudo);
        }
        var fim = saida.Position;
        var final = new BufferDeBytes();
        var grande = _entradas.Count >= 0xFFFF || fim >= No32;
        if (grande)   // mais de 65 mil arquivos ou de 4 GB: precisa do índice de 64 bits
            final.U32(0x06064B50).U64(44).U16(45).U16(45).U32(0).U32(0).U64(_entradas.Count).U64(_entradas.Count).U64(fim - inicio).U64(inicio)
                .U32(0x07064B50).U32(0).U64(fim).U32(1);
        var quantos = grande ? 0xFFFF : _entradas.Count;
        final.U32(0x06054B50).U16(0).U16(0).U16(quantos).U16(quantos).U32(grande ? No32 : (uint)(fim - inicio)).U32(grande ? No32 : (uint)inicio).U16(0);
        saida.Write(final.Tudo);
    }

    // Data no formato do zip: de 1980 a 2107, de 2 em 2 segundos. A data exata fica no arquivos.tsv
    static uint DataDoZip(DateTime d)
    {
        if (d.Year is < 1980 or > 2107) d = new DateTime(1980, 1, 1);
        return (uint)((d.Year - 1980) << 25 | d.Month << 21 | d.Day << 16 | d.Hour << 11 | d.Minute << 5 | d.Second / 2);
    }

    sealed class BufferDeBytes
    {
        readonly MemoryStream _m = new();
        public ReadOnlySpan<byte> Tudo => _m.GetBuffer().AsSpan(0, (int)_m.Length);
        public BufferDeBytes U16(int v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, (ushort)v); _m.Write(b); return this; }
        public BufferDeBytes U32(uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); _m.Write(b); return this; }
        public BufferDeBytes U64(long v) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteInt64LittleEndian(b, v); _m.Write(b); return this; }
        public BufferDeBytes Bytes(ReadOnlySpan<byte> v) { _m.Write(v); return this; }
    }
}
