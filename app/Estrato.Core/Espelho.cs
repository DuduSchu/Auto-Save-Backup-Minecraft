namespace Estrato.Core;

/// <summary>
/// O backup em nuvem: mantém na pasta da nuvem um espelho das cópias da pasta principal. Só aqui se decide qual cópia vai,
/// o que fica protegido lá e o que sai. Abrir um arquivo da nuvem pode fazer o aplicativo dela baixá-lo de volta;
/// por isso, o que já se sabe pela cópia do computador não é lido de novo.
/// </summary>
public sealed class Espelho(Ajustes ajustes, TimeProvider? tempo = null)
{
    /// <summary>
    /// Leva a cópia mais nova do mundo. Antes dela vão as fixadas que a nuvem perdeu, por estar desligada na hora.
    /// Se falhar, a próxima rodada tenta de novo: o que falta é descoberto olhando as duas pastas.
    /// </summary>
    public void Levar(Mundo mundo, Deposito principal, IProgress<Progresso>? progresso = null, CancellationToken parar = default)
    {
        var agora = (tempo ?? TimeProvider.System).GetLocalNow().DateTime;
        var daqui = principal.Copias();
        if (Copia.Atual(daqui, agora) is not { } ultima) return;
        Discos.ExigirLigado(ajustes.DestinoExtra);
        var pasta = Arquivos.CaminhoReal(ajustes.DestinoExtra);
        Directory.CreateDirectory(pasta);
        Deposito.AdotarComo(pasta, principal);   // o Windows foi formatado, e o mundo voltou em outro endereço
        var extra = Deposito.Criar(pasta, mundo);
        extra.LimparProvisorios();
        // Antes de qualquer limpeza: a cópia fixada aqui é a que não pode faltar lá
        foreach (var c in daqui.Where(c => c.Fixada)) Fixar(extra, c.Nome, true);

        // Só pelos nomes, sem abrir nada. Uma cópia com data no futuro (o relógio estava errado) não impede as de hoje de irem.
        var datas = extra.Datas();
        var naNuvem = datas.Where(d => d <= agora).Select(d => (DateTime?)d).ToList();
        var (maisNova, primeira) = (naNuvem.Max(), naNuvem.Min());   // o que é de antes de a nuvem ser escolhida não vai
        var faltam = daqui.Where(c => c.Fixada && c.Legivel && c.Data > primeira && c.Data < ultima.Data).OrderBy(c => c.Data).ToList();
        if (maisNova is null || ultima.Data > maisNova) faltam.Add(ultima);   // se a pessoa excluiu a mais nova daqui, não envia uma antiga
        Exception? falha = null;
        foreach (var c in faltam.Where(c => !datas.Contains(c.Data)))
        {
            try { Enviar(c); }
            // Uma fixada que não vai (estragou, ou não cabe) não segura a mais nova. A falha é contada no fim.
            catch (Exception e) when (c != ultima && Falha.Prevista(e))
            { falha ??= new Falha($"A cópia fixada de {c.Data:dd/MM/yyyy 'às' HH:mm} não foi para a nuvem. {e.Message}"); }
        }
        if (falha is not null) throw falha;

        void Enviar(Copia c)
        {
            Discos.ExigirEspaco(extra.Pasta, c.Tamanho, "na pasta da nuvem");
            progresso?.Report(new(mundo.Nome, "Copiando para a pasta da nuvem", 0, 0));
            extra.Guardar(c.Nome, parcial => File.Copy(c.Arquivo, parcial), progresso, parar, doDisco: false);
            if (c.Fixada) Fixar(extra, c.Nome, true);
            // Na nuvem fica sempre uma por dia, mesmo se o computador guarda todas: o espaço lá costuma ser pouco
            if (c == ultima && c.Boa && principal.PodeLimpar)
                foreach (var velha in Limpeza.Escolher(Copias(principal, extra), c.Nome, ajustes.DiasNoExtra)) Arquivos.Apagar(velha.Arquivo);
        }
    }

    /// <summary>
    /// As cópias da nuvem. Conta como fixada também a que só está fixada no computador, porque a mudança de lá pode ter falhado.
    /// </summary>
    /// <param name="principal">O depósito do mesmo mundo no computador; nada se não houver.</param>
    public static List<Copia> Copias(Deposito? principal, Deposito extra)
    {
        var daqui = principal?.Copias() ?? [];
        var fixadas = daqui.Where(c => c.Fixada).Select(c => c.Nome).ToHashSet();
        return [.. extra.Copias(daqui).Select(c => fixadas.Contains(c.Nome) ? c with { Fixada = true } : c)];
    }

    /// <summary>A pessoa fixou ou soltou uma cópia: faz o mesmo na nuvem, se der. Uma que continue fixada lá só ocupa espaço.</summary>
    public static void Acompanhar(Ajustes ajustes, string mundo, string nome, bool fixar)
    {
        try { if (ajustes.DestinoExtra != "" && Deposito.Procurar(ajustes.DestinoExtra, mundo) is { } extra) Fixar(extra, nome, fixar); }
        catch (Exception e) when (Falha.Prevista(e)) { }   // na próxima cópia, as fixadas são acertadas de novo
    }

    static void Fixar(Deposito extra, string nome, bool fixar)
    {
        var arquivo = Path.Combine(extra.Pasta, fixar ? "" : FormatoDaCopia.PastaDasFixadas, nome);
        if (!File.Exists(arquivo) || FormatoDaCopia.DataDe(arquivo) is not { } data) return;
        try { extra.Fixar(new Copia { Arquivo = arquivo, Data = data, Fixada = !fixar }, fixar); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // presa pelo aplicativo da nuvem: a limpeza a respeita assim mesmo
    }
}
