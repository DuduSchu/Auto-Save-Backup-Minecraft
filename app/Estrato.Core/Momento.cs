using System.IO.Compression;
using System.Text.Json;

namespace Estrato.Core;

/// <summary>O que o jogo anotou sobre um jogador. As conquistas são nulas se não deu para ler.</summary>
public sealed record Jogador(string Id, long Ticks, long Mortes, IReadOnlySet<string>? Conquistas);

/// <summary>
/// Até onde se chegou no mundo: tempo de jogo, mortes e conquistas. Vem dos arquivos que o próprio jogo grava,
/// e por isso existe também nas cópias já feitas.
/// </summary>
public sealed class Momento(IReadOnlyList<Jogador> jogadores)
{
    public const int TicksPorSegundo = 20;

    public IReadOnlyList<Jogador> Jogadores => jogadores;
    /// <summary>As horas de quem jogou mais.</summary>
    public double Horas => jogadores.Max(j => j.Ticks) / (3600.0 * TicksPorSegundo);

    /// <summary>
    /// O que aconteceu desde o outro momento, contado por quem mais jogou nesse intervalo. Nulo se não dá para
    /// comparar: nenhum jogador em comum, ou um mundo que voltou no tempo.
    /// </summary>
    public Passagem? Desde(Momento? antes)
    {
        if (antes is null || !jogadores.Any(j => antes.Jogadores.Any(a => a.Id == j.Id))) return null;
        var pares = jogadores.Select(j => (Agora: j, Antes: antes.Jogadores.FirstOrDefault(a => a.Id == j.Id) ?? new(j.Id, 0, 0, new HashSet<string>()))).ToList();
        if (pares.Any(p => p.Agora.Ticks < p.Antes.Ticks)) return null;
        var (agora, velho) = pares.MaxBy(p => p.Agora.Ticks - p.Antes.Ticks);
        var novas = agora.Conquistas is null || velho.Conquistas is null ? [] : agora.Conquistas.Except(velho.Conquistas).ToList();
        return new(TimeSpan.FromSeconds((agora.Ticks - velho.Ticks) / (double)TicksPorSegundo), Math.Max(0, agora.Mortes - velho.Mortes), novas);
    }

    // Dois momentos são iguais se contam o mesmo. A janela também compara este texto, para saber se precisa se redesenhar.
    public override bool Equals(object? outro) => outro is Momento m && m.ToString() == ToString();
    public override int GetHashCode() => ToString().GetHashCode();
    public override string ToString() => string.Join(' ', jogadores.Select(j => $"{j.Id}:{j.Ticks}:{j.Mortes}"));

    // ---------- Leitura ----------

    static readonly string[] Raizes = ["", "players/"];   // antes e depois da mudança de pastas do Minecraft 26.1

    public static Momento? DoMundo(string pasta) => Ler(
        lugar => Directory.Exists(Path.Combine(pasta, lugar)) ? Directory.GetFiles(Path.Combine(pasta, lugar), "*.json").Select(a => Path.GetFileName(a)) : [],
        caminho => File.Exists(Path.Combine(pasta, caminho)) ? Arquivos.Ler(Path.Combine(pasta, caminho)) : null);

    public static Momento? DaCopia(ZipArchive zip, string mundo) => Ler(
        lugar => zip.Entries.Select(e => e.FullName).Where(n => n.StartsWith($"{mundo}/{lugar}", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal))
            .Select(n => n[(mundo.Length + 1 + lugar.Length)..]).Where(n => !n.Contains('/')),
        caminho => zip.GetEntry($"{mundo}/{caminho}")?.Open());

    // Só enfeita a tela: qualquer tropeço devolve nada, e nunca impede de usar o mundo ou a cópia
    static Momento? Ler(Func<string, IEnumerable<string>> listar, Func<string, Stream?> abrir)
    {
        var achados = new Dictionary<string, Jogador>();
        try
        {
            foreach (var raiz in Raizes)
                foreach (var nome in listar(raiz + "stats/").ToList())
                {
                    var (ticks, mortes) = Abrir(abrir, $"{raiz}stats/{nome}", Contagens);
                    var id = Path.GetFileNameWithoutExtension(nome);
                    if (ticks > (achados.GetValueOrDefault(id)?.Ticks ?? 0))
                        achados[id] = new(id, ticks, mortes, Abrir(abrir, $"{raiz}advancements/{nome}", Concluidas));
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return achados.Count == 0 ? null : new([.. achados.Values]);
    }

    static T? Abrir<T>(Func<string, Stream?> abrir, string caminho, Func<JsonElement, T> ler)
    {
        try
        {
            using var dados = abrir(caminho);
            if (dados is null) return default;
            using var json = JsonDocument.Parse(dados);
            return ler(json.RootElement);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or JsonException or InvalidOperationException or UnauthorizedAccessException) { return default; }
    }

    const long Absurdo = 1_000_000_000_000;   // mais de mil anos de jogo: arquivo estragado

    static (long Ticks, long Mortes) Contagens(JsonElement raiz)
    {
        if (!raiz.TryGetProperty("stats", out var s) || !s.TryGetProperty("minecraft:custom", out var c)) return default;
        long Numero(string nome) => c.TryGetProperty(nome, out var v) && v.TryGetInt64(out var n) && n is > 0 and < Absurdo ? n : 0;
        return (Math.Max(Numero("minecraft:play_time"), Numero("minecraft:play_one_minute")), Numero("minecraft:deaths"));   // o nome mudou no 1.17
    }

    // Só as conquistas do jogo original. O mesmo arquivo guarda as receitas e o começo de cada aba ("root"), que não contam uma história.
    static HashSet<string> Concluidas(JsonElement raiz)
    {
        const string Original = "minecraft:";
        var prontas = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in raiz.EnumerateObject())
            if (c.Name.StartsWith(Original, StringComparison.Ordinal) && !c.Name.StartsWith(Original + "recipes/", StringComparison.Ordinal) && !c.Name.EndsWith("/root", StringComparison.Ordinal)
                && c.Value.ValueKind == JsonValueKind.Object && c.Value.TryGetProperty("done", out var feita) && feita.ValueKind == JsonValueKind.True)
                prontas.Add(c.Name[Original.Length..]);
        return prontas;
    }
}

/// <summary>O que aconteceu no mundo entre dois momentos, em palavras.</summary>
public sealed record Passagem(TimeSpan Jogo, long Mortes, IReadOnlyList<string> Conquistas)
{
    /// <summary>Só o tempo de jogo: "42 min" ou "3 h 20 min".</summary>
    public string Tempo
    {
        get
        {
            var minutos = (long)Jogo.TotalMinutes;
            return minutos < 60 ? $"{minutos} min" : minutos % 60 == 0 ? $"{minutos / 60:N0} h" : $"{minutos / 60:N0} h {minutos % 60} min";
        }
    }

    /// <summary>Para caber em uma camada: "3 h 20 min, 2 conquistas, 1 morte", ou "42 min de jogo". Vazio se nada aconteceu.</summary>
    public string Curta => Conquistas.Count == 0 && Mortes == 0 ? Frase : string.Join(", ", Partes("", mortes: true));

    /// <summary>Para uma frase: "3 h 20 min de jogo, 2 conquistas e 1 morte".</summary>
    public string Frase => Juntar(Partes(" de jogo", mortes: true));

    /// <summary>O que se deixa para trás ao voltar: "3 h 20 min de jogo e 2 conquistas". Ninguém sente falta das mortes.</summary>
    public string Perda => Juntar(Partes(" de jogo", mortes: false));

    /// <summary>As conquistas mais marcantes, com as nossas palavras: "entrou no Nether, achou diamantes e teve mais 3 conquistas".</summary>
    public string Feitos
    {
        get
        {
            const int Maximo = 3;
            var nomes = Marcantes.Where(m => Conquistas.Contains(m.Id)).Select(m => m.Texto).Take(Maximo).ToList();
            if (nomes.Count > 0 && Conquistas.Count > nomes.Count) nomes.Add(Conquistas.Count - nomes.Count is var n and > 1 ? $"teve mais {n} conquistas" : "teve mais 1 conquista");
            return Juntar(nomes);
        }
    }

    List<string> Partes(string deJogo, bool mortes)
    {
        var partes = new List<string>();
        if (Jogo.TotalMinutes >= 1) partes.Add(Tempo + deJogo);
        if (Conquistas.Count > 0) partes.Add(Conquistas.Count == 1 ? "1 conquista" : $"{Conquistas.Count} conquistas");
        if (mortes && Mortes > 0) partes.Add(Mortes == 1 ? "1 morte" : $"{Mortes} mortes");
        return partes;
    }

    static string Juntar(List<string> partes) => partes.Count < 2 ? string.Concat(partes) : $"{string.Join(", ", partes.SkipLast(1))} e {partes[^1]}";

    // Da mais marcante para a mais comum. As que não estão aqui entram na contagem, sem nome.
    static readonly (string Id, string Texto)[] Marcantes =
    [
        ("end/kill_dragon", "derrotou o dragão"),
        ("nether/summon_wither", "invocou o Wither"),
        ("end/elytra", "conseguiu élitros"),
        ("nether/netherite_armor", "vestiu armadura de netherita"),
        ("nether/create_full_beacon", "ligou um sinalizador completo"),
        ("end/find_end_city", "achou uma cidade do End"),
        ("story/enter_the_end", "chegou ao End"),
        ("nether/create_beacon", "ligou um sinalizador"),
        ("adventure/hero_of_the_village", "defendeu uma vila"),
        ("adventure/totem_of_undying", "escapou da morte com um totem"),
        ("story/follow_ender_eye", "achou o portal do End"),
        ("nether/obtain_ancient_debris", "achou detritos ancestrais"),
        ("nether/find_bastion", "achou um bastião"),
        ("nether/find_fortress", "achou uma fortaleza do Nether"),
        ("story/enter_the_nether", "entrou no Nether"),
        ("story/shiny_gear", "vestiu armadura de diamante"),
        ("story/mine_diamond", "achou diamantes"),
        ("story/enchant_item", "encantou um item"),
        ("story/cure_zombie_villager", "curou um aldeão zumbi"),
        ("nether/get_wither_skull", "pegou um crânio do Wither"),
        ("nether/obtain_blaze_rod", "pegou uma vara de blaze"),
        ("nether/brew_potion", "preparou uma poção"),
        ("adventure/trade", "negociou com um aldeão"),
        ("husbandry/tame_an_animal", "domou um animal"),
        ("story/form_obsidian", "conseguiu obsidiana"),
        ("adventure/sleep_in_bed", "dormiu em uma cama"),
        ("story/iron_tools", "fez uma picareta de ferro"),
        ("story/smelt_iron", "fundiu ferro"),
        ("adventure/kill_a_mob", "derrotou um monstro"),
        ("story/mine_stone", "minerou pedra"),
    ];
}
