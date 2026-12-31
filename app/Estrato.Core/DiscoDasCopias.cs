namespace Estrato.Core;

/// <summary>Um disco ligado agora. Raiz = "E:\"; Série = o número que o Windows deu ao disco ao formatar, e que não muda com a letra.</summary>
public sealed record Volume(string Raiz, string Serie);

/// <summary>
/// Onde está o disco das cópias. NoLugar = nada a fazer. Mudou = está em outra letra. Fora = não está ligado.
/// Outro = na letra dele há um disco diferente, sem cópias.
/// </summary>
public enum Paradeiro { NoLugar, Mudou, Fora, Outro }

/// <summary>
/// Reconhece o disco das cópias quando ele volta com outra letra. Guarda o número de série do disco em que cada pasta
/// de cópias está. Só troca de endereço com certeza: a pasta de antes não tem cópias, e um único disco ligado tem
/// o mesmo número de série e, na mesma pasta, cópias.
/// </summary>
/// <param name="volumes">Os discos ligados agora. Trocado nos testes.</param>
public sealed class DiscoDasCopias(string arquivo, Func<IReadOnlyList<Volume>>? volumes = null)
{
    sealed record Conhecido(string Pasta, string Raiz, string Serie);

    readonly Ficha<List<Conhecido>> _ficha = new(arquivo);
    readonly Func<IReadOnlyList<Volume>> _volumes = volumes ?? Discos.Volumes;

    /// <summary>Onde está agora o disco desta pasta. A pasta nova só vem quando ele mudou de letra. Só olha e, na primeira vez, guarda qual é o disco.</summary>
    public (Paradeiro Paradeiro, string Pasta) Procurar(string pasta)
    {
        var (leitura, conhecidos) = Ler();
        if (leitura == Resposta.SemResposta) return (Paradeiro.NoLugar, pasta);   // sem saber qual era o disco, não troca nada
        var ligados = _volumes();
        var conhecido = conhecidos.FirstOrDefault(c => Arquivos.MesmoCaminho(c.Pasta, pasta));
        var aqui = Em(ligados, pasta);

        if (aqui is not null && aqui.Serie == conhecido?.Serie) return (Paradeiro.NoLugar, pasta);
        // Dois discos de cópias podem ter trocado de letra entre si: o que está aqui é o da outra pasta, e não um disco novo
        var trocado = aqui is not null && conhecido is not null
            && conhecidos.Any(c => c != conhecido && c.Serie == aqui.Serie && Arquivos.MesmoCaminho(Na(aqui, c), pasta));
        if (!trocado && TemCopias(pasta))
        {
            if (aqui is not null) Guardar(conhecidos.Where(c => c != conhecido).Append(new(pasta, aqui.Raiz, aqui.Serie)));   // disco novo para o Estrato, já em uso
            return (Paradeiro.NoLugar, pasta);
        }
        if (conhecido is null) return (Paradeiro.NoLugar, pasta);

        var achadas = ligados.Where(v => v.Serie == conhecido.Serie).Select(v => Na(v, conhecido)).Where(TemCopias).ToList();
        if (achadas.Count == 1) return (Paradeiro.Mudou, achadas[0]);   // dois iguais (um disco clonado): não dá para saber qual é
        return (aqui is null ? Paradeiro.Fora : Paradeiro.Outro, pasta);
    }

    /// <summary>
    /// Guarda os endereços novos e esquece as pastas que não são mais usadas: se a pessoa escolher uma delas de novo,
    /// vale a escolha dela, e não o disco que esteve ali antes.
    /// </summary>
    public void Acompanhar(IReadOnlyList<(string De, string Para)> mudaram, IEnumerable<string> emUso)
    {
        var (leitura, antes) = Ler();
        if (leitura != Resposta.Lida) return;
        var ligados = _volumes();
        var depois = antes.Select(c => mudaram.FirstOrDefault(m => Arquivos.MesmoCaminho(m.De, c.Pasta)).Para is { } para && Em(ligados, para) is { } v ? new Conhecido(para, v.Raiz, v.Serie) : c)
            .Where(c => emUso.Any(p => Arquivos.MesmoCaminho(p, c.Pasta))).ToList();
        if (!depois.SequenceEqual(antes)) Guardar(depois);
    }

    /// <summary>Já guardou qual é o disco de cada uma destas pastas?</summary>
    public bool Conhece(IEnumerable<string> pastas)
    {
        var conhecidos = Ler().Item2;
        return pastas.All(p => conhecidos.Any(c => Arquivos.MesmoCaminho(c.Pasta, p)));
    }

    (Resposta, List<Conhecido>) Ler()
    {
        var (leitura, lidos) = _ficha.Ler();
        return (leitura, [.. (lidos ?? []).Where(c => c is { Pasta: not null, Raiz: not null, Serie: not null })]);
    }

    void Guardar(IEnumerable<Conhecido> todos) => _ficha.Mudar([], _ => [.. todos]);

    static Volume? Em(IEnumerable<Volume> ligados, string pasta) => ligados.FirstOrDefault(v => Arquivos.Dentro(pasta, v.Raiz));

    // A mesma pasta de cópias, neste disco. As cópias podem ficar direto na raiz dele.
    static string Na(Volume v, Conhecido c) => Path.GetRelativePath(c.Raiz, c.Pasta) is var resto and not "." ? Path.Combine(v.Raiz, resto) : v.Raiz;

    static bool TemCopias(string pasta) => Deposito.Listar(pasta).Any(d => d.TemCopias);
}
