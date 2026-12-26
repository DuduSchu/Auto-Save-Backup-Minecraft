using System.Text;
using System.Text.Json;

namespace Estrato.Core;

/// <summary>Um mundo encontrado nas pastas do jogo.</summary>
public sealed record Mundo(string Nome, string Pasta, string Fonte);

/// <summary>O que dá para contar sobre um mundo sem abrir o jogo.</summary>
public sealed record FichaDoMundo
{
    public string Titulo { get; init; } = "";
    public string Versao { get; init; } = "";
    public long VersaoDosDados { get; init; }
    public string Modo { get; init; } = "";
    public bool Hardcore { get; init; }
    public long? Dia { get; init; }
    public DateTime? UltimaVez { get; init; }
    public double? HorasJogadas { get; init; }
}

public static class Mundos
{
    /// <summary>Lista os mundos: pastas com level.dat (ou level.dat_old) dentro das fontes ativas.</summary>
    public static List<Mundo> Listar(Ajustes ajustes)
    {
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mundos = new List<Mundo>();
        foreach (var fonte in ajustes.Fontes.Where(f => f.Ativa))
            foreach (var saves in Arquivos.Expandir(fonte.Caminho))
                foreach (var pasta in Directory.GetDirectories(saves))
                {
                    if (!File.Exists(Path.Combine(pasta, "level.dat")) && !File.Exists(Path.Combine(pasta, "level.dat_old"))) continue;
                    var real = Arquivos.CaminhoReal(pasta);   // o mesmo mundo por dois caminhos entra uma vez só
                    if (vistos.Add(real)) mundos.Add(new Mundo(Path.GetFileName(pasta), real, fonte.Nome));
                }
        return mundos;
    }

    /// <summary>
    /// O Minecraft Java trava o session.lock enquanto o mundo está aberto.
    /// Versões antigas (como a 1.7.10) não travam, então "falso" não é garantia.
    /// </summary>
    public static bool Aberto(string pasta)
    {
        var arquivo = Path.Combine(pasta, "session.lock");
        if (!File.Exists(arquivo)) return false;
        try { using var f = Arquivos.Ler(arquivo); f.ReadByte(); return false; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }
        catch (IOException) { return true; }
    }

    /// <summary>Confere se o level.dat, o arquivo principal, está legível. Uma queda de luz pode zerá-lo.</summary>
    public static bool LevelLegivel(string pasta)
    {
        var arquivo = Path.Combine(pasta, "level.dat");
        if (!File.Exists(arquivo)) return false;
        try { using var f = Arquivos.Ler(arquivo); return Nbt.Ler(f).Count > 0; }
        catch (InvalidDataException) { return false; }
    }

    /// <summary>Muda o título que o jogo mostra na lista. Só para um mundo recém-extraído, nunca para um em uso.</summary>
    public static void MudarTitulo(string pasta, string titulo)
    {
        foreach (var nome in new[] { "level.dat", "level.dat_old" })
        {
            var arquivo = Path.Combine(pasta, nome);
            if (!File.Exists(arquivo)) continue;
            byte[]? novo;
            try { using var f = Arquivos.Ler(arquivo); novo = Nbt.ComTitulo(f, titulo); }
            catch (InvalidDataException) { continue; }   // já veio estragado na cópia: fica como está
            if (novo is not null) File.WriteAllBytes(arquivo, novo);
        }
    }

    /// <summary>Lê os dados do mundo. O que não existir fica em branco; nunca dá erro.</summary>
    public static FichaDoMundo LerFicha(string pasta)
    {
        foreach (var nome in new[] { "level.dat", "level.dat_old" })
            try
            {
                using var f = Arquivos.Ler(Path.Combine(pasta, nome));
                return FichaDe(Nbt.Ler(f)) with { HorasJogadas = Horas(pasta) };
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
        return new FichaDoMundo { Titulo = Path.GetFileName(pasta) };
    }

    public static FichaDoMundo FichaDe(Dictionary<string, object> raiz)
    {
        var d = raiz.GetValueOrDefault("Data") as Dictionary<string, object> ?? [];
        long? Numero(string n) => d.GetValueOrDefault(n) as long?;
        var versao = d.GetValueOrDefault("Version") as Dictionary<string, object>;
        var dificuldade = d.GetValueOrDefault("difficulty_settings") as Dictionary<string, object>;   // 26.1 em diante
        return new FichaDoMundo
        {
            Titulo = d.GetValueOrDefault("LevelName") as string ?? "",
            Versao = versao?.GetValueOrDefault("Name") as string ?? "",
            VersaoDosDados = Numero("DataVersion") ?? 0,
            Hardcore = (Numero("hardcore") ?? dificuldade?.GetValueOrDefault("hardcore") as long?) == 1,
            Modo = Numero("GameType") switch { 0 => "Sobrevivência", 1 => "Criativo", 2 => "Aventura", 3 => "Espectador", _ => "" },
            Dia = Numero("DayTime") is { } t and >= 0 ? t / 24000 : null,
            UltimaVez = Numero("LastPlayed") is { } ms and > 0 and < 253402300799999 ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime : null,
        };
    }

    // O tempo de jogo fica nas estatísticas do jogador, em "ticks" (20 por segundo)
    static double? Horas(string pasta)
    {
        long maior = 0;
        foreach (var lugar in new[] { "stats", Path.Combine("players", "stats") })
        {
            var stats = Path.Combine(pasta, lugar);
            if (!Directory.Exists(stats)) continue;
            foreach (var arquivo in Directory.GetFiles(stats, "*.json"))
                try
                {
                    using var json = JsonDocument.Parse(File.ReadAllText(arquivo));
                    if (json.RootElement.TryGetProperty("stats", out var s) && s.TryGetProperty("minecraft:custom", out var c))
                        foreach (var nome in new[] { "minecraft:play_time", "minecraft:play_one_minute" })
                            if (c.TryGetProperty(nome, out var v) && v.TryGetInt64(out var ticks)) maior = Math.Max(maior, ticks);
                }
                catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException) { }
        }
        return maior > 0 ? maior / 72000.0 : null;
    }
}

public sealed record ItemDoInventario(string Caminho, long Tamanho, long Ticks);

/// <summary>Lista dos arquivos do mundo com tamanho e data: diz o que copiar e se algo mudou no meio.</summary>
public sealed class Inventario
{
    public SortedDictionary<string, ItemDoInventario> Itens { get; } = new(StringComparer.Ordinal);
    public List<string> Vazias { get; } = [];
    public long Total { get; private set; }
    public string Resumo { get; private set; } = "";

    public static Inventario De(string pasta)
    {
        var inv = new Inventario();
        var fila = new Queue<(string Caminho, string Relativo)>([(pasta, "")]);
        while (fila.TryDequeue(out var atual))
        {
            var itens = new DirectoryInfo(atual.Caminho).GetFileSystemInfos();
            if (itens.Length == 0 && atual.Relativo != "") inv.Vazias.Add(atual.Relativo);
            foreach (var item in itens)
            {
                var nome = atual.Relativo + item.Name;
                if (nome == "session.lock") continue;   // o jogo recria este arquivo
                if (item.LinkTarget is not null) throw new Falha($"Há um atalho dentro do mundo e não sei se devo segui-lo: {nome}");
                if (item is DirectoryInfo) { fila.Enqueue((item.FullName, nome + "/")); continue; }
                item.Refresh();   // garante tamanho e data atuais
                var arquivo = (FileInfo)item;
                inv.Itens[nome] = new(arquivo.FullName, arquivo.Length, arquivo.LastWriteTimeUtc.Ticks);
                inv.Total += arquivo.Length;
            }
        }
        inv.Resumo = Resumir(inv.Itens.Select(p => (p.Value.Tamanho, p.Value.Ticks, p.Key)));
        return inv;
    }

    public static string Resumir(IEnumerable<(long Tamanho, long Ticks, string Nome)> itens)
    {
        var texto = new StringBuilder();
        foreach (var (tamanho, ticks, nome) in itens)
        {
            if (texto.Length > 0) texto.Append('\n');
            texto.Append(tamanho).Append('|').Append(ticks).Append('|').Append(nome);
        }
        return texto.ToString();
    }
}
