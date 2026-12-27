namespace Estrato.Core;

/// <summary>
/// Como está um mundo da lista. SemDisco = o disco das cópias está desligado, então não dá para saber.
/// Quebrado = a pasta existe, mas sem o arquivo principal, e o jogo não o mostra mais.
/// </summary>
public enum Protecoes { Protegido, SemCopia, SemDisco, Quebrado, Apagado, Fora }

/// <summary>Um mundo como aparece na lista: o que está no jogo e as cópias dele.</summary>
public sealed record ItemDaLista(string Nome, string Pasta, Protecoes Protecao, FichaDoMundo Ficha, List<Copia> Copias, bool NoJogo)
{
    public string Titulo => Ficha.Titulo is "" ? Nome : Ficha.Titulo;
}

/// <summary>
/// Junta os mundos do jogo com as cópias guardadas, e faz as mudanças que a pessoa pede em uma cópia.
/// Cada mudança pega a trava e refaz a LISTA DE COPIAS.txt.
/// </summary>
public static class Acervo
{
    /// <summary>Os mundos do jogo e, depois deles, os que só existem nas cópias. Só lê.</summary>
    public static List<ItemDaLista> Listar(Ajustes ajustes)
    {
        var itens = new List<ItemDaLista>();
        List<Deposito> depositos;
        try { depositos = Deposito.Listar(ajustes.Destino); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { depositos = []; }
        var semDisco = ajustes.Destino != "" && !Discos.Ligado(ajustes.Destino);
        foreach (var m in Mundos.Listar(ajustes))
        {
            var d = Deposito.Do(depositos, m.Pasta);
            var copias = d?.Copias() ?? [];
            var fora = ajustes.EstaFora(m.Pasta);
            itens.Add(new(m.Nome, m.Pasta, fora ? Protecoes.Fora : copias.Count > 0 ? Protecoes.Protegido : semDisco ? Protecoes.SemDisco : Protecoes.SemCopia,
                Mundos.LerFicha(m.Pasta), copias, true));
        }
        // Cópias de mundos que saíram do jogo continuam aqui, prontas para voltar
        foreach (var d in depositos.Where(d => !itens.Any(i => Arquivos.MesmoCaminho(i.Pasta, d.Origem))))
        {
            var copias = d.Copias();
            if (copias.Count == 0) continue;
            var nome = copias.FirstOrDefault(c => c.Problema == "")?.Manifesto.mundo ?? Path.GetFileName(d.Pasta);
            var existe = Directory.Exists(d.Origem);
            itens.Add(new(nome, d.Origem, !existe ? Protecoes.Apagado : Mundos.PerdeuOLevel(ajustes, d.Origem) ? Protecoes.Quebrado : Protecoes.Fora,
                existe ? Mundos.LerFicha(d.Origem) : new FichaDoMundo { Titulo = nome, Versao = copias[0].Manifesto.versao }, copias, false));
        }
        return itens.OrderBy(i => i.Protecao switch { Protecoes.Apagado => 1, Protecoes.Fora => 2, _ => 0 }).ThenByDescending(i => i.Ficha.UltimaVez ?? i.Copias.FirstOrDefault()?.Data).ToList();
    }

    /// <summary>Os mundos com cópias que o jogo não mostra mais porque perderam o level.dat, e que por isso ninguém está copiando.</summary>
    public static List<string> Quebrados(Ajustes ajustes) =>
        [.. Deposito.Listar(ajustes.Destino).Where(d => Mundos.PerdeuOLevel(ajustes, d.Origem) && d.Copias().Count > 0).Select(d => d.Origem)];

    /// <summary>Muda a nota ou o "fixada" de uma cópia do mundo que fica nesta pasta.</summary>
    public static void Marcar(Ajustes ajustes, string mundo, Copia copia, bool? fixar = null, string? nota = null)
    {
        using var trava = Trava.Pegar(ajustes.Destino);
        var deposito = Deposito.Procurar(ajustes.Destino, mundo) ?? throw new Falha("Não achei a pasta das cópias deste mundo.");
        if (nota is not null) deposito.Anotar(copia.Nome, nota);
        if (fixar is { } f)
        {
            deposito.Fixar(copia, f);
            Espelho.Acompanhar(ajustes, deposito.Origem, copia.Nome, f);
        }
        ListaDeCopias.Atualizar(ajustes);
    }

    /// <summary>Guarda como a cópia saiu da conferência. Problema vazio = íntegra.</summary>
    public static void AnotarConferencia(Ajustes ajustes, Deposito deposito, Copia copia, string problema, DateTime? quando = null)
    {
        using var trava = Trava.Pegar(ajustes.Destino);
        deposito.AnotarConferencia(copia.Nome, problema, quando ?? DateTime.Now);
        if (problema != copia.Estragada) ListaDeCopias.Atualizar(ajustes);
    }

    /// <summary>Manda uma cópia para a Lixeira. A da nuvem, se houver, continua lá.</summary>
    public static void Excluir(Ajustes ajustes, Copia copia)
    {
        using var trava = Trava.Pegar(ajustes.Destino);
        if (!File.Exists(copia.Arquivo)) throw new Falha("Esta cópia já não está na pasta.");
        Arquivos.MandarParaLixeira(copia.Arquivo);
        ListaDeCopias.Atualizar(ajustes);
    }
}
