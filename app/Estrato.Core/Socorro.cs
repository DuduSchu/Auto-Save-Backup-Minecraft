namespace Estrato.Core;

/// <summary>A pessoa clicou em "Deu ruim!" com o jogo aberto: a cópia que foi fixada, para oferecer quando o jogo fechar.</summary>
/// <param name="Mundo">A pasta do mundo.</param>
/// <param name="Copia">O nome do arquivo da cópia.</param>
public sealed record Socorro(string Mundo, string Nome, string Copia, DateTime Data)
{
    /// <summary>Fixa a última cópia boa do mundo que está sendo jogado. O mundo em si não é tocado.</summary>
    /// <param name="abriuEm">Quando o jogo abriu; nada se não se sabe.</param>
    public static Socorro Fixar(Ajustes ajustes, DateTime? abriuEm)
    {
        var mundo = Jogado(ajustes, abriuEm)
            ?? throw new Falha("Não sei qual mundo você está jogando. Entre no mundo e clique de novo, ou abra o Estrato e fixe a cópia que quiser.");
        Discos.ExigirLigado(ajustes.Destino);
        var boas = Deposito.Procurar(ajustes.Destino, mundo.Pasta)?.Copias().Where(c => c.Boa).ToList() ?? [];
        // Uma cópia com data no futuro, feita com o relógio errado, só vale se não houver outra
        var boa = boas.FirstOrDefault(c => c.Data <= DateTime.Now) ?? boas.FirstOrDefault()
            ?? throw new Falha($"{mundo.Nome} ainda não tem uma cópia boa para fixar.");
        Acervo.Marcar(ajustes, mundo.Pasta, boa, fixar: true, nota: boa.Nota == "" ? "Última cópia boa antes de dar ruim" : null);
        return new(mundo.Pasta, mundo.Nome, boa.Nome, boa.Data);
    }

    /// <summary>
    /// O mundo aberto agora. Versões antigas do jogo não travam o mundo, e quem já saiu para o menu também não tem
    /// nenhum aberto: vale então o último em que a pessoa entrou desde que o jogo abriu. Sem certeza, não adivinha.
    /// </summary>
    internal static Mundo? Jogado(Ajustes ajustes, DateTime? abriuEm)
    {
        // Olha também as pastas desligadas: se o mundo aberto está em uma delas, fixar a cópia de outro seria um engano
        var todas = ajustes.Clonar();
        foreach (var f in todas.Fontes) f.Ativa = true;
        var mundos = Mundos.Listar(todas).Select(m => (Mundo: m, Entrou: File.GetLastWriteTime(Path.Combine(m.Pasta, "session.lock"))))
            .OrderByDescending(m => m.Entrou).ToList();
        return mundos.FirstOrDefault(m => Mundos.Aberto(m.Mundo.Pasta)).Mundo
            ?? mundos.FirstOrDefault(m => m.Entrou >= abriuEm).Mundo;
    }
}
