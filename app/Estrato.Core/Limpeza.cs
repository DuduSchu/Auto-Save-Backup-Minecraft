namespace Estrato.Core;

/// <summary>
/// Regra do que fica: uma cópia boa por dia (a mais nova) nos últimos N dias com cópia.
/// Dias sem jogar não contam. Cópias suspeitas não contam, para não empurrar as boas para fora.
/// </summary>
public static class Limpeza
{
    public static List<Copia> Escolher(IReadOnlyList<Copia> copias, string nova, int dias)
    {
        var fila = copias.Where(c => !c.Fixada).OrderByDescending(c => c.Nome, StringComparer.Ordinal).ToList();
        // Há cópia "do futuro" (o relógio mudou?): não dá para confiar na ordem, então não apaga nada
        if (fila.Count == 0 || fila[0].Nome != nova || !fila[0].Boa) return [];
        var apagar = new List<Copia>();
        var vistos = new HashSet<DateTime>();
        foreach (var c in fila)
        {
            if (vistos.Count >= dias && !vistos.Contains(c.Data.Date)) { apagar.Add(c); continue; }
            if (!c.Boa) continue;
            if (!vistos.Add(c.Data.Date)) apagar.Add(c);
        }
        return apagar;
    }
}
