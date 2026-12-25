using System.Collections.Concurrent;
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
}

/// <summary>Uma cópia pronta no disco. Nome do arquivo: ano-mês-dia_hora-minuto-segundo.zip.</summary>
public sealed record Copia
{
    public required string Arquivo { get; init; }
    public required DateTime Data { get; init; }
    public long Tamanho { get; init; }
    public bool Fixada { get; init; }
    public string Nota { get; init; } = "";
    public string Problema { get; init; } = "";      // preenchido se nem deu para abrir
    public Manifesto Manifesto { get; init; } = new();
    public string Nome => Path.GetFileName(Arquivo);
    public bool Boa => Problema == "" && !Manifesto.suspeita;
}

/// <summary>Leitura e conferência do formato das cópias, o mesmo da ferramenta em PowerShell.</summary>
public static partial class FormatoDaCopia
{
    public const string DataNoNome = "yyyy-MM-dd_HH-mm-ss";
    public const string PastaDasFixadas = "Fixadas";

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}\.zip$")]
    private static partial Regex Nome();

    public static DateTime? DataDe(string arquivo) =>
        Nome().IsMatch(Path.GetFileName(arquivo)) && DateTime.TryParseExact(Path.GetFileNameWithoutExtension(arquivo), DataNoNome,
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    public static ZipArchive Abrir(string arquivo) =>
        new(new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete), ZipArchiveMode.Read, false, Encoding.UTF8);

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
    public static Manifesto Conferir(string arquivo, IProgress<Progresso>? progresso = null, CancellationToken parar = default, string? extrairEm = null)
    {
        try
        {
            Manifesto manifesto;
            List<ItemDaCopia> itens;
            using (var zip = Abrir(arquivo))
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
            Parallel.For(0, Math.Clamp(Environment.ProcessorCount, 1, 4), new ParallelOptions { CancellationToken = parar }, _ =>
            {
                using var zip = Abrir(arquivo);
                var bloco = new byte[1 << 18];
                for (int i; (i = Interlocked.Increment(ref proximo)) < itens.Count;)
                {
                    parar.ThrowIfCancellationRequested();
                    var item = itens[i];
                    using var dados = zip.GetEntry($"{manifesto.mundo}/{item.Relativo}")!.Open();
                    var alvo = extrairEm is null ? null : Path.Combine(extrairEm, item.Relativo);
                    if (alvo is null) ConferirDados(dados, item, null, bloco);
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(alvo)!);
                        using (var saida = new FileStream(alvo, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            ConferirDados(dados, item, saida, bloco);
                            saida.Flush(true);   // garante que chegou ao disco, não só à memória
                        }
                        File.SetLastWriteTimeUtc(alvo, new DateTime(item.Ticks, DateTimeKind.Utc));
                    }
                    progresso?.Report(new(manifesto.mundo, etapa, Interlocked.Add(ref feito, item.Tamanho), total));
                }
            });
            return manifesto;
        }
        catch (AggregateException e) when (e.InnerExceptions.OfType<Falha>().FirstOrDefault() is { } falha) { throw falha; }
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

    static void ConferirDados(Stream dados, ItemDaCopia item, Stream? saida, byte[] bloco)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long tamanho = 0;
        for (int n; (n = dados.Read(bloco)) > 0; tamanho += n)
        {
            sha.AppendData(bloco, 0, n);
            saida?.Write(bloco, 0, n);
        }
        if (tamanho != item.Tamanho || !Convert.ToHexString(sha.GetHashAndReset()).Equals(item.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new Falha($"Conteúdo diferente do original: {item.Relativo}");
    }
}

/// <summary>A pasta onde ficam as cópias de um mundo.</summary>
public sealed class Deposito
{
    public string Pasta { get; }
    public string Origem { get; }
    string ArquivoDasNotas => Path.Combine(Pasta, "estrato.json");

    Deposito(string pasta, string origem) { Pasta = pasta; Origem = origem; }

    // O origem.json diz de onde o mundo veio, para que dois mundos de mesmo nome não se misturem
    static string? OrigemDe(string pasta)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(pasta, "origem.json")));
            return json.RootElement.GetProperty("origem").GetString();
        }
        catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Todos os depósitos de um destino, inclusive de mundos que já não existem no jogo.</summary>
    public static List<Deposito> Listar(string destino)
    {
        if (destino == "" || !Directory.Exists(destino)) return [];
        return [.. Directory.GetDirectories(destino).Order(StringComparer.OrdinalIgnoreCase)
            .Select(p => OrigemDe(p) is { } o ? new Deposito(p, o) : null).OfType<Deposito>()];
    }

    public static Deposito? Procurar(string destino, string origem) =>
        Listar(destino).FirstOrDefault(d => Arquivos.MesmoCaminho(d.Origem, origem));

    public static Deposito Criar(string destino, Mundo mundo)
    {
        for (var n = 1; ; n++)
        {
            var pasta = Path.Combine(destino, n == 1 ? mundo.Nome : $"{mundo.Nome} ({n})");
            if (File.Exists(Path.Combine(pasta, "origem.json")))
            {
                if (OrigemDe(pasta) is { } o && Arquivos.MesmoCaminho(o, mundo.Pasta)) return new(pasta, mundo.Pasta);
                continue;
            }
            // Pasta que já tinha outras coisas não é nossa: não mexe nela
            if (Directory.Exists(pasta) && Directory.EnumerateFileSystemEntries(pasta).Any()) continue;
            Directory.CreateDirectory(pasta);
            Arquivos.GravarSeguro(Path.Combine(pasta, "origem.json"), JsonSerializer.Serialize(new { origem = mundo.Pasta }, Arquivos.Json));
            return new(pasta, mundo.Pasta);
        }
    }

    /// <summary>Cópias prontas, da mais nova para a mais antiga. Uma cópia ruim não esconde as boas.</summary>
    public List<Copia> Copias()
    {
        var notas = LerNotas();
        var copias = new List<Copia>();
        foreach (var (pasta, fixada) in new[] { (Pasta, false), (Path.Combine(Pasta, FormatoDaCopia.PastaDasFixadas), true) })
        {
            if (!Directory.Exists(pasta)) continue;
            foreach (var arquivo in Directory.GetFiles(pasta, "*.zip"))
            {
                if (FormatoDaCopia.DataDe(arquivo) is not { } data) continue;
                var copia = new Copia
                {
                    Arquivo = arquivo, Data = data, Fixada = fixada,
                    Nota = notas.GetValueOrDefault(Path.GetFileName(arquivo), ""),
                };
                try
                {
                    var info = new FileInfo(arquivo);
                    copia = copia with { Tamanho = info.Length, Manifesto = ManifestoDe(info) };
                }
                catch (FileNotFoundException) { continue; }   // outra tarefa acabou de tirar ou fixar esta cópia
                catch (Exception e) when (e is Falha or IOException or InvalidDataException or UnauthorizedAccessException)
                { copia = copia with { Problema = e.Message }; }
                copias.Add(copia);
            }
        }
        return [.. copias.OrderByDescending(c => c.Nome, StringComparer.Ordinal)];
    }

    // Uma cópia pronta nunca muda, então basta abrir o zip uma vez. Isso também evita que a nuvem
    // baixe de volta um arquivo só para montar a lista.
    static readonly ConcurrentDictionary<string, (long Tamanho, DateTime Gravado, Manifesto Dados)> s_lidos = new(StringComparer.OrdinalIgnoreCase);

    static Manifesto ManifestoDe(FileInfo arquivo)
    {
        if (s_lidos.TryGetValue(arquivo.FullName, out var lido) && lido.Tamanho == arquivo.Length && lido.Gravado == arquivo.LastWriteTimeUtc) return lido.Dados;
        using var zip = FormatoDaCopia.Abrir(arquivo.FullName);
        var dados = ComVersao(zip, FormatoDaCopia.LerManifesto(zip));
        s_lidos[arquivo.FullName] = (arquivo.Length, arquivo.LastWriteTimeUtc, dados);
        return dados;
    }

    // Cópias da ferramenta antiga não trazem a versão do jogo: lê do level.dat guardado
    static Manifesto ComVersao(ZipArchive zip, Manifesto m)
    {
        if (m.versao_dos_dados != 0 || zip.GetEntry($"{m.mundo}/level.dat") is not { } level) return m;
        try
        {
            using var dados = level.Open();
            var ficha = Mundos.FichaDe(Nbt.Ler(dados));
            return m with { versao = ficha.Versao, versao_dos_dados = ficha.VersaoDosDados };
        }
        catch (InvalidDataException) { return m; }
    }

    Dictionary<string, string> LerNotas()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(ArquivoDasNotas)) ?? []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    public void Anotar(string nomeDaCopia, string nota)
    {
        var notas = LerNotas();
        if (notas.GetValueOrDefault(nomeDaCopia, "") == nota.Trim()) return;
        if (string.IsNullOrWhiteSpace(nota)) notas.Remove(nomeDaCopia); else notas[nomeDaCopia] = nota.Trim();
        // Notas de cópias que já saíram não precisam ficar
        var existentes = Copias().Select(c => c.Nome).ToHashSet();
        foreach (var velha in notas.Keys.Where(k => !existentes.Contains(k)).ToList()) notas.Remove(velha);
        Arquivos.GravarSeguro(ArquivoDasNotas, JsonSerializer.Serialize(notas, Arquivos.Json));
    }

    /// <summary>
    /// Fixar = mover para a subpasta "Fixadas", onde nenhuma limpeza chega,
    /// nem a deste programa nem a da ferramenta em PowerShell.
    /// </summary>
    public string Fixar(Copia copia, bool fixar)
    {
        if (copia.Fixada == fixar) return copia.Arquivo;
        var pasta = fixar ? Path.Combine(Pasta, FormatoDaCopia.PastaDasFixadas) : Pasta;
        Directory.CreateDirectory(pasta);
        var alvo = Path.Combine(pasta, copia.Nome);
        File.Move(copia.Arquivo, alvo);   // no mesmo disco é só uma troca de endereço, não regrava nada
        return alvo;
    }
}
