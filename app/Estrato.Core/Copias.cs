using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;

namespace Estrato.Core;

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
    public DateTime? Conferida { get; init; }        // quando foi relida depois de pronta, a pedido ou pela ronda
    public string Estragada { get; init; } = "";     // preenchido se essa releitura achou um estrago
    public Momento? Momento { get; init; }           // até onde a pessoa tinha chegado; nada se o mundo não tem estatísticas
    public string Nome => Path.GetFileName(Arquivo);
    public bool Boa => Problema == "" && Estragada == "" && !Manifesto.suspeita;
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
        var conferencias = LerConferencias();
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
                if (conferencias.GetValueOrDefault(copia.Nome) is { } vista) copia = copia with { Conferida = vista.quando, Estragada = vista.problema ?? "" };
                try
                {
                    var info = new FileInfo(arquivo);
                    copia = copia with { Tamanho = info.Length };
                    var (manifesto, momento) = DadosDe(info);
                    copia = copia with { Manifesto = manifesto, Momento = momento };
                }
                catch (FileNotFoundException) { continue; }   // outra tarefa acabou de tirar ou fixar esta cópia
                catch (Exception e) when (Falha.Prevista(e) || e is InvalidDataException)
                { copia = copia with { Problema = e.Message }; }
                copias.Add(copia);
            }
        }
        return [.. copias.OrderByDescending(c => c.Nome, StringComparer.Ordinal)];
    }

    // Uma cópia pronta nunca muda, então basta abrir o zip uma vez. Isso também evita que a nuvem
    // baixe de volta um arquivo só para montar a lista.
    static readonly ConcurrentDictionary<string, (long Tamanho, DateTime Gravado, (Manifesto, Momento?) Dados)> s_lidos = new(StringComparer.OrdinalIgnoreCase);

    static (Manifesto, Momento?) DadosDe(FileInfo arquivo)
    {
        if (s_lidos.TryGetValue(arquivo.FullName, out var lido) && lido.Tamanho == arquivo.Length && lido.Gravado == arquivo.LastWriteTimeUtc) return lido.Dados;
        using var zip = FormatoDaCopia.Abrir(arquivo.FullName);
        var manifesto = ComVersao(zip, FormatoDaCopia.LerManifesto(zip));
        var dados = (manifesto, Momento.DaCopia(zip, manifesto.mundo));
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

    /// <summary>
    /// Guarda uma cópia nova. Ela é gravada com nome provisório e só vira .zip depois de relida e conferida;
    /// se algo falhar no caminho, não sobra nada. Devolve os dados da cópia já conferida.
    /// </summary>
    /// <param name="doDisco">Relê do disco de verdade. Não vale para a nuvem, cuja pasta pode ser um disco virtual.</param>
    public Manifesto Guardar(string nome, Action<string> gravar, IProgress<Progresso>? progresso = null, CancellationToken parar = default, bool doDisco = true)
    {
        var final = Path.Combine(Pasta, nome);
        var parcial = final + Provisorio;
        try
        {
            gravar(parcial);
            var manifesto = FormatoDaCopia.Conferir(parcial, progresso, parar, doDisco: doDisco);
            File.Move(parcial, final);
            return manifesto;
        }
        catch
        {
            Arquivos.Apagar(parcial);   // se sobrar, sai na próxima cópia
            throw;
        }
    }

    const string Provisorio = ".parcial";

    /// <summary>Tira o que uma cópia interrompida (queda de luz) deixou pela metade.</summary>
    public void LimparProvisorios()
    {
        foreach (var resto in Directory.GetFiles(Pasta, "*.zip" + Provisorio)) Arquivos.Apagar(resto);
    }

    /// <summary>A pasta das cópias (o destino) a que este arquivo pertence.</summary>
    public static string DestinoDe(string arquivoDaCopia)
    {
        var pasta = Path.GetDirectoryName(arquivoDaCopia)!;
        if (Path.GetFileName(pasta) == FormatoDaCopia.PastaDasFixadas) pasta = Path.GetDirectoryName(pasta)!;
        return Path.GetDirectoryName(pasta)!;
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

    // Quando cada cópia foi relida e o que se achou. Fica junto delas, para valer também depois de formatar o PC.
    sealed record Conferencia(DateTime quando, string? problema);
    string ArquivoDasConferencias => Path.Combine(Pasta, "conferencias.json");

    Dictionary<string, Conferencia?> LerConferencias()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, Conferencia?>>(File.ReadAllText(ArquivoDasConferencias)) ?? []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Guarda o resultado de uma conferência. Problema vazio = a cópia está íntegra, e uma marca antiga sai.</summary>
    public void AnotarConferencia(string nomeDaCopia, string problema, DateTime quando)
    {
        var existentes = Copias().Select(c => c.Nome).ToHashSet();
        var todas = LerConferencias().Where(p => existentes.Contains(p.Key)).ToDictionary();
        if (existentes.Contains(nomeDaCopia)) todas[nomeDaCopia] = new(quando, problema);
        Arquivos.GravarSeguro(ArquivoDasConferencias, JsonSerializer.Serialize(todas, Arquivos.Json));
    }

    string ArquivoDaVolta => Path.Combine(Pasta, "voltou.json");

    /// <summary>Anota que a pessoa voltou para uma cópia agora: o mundo pode ter ficado menor, e isso não é um sumiço.</summary>
    public void AnotarVolta() => Arquivos.GravarSeguro(ArquivoDaVolta, JsonSerializer.Serialize(DateTime.Now));

    /// <summary>Quando a pessoa voltou para uma cópia pela última vez, também se foi pela ferramenta em PowerShell.</summary>
    public DateTime? Voltou()
    {
        var pelaPasta = Restauracao.UltimoGuardado(Origem)?.Quando;
        try { return JsonSerializer.Deserialize<DateTime>(File.ReadAllText(ArquivoDaVolta)) is var d && pelaPasta > d ? pelaPasta : d; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return pelaPasta; }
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
