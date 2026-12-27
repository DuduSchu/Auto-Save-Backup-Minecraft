using System.Text.Json;

namespace Estrato.Core;

/// <summary>
/// Devolve um mundo a partir da cópia. O mundo atual nunca é apagado: vai para "restauracao_de_saves",
/// ao lado da pasta de saves. Uma anotação no disco permite desfazer a troca depois de uma queda de luz.
/// </summary>
public sealed class Restauracao(Func<bool> jogoAberto)
{
    public const string PastaDeTrabalho = "restauracao_de_saves";
    const string Diario = "em_andamento.json";          // mesmo nome e formato da ferramenta em PowerShell
    const string DiarioDoRetorno = "retorno_em_andamento.json";
    const string DataLonga = "yyyy-MM-dd_HH-mm-ss-fff";
    const string Preparando = "preparando_";

    sealed record Troca(string mundo, string guardado, string preparo);

    // Fica fora de "saves" para o jogo não mostrar o mundo guardado como outro mundo
    static string Trabalho(string saves) => Path.Combine(Path.GetDirectoryName(saves.TrimEnd('\\', '/'))!, PastaDeTrabalho);

    void ExigirFechado(string mundo)
    {
        if (jogoAberto() || Mundos.Aberto(mundo)) throw new Falha("O Minecraft está aberto. Feche o jogo e tente de novo.", TipoDeFalha.EmUso);
    }

    /// <summary>Troca o mundo atual pela cópia. Devolve onde o mundo atual ficou guardado, ou nada se ele não existia.</summary>
    public string? Restaurar(string arquivo, Ajustes ajustes, IProgress<Progresso>? progresso = null, CancellationToken parar = default)
    {
        var m = FormatoDaCopia.LerManifesto(arquivo);
        var lugar = Localizar(arquivo, m, ajustes);
        var mundo = lugar.Mundo;
        ExigirFechado(mundo);
        using var trava = Trava.Pegar(Deposito.DestinoDe(arquivo));
        ExigirLugarLivre();
        var trabalho = Trabalho(Path.GetDirectoryName(mundo)!);
        Directory.CreateDirectory(trabalho);
        Desfazer(trabalho);

        var marca = DateTime.Now.ToString(DataLonga);
        var preparo = Path.Combine(trabalho, Preparando + marca);
        var guardado = Path.Combine(trabalho, $"{Path.GetFileName(mundo)}_antes_{marca}");
        var terminou = false;
        try
        {
            // 1. Prepara e confere tudo à parte; o mundo atual ainda não foi tocado
            ExigirEspaco(trabalho, arquivo);
            Directory.CreateDirectory(preparo);
            FormatoDaCopia.Conferir(arquivo, progresso, parar, preparo);
            // 2. Confere de novo, porque o jogo pode ter sido aberto nesse meio-tempo
            ExigirFechado(mundo);
            parar.ThrowIfCancellationRequested();
            if (lugar.CriarPasta) Directory.CreateDirectory(lugar.Saves);
            if (lugar.Realocado)
            {
                ExigirLugarLivre();
                // Adota antes de mover: se faltar luz entre os dois, o mundo só continua fora do jogo, pronto para voltar.
                // Na ordem contrária, a cópia seguinte criaria uma segunda pasta para o mesmo mundo.
                DonoDaCopia(arquivo, m)?.Adotar(mundo);
            }
            // 3. Anota a troca antes de começar
            Arquivos.GravarSeguro(Path.Combine(trabalho, Diario), JsonSerializer.Serialize(new Troca(mundo, guardado, preparo), Arquivos.Json));
            // 4. Troca: guarda o mundo atual e coloca a cópia no lugar
            var havia = Directory.Exists(mundo);
            if (havia) Mover(mundo, guardado);
            Mover(preparo, mundo);
            terminou = true;
            try { File.Delete(Path.Combine(trabalho, Diario)); } catch (IOException) { }   // a próxima execução limpa
            try { Deposito.Procurar(ajustes.Destino, mundo)?.AnotarVolta(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // o mundo já voltou; sem a anotação, só pode sobrar um aviso
            return havia ? guardado : null;
        }
        finally
        {
            if (!terminou)
            {
                Desfazer(trabalho);
                if (Directory.Exists(preparo)) Directory.Delete(preparo, true);   // veio da cópia, que continua intacta
            }
        }

        // Fora do endereço de origem, o que estiver no lugar é outro mundo: nunca troca um pelo outro
        void ExigirLugarLivre()
        {
            if (Reencontro.Ocupado(lugar, Deposito.DestinoDe(arquivo)))
                throw new Falha($"Já existe outro mundo com o nome {Path.GetFileName(mundo)} aqui, e ele não será trocado. Use Abrir como outro mundo.");
        }
    }

    /// <summary>A pasta de mundos onde um mundo separado, feito desta cópia, é criado.</summary>
    public static string PastaDosMundos(string arquivo, Ajustes ajustes) =>
        Localizar(arquivo, FormatoDaCopia.LerManifesto(arquivo), ajustes, deOutraConta: true).Saves;

    public const int MaximoDoNome = 100;

    /// <summary>
    /// Nomes que um mundo novo não pode usar: os que já estão na pasta de saves e os de mundos que saíram do jogo
    /// mas ainda têm cópias. Sem isso, as cópias do mundo novo se misturariam às do antigo e as apagariam com o tempo.
    /// </summary>
    public static HashSet<string> NomesUsados(string saves, Ajustes ajustes)
    {
        var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(saves)) usados.UnionWith(Directory.EnumerateFileSystemEntries(saves).Select(p => Path.GetFileName(p)));
        foreach (var destino in ajustes.Destinos())
            foreach (var d in Deposito.Listar(destino))
                if (Path.GetDirectoryName(d.Origem) is { } pasta && Arquivos.MesmoCaminho(pasta, saves)
                    && Directory.EnumerateFiles(d.Pasta, "*.zip", SearchOption.AllDirectories).Any()) usados.Add(Path.GetFileName(d.Origem));
        return usados;
    }

    /// <summary>Um nome livre com a data da cópia, para quem não quiser inventar outro.</summary>
    public static string SugerirNome(string mundo, DateTime data, ISet<string> usados)
    {
        var fim = $" (cópia de {data:yyyy-MM-dd HH-mm})";
        var inicio = mundo.Length + fim.Length + 4 > MaximoDoNome ? mundo[..(MaximoDoNome - fim.Length - 4)] : mundo;
        var nome = inicio + fim;
        for (var n = 2; usados.Contains(nome); n++) nome = $"{inicio}{fim} {n}";
        return nome;
    }

    /// <summary>Por que este nome não serve, ou nada se estiver tudo certo.</summary>
    public static string? ProblemaNoNome(string nome, ISet<string> usados) =>
        nome == "" ? "Digite um nome para o mundo."
        : nome.Length > MaximoDoNome ? $"O nome pode ter até {MaximoDoNome} caracteres."
        : nome.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0 ? "O Windows não aceita estes caracteres no nome: \\ / : * ? \" < > |"
        : nome.EndsWith('.') ? "O nome não pode terminar com ponto."
        : !FormatoDaCopia.NomeAceito(nome) ? "O Windows não aceita este nome. Escolha outro."
        : usados.Contains(nome) ? "Já existe um mundo, ou cópias de um mundo, com este nome. Escolha outro."
        : null;

    /// <summary>
    /// Extrai a cópia como outro mundo, sem tocar no atual. O nome vale para a pasta e para o título na lista do jogo.
    /// </summary>
    public static string AbrirComoNovo(string arquivo, string nome, Ajustes ajustes, IProgress<Progresso>? progresso = null, CancellationToken parar = default)
    {
        var saves = PastaDosMundos(arquivo, ajustes);
        nome = nome.Trim();
        void ExigirNomeLivre() { if (ProblemaNoNome(nome, NomesUsados(saves, ajustes)) is { } p) throw new Falha(p); }
        ExigirNomeLivre();
        var trabalho = Trabalho(saves);
        var preparo = Path.Combine(trabalho, Preparando + DateTime.Now.ToString(DataLonga));
        try
        {
            Directory.CreateDirectory(preparo);
            ExigirEspaco(trabalho, arquivo);
            FormatoDaCopia.Conferir(arquivo, progresso, parar, preparo);
            Mundos.MudarTitulo(preparo, nome);
            ExigirNomeLivre();   // outro mundo pode ter aparecido durante a extração
            Directory.CreateDirectory(saves);   // em um Windows recém-formatado, a do launcher oficial pode faltar
            Mover(preparo, Path.Combine(saves, nome));
            return nome;
        }
        finally { if (Directory.Exists(preparo)) Directory.Delete(preparo, true); }
    }

    /// <summary>O mundo que a última restauração tirou do lugar, se ainda estiver guardado.</summary>
    public static (string Pasta, DateTime Quando)? UltimoGuardado(string mundo)
    {
        if (Path.GetDirectoryName(mundo.TrimEnd('\\', '/')) is not { Length: > 0 } saves || Path.GetDirectoryName(saves.TrimEnd('\\', '/')) is null) return null;
        var trabalho = Trabalho(saves);
        if (!Directory.Exists(trabalho)) return null;
        var prefixo = Path.GetFileName(mundo) + "_antes_";
        return Directory.GetDirectories(trabalho).Select(p => (Pasta: p, Nome: Path.GetFileName(p)))
            .Where(p => p.Nome.StartsWith(prefixo, StringComparison.OrdinalIgnoreCase))
            .Select(p => DateTime.TryParseExact(p.Nome[prefixo.Length..], DataLonga, null, System.Globalization.DateTimeStyles.None, out var d)
                ? ((string, DateTime)?)(p.Pasta, d) : null)
            .Where(p => p is not null).OrderByDescending(p => p!.Value.Item2).FirstOrDefault();
    }

    /// <summary>Desfaz a restauração: o mundo guardado volta e o atual fica guardado no lugar dele.</summary>
    public void Voltar(string mundo, string guardado)
    {
        ExigirFechado(mundo);
        var trabalho = Trabalho(Path.GetDirectoryName(mundo)!);
        Desfazer(trabalho);
        var atual = Path.Combine(trabalho, $"{Path.GetFileName(mundo)}_antes_{DateTime.Now.ToString(DataLonga)}");
        var anotacao = Path.Combine(trabalho, DiarioDoRetorno);
        Arquivos.GravarSeguro(anotacao, JsonSerializer.Serialize(new Troca(mundo, atual, ""), Arquivos.Json));
        try
        {
            if (Directory.Exists(mundo)) Mover(mundo, atual);
            Mover(guardado, mundo);
        }
        finally { Desfazer(trabalho); }   // se parou no meio, recoloca o mundo atual; se deu certo, só limpa a anotação
    }

    /// <summary>Se uma troca parou no meio (queda de luz), recoloca o mundo. Responde quais voltaram.</summary>
    public static List<string> DesfazerPendencias(Ajustes ajustes)
    {
        var devolvidos = new List<string>();
        foreach (var saves in Saves(ajustes))
            if (Desfazer(Trabalho(saves)) is { } nome) devolvidos.Add(nome);
        return devolvidos;
    }

    static IEnumerable<string> Saves(Ajustes ajustes) => ajustes.PastasDeMundos(todas: true).Select(s => Arquivos.CaminhoReal(s)).Distinct();

    /// <summary>
    /// Tira as extrações que uma queda de luz deixou pela metade: vieram de uma cópia, que continua intacta.
    /// Só as do próprio programa, pelo nome e pela data, e com mais de um dia, porque nenhuma extração demora tanto.
    /// </summary>
    public static void LimparPreparos(Ajustes ajustes)
    {
        foreach (var pasta in Saves(ajustes).Select(Trabalho).Where(Directory.Exists).SelectMany(t => Directory.GetDirectories(t, Preparando + "*")))
            if (DateTime.TryParseExact(Path.GetFileName(pasta)[Preparando.Length..], DataLonga, null, System.Globalization.DateTimeStyles.None, out var d) && (DateTime.Now - d).TotalDays > 1)
                try { Directory.Delete(pasta, true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // fica para a próxima vez
    }

    static string? Desfazer(string trabalho)
    {
        string? devolvido = null;
        foreach (var nome in new[] { Diario, DiarioDoRetorno })
        {
            var anotacao = Path.Combine(trabalho, nome);
            if (!File.Exists(anotacao)) continue;
            Troca t;
            try { t = JsonSerializer.Deserialize<Troca>(File.ReadAllText(anotacao))!; }
            catch (JsonException) { t = new("", "", ""); }
            // Só os nomes valem; as pastas têm de estar aqui dentro
            var guardado = Path.Combine(trabalho, Path.GetFileName(t.guardado));
            var preparo = Path.Combine(trabalho, Path.GetFileName(t.preparo));
            if (!Path.IsPathRooted(t.mundo) || Path.GetFileName(t.guardado) == "" || (nome == Diario && !Path.GetFileName(preparo).StartsWith(Preparando)))
                throw new Falha($"Uma restauração anterior parou no meio e a anotação está ilegível. Nada foi alterado. Confira os mundos guardados em {trabalho}.");
            if (!Directory.Exists(t.mundo) && Directory.Exists(guardado)) { Mover(guardado, t.mundo); devolvido = Path.GetFileName(t.mundo); }
            if (nome == Diario && Directory.Exists(preparo)) Directory.Delete(preparo, true);
            File.Delete(anotacao);
        }
        return devolvido;
    }

    // Só aceita gravar dentro de uma pasta de mundos conhecida. Vale também para fontes desligadas.
    // Quem sabe o endereço é o depósito, que acompanha o mundo quando ele muda de lugar. Se a cópia veio de outro
    // mundo e alguém a colocou nesta pasta, vale o endereço gravado nela.
    internal static Reencontro.Lugar Localizar(string arquivo, Manifesto m, Ajustes ajustes, bool deOutraConta = false)
    {
        var lugar = Reencontro.Localizar(DonoDaCopia(arquivo, m)?.Origem ?? m.origem, ajustes, deOutraConta);
        if (!Arquivos.MesmoCaminho(Arquivos.CaminhoReal(lugar.Mundo), lugar.Mundo))
            throw new Falha($"A pasta do mundo agora é um atalho para outro lugar e não será trocada: {lugar.Mundo}");
        return lugar;
    }

    static Deposito? DonoDaCopia(string arquivo, Manifesto m) =>
        Deposito.DoArquivo(arquivo) is { } d && d.Antigas.Append(d.Origem).Any(o => Arquivos.MesmoCaminho(o, m.origem)) ? d : null;

    static void ExigirEspaco(string pasta, string arquivo)
    {
        using var zip = FormatoDaCopia.Abrir(arquivo);
        Discos.ExigirEspaco(pasta, FormatoDaCopia.LerItens(zip).Sum(i => i.Tamanho), "no disco do jogo");
    }

    // Move no mesmo disco, sem nunca sobrescrever. O antivírus pode segurar a pasta por instantes.
    static void Mover(string de, string para)
    {
        for (var tentativa = 1; ; tentativa++)
            try { Directory.Move(de, para); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && tentativa < 6) { Thread.Sleep(300); }
    }
}
