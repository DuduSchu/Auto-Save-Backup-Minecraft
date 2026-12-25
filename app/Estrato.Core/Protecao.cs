using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Estrato.Core;

/// <summary>Por que a cópia está sendo feita. Inicializacao = ao ligar o PC depois de uma sessão interrompida.</summary>
public enum Motivo { Manual, Fechamento, Inicializacao }

public enum Situacao { Copiou, Igual, Pulou, Falhou }

/// <summary>O que aconteceu com um mundo em uma rodada de cópias.</summary>
public sealed record Resultado(Mundo Mundo, Situacao Situacao, string Texto)
{
    public string? Arquivo { get; init; }
    public string Aviso { get; init; } = "";       // algo que a pessoa precisa saber mesmo com a cópia feita
    public bool EmUso { get; init; }
    public string FalhaExtra { get; init; } = "";  // a cópia principal está boa, a da nuvem não
}

/// <summary>Faz as cópias. O mundo original só é lido, nunca alterado.</summary>
public sealed class Protecao(Ajustes ajustes)
{
    const string EmUso = "O mundo está aberto ou sendo gravado. Feche o jogo e tente de novo.";
    static readonly long Folga = 50L << 20;

    /// <summary>Copia os mundos que mudaram. Um mundo com problema não impede a cópia dos outros.</summary>
    public List<Resultado> Copiar(Motivo motivo, double minutos = -1, string sessao = "", string? soEste = null,
        IProgress<Progresso>? progresso = null, CancellationToken parar = default)
    {
        ajustes.Validar();
        ExigirDisco(ajustes.Destino, TipoDeFalha.Configuracao);
        var destino = Arquivos.CaminhoReal(ajustes.Destino);
        var mundos = Mundos.Listar(ajustes);
        mundos = soEste is null
            ? [.. mundos.Where(m => !ajustes.MundosFora.Any(f => Arquivos.MesmoCaminho(f, m.Pasta)))]
            : [.. mundos.Where(m => Arquivos.MesmoCaminho(m.Pasta, soEste))];
        if (soEste is not null && mundos.Count == 0) throw new Falha("Não achei a pasta deste mundo.", TipoDeFalha.Configuracao);
        if (mundos.Count == 0) return [];

        Directory.CreateDirectory(destino);
        using var trava = Trava.Pegar(destino);
        var resultados = new List<Resultado>();
        foreach (var mundo in mundos)
        {
            parar.ThrowIfCancellationRequested();
            Resultado r;
            try { r = CopiarMundo(mundo, destino, motivo, minutos, sessao, progresso, parar); }
            catch (Exception e) when (e is Falha or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                resultados.Add(new(mundo, Situacao.Falhou, e.Message) { EmUso = e is Falha { Tipo: TipoDeFalha.EmUso } });
                continue;
            }
            if (ajustes.DestinoExtra != "")
                try { LevarAoExtra(mundo, destino, progresso, parar); }
                catch (Exception e) when (e is Falha or IOException or UnauthorizedAccessException) { r = r with { FalhaExtra = e.Message }; }
            resultados.Add(r);
        }
        foreach (var d in new[] { destino, ajustes.DestinoExtra }.Where(d => d != "" && Directory.Exists(d)))
            try { GravarLista(d); }   // a lista é só uma ajuda: se falhar, as cópias continuam valendo
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return resultados;
    }

    static void ExigirDisco(string pasta, TipoDeFalha tipo = TipoDeFalha.Geral)
    {
        var raiz = Path.GetPathRoot(Path.GetFullPath(pasta))!;
        if (!Directory.Exists(raiz))
            throw new Falha($"O disco {raiz} não está disponível. Se for externo, conecte-o; se for da nuvem, abra o aplicativo dela.", tipo);
    }

    Resultado CopiarMundo(Mundo mundo, string destino, Motivo motivo, double minutos, string sessao,
        IProgress<Progresso>? progresso, CancellationToken parar)
    {
        if (Mundos.Aberto(mundo.Pasta)) throw new Falha(EmUso, TipoDeFalha.EmUso);
        progresso?.Report(new(mundo.Nome, "Procurando mudanças", 0, 0));
        var antes = Inventario.De(mundo.Pasta);
        var deposito = Deposito.Criar(destino, mundo);
        LimparProvisorios(deposito.Pasta);

        // Nada mudou desde a última? Então não gasta espaço nem empurra cópias antigas
        var copias = deposito.Copias();
        var ultima = copias.FirstOrDefault(c => c.Problema == "");
        if (ultima is not null && ResumoDe(ultima) == antes.Resumo)
            return new(mundo, Situacao.Igual, "Nada mudou desde a última cópia.");

        var pular = MotivoParaPular(deposito.Pasta, copias, antes, motivo, minutos, sessao);
        if (pular is not null) return new(mundo, Situacao.Pulou, pular);

        ExigirEspaco(deposito.Pasta, antes.Total);
        var levelBom = Mundos.LevelLegivel(mundo.Pasta);
        var ficha = Mundos.LerFicha(mundo.Pasta);

        var agora = DateTime.Now;
        string final;
        while (File.Exists(final = Path.Combine(deposito.Pasta, agora.ToString(FormatoDaCopia.DataNoNome) + ".zip")))
        {
            Thread.Sleep(1100);
            agora = DateTime.Now;
        }

        // Tudo é feito com nome provisório. Só depois de conferida a cópia vira .zip
        var parcial = final + ".parcial";
        Manifesto manifesto;
        var novosDanos = 0;
        try
        {
            manifesto = GravarZip(parcial, mundo, antes, progresso, parar, danos =>
            {
                novosDanos = danos == 0 ? 0 : Math.Max(0, danos - DanosDe(ultima));
                return new Manifesto
                {
                    mundo = mundo.Nome, origem = mundo.Pasta, criado_em = DateTimeOffset.Now.ToString("o"),
                    motivo = motivo.ToString().ToLowerInvariant(),
                    suspeita = !levelBom || motivo == Motivo.Inicializacao || novosDanos > 0,
                    versao = ficha.Versao, versao_dos_dados = ficha.VersaoDosDados, danos = danos,
                };
            });
            if (Mundos.Aberto(mundo.Pasta) || Inventario.De(mundo.Pasta).Resumo != antes.Resumo) throw new Falha(EmUso, TipoDeFalha.EmUso);
            FormatoDaCopia.Conferir(parcial, progresso, parar);
            File.Move(parcial, final);
        }
        catch
        {
            Apagar(parcial);   // se sobrar, sai na próxima cópia
            throw;
        }

        // Daqui em diante a cópia já está pronta: um tropeço na arrumação não pode dizer que ela falhou
        string aviso;
        var podeLimpar = !manifesto.suspeita;
        try { aviso = ProtegerUltimaBoa(deposito, copias, manifesto, levelBom, novosDanos); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            (aviso, podeLimpar) = ("O mundo mudou de versão ou parece danificado, e não consegui fixar a última cópia boa. Não apaguei nenhuma. Fixe a que quiser manter.", false);
        }
        if (podeLimpar)
        {
            Apagar(Path.Combine(deposito.Pasta, "espera.json"));   // recomeça a contagem
            foreach (var velha in Limpeza.Escolher(deposito.Copias(), Path.GetFileName(final), ajustes.DiasGuardados)) Apagar(velha.Arquivo);
        }
        return new(mundo, Situacao.Copiou, $"Cópia conferida, {Arquivos.Tamanho(new FileInfo(final).Length)}.") { Arquivo = final, Aviso = aviso };
    }

    // Quando o mundo muda de versão ou aparece dano, a última cópia boa é fixada: a limpeza nunca a alcança
    static string ProtegerUltimaBoa(Deposito deposito, List<Copia> copias, Manifesto nova, bool levelBom, int novosDanos)
    {
        var boa = copias.FirstOrDefault(c => c.Boa);
        var anterior = boa?.Manifesto.versao_dos_dados ?? 0;
        string nota, aviso;
        if (!levelBom)
            (nota, aviso) = ("Última cópia boa antes de o mundo aparecer danificado",
                "O arquivo principal do mundo (level.dat) está danificado.");
        else if (novosDanos > 0)
            (nota, aviso) = ("Última cópia boa antes de o terreno aparecer danificado",
                $"{novosDanos} {(novosDanos == 1 ? "pedaço" : "pedaços")} do terreno (chunks) não {(novosDanos == 1 ? "pode ser lido" : "podem ser lidos")} pelo jogo.");
        else if (anterior != 0 && nova.versao_dos_dados > anterior)
            (nota, aviso) = ($"Última cópia antes de atualizar para {nova.versao}",
                $"O mundo foi atualizado de {boa!.Manifesto.versao} para {nova.versao}. A última cópia da versão anterior foi fixada.");
        else return "";
        if (boa is null) return aviso;
        if (!boa.Fixada) deposito.Fixar(boa, true);
        if (boa.Nota == "") deposito.Anotar(boa.Nome, nota);
        return nova.versao_dos_dados > anterior && levelBom && novosDanos == 0 ? aviso
            : $"{aviso} Fixei a última cópia boa, de {boa.Data:dd/MM 'às' HH:mm}, para você poder voltar a ela.";
    }

    // Um arquivo em uso (aberto no Explorador, por exemplo) fica para a próxima limpeza
    static void Apagar(string arquivo)
    {
        try { File.Delete(arquivo); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void LimparProvisorios(string pasta)
    {
        foreach (var resto in Directory.GetFiles(pasta, "*.zip.parcial")) Apagar(resto);
    }

    static string ResumoDe(Copia copia)
    {
        try
        {
            using var zip = FormatoDaCopia.Abrir(copia.Arquivo);
            return Inventario.Resumir(FormatoDaCopia.LerItens(zip).Select(i => (i.Tamanho, i.Ticks, i.Relativo)));
        }
        catch (Exception e) when (e is Falha or IOException or InvalidDataException) { return "?"; }   // não deu para ler: faz outra
    }

    // Cópias da ferramenta antiga não trazem a contagem de danos: conta agora, só quando faz falta
    static int DanosDe(Copia? copia)
    {
        if (copia is null) return 0;
        if (copia.Manifesto.danos is { } n) return n;
        try
        {
            using var zip = FormatoDaCopia.Abrir(copia.Arquivo);
            var soma = 0;
            foreach (var e in zip.Entries.Where(e => Regiao.EhRegiao(e.FullName)))
            {
                using var dados = e.Open();
                using var memoria = new MemoryStream();
                dados.CopyTo(memoria);
                soma += Regiao.ContarDanos(memoria.GetBuffer().AsSpan(0, (int)memoria.Length));
            }
            return soma;
        }
        catch (Exception e) when (e is IOException or InvalidDataException) { return 0; }
    }

    static void ExigirEspaco(string pasta, long total)
    {
        if (pasta.StartsWith(@"\\")) return;   // pasta de rede: o Windows não informa por aqui
        var livre = new DriveInfo(Path.GetPathRoot(pasta)!).AvailableFreeSpace;
        if (livre < total + Folga)
            throw new Falha($"Falta espaço na pasta das cópias: preciso de {Arquivos.Tamanho(total + Folga)} e há {Arquivos.Tamanho(livre)} livres.");
    }

    const long NaMemoria = 64L << 20;   // até este tamanho, o arquivo é lido de uma vez só

    sealed record Lido(EscritorDeZip.Pronto Pronto, string Sha256, int Danos);

    static Manifesto GravarZip(string caminho, Mundo mundo, Inventario inv, IProgress<Progresso>? progresso,
        CancellationToken parar, Func<int, Manifesto> manifestar)
    {
        using var fluxo = new FileStream(caminho, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 20);
        Manifesto manifesto;
        using (var zip = new EscritorDeZip(fluxo))
        {
            foreach (var vazia in inv.Vazias) zip.Pasta($"{mundo.Nome}/{vazia}");
            var lista = new StringBuilder();
            var danos = 0;
            long feito = 0;
            // Vários arquivos são lidos e comprimidos ao mesmo tempo, mas gravados sempre na mesma ordem.
            // Deixa um núcleo livre, para o computador não travar durante a cópia.
            var ajudantes = Math.Clamp(Environment.ProcessorCount - 1, 1, 6);
            var fila = new Queue<(string Nome, ItemDoInventario Item, Task<Lido>? Tarefa)>();
            var itens = inv.Itens.GetEnumerator();
            try
            {
                while (true)
                {
                    while (fila.Count < ajudantes && itens.MoveNext())
                    {
                        var (n, i) = itens.Current;
                        fila.Enqueue((n, i, i.Tamanho > NaMemoria ? null : Task.Run(() => LerInteiro(n, i), parar)));
                    }
                    if (!fila.TryDequeue(out var vez)) break;
                    parar.ThrowIfCancellationRequested();
                    var (nome, item, tarefa) = vez;
                    var dentro = $"{mundo.Nome}/{nome}";
                    var data = new DateTime(item.Ticks, DateTimeKind.Utc).ToLocalTime();
                    string sha;
                    if (tarefa is not null)
                    {
                        var lido = tarefa.GetAwaiter().GetResult();
                        zip.Gravar(dentro, data, lido.Pronto);
                        (sha, danos) = (lido.Sha256, danos + lido.Danos);
                    }
                    else
                    {
                        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        zip.GravarAosPoucos(dentro, data, gravar =>
                        {
                            using var origem = Arquivos.Ler(item.Caminho);
                            var bloco = new byte[1 << 20];
                            long soma = 0;
                            for (int n; (n = origem.Read(bloco)) > 0; soma += n)
                            {
                                parar.ThrowIfCancellationRequested();
                                hash.AppendData(bloco, 0, n);
                                gravar(bloco.AsMemory(0, n));
                            }
                            return soma;
                        });
                        sha = Convert.ToHexStringLower(hash.GetHashAndReset());
                    }
                    lista.Append(sha).Append('\t').Append(item.Tamanho).Append('\t').Append(item.Ticks).Append('\t').Append(nome).Append('\n');
                    progresso?.Report(new(mundo.Nome, "Copiando", feito += item.Tamanho, inv.Total));
                }
            }
            finally
            {
                // Se parou no meio, espera as leituras já começadas, para não deixar arquivos do mundo abertos
                foreach (var t in fila.Select(x => x.Tarefa).OfType<Task>())
                    try { t.Wait(CancellationToken.None); } catch (AggregateException) { }
            }
            manifesto = manifestar(danos);
            zip.Texto("arquivos.tsv", lista.ToString());
            zip.Texto("manifesto.json", JsonSerializer.Serialize(manifesto, Arquivos.Json));
        }
        fluxo.Flush(true);   // força a gravação no disco, não só na memória
        return manifesto;
    }

    // Uma leitura só do original: calcula a impressão digital, procura danos no terreno e comprime
    static Lido LerInteiro(string nome, ItemDoInventario item)
    {
        var tudo = ArrayPool<byte>.Shared.Rent((int)item.Tamanho + 1);
        try
        {
            using var origem = Arquivos.Ler(item.Caminho);
            // Tenta ler 1 byte a mais: se vier, o arquivo cresceu, e a conferência vai perceber
            var dados = tudo.AsSpan(0, origem.ReadAtLeast(tudo.AsSpan(0, (int)item.Tamanho + 1), (int)item.Tamanho + 1, throwOnEndOfStream: false));
            return new(EscritorDeZip.Comprimir(dados), Convert.ToHexStringLower(SHA256.HashData(dados)), Regiao.EhRegiao(nome) ? Regiao.ContarDanos(dados) : 0);
        }
        finally { ArrayPool<byte>.Shared.Return(tudo); }
    }

    // ---------- Regras da cópia automática ----------

    sealed record Espera(double anteriores = 0, string sessao = "", double minutos = 0, string retrato = "");

    // Decide se a cópia automática pode ser pulada. O que foi pulado não se perde:
    // os minutos e as mudanças se somam até a próxima cópia.
    string? MotivoParaPular(string pasta, List<Copia> copias, Inventario inv, Motivo motivo, double minutos, string sessao)
    {
        if (motivo == Motivo.Manual) return null;
        var boa = copias.FirstOrDefault(c => c.Boa);
        if (boa is null) return null;   // sem nenhuma cópia boa, sempre copia

        var arquivo = Path.Combine(pasta, "espera.json");
        Espera espera;
        try { espera = JsonSerializer.Deserialize<Espera>(File.ReadAllText(arquivo)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException) { espera = new(); }
        var retrato = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(inv.Resumo)));
        if (retrato == espera.retrato) return "Nada mudou desde a última sessão, que foi curta ou mudou pouco.";
        if (motivo == Motivo.Inicializacao) return null;   // pode vir de uma queda de luz: copia sempre

        // Repetir a mesma sessão (nova tentativa) atualiza os minutos em vez de somar de novo
        var anteriores = espera.anteriores + (espera.sessao != "" && espera.sessao != sessao ? espera.minutos : 0);
        var total = anteriores + minutos;
        string? texto = null;
        if (minutos >= 0 && total < ajustes.MinutosMinimos)
            texto = $"Só {Math.Floor(total):N0} min de jogo desde a última cópia (o mínimo é {ajustes.MinutosMinimos:N0}).";
        else if (ajustes.MudancaMinimaMB > 0)
        {
            var limite = (long)(ajustes.MudancaMinimaMB * (1 << 20));
            long mudou;
            try { mudou = MedirMudanca(boa.Arquivo, inv, limite); }
            catch (Exception e) when (e is Falha or IOException or InvalidDataException) { return null; }   // na dúvida, copia
            if (mudou < limite) texto = $"Só {mudou / 1048576.0:N2} MB mudaram desde a última cópia (o mínimo é {ajustes.MudancaMinimaMB:0.##}).";
        }
        if (texto is not null)
            Arquivos.GravarSeguro(arquivo, JsonSerializer.Serialize(new Espera(anteriores, sessao, Math.Max(0, minutos), retrato), Arquivos.Json));
        return texto;
    }

    /// <summary>
    /// Quantos bytes do mundo mudaram desde a cópia; para ao chegar no limite. Compara o conteúdo em
    /// blocos de 4 KB, porque o jogo regrava os arquivos por dentro sem mudar o tamanho.
    /// </summary>
    public static long MedirMudanca(string copia, Inventario inv, long limite)
    {
        using var zip = FormatoDaCopia.Abrir(copia);
        var mundo = FormatoDaCopia.LerManifesto(zip).mundo;
        var antigos = FormatoDaCopia.LerItens(zip).ToDictionary(i => i.Relativo, StringComparer.Ordinal);
        long soma = 0;
        byte[] a = new byte[4096], b = new byte[4096];
        foreach (var (nome, novo) in inv.Itens)
        {
            if (soma >= limite) return soma;
            if (!antigos.Remove(nome, out var antigo)) { soma += novo.Tamanho; continue; }   // arquivo novo
            if (antigo.Tamanho == novo.Tamanho && antigo.Ticks == novo.Ticks) continue;
            using var noZip = (zip.GetEntry($"{mundo}/{nome}") ?? throw new Falha($"Falta na cópia: {nome}")).Open();
            using var noDisco = Arquivos.Ler(novo.Caminho);
            while (soma < limite)
            {
                int x = noZip.ReadAtLeast(a, a.Length, false), y = noDisco.ReadAtLeast(b, b.Length, false);
                if (x == 0 && y == 0) break;
                if (!a.AsSpan(0, x).SequenceEqual(b.AsSpan(0, y))) soma += Math.Max(x, y);
            }
        }
        return soma + antigos.Values.Sum(i => i.Tamanho);   // arquivos apagados também contam
    }

    // ---------- Backup em nuvem ----------

    // Leva a cópia mais nova para a pasta da nuvem. Se falhar, a próxima rodada tenta de novo.
    void LevarAoExtra(Mundo mundo, string destino, IProgress<Progresso>? progresso, CancellationToken parar)
    {
        var ultima = Deposito.Criar(destino, mundo).Copias().FirstOrDefault(c => c.Problema == "");
        if (ultima is null) return;
        ExigirDisco(ajustes.DestinoExtra);
        var extra = Arquivos.CaminhoReal(ajustes.DestinoExtra);
        Directory.CreateDirectory(extra);
        var deposito = Deposito.Criar(extra, mundo);
        LimparProvisorios(deposito.Pasta);
        // Pergunta só pelo nome: abrir os arquivos faria a nuvem baixá-los de volta
        if (new[] { "", FormatoDaCopia.PastaDasFixadas }.Any(p => File.Exists(Path.Combine(deposito.Pasta, p, ultima.Nome)))) return;
        ExigirEspaco(deposito.Pasta, ultima.Tamanho);
        progresso?.Report(new(mundo.Nome, "Copiando para a pasta da nuvem", 0, 0));
        var final = Path.Combine(deposito.Pasta, ultima.Nome);
        var parcial = final + ".parcial";
        try
        {
            File.Copy(ultima.Arquivo, parcial);
            FormatoDaCopia.Conferir(parcial, progresso, parar);
            File.Move(parcial, final);
        }
        catch
        {
            Apagar(parcial);
            throw;
        }
        if (ultima.Boa)
            foreach (var velha in Limpeza.Escolher(deposito.Copias(), ultima.Nome, ajustes.DiasNoExtra)) Apagar(velha.Arquivo);
    }

    // Lista em texto, para quem abrir a pasta sem o programa
    static void GravarLista(string destino)
    {
        var texto = new StringBuilder("CÓPIAS DO MINECRAFT, da mais nova para a mais antiga\r\n")
            .Append("Cada cópia é um arquivo .zip, dentro da pasta com o nome do mundo.\r\n")
            .Append("Lista feita pelo programa a cada cópia. Para voltar a uma delas, abra o Estrato.\r\n");
        foreach (var d in Deposito.Listar(destino))
        {
            texto.Append($"\r\nMundo: {Path.GetFileName(d.Pasta)}\r\n");
            foreach (var c in d.Copias())
                texto.Append($"  {c.Data:dd/MM/yyyy 'às' HH:mm:ss}   {c.Tamanho / 1048576.0,9:N1} MB   {(c.Fixada ? FormatoDaCopia.PastaDasFixadas + "\\" : "")}{c.Nome}")
                    .Append(c.Problema != "" ? "   [COM PROBLEMA: não pôde ser lida]" : c.Manifesto.suspeita ? "   [SUSPEITA: prefira outra]" : "")
                    .Append(c.Nota != "" ? $"   ({c.Nota})" : "").Append("\r\n");
        }
        var arquivo = Path.Combine(destino, "LISTA DE COPIAS.txt");
        // Só regrava se mudou, para não reenviar à nuvem sem necessidade
        if (File.Exists(arquivo) && File.ReadAllText(arquivo) == texto.ToString()) return;
        Arquivos.GravarSeguro(arquivo, texto.ToString(), comBom: true);
    }
}

/// <summary>Impede duas cópias ou restaurações ao mesmo tempo, também com a ferramenta em PowerShell.</summary>
public static class Trava
{
    public static FileStream Pegar(string destino)
    {
        // O Windows solta a trava sozinho se o programa cair
        try { return new(Path.Combine(destino, ".backup.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw new Falha("Outra cópia ou restauração já está em andamento.", TipoDeFalha.EmUso); }
    }
}
