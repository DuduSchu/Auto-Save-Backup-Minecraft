using System.IO.Compression;

namespace Estrato.Core;

/// <summary>
/// Percebe quando o mundo está inteiro, mas já não é o que a pessoa tinha: outro mundo entrou na mesma pasta
/// ou boa parte do terreno sumiu. Sem isso, as cópias do mundo novo empurrariam as do antigo para fora.
/// </summary>
public static class Sumico
{
    const int MinimoDeChunks = 200;       // menos que isso pode ser só limpeza de quem mexe no mundo
    const double MinimoDaParte = .10;

    /// <summary>
    /// Compara a cópia nova com a última boa e devolve qual fixar, com a nota e o aviso; nada se está tudo normal.
    /// Se a última não pode ser lida, tenta com a anterior a ela.
    /// </summary>
    /// <param name="boas">Da mais nova para a mais antiga.</param>
    /// <param name="voltou">Quando a pessoa voltou para uma cópia pela última vez.</param>
    public static (Copia Fixar, string Nota, string Aviso)? Procurar(IReadOnlyList<Copia> boas, string nova, DateTime? voltou)
    {
        foreach (var boa in boas)
            try { return Comparar(boa, nova, voltou) is var (nota, aviso) ? (boa, nota, aviso) : null; }
            catch (Exception e) when (Falha.Prevista(e) || e is InvalidDataException) { }   // tenta com a anterior
        // Não saber não é o mesmo que estar tudo bem: a limpeza não pode apagar a que talvez seja a única inteira
        return boas.Count == 0 ? null : (boas[0], "Fixada porque não pôde ser comparada com o mundo",
            "Não consegui abrir a última cópia boa para comparar com o mundo. No Estrato, use Conferir para saber se ela está inteira.");
    }

    static (string Nota, string Aviso)? Comparar(Copia boa, string nova, DateTime? voltou)
    {
        using (ZipArchive antes = FormatoDaCopia.Abrir(boa.Arquivo), agora = FormatoDaCopia.Abrir(nova))
            if (Semente(antes, boa.Manifesto.mundo) is { } a && Semente(agora, FormatoDaCopia.LerManifesto(agora).mundo) is { } b && a != b)
                return ("Última cópia do mundo que ficava nesta pasta", "Esta pasta agora tem outro mundo, com outra semente.");

        if (voltou > boa.Data) return null;   // depois de voltar para uma cópia antiga, é normal haver menos terreno
        int havia = 0, sumiram = 0;
        foreach (var d in Enum.GetValues<Dimensao>())
        {
            var velho = Mapa.DaCopia(boa.Arquivo, d);
            havia += velho.Chunks;
            sumiram += Mapa.Sumidos(Mapa.DaCopia(nova, d), velho);
        }
        return sumiram < MinimoDeChunks || sumiram < havia * MinimoDaParte ? null
            : ("Última cópia boa antes de o terreno encolher", $"O terreno encolheu: dos {havia:N0} chunks que existiam na última cópia, {sumiram:N0} sumiram.");
    }

    // A semente muda de lugar conforme a versão: level.dat até o 1.21, arquivo próprio a partir do 26.1
    static long? Semente(ZipArchive zip, string mundo) =>
        Ler(zip, $"{mundo}/data/minecraft/world_gen_settings.dat") is { } novo ? Numero(Grupo(novo, "data") ?? novo, "seed")
        : Ler(zip, $"{mundo}/level.dat") is { } level && Grupo(level, "Data") is { } dados ? Numero(Grupo(dados, "WorldGenSettings") ?? [], "seed") ?? Numero(dados, "RandomSeed")
        : null;

    static Dictionary<string, object>? Ler(ZipArchive zip, string nome)
    {
        if (zip.GetEntry(nome) is not { } item) return null;
        try { using var dados = item.Open(); return Nbt.Ler(dados); }
        catch (InvalidDataException) { return null; }
    }

    static Dictionary<string, object>? Grupo(Dictionary<string, object> pai, string nome) => pai.GetValueOrDefault(nome) as Dictionary<string, object>;
    static long? Numero(Dictionary<string, object> pai, string nome) => pai.GetValueOrDefault(nome) as long?;
}
