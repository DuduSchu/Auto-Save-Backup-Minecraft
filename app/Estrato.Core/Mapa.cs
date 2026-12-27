namespace Estrato.Core;

/// <summary>O terreno já explorado de uma dimensão: para cada chunk, quando o jogo o gravou.</summary>
public sealed class Mapa
{
    public Dictionary<(int X, int Z), uint[]> Regioes { get; } = [];
    public int Chunks => Regioes.Values.Sum(r => r.Count(d => d != 0));

    /// <summary>Lê só o índice (8 KB) de cada arquivo de terreno; por isso é rápido mesmo em mundos grandes.</summary>
    public static Mapa DoMundo(string pasta, Dimensao dimensao, CancellationToken parar = default)
    {
        var mapa = new Mapa();
        var cabecalho = new byte[Regiao.Cabecalho];
        foreach (var lugar in Dimensoes.Pastas(dimensao).Select(p => Path.Combine(pasta, p)).Where(Directory.Exists))
            foreach (var arquivo in Directory.GetFiles(lugar, "*.mca"))
            {
                parar.ThrowIfCancellationRequested();
                if (Regiao.Posicao(arquivo) is not { } p) continue;
                using var f = Arquivos.Ler(arquivo);
                mapa.Guardar(p, cabecalho.AsSpan(0, f.ReadAtLeast(cabecalho, cabecalho.Length, false)));
            }
        return mapa;
    }

    public static Mapa DaCopia(string arquivo, Dimensao dimensao, CancellationToken parar = default)
    {
        var mapa = new Mapa();
        var cabecalho = new byte[Regiao.Cabecalho];
        using var zip = FormatoDaCopia.Abrir(arquivo);
        var prefixo = FormatoDaCopia.LerManifesto(zip).mundo + "/";
        foreach (var e in zip.Entries)
        {
            parar.ThrowIfCancellationRequested();
            if (!e.FullName.StartsWith(prefixo, StringComparison.Ordinal) || Dimensoes.De(e.FullName[prefixo.Length..]) != dimensao) continue;
            if (Regiao.Posicao(e.FullName) is not { } p) continue;
            using var f = e.Open();
            mapa.Guardar(p, cabecalho.AsSpan(0, f.ReadAtLeast(cabecalho, cabecalho.Length, false)));
        }
        return mapa;
    }

    void Guardar((int, int) posicao, ReadOnlySpan<byte> cabecalho)
    {
        var datas = Regiao.LerDatas(cabecalho);
        if (datas.All(d => d == 0)) return;
        // Um mundo que mudou de pasta na 26.1 pode ter a mesma região nas duas: vale o chunk mais novo
        if (Regioes.TryGetValue(posicao, out var outra)) for (var i = 0; i < datas.Length; i++) datas[i] = Math.Max(datas[i], outra[i]);
        Regioes[posicao] = datas;
    }

    /// <summary>Quantos chunks existem hoje e não são iguais aos da cópia (novos ou regravados).</summary>
    public static int Mudados(Mapa agora, Mapa antes)
    {
        var soma = 0;
        foreach (var (p, datas) in agora.Regioes)
        {
            var velhas = antes.Regioes.GetValueOrDefault(p);
            for (var i = 0; i < datas.Length; i++) if (datas[i] != 0 && datas[i] != (velhas?[i] ?? 0)) soma++;
        }
        return soma;
    }

    /// <summary>Quantos chunks da cópia não existem mais. O jogo nunca apaga chunks por conta própria.</summary>
    public static int Sumidos(Mapa agora, Mapa antes)
    {
        var soma = 0;
        foreach (var (p, velhas) in antes.Regioes)
        {
            var datas = agora.Regioes.GetValueOrDefault(p);
            for (var i = 0; i < velhas.Length; i++) if (velhas[i] != 0 && (datas?[i] ?? 0) == 0) soma++;
        }
        return soma;
    }
}
