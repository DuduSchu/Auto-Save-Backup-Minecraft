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
    public List<Copia> Sairam { get; init; } = [];  // cópias antigas que passaram do limite de dias
    public string FalhaExtra { get; init; } = "";  // a cópia principal está boa, a da nuvem não
}

/// <summary>Faz as cópias. O mundo original só é lido, nunca alterado.</summary>
public sealed class Protecao(Ajustes ajustes)
{
    const string EmUso = "O mundo está aberto ou sendo gravado. Feche o jogo e tente de novo.";

    /// <summary>Copia os mundos que mudaram. Um mundo com problema não impede a cópia dos outros.</summary>
    public List<Resultado> Copiar(Motivo motivo, double minutos = -1, string sessao = "", string? soEste = null,
        IProgress<Progresso>? progresso = null, CancellationToken parar = default)
    {
        ajustes.Validar();
        Discos.ExigirLigado(ajustes.Destino, TipoDeFalha.Configuracao);
        var destino = Arquivos.CaminhoReal(ajustes.Destino);
        var mundos = Mundos.Listar(ajustes);
        mundos = soEste is null
            ? [.. mundos.Where(m => !ajustes.EstaFora(m.Pasta))]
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
            catch (Exception e) when (Falha.Prevista(e) || e is InvalidDataException)
            {
                resultados.Add(new(mundo, Situacao.Falhou, e.Message) { EmUso = e is Falha { Tipo: TipoDeFalha.EmUso } });
                continue;
            }
            if (ajustes.DestinoExtra != "")
                try { LevarAoExtra(mundo, destino, progresso, parar); }
                catch (Exception e) when (Falha.Prevista(e)) { r = r with { FalhaExtra = e.Message }; }
            resultados.Add(r);
        }
        ListaDeCopias.Atualizar(ajustes);
        return resultados;
    }

    Resultado CopiarMundo(Mundo mundo, string destino, Motivo motivo, double minutos, string sessao,
        IProgress<Progresso>? progresso, CancellationToken parar)
    {
        if (Mundos.Aberto(mundo.Pasta)) throw new Falha(EmUso, TipoDeFalha.EmUso);
        progresso?.Report(new(mundo.Nome, "Procurando mudanças", 0, 0));
        var antes = Inventario.De(mundo.Pasta);
        var deposito = Deposito.Criar(destino, mundo);
        deposito.LimparProvisorios();

        // Nada mudou desde a última? Então não gasta espaço nem empurra cópias antigas. Uma estragada não vale como última.
        var copias = deposito.Copias();
        var ultima = copias.FirstOrDefault(c => c.Problema == "" && c.Estragada == "");
        if (ultima is not null && ResumoDe(ultima) == antes.Resumo)
            return new(mundo, Situacao.Igual, "Nada mudou desde a última cópia.");

        // Com o arquivo principal danificado, nenhuma sessão é curta demais para avisar
        var levelBom = Mundos.LevelLegivel(mundo.Pasta);
        var espera = new RegraDaEspera(deposito, ajustes);
        var pular = levelBom ? espera.MotivoParaPular(copias, antes, motivo, minutos, sessao) : null;
        if (pular is not null) return new(mundo, Situacao.Pulou, pular);

        Discos.ExigirEspaco(deposito.Pasta, antes.Total, "na pasta das cópias");
        var ficha = Mundos.LerFicha(mundo.Pasta);

        var agora = DateTime.Now;
        string final;
        while (File.Exists(final = Path.Combine(deposito.Pasta, agora.ToString(FormatoDaCopia.DataNoNome) + ".zip")))
        {
            Thread.Sleep(1100);
            agora = DateTime.Now;
        }

        var novosDanos = 0;
        var manifesto = deposito.Guardar(Path.GetFileName(final), parcial =>
        {
            FormatoDaCopia.Gravar(parcial, mundo, antes, progresso, parar, danos =>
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
            // O jogo mexeu no mundo durante a cópia? Então ela mistura dois momentos e não serve
            if (Mundos.Aberto(mundo.Pasta) || Inventario.De(mundo.Pasta).Resumo != antes.Resumo) throw new Falha(EmUso, TipoDeFalha.EmUso);
        }, progresso, parar);

        // Daqui em diante a cópia já está pronta: um tropeço na arrumação não pode dizer que ela falhou
        string aviso;
        var podeLimpar = !manifesto.suspeita;
        var sairam = new List<Copia>();
        try { aviso = ProtegerUltimaBoa(deposito, copias, manifesto, final, levelBom, novosDanos); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            (aviso, podeLimpar) = ("O mundo mudou de versão, encolheu ou parece danificado, e não consegui fixar a última cópia boa. Não apaguei nenhuma. Fixe a que quiser manter.", false);
        }
        if (podeLimpar)
        {
            espera.Recomecar();
            foreach (var velha in Limpeza.Escolher(deposito.Copias(), Path.GetFileName(final), ajustes.DiasGuardados))
                if (Arquivos.Apagar(velha.Arquivo) && velha.Data.Date != agora.Date) sairam.Add(velha);   // a do mesmo dia foi só substituída
        }
        var historia = ficha.Momento?.Desde(copias.FirstOrDefault(c => c.Momento is not null)?.Momento)?.Frase ?? "";
        return new(mundo, Situacao.Copiou, $"Cópia conferida, {Arquivos.Tamanho(new FileInfo(final).Length)}.{(historia == "" ? "" : $" Desde a anterior: {historia}.")}") { Arquivo = final, Aviso = aviso, Sairam = sairam };
    }

    // Quando o mundo muda de versão, encolhe ou aparece dano, a última cópia boa é fixada: a limpeza nunca a alcança
    static string ProtegerUltimaBoa(Deposito deposito, List<Copia> copias, Manifesto nova, string arquivo, bool levelBom, int novosDanos)
    {
        var boa = copias.FirstOrDefault(c => c.Boa);
        var anterior = boa?.Manifesto.versao_dos_dados ?? 0;
        string nota, aviso;
        var soVersao = false;
        if (!levelBom)
            (nota, aviso) = ("Última cópia boa antes de o mundo aparecer danificado",
                "O arquivo principal do mundo (level.dat) está danificado.");
        else if (novosDanos > 0)
            (nota, aviso) = ("Última cópia boa antes de o terreno aparecer danificado",
                $"{novosDanos} {(novosDanos == 1 ? "pedaço" : "pedaços")} do terreno (chunks) não {(novosDanos == 1 ? "pode ser lido" : "podem ser lidos")} pelo jogo.");
        else if (Sumico.Procurar([.. copias.Where(c => c.Boa)], arquivo, deposito.Voltou()) is { } sumico) (boa, nota, aviso) = sumico;
        else if (anterior != 0 && nova.versao_dos_dados > anterior)
            (nota, aviso, soVersao) = ($"Última cópia antes de atualizar para {nova.versao}",
                $"O mundo foi atualizado de {boa!.Manifesto.versao} para {nova.versao}. A última cópia da versão anterior foi fixada.", true);
        else return "";
        if (boa is null) return aviso;
        if (!boa.Fixada) deposito.Fixar(boa, true);
        if (boa.Nota == "") deposito.Anotar(boa.Nome, nota);
        return soVersao ? aviso
            : $"{aviso} Fixei a cópia de {boa.Data:dd/MM 'às' HH:mm}, para você poder voltar a ela.";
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

    // ---------- Backup em nuvem ----------

    // Leva a cópia mais nova para a pasta da nuvem. Se falhar, a próxima rodada tenta de novo.
    void LevarAoExtra(Mundo mundo, string destino, IProgress<Progresso>? progresso, CancellationToken parar)
    {
        var principal = Deposito.Criar(destino, mundo);
        var ultima = principal.Copias().FirstOrDefault(c => c.Problema == "" && c.Estragada == "");
        if (ultima is null) return;
        Discos.ExigirLigado(ajustes.DestinoExtra);
        var extra = Arquivos.CaminhoReal(ajustes.DestinoExtra);
        Directory.CreateDirectory(extra);
        Deposito.AdotarComo(extra, principal);   // o Windows foi formatado, e o mundo voltou em outro endereço
        var deposito = Deposito.Criar(extra, mundo);
        deposito.LimparProvisorios();
        // Pergunta só pelo nome: abrir os arquivos faria a nuvem baixá-los de volta
        if (new[] { "", FormatoDaCopia.PastaDasFixadas }.Any(p => File.Exists(Path.Combine(deposito.Pasta, p, ultima.Nome)))) return;
        // A nuvem já tem uma mais nova (a pessoa excluiu a daqui): não envia uma antiga
        if (Directory.GetFiles(deposito.Pasta, "*.zip").Any(a => FormatoDaCopia.DataDe(a) > ultima.Data)) return;
        Discos.ExigirEspaco(deposito.Pasta, ultima.Tamanho, "na pasta das cópias");
        progresso?.Report(new(mundo.Nome, "Copiando para a pasta da nuvem", 0, 0));
        deposito.Guardar(ultima.Nome, parcial => File.Copy(ultima.Arquivo, parcial), progresso, parar, doDisco: false);
        if (ultima.Boa)
            foreach (var velha in Limpeza.Escolher(deposito.Copias(), ultima.Nome, ajustes.DiasNoExtra)) Arquivos.Apagar(velha.Arquivo);
    }
}
