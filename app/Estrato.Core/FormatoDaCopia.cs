using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Estrato.Core;

/// <summary>Um arquivo dentro da cópia, com o SHA-256 ("impressão digital" do conteúdo).</summary>
public sealed record ItemDaCopia(string Relativo, long Tamanho, long Ticks, string Sha256);

/// <summary>Os dados que acompanham cada cópia, no manifesto.json dentro do zip.</summary>
public sealed record Manifesto
{
    public int formato { get; init; } = 1;
    public string mundo { get; init; } = "";
    public string origem { get; init; } = "";
    public string criado_em { get; init; } = "";
    public string motivo { get; init; } = "";
    public bool suspeita { get; init; }
    // Só nas cópias feitas pelo Estrato; a ferramenta em PowerShell ignora estes campos
    public string versao { get; init; } = "";
    public long versao_dos_dados { get; init; }
    public int? danos { get; init; }                  // chunks que o jogo não conseguiria ler
    public string suspeita_por { get; init; } = "";   // um dos dois abaixo; vazio se não é suspeita ou se a cópia é antiga
    public const string PorDano = "dano", PorInterrupcao = "interrupcao";
}

/// <summary>
/// O formato das cópias, o mesmo da ferramenta em PowerShell. Aqui ficam a leitura e a conferência;
/// a gravação fica em FormatoDaCopia.Gravacao.cs.
/// </summary>
public static partial class FormatoDaCopia
{
    public const string DataNoNome = "yyyy-MM-dd_HH-mm-ss";
    public const string PastaDasFixadas = "Fixadas";

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}\.zip$")]
    private static partial Regex Nome();

    public static DateTime? DataDe(string arquivo) =>
        Nome().IsMatch(Path.GetFileName(arquivo)) && DateTime.TryParseExact(Path.GetFileNameWithoutExtension(arquivo), DataNoNome,
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <param name="doDisco">Lê do disco de verdade, e não do que o Windows ainda guarda na memória.</param>
    public static ZipArchive Abrir(string arquivo, bool doDisco = false)
    {
        Stream fluxo = doDisco ? new LeituraDoDisco(arquivo) : new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        try { return new(fluxo, ZipArchiveMode.Read, false, Encoding.UTF8); }
        catch { fluxo.Dispose(); throw; }   // um zip estragado não pode deixar o arquivo preso
    }

    static string Texto(ZipArchive zip, string nome)
    {
        var item = zip.GetEntry(nome) ?? throw new Falha($"A cópia está incompleta: falta {nome}.");
        using var leitor = new StreamReader(item.Open(), Encoding.UTF8);
        return leitor.ReadToEnd();
    }

    public static Manifesto LerManifesto(ZipArchive zip)
    {
        Manifesto m;
        try { m = JsonSerializer.Deserialize<Manifesto>(Texto(zip, "manifesto.json"), Arquivos.Json)!; }
        catch (JsonException) { throw new Falha("Os dados da cópia estão ilegíveis."); }
        if (m is not { formato: 1 }) throw new Falha("Esta cópia usa um formato que esta versão não conhece.");
        ValidarNome(m.mundo);
        if (m.mundo.Contains('/') || m.origem == "") throw new Falha("Os dados da cópia estão inválidos.");
        return m;
    }

    public static Manifesto LerManifesto(string arquivo)
    {
        using var zip = Abrir(arquivo);
        return LerManifesto(zip);
    }

    public static List<ItemDaCopia> LerItens(ZipArchive zip)
    {
        var itens = new List<ItemDaCopia>();
        foreach (var linha in Texto(zip, "arquivos.tsv").Split('\n'))
        {
            if (linha.TrimEnd('\r') == "") continue;
            var c = linha.TrimEnd('\r').Split('\t', 4);
            if (c.Length != 4 || !long.TryParse(c[1], out var tamanho) || !long.TryParse(c[2], out var ticks))
                throw new Falha("A lista de arquivos da cópia está ilegível.");
            itens.Add(new(c[3], tamanho, ticks, c[0]));
        }
        return itens;
    }

    /// <summary>Recusa nomes que gravariam fora da pasta do mundo ou que o Windows não aceita.</summary>
    public static void ValidarNome(string caminho)
    {
        foreach (var parte in caminho.Split('/'))
            if (parte is "" or "." or ".." || Proibidos().IsMatch(parte) || Reservados().IsMatch(parte))
                throw new Falha($"A cópia tem um nome de arquivo que não é permitido: {caminho}");
    }

    /// <summary>O Windows aceita este nome para uma pasta?</summary>
    public static bool NomeAceito(string nome) =>
        nome is not ("" or "." or "..") && !nome.Contains('/') && !Proibidos().IsMatch(nome) && !Reservados().IsMatch(nome);

    [GeneratedRegex(@"[\\:*?""<>|\x00-\x1f]|[. ]$")]
    private static partial Regex Proibidos();
    [GeneratedRegex(@"^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\..*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Reservados();

    /// <summary>
    /// Relê a cópia inteira e compara cada arquivo com a impressão digital gravada nela.
    /// Se receber uma pasta, também grava os arquivos lá. Usa várias leituras ao mesmo tempo.
    /// </summary>
    /// <param name="doDisco">Lê do disco de verdade; sem isso, uma cópia recém-gravada seria relida da memória.</param>
    /// <param name="trabalhadores">Quantas leituras ao mesmo tempo; 0 = o programa escolhe; 1 = só na tarefa de quem chamou.</param>
    public static Manifesto Conferir(string arquivo, IProgress<Progresso>? progresso = null, CancellationToken parar = default, string? extrairEm = null,
        bool doDisco = false, int trabalhadores = 0)
    {
        try
        {
            Manifesto manifesto;
            List<ItemDaCopia> itens;
            using (var zip = Abrir(arquivo, doDisco))
            {
                manifesto = LerManifesto(zip);
                itens = LerItens(zip);
                ConferirLista(zip, manifesto, itens, extrairEm);
            }
            if (!itens.Any(i => i.Relativo is "level.dat" or "level.dat_old")) throw new Falha("Falta o level.dat, o arquivo principal do mundo.");

            long total = itens.Sum(i => i.Tamanho), feito = 0;
            var etapa = extrairEm is null ? "Conferindo" : "Extraindo";
            var proximo = -1;
            // Cada trabalhador abre o zip por conta própria, porque o leitor do zip não pode ser dividido
            void Trabalhar(int _)
            {
                using var zip = Abrir(arquivo, doDisco);
                var bloco = new byte[1 << 18];
                for (int i; (i = Interlocked.Increment(ref proximo)) < itens.Count;)
                {
                    parar.ThrowIfCancellationRequested();
                    var item = itens[i];
                    using var dados = zip.GetEntry($"{manifesto.mundo}/{item.Relativo}")!.Open();
                    var alvo = extrairEm is null ? null : Path.Combine(extrairEm, item.Relativo);
                    if (alvo is null) ConferirDados(dados, item, null, bloco, parar);
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(alvo)!);
                        using (var saida = new FileStream(alvo, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            ConferirDados(dados, item, saida, bloco, parar);
                            saida.Flush(true);   // garante que chegou ao disco, não só à memória
                        }
                        File.SetLastWriteTimeUtc(alvo, new DateTime(item.Ticks, DateTimeKind.Utc));
                    }
                    progresso?.Report(new(manifesto.mundo, etapa, Interlocked.Add(ref feito, item.Tamanho), total));
                }
            }
            if (trabalhadores == 1) Trabalhar(0);
            else Parallel.For(0, trabalhadores > 0 ? trabalhadores : Math.Clamp(Environment.ProcessorCount, 1, 4), new ParallelOptions { CancellationToken = parar }, Trabalhar);
            return manifesto;
        }
        catch (AggregateException e) when (e.InnerExceptions.OfType<Falha>().FirstOrDefault() is { } falha) { throw falha; }
        catch (AggregateException e) when (e.GetBaseException() is OperationCanceledException) { throw new OperationCanceledException(parar); }
        catch (Exception e) when (e.GetBaseException() is OutOfMemoryException) { throw new Falha("Falta memória no computador para conferir a cópia agora.", TipoDeFalha.EmUso); }
        catch (AggregateException e) { throw new Falha($"A cópia tem um problema: {e.GetBaseException().Message}"); }
        catch (InvalidDataException e) { throw new Falha($"A cópia está danificada: {e.Message}"); }
    }

    // A lista e o zip precisam ter exatamente os mesmos arquivos
    static void ConferirLista(ZipArchive zip, Manifesto manifesto, List<ItemDaCopia> itens, string? extrairEm)
    {
        // O Windows não diferencia maiúsculas: "A.dat" e "a.dat" seriam o mesmo arquivo
        var esperados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in itens)
        {
            ValidarNome(i.Relativo);
            if (!esperados.Add(i.Relativo)) throw new Falha($"A cópia repete um arquivo: {i.Relativo}");
        }
        var vistos = 0;
        var prefixo = manifesto.mundo + "/";
        foreach (var e in zip.Entries)
        {
            if (e.FullName is "manifesto.json" or "arquivos.tsv") continue;
            if (!e.FullName.StartsWith(prefixo, StringComparison.Ordinal)) throw new Falha($"A cópia tem um arquivo inesperado: {e.FullName}");
            var relativo = e.FullName[prefixo.Length..];
            if (relativo == "") continue;
            if (relativo.EndsWith('/'))
            {
                ValidarNome(relativo.TrimEnd('/'));
                if (extrairEm is not null) Directory.CreateDirectory(Path.Combine(extrairEm, relativo));
                continue;
            }
            if (!esperados.Contains(relativo)) throw new Falha($"A cópia tem um arquivo fora da lista: {relativo}");
            vistos++;
        }
        if (vistos != itens.Count) throw new Falha("A cópia tem arquivos a mais ou a menos.");
        foreach (var i in itens)
            if (zip.GetEntry(prefixo + i.Relativo) is null) throw new Falha($"Falta na cópia: {i.Relativo}");
    }

    static void ConferirDados(Stream dados, ItemDaCopia item, Stream? saida, byte[] bloco, CancellationToken parar)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long tamanho = 0;
        for (int n; (n = dados.Read(bloco)) > 0; tamanho += n)
        {
            parar.ThrowIfCancellationRequested();
            sha.AppendData(bloco, 0, n);
            saida?.Write(bloco, 0, n);
        }
        if (tamanho != item.Tamanho || !Convert.ToHexString(sha.GetHashAndReset()).Equals(item.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new Falha($"Conteúdo diferente do original: {item.Relativo}");
    }
}
