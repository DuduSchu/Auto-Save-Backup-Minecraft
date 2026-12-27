using Microsoft.Win32.SafeHandles;

namespace Estrato.Core;

/// <summary>
/// Lê um arquivo do disco de verdade. O Windows guarda na memória o que acabou de ser gravado, e reler dali
/// não prova que o disco gravou certo. Aqui ele é aberto sem essa ajuda (FILE_FLAG_NO_BUFFERING), o que obriga
/// a ler em blocos inteiros, em posições múltiplas de 4 KB. Onde isso não é aceito (rede, disco virtual),
/// e fora do Windows, a leitura é a comum.
/// </summary>
public sealed class LeituraDoDisco : Stream
{
    const FileOptions SemMemoria = (FileOptions)0x20000000;
    const int Setor = 4096, Bloco = 1 << 20;

    readonly string _arquivo;
    readonly byte[] _dados = GC.AllocateUninitializedArray<byte>(Bloco + Setor, pinned: true);   // pinned: o endereço não muda
    readonly int _margem;           // onde começa, no vetor, o primeiro endereço múltiplo de 4 KB
    SafeFileHandle _alca;
    long _posicao, _inicio;         // _inicio: de que ponto do arquivo veio o bloco
    int _tem;                       // quantos bytes do bloco valem

    /// <summary>Falso se o sistema recusou a leitura direta e ela está sendo a comum.</summary>
    public bool Direta { get; private set; }
    public SafeFileHandle Alca => _alca;
    public override long Length { get; }

    public unsafe LeituraDoDisco(string arquivo)
    {
        _arquivo = arquivo;
        var endereco = (long)System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(_dados, 0);
        _margem = (int)((Setor - endereco % Setor) % Setor);
        SafeFileHandle? alca = null;
        if (OperatingSystem.IsWindows())
            try { alca = Abrir(arquivo, SemMemoria); Direta = true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // se o problema for outro, a leitura comum também acusa
        _alca = alca ?? Abrir(arquivo, FileOptions.None);
        try { Length = RandomAccess.GetLength(_alca); }
        catch { _alca.Dispose(); throw; }
    }

    static SafeFileHandle Abrir(string arquivo, FileOptions opcoes) => File.OpenHandle(arquivo, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, opcoes);

    public override int Read(Span<byte> destino)
    {
        if (destino.IsEmpty || _posicao >= Length) return 0;
        if (_posicao < _inicio || _posicao >= _inicio + _tem) Carregar();
        var n = (int)Math.Min(destino.Length, _inicio + _tem - _posicao);
        _dados.AsSpan(_margem + (int)(_posicao - _inicio), n).CopyTo(destino);
        _posicao += n;
        return n;
    }

    void Carregar()
    {
        _tem = 0;   // se a leitura falhar, o bloco velho não pode ser confundido com o novo
        _inicio = _posicao - _posicao % Setor;
        var bloco = _dados.AsSpan(_margem, Bloco);
        int n;
        try { n = RandomAccess.Read(_alca, bloco, _inicio); }
        catch (IOException e) when (Direta && NaoAceita(e))
        {
            var comum = Abrir(_arquivo, FileOptions.None);
            _alca.Dispose();
            (_alca, Direta) = (comum, false);
            n = RandomAccess.Read(_alca, bloco, _inicio);
        }
        if (_inicio + n <= _posicao) throw new EndOfStreamException("O disco devolveu menos dados do que o arquivo deveria ter.");
        _tem = n;
    }

    // Função inválida, não suportado e parâmetro inválido: o disco não conhece esta forma de ler. Defeito físico tem outros códigos.
    static bool NaoAceita(IOException e) => (uint)e.HResult is 0x80070001 or 0x80070032 or 0x80070057;

    public override int Read(byte[] destino, int inicio, int quantos) => Read(destino.AsSpan(inicio, quantos));

    public override long Position
    {
        get => _posicao;
        set { ArgumentOutOfRangeException.ThrowIfNegative(value); _posicao = value; }
    }

    public override long Seek(long distancia, SeekOrigin de)
    {
        var alvo = distancia + de switch { SeekOrigin.Begin => 0, SeekOrigin.Current => _posicao, _ => Length };
        if (alvo < 0) throw new IOException("O arquivo aponta para uma posição que não existe.");   // o índice do zip está estragado
        return _posicao = alvo;
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override void Flush() { }
    public override void SetLength(long tamanho) => throw new NotSupportedException();
    public override void Write(byte[] dados, int inicio, int quantos) => throw new NotSupportedException();

    protected override void Dispose(bool descartar)
    {
        if (descartar) _alca.Dispose();
        base.Dispose(descartar);
    }
}
