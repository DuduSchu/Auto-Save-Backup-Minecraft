using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Estrato.Core;

namespace Estrato.Testes;

/// <summary>Cria mundos fictícios em uma pasta provisória. Nenhum teste toca em saves de verdade.</summary>
public sealed class Fabrica : IDisposable
{
    public string Raiz { get; } = Path.Combine(Path.GetTempPath(), "estrato-" + Guid.NewGuid().ToString("N"));
    public string Saves => Path.Combine(Raiz, "jogo", "saves");
    public string Destino => Path.Combine(Raiz, "copias");
    public Ajustes Ajustes { get; }

    public Fabrica()
    {
        Directory.CreateDirectory(Saves);
        Ajustes = new Ajustes { Destino = Destino, Fontes = [new Fonte { Nome = "Minecraft Launcher", Caminho = Saves, Ativa = true }] };
    }

    public void Dispose() { try { Directory.Delete(Raiz, true); } catch (IOException) { } }

    public string Mundo(string nome = "Consolidado", string versao = "1.21.11", int dados = 4671, int regioes = 2)
    {
        var pasta = Path.Combine(Saves, nome);
        Directory.CreateDirectory(Path.Combine(pasta, "region"));
        Directory.CreateDirectory(Path.Combine(pasta, "datapacks"));   // pasta vazia também precisa voltar
        Level(pasta, nome, versao, dados);
        for (var i = 0; i < regioes; i++) File.WriteAllBytes(Path.Combine(pasta, "region", $"r.{i}.-1.mca"), Regiao(i, 1000));
        Directory.CreateDirectory(Path.Combine(pasta, "stats"));
        File.WriteAllText(Path.Combine(pasta, "stats", "a.json"), """{"stats":{"minecraft:custom":{"minecraft:play_time":6264000}}}""");
        File.WriteAllBytes(Path.Combine(pasta, "session.lock"), [0xE2, 0x98, 0x83]);
        return pasta;
    }

    public static void Level(string pasta, string nome, string versao, int dados, long dia = 342, long? semente = null)
    {
        using var m = new MemoryStream();
        void Nome(byte tipo, string n) { m.WriteByte(tipo); Texto(n); }
        void Texto(string t) { var b = Encoding.UTF8.GetBytes(t); m.Write([(byte)(b.Length >> 8), (byte)b.Length]); m.Write(b); }
        void Int(int v) { var b = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, v); m.Write(b); }
        void Long(long v) { var b = new byte[8]; BinaryPrimitives.WriteInt64BigEndian(b, v); m.Write(b); }
        Nome(10, ""); Nome(10, "Data");
        Nome(8, "LevelName"); Texto(nome);
        Nome(3, "DataVersion"); Int(dados);
        Nome(3, "GameType"); Int(0);
        Nome(1, "hardcore"); m.WriteByte(0);
        Nome(4, "DayTime"); Long(dia * 24000 + 500);
        Nome(4, "LastPlayed"); Long(new DateTimeOffset(2026, 12, 24, 19, 30, 0, TimeSpan.FromHours(-3)).ToUnixTimeMilliseconds());
        if (semente is { } s) { Nome(10, "WorldGenSettings"); Nome(4, "seed"); Long(s); m.WriteByte(0); }
        Nome(9, "ScoreboardData"); m.WriteByte(0); Int(0);
        Nome(12, "Vetor"); Int(3); Long(1); Long(2); Long(3);
        Nome(10, "Version"); Nome(8, "Name"); Texto(versao); m.WriteByte(0);
        m.WriteByte(0); m.WriteByte(0);
        using var f = File.Create(Path.Combine(pasta, "level.dat"));
        using var g = new GZipStream(f, CompressionLevel.Fastest);
        g.Write(m.ToArray());
    }

    /// <summary>O que o jogo anota sobre o jogador. O Minecraft 26.1 mudou estes arquivos para a pasta players.</summary>
    public static void Progresso(string pasta, double horas, int mortes = 0, string[]? conquistas = null, string jogador = "a", bool pastasNovas = false)
    {
        void Gravar(string lugar, object dados) => File.WriteAllText(
            Path.Combine(Directory.CreateDirectory(Path.Combine(pasta, pastasNovas ? "players" : "", lugar)).FullName, jogador + ".json"), JsonSerializer.Serialize(dados));
        Gravar("stats", new { stats = new Dictionary<string, object> { ["minecraft:custom"] = new Dictionary<string, long>
            { ["minecraft:play_time"] = (long)Math.Round(horas * 3600 * Momento.TicksPorSegundo), ["minecraft:deaths"] = mortes } } });
        if (conquistas is null) return;
        var todas = conquistas.Select(c => "minecraft:" + c).Concat(["minecraft:story/root", "minecraft:recipes/tools/axe", "mod:story/x"]).ToDictionary(c => c, object (_) => new { done = true });
        todas["minecraft:story/form_obsidian"] = new { done = false };   // começada, mas não concluída
        todas["DataVersion"] = 4671;
        Gravar("advancements", todas);
    }

    /// <summary>Região válida: cada chunk ocupa um setor com dados que não se comprimem.</summary>
    public static byte[] Regiao(int semente, uint data, Func<int, bool>? existe = null)
    {
        existe ??= i => i % 3 != 0;
        var r = new Random(semente);
        using var m = new MemoryStream();
        m.Write(new byte[Core.Regiao.Cabecalho]);
        var indice = new byte[Core.Regiao.Cabecalho];
        var setor = 2;
        for (var i = 0; i < Core.Regiao.Chunks; i++)
        {
            if (!existe(i)) continue;
            BinaryPrimitives.WriteUInt32BigEndian(indice.AsSpan(i * 4), (uint)(setor++ << 8 | 1));
            BinaryPrimitives.WriteUInt32BigEndian(indice.AsSpan(4096 + i * 4), data);
            var chunk = new byte[4096];
            r.NextBytes(chunk.AsSpan(5, 3000));
            BinaryPrimitives.WriteInt32BigEndian(chunk, 3001);
            chunk[4] = 2;
            m.Write(chunk);
        }
        var tudo = m.ToArray();
        indice.CopyTo(tudo, 0);
        return tudo;
    }

    /// <summary>Muda o mundo como uma sessão de jogo faria.</summary>
    public static void Jogar(string pasta, int semente, uint data = 2000) =>
        File.WriteAllBytes(Path.Combine(pasta, "region", "r.0.-1.mca"), Regiao(semente, data));

    public List<Resultado> Copiar(Motivo motivo = Motivo.Manual, double minutos = -1, string sessao = "") =>
        new Protecao(Ajustes).Copiar(motivo, minutos, sessao);

    public List<Copia> Copias(string mundo = "Consolidado") =>
        Deposito.Procurar(Destino, Path.Combine(Saves, mundo))?.Copias() ?? [];

    /// <summary>Muda a data no nome de uma cópia, para simular dias diferentes.</summary>
    public static string Envelhecer(Copia c, DateTime data)
    {
        var novo = Path.Combine(Path.GetDirectoryName(c.Arquivo)!, data.ToString(FormatoDaCopia.DataNoNome) + ".zip");
        File.Move(c.Arquivo, novo);
        return novo;
    }

    /// <summary>Conteúdo da pasta inteira, para comparar antes e depois.</summary>
    public static Dictionary<string, string> Foto(string pasta) =>
        Directory.GetFileSystemEntries(pasta, "*", SearchOption.AllDirectories).Where(p => Path.GetFileName(p) != "session.lock")
            .ToDictionary(p => Path.GetRelativePath(pasta, p), p => Directory.Exists(p) ? "pasta"
                : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p))) + File.GetLastWriteTimeUtc(p).Ticks);
}
