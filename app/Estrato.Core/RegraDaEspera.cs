using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Estrato.Core;

/// <summary>
/// Decide se a cópia automática de um mundo pode ser pulada: sessão curta ou mudança pequena.
/// O que foi pulado não se perde: os minutos e as mudanças se somam até a próxima cópia, no espera.json.
/// </summary>
public sealed class RegraDaEspera(Deposito deposito, Ajustes ajustes)
{
    sealed record Espera(double anteriores = 0, string sessao = "", double minutos = 0, string retrato = "");

    string Arquivo => Path.Combine(deposito.Pasta, "espera.json");

    /// <summary>Por que a cópia pode ser pulada, ou nada se ela deve ser feita.</summary>
    public string? MotivoParaPular(IReadOnlyList<Copia> copias, Inventario inv, Motivo motivo, double minutos, string sessao)
    {
        if (motivo == Motivo.Manual) return null;
        var boa = copias.FirstOrDefault(c => c.Boa);
        if (boa is null) return null;   // sem nenhuma cópia boa, sempre copia
        if (copias[0].Estragada != "") return null;   // a mais nova estragou: a próxima ocupa o lugar dela, por menor que seja a sessão

        Espera espera;
        try { espera = JsonSerializer.Deserialize<Espera>(File.ReadAllText(Arquivo)) ?? new(); }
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
            Arquivos.GravarSeguro(Arquivo, JsonSerializer.Serialize(new Espera(anteriores, sessao, Math.Max(0, minutos), retrato), Arquivos.Json));
        return texto;
    }

    /// <summary>Uma cópia boa ficou pronta: a contagem recomeça do zero.</summary>
    public void Recomecar() => Arquivos.Apagar(Arquivo);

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
}
