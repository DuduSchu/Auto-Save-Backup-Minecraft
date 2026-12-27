using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Estrato.Core;

/// <summary>Como uma cópia guarda um lugar, em comparação com o mundo de hoje. NaoLida = não deu para saber.</summary>
public enum VersaoDoLugar { Igual, Diferente, NaoExistia, NaoLida }

/// <summary>O lugar em cada cópia, pelo arquivo dela.</summary>
/// <param name="Existe">O lugar existe hoje no mundo (ou na referência)?</param>
/// <param name="Referencia">Com qual cópia comparou, se o mundo saiu do jogo; nada = com o mundo de hoje.</param>
public sealed record ComparacaoDoLugar(bool Existe, Copia? Referencia, IReadOnlyDictionary<string, VersaoDoLugar> Copias)
{
    /// <summary>Alguém já explorou este lugar, no mundo ou em alguma cópia? Uma cópia que não pôde ser lida não prova que sim.</summary>
    public bool Explorado => Existe || Copias.Values.Contains(VersaoDoLugar.Diferente);
}

/// <summary>
/// Um retângulo de chunks em uma dimensão. Compara quando o jogo gravou cada chunk, sem abrir o terreno:
/// só o índice (8 KB) das regiões que tocam o lugar é lido.
/// </summary>
public readonly partial record struct Lugar(Dimensao Dimensao, int X0, int Z0, int X1, int Z1)
{
    const int Borda = 1;               // uma casa costuma passar de um chunk
    const int LimiteDoMundo = 30_000_000;

    /// <summary>Os chunks de um ponto do mapa e os vizinhos. "lado" = quantos chunks o ponto junta.</summary>
    public static Lugar EmVolta(Dimensao dimensao, int x, int z, int lado = 1) =>
        new(dimensao, x - Borda, z - Borda, x + lado - 1 + Borda, z + lado - 1 + Borda);

    public static Lugar DoBloco(Dimensao dimensao, int x, int z) => EmVolta(dimensao, x >> 4, z >> 4);   // >> 4 arredonda para baixo também nos negativos

    /// <summary>O bloco do meio, para mostrar à pessoa.</summary>
    public (int X, int Z) Bloco => ((X0 + X1 + 1) * 8, (Z0 + Z1 + 1) * 8);

    /// <summary>Lê "160 -48" ou a linha XYZ do F3, com a altura no meio. Nada se não der para entender.</summary>
    public static (int X, int Z)? LerCoordenadas(string? texto)
    {
        if (Coordenadas().Match((texto ?? "").Replace('−', '-')) is not { Success: true } m) return null;
        int? Bloco(string grupo) => double.TryParse(m.Groups[grupo].Value, System.Globalization.CultureInfo.InvariantCulture, out var n)
            && Math.Abs(n) <= LimiteDoMundo ? (int)Math.Floor(n) : null;
        return Bloco("x") is { } x && Bloco("z") is { } z ? (x, z) : null;
    }

    [GeneratedRegex(@"^\s*(?:XYZ:|X[:=]?)?\s*(?<x>-?\d+(?:\.\d+)?)(?:[\s,;/]+(?:Y[:=]?\s*)?-?\d+(?:\.\d+)?)?[\s,;/]+(?:Z[:=]?\s*)?(?<z>-?\d+(?:\.\d+)?)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Coordenadas();

    /// <summary>
    /// Compara o lugar no mundo com cada cópia. Sem o mundo (nulo), compara com a cópia mais nova que puder ser lida, de preferência uma que não esteja estragada.
    /// Uma diferença nunca é escondida: o que não deu para ler volta como NaoLida.
    /// </summary>
    /// <param name="copias">Da mais nova para a mais antiga.</param>
    public ComparacaoDoLugar Comparar(string? mundo, IReadOnlyList<Copia> copias, CancellationToken parar = default)
    {
        var lidas = new Dictionary<string, uint[]?>();
        foreach (var c in copias)
        {
            parar.ThrowIfCancellationRequested();
            try { lidas[c.Arquivo] = c.Problema == "" ? DaCopia(c) : null; }
            catch (Exception e) when (Falha.Prevista(e) || e is InvalidDataException) { lidas[c.Arquivo] = null; }
        }
        var referencia = mundo is null ? copias.Where(c => lidas[c.Arquivo] is not null).OrderBy(c => c.Estragada != "").FirstOrDefault() : null;
        var hoje = mundo is not null ? DoMundo(mundo) : referencia is null ? null : lidas[referencia.Arquivo];
        return new(hoje?.Any(d => d != 0) == true, referencia, lidas.ToDictionary(p => p.Key, p =>
            p.Value is not { } datas || hoje is null ? VersaoDoLugar.NaoLida
            : datas.All(d => d == 0) ? VersaoDoLugar.NaoExistia
            : datas.AsSpan().SequenceEqual(hoje) ? VersaoDoLugar.Igual : VersaoDoLugar.Diferente));
    }

    uint[] DoMundo(string pasta) => Juntar(relativo =>
    {
        var arquivo = Path.Combine(pasta, relativo);
        return File.Exists(arquivo) ? Arquivos.Ler(arquivo) : null;
    }, exigirInteiro: false)!;

    uint[]? DaCopia(Copia copia)
    {
        using var zip = FormatoDaCopia.Abrir(copia.Arquivo);
        return Juntar(relativo => zip.GetEntry($"{copia.Manifesto.mundo}/{relativo}")?.Open(), exigirInteiro: true);
    }

    // Quando cada chunk do lugar foi gravado, sempre na mesma ordem; 0 = não existe.
    // Um índice cortado, em uma cópia, não prova que o lugar não existia: devolve nada.
    uint[]? Juntar(Func<string, Stream?> abrir, bool exigirInteiro)
    {
        const int L = Regiao.Lado;
        var largura = X1 - X0 + 1;
        var datas = new uint[largura * (Z1 - Z0 + 1)];
        var cabecalho = new byte[Regiao.Cabecalho];
        for (var rz = Z0 >> 5; rz <= Z1 >> 5; rz++)
            for (var rx = X0 >> 5; rx <= X1 >> 5; rx++)
                foreach (var pasta in Dimensoes.Pastas(Dimensao))
                {
                    using var f = abrir($"{pasta}r.{rx}.{rz}.mca");
                    if (f is null) continue;
                    var lidos = f.ReadAtLeast(cabecalho, cabecalho.Length, false);
                    if (exigirInteiro && lidos > 0 && lidos < cabecalho.Length) return null;
                    var regiao = Regiao.LerDatas(cabecalho.AsSpan(0, lidos));
                    for (var z = Math.Max(Z0, rz * L); z <= Math.Min(Z1, rz * L + L - 1); z++)
                        for (var x = Math.Max(X0, rx * L); x <= Math.Min(X1, rx * L + L - 1); x++)
                        {
                            // Como no mapa: com a região na pasta antiga e na da 26.1, vale o chunk mais novo
                            ref var data = ref datas[(z - Z0) * largura + x - X0];
                            data = Math.Max(data, regiao[(z - rz * L) * L + x - rx * L]);
                        }
                }
        return datas;
    }
}
