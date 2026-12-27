using System.Text.RegularExpressions;

namespace Estrato.Core;

/// <summary>Um mundo que tem cópias e não está no jogo. Motivo vazio = pode voltar com um clique.</summary>
/// <param name="Preterida">Uma cópia mais nova que a melhor, mas suspeita ou com problema. A pessoa precisa saber que ela existe.</param>
public sealed record Perdido(string Nome, Copia? Melhor, string Motivo, Copia? Preterida = null);

/// <summary>O que aconteceu com um mundo no reencontro. Problema vazio = voltou.</summary>
public sealed record Volta(string Nome, Copia? Copia, string Problema);

/// <summary>
/// O dia para o qual o backup existe: o Windows foi formatado, e só as cópias sobraram. Aqui se decide onde cada
/// mundo fica neste computador, mesmo que o usuário do Windows tenha outro nome. Só valem pastas conhecidas.
/// </summary>
public static partial class Reencontro
{
    /// <param name="Mundo">Onde o mundo fica hoje.</param>
    /// <param name="Realocado">Não é o lugar de onde a cópia veio, então nada que já esteja ali pode ser trocado.</param>
    /// <param name="CriarPasta">A pasta de mundos do launcher oficial ainda não existe: é criada na hora de trazer.</param>
    public sealed record Lugar(string Mundo, bool Realocado, bool CriarPasta)
    {
        public string Saves => Path.GetDirectoryName(Mundo)!;
    }

    [GeneratedRegex(@"^([A-Za-z]:[\\/]+Users[\\/]+([^\\/]+))[\\/]+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex NoPerfil();

    // As cópias sempre vêm do Windows, e os testes rodam também no Linux: aceita as duas barras
    static string[] Partes(string caminho) => caminho.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);

    static string NomeDe(string origem) => Partes(origem).LastOrDefault() ?? "";

    /// <summary>
    /// Onde o mundo que estava em "origem" fica neste computador. Se não der para ter certeza, explica o motivo em vez de adivinhar.
    /// </summary>
    /// <param name="deOutraConta">Aceita um mundo de outra conta que ainda existe neste PC. Só para criar um mundo separado.</param>
    public static Lugar Localizar(string origem, Ajustes ajustes, bool deOutraConta = false, Func<string, bool>? existe = null)
    {
        existe ??= Directory.Exists;
        var nome = NomeDe(origem);
        FormatoDaCopia.ValidarNome(nome);
        // Fonte com * só vale se a pasta existe. O launcher oficial tem um caminho só, que pode ainda não ter sido criado.
        var conhecidas = ajustes.Fontes.SelectMany(f =>
        {
            var pastas = Arquivos.Expandir(f.Caminho);
            var caminho = Environment.ExpandEnvironmentVariables(f.Caminho);
            var criar = pastas.Count == 0 && f.Nome == Launchers.Conhecidos[0].Nome && !caminho.Contains('*') && Path.IsPathFullyQualified(caminho);
            return criar ? [(Pasta: caminho, Criar: true)] : pastas.Select(p => (Pasta: p, Criar: false));
        }).ToList();

        // 1. O mesmo lugar de antes
        var antiga = Path.GetDirectoryName(Path.GetFullPath(origem)) ?? "";
        foreach (var (pasta, criar) in conhecidas)
            if (Arquivos.MesmoCaminho(Arquivos.CaminhoReal(pasta), antiga)) return new(Path.Combine(antiga, nome), false, criar);

        // 2. A mesma pasta dentro do usuário do Windows, que agora tem outro nome
        if (NoPerfil().Match(origem) is { Success: true } m && !Arquivos.MesmoCaminho(m.Groups[1].Value, ajustes.Perfil))
        {
            var resto = Partes(m.Groups[3].Value)[..^1];
            foreach (var (pasta, criar) in conhecidas)
            {
                if (!Arquivos.Dentro(pasta, ajustes.Perfil) || !Partes(Path.GetRelativePath(ajustes.Perfil, pasta)).SequenceEqual(resto, StringComparer.OrdinalIgnoreCase)) continue;
                if (!deOutraConta && existe(m.Groups[1].Value))
                    throw new Falha($"Este mundo é de outra conta deste computador ({m.Groups[2].Value}). Para jogar nele aqui sem mexer nas cópias dela, use Abrir como outro mundo.");
                return new(Path.Combine(Arquivos.CaminhoReal(pasta), nome), true, criar);
            }
        }
        throw new Falha($"Não sei onde colocar este mundo neste computador. Ele ficava em {origem}. Se era de outro launcher, instale o launcher, crie o mesmo perfil e tente de novo. Se for uma pasta sua, acrescente-a em Ajustes.");
    }

    /// <summary>Este mundo iria para outro lugar, e lá o nome já está em uso? Então ele só pode voltar com outro nome.</summary>
    public static bool NomeOcupado(string arquivoDaCopia, Ajustes ajustes)
    {
        var lugar = Restauracao.Localizar(arquivoDaCopia, FormatoDaCopia.LerManifesto(arquivoDaCopia), ajustes);
        return Ocupado(lugar, Deposito.DestinoDe(arquivoDaCopia));
    }

    /// <summary>
    /// Já há ali um mundo, ou cópias de outro com o mesmo endereço? Dois depósitos com a mesma origem esconderiam um ao outro.
    /// </summary>
    internal static bool Ocupado(Lugar lugar, string destino) => lugar.Realocado
        && (Path.Exists(lugar.Mundo) || Deposito.Listar(destino).Any(d => Arquivos.MesmoCaminho(d.Origem, lugar.Mundo) && d.TemCopias));

    /// <summary>
    /// Os mundos com cópias nesta pasta, só pelos nomes dos arquivos, e a data da mais nova. Não abre nenhuma cópia.
    /// </summary>
    public static List<(string Nome, DateTime Nova)> ComCopias(string destino)
    {
        try
        {
            return [.. Deposito.Listar(destino).Select(d => (NomeDe(d.Origem), Datas: d.Datas())).Where(d => d.Datas.Count > 0).Select(d => (d.Item1, d.Datas.Max()))];
        }
        catch (Exception e) when (Falha.Prevista(e)) { return []; }
    }

    /// <summary>
    /// Os mundos que têm cópia na pasta das cópias e não estão no jogo, com a cópia que voltaria: a mais nova sem suspeita.
    /// Os de outra conta do Windows e os que a pessoa tirou da proteção não entram.
    /// </summary>
    public static List<Perdido> Procurar(Ajustes ajustes, Func<string, bool>? existe = null)
    {
        var achados = new List<(Perdido Perdido, DateTime Nova, string Alvo)>();
        foreach (var d in Deposito.Listar(ajustes.Destino))
        {
            if (Directory.Exists(d.Origem) || ajustes.EstaFora(d.Origem) || !d.TemCopias) continue;
            var copias = d.Copias();
            if (copias.Count == 0) continue;
            var (nome, melhor) = (NomeDe(d.Origem), copias.FirstOrDefault(c => c.Boa));
            Lugar lugar;
            try { lugar = Localizar(d.Origem, ajustes, deOutraConta: true, existe); }
            catch (Falha e) { achados.Add((new(nome, melhor, e.Message), copias[0].Data, "")); continue; }
            if (lugar.Realocado)
                try { Localizar(d.Origem, ajustes, existe: existe); } catch (Falha) { continue; }   // a outra conta cuida do que é dela
            var motivo = Ocupado(lugar, ajustes.Destino) ? "já existe outro com este nome aqui. Na tela dele, você pode trazê-lo com um nome novo."
                : melhor is null ? "nenhuma cópia dele parece boa. Escolha uma na tela dele." : "";
            achados.Add((new(nome, melhor, motivo, melhor is null || copias[0].Nome == melhor.Nome ? null : copias[0]), (melhor ?? copias[0]).Data, lugar.Mundo));
        }
        // Dois depósitos do mesmo mundo (dois Windows formatados, por exemplo): vem o de cópia mais nova
        return [.. achados.OrderByDescending(a => a.Nova).Select((a, i) =>
            a.Perdido.Motivo == "" && achados.Any(b => b.Perdido.Motivo == "" && !ReferenceEquals(b.Perdido, a.Perdido) && Arquivos.MesmoCaminho(a.Alvo, b.Alvo)
                    && (b.Nova, b.Perdido.Melhor!.Arquivo).CompareTo((a.Nova, a.Perdido.Melhor!.Arquivo)) > 0)
                ? a.Perdido with { Motivo = "há outro mundo com o mesmo nome e uma cópia mais nova, e só um pode ocupar o lugar. Na tela dele, você pode trazê-lo com um nome novo." }
                : a.Perdido)];
    }

    /// <summary>Traz de volta todos os que podem voltar. Um que falhe não impede os outros.</summary>
    public static List<Volta> Trazer(Ajustes ajustes, Func<bool> jogoAberto, IProgress<Progresso>? progresso = null, CancellationToken parar = default)
    {
        var voltas = new List<Volta>();
        foreach (var p in Procurar(ajustes))
        {
            var problema = p.Motivo;
            if (problema == "")
                try { new Restauracao(jogoAberto).Restaurar(p.Melhor!.Arquivo, ajustes, progresso, parar); }
                catch (OperationCanceledException) { problema = "você cancelou."; }
                catch (Exception e) when (Falha.Prevista(e) || e is InvalidDataException) { problema = e.Message; }
            voltas.Add(new(p.Nome, p.Melhor, problema));
        }
        return voltas;
    }
}
