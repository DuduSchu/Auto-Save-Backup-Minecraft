using System.Text.Json;

namespace Estrato.Core;

/// <summary>Uma cópia que vai sair ou saiu na limpeza.</summary>
public sealed record Saida(string Mundo, Copia Copia, bool NaNuvem);

/// <summary>
/// Decide o que sai. Há duas regras: a da quantidade, aplicada quando uma cópia nova fica pronta,
/// e a do tempo, opcional, conferida todo dia. As fixadas nunca saem.
/// Na da quantidade, a pessoa escolhe: uma cópia por dia, ou todas as do dia até um número de cópias.
/// </summary>
public static class Limpeza
{
    /// <summary>
    /// Fica uma cópia boa por dia (a mais nova) nos últimos N dias com cópia.
    /// Dias sem jogar não contam. Cópias suspeitas não contam, para não empurrar as boas para fora.
    /// </summary>
    /// <param name="minimo">Quem guarda todas as cópias do dia: as N boas mais novas ficam, sejam de que dia forem. Isto só
    /// acrescenta à regra dos dias, nunca tira dela: um dia com muitas sessões não apaga os dias anteriores.</param>
    public static List<Copia> Escolher(IReadOnlyList<Copia> copias, string nova, int dias, int minimo = 0)
    {
        var fila = copias.Where(c => !c.Fixada).OrderByDescending(c => c.Nome, StringComparer.Ordinal).ToList();
        // Há cópia "do futuro" (o relógio mudou?): não dá para confiar na ordem, então não apaga nada
        if (fila.Count == 0 || fila[0].Nome != nova || !fila[0].Boa) return [];
        var apagar = new List<Copia>();
        var vistos = new HashSet<DateTime>();
        var boas = 0;
        foreach (var c in fila)
        {
            if (boas < minimo)   // ainda dentro do número de cópias: fica, e o dia dela conta
            {
                if (c.Boa) { boas++; vistos.Add(c.Data.Date); }
                continue;
            }
            if (vistos.Count >= dias && !vistos.Contains(c.Data.Date)) { apagar.Add(c); continue; }
            if (!c.Boa) continue;
            if (!vistos.Add(c.Data.Date)) apagar.Add(c);
        }
        return apagar;
    }

    /// <summary>
    /// O maior número de dias com cópia que algum mundo já tem nesta pasta. Quem recomeça (Windows formatado,
    /// ajustes perdidos) não pode ter cópias apagadas só porque o limite voltou ao padrão.
    /// </summary>
    public static int DiasJaGuardados(string destino) =>
        Deposito.Listar(destino).Select(d => d.Datas(comFixadas: false).Select(x => x.Date).Distinct().Count()).DefaultIfEmpty().Max();

    /// <summary>
    /// Quantas cópias tem o mundo que mais tem, se algum guarda mais de uma boa no mesmo dia; 0 se fica só uma por dia.
    /// Pelo mesmo motivo: recomeçar com "uma por dia" apagaria as outras.
    /// </summary>
    public static int CopiasJaGuardadas(string destino) =>
        Deposito.Listar(destino).Select(d => d.Copias().Where(c => c.Boa && !c.Fixada).ToList())
            .Where(boas => boas.GroupBy(c => c.Data.Date).Any(dia => dia.Count() > 1)).Select(boas => boas.Count).DefaultIfEmpty().Max();

    /// <summary>Esta pasta tem mais de uma cópia do mesmo dia? Só pelos nomes, porque na nuvem abrir faria baixar.</summary>
    public static bool VariasNoMesmoDia(string destino) =>
        Deposito.Listar(destino).Any(d => d.Datas(comFixadas: false).GroupBy(x => x.Date).Any(dia => dia.Count() > 1));

    /// <summary>As cópias com mais de N dias. A última cópia boa fica sempre, por mais antiga que seja.</summary>
    public static List<Copia> Vencidas(IReadOnlyList<Copia> copias, int dias, DateTime agora)
    {
        var ultimaBoa = copias.Where(c => c.Boa).MaxBy(c => c.Nome, StringComparer.Ordinal);
        // Sem nenhuma boa, ou com cópia "do futuro", não apaga nada
        if (dias <= 0 || ultimaBoa is null || copias.Any(c => c.Data > agora)) return [];
        // Uma cópia que não pôde ser lida pode ser só um tropeço do disco: fica para a pessoa decidir
        return [.. copias.Where(c => !c.Fixada && c.Problema == "" && c.Nome != ultimaBoa.Nome && (agora.Date - c.Data.Date).Days > dias)];
    }

    /// <summary>O que passaria a sair se os ajustes mudassem de um para o outro. Só olha, não apaga.</summary>
    public static List<Saida> Prever(Ajustes antes, Ajustes depois, DateTime agora)
    {
        var ativos = Mundos.Listar(depois).Where(m => !depois.EstaFora(m.Pasta)).Select(m => m.Pasta).ToList();
        var saidas = new List<Saida>();
        foreach (var (deposito, copias, naNuvem) in Depositos(depois))
        {
            var nova = copias.FirstOrDefault(c => !c.Fixada)?.Nome ?? "";
            var ativo = ativos.Any(p => Arquivos.MesmoCaminho(p, deposito.Origem));   // sem cópia nova, a regra da quantidade não age
            HashSet<string> Saem(Ajustes a) =>
                [.. (ativo ? (naNuvem ? Escolher(copias, nova, a.DiasNoExtra) : Escolher(copias, nova, a.DiasGuardados, a.MinimoDeCopias())) : []).Concat(Vencidas(copias, a.DiasDeIdade, agora)).Select(c => c.Arquivo)];
            var (ja, novas) = (Saem(antes), Saem(depois));
            saidas.AddRange(copias.Where(c => novas.Contains(c.Arquivo) && !ja.Contains(c.Arquivo)).Select(c => new Saida(Path.GetFileName(deposito.Pasta), c, naNuvem)));
        }
        return saidas;
    }

    /// <summary>Apaga as cópias que passaram do limite de tempo, na pasta das cópias e na da nuvem.</summary>
    public static List<Saida> ApagarVencidas(Ajustes ajustes, DateTime agora)
    {
        var saidas = new List<Saida>();
        if (ajustes.DiasDeIdade <= 0 || !Directory.Exists(ajustes.Destino)) return saidas;
        using var trava = Trava.Pegar(ajustes.Destino);
        foreach (var (deposito, copias, naNuvem) in Depositos(ajustes))
            if (deposito.PodeLimpar) foreach (var c in Vencidas(copias, ajustes.DiasDeIdade, agora))
                if (Arquivos.Apagar(c.Arquivo)) saidas.Add(new(Path.GetFileName(deposito.Pasta), c, naNuvem));
        if (saidas.Count > 0) ListaDeCopias.Atualizar(ajustes);
        return saidas;
    }

    static IEnumerable<(Deposito, List<Copia>, bool NaNuvem)> Depositos(Ajustes a)
    {
        var principais = Deposito.Listar(a.Destino);
        return principais.Select(d => (d, d.Copias(), false))
            .Concat(Deposito.Listar(a.DestinoExtra).Select(d => (d, Espelho.Copias(Deposito.Do(principais, d.Origem), d), true)));
    }
}

/// <summary>
/// Protege a limpeza por tempo de um relógio errado: se o PC pular para o futuro, todas as cópias
/// pareceriam velhas. Depois de um salto, espera um dia inteiro antes de confiar na data de novo.
/// </summary>
public sealed class RelogioDeConfianca(string arquivo)
{
    static readonly TimeSpan Salto = TimeSpan.FromDays(15), Prova = TimeSpan.FromDays(1);

    sealed record Visto(DateTime Desde, DateTime Ultima);

    public bool Confiavel(DateTime agoraUtc)
    {
        Visto? v = null;
        try { v = JsonSerializer.Deserialize<Visto>(File.ReadAllText(arquivo)); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        if (v is null || agoraUtc < v.Ultima || agoraUtc - v.Ultima > Salto) v = new(agoraUtc, agoraUtc);
        Arquivos.GravarSeguro(arquivo, JsonSerializer.Serialize(v with { Ultima = agoraUtc }));
        return agoraUtc - v.Desde >= Prova;
    }
}
