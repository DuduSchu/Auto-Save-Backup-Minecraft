namespace Estrato.Core;

/// <summary>
/// A situação geral, para o ícone ao lado do relógio: está tudo guardado ou falta algo?
/// Mundos que saíram do jogo, mundos fora da cópia automática e sessões curtas não contam como falta.
/// </summary>
/// <param name="Faltas">O que falta, do mais grave para o menos grave.</param>
/// <param name="Ultima">A cópia mais nova dos mundos do jogo; nada se ainda não há mundo para guardar.</param>
public sealed record Panorama(IReadOnlyList<string> Faltas, DateTime? Ultima, bool Jogando, bool Guardando = false)
{
    public bool TudoGuardado => Faltas.Count == 0;

    /// <summary>Usado quando não deu para olhar: não saber não é o mesmo que estar tudo guardado.</summary>
    public static readonly Panorama SemResposta = new(["Não consegui verificar as cópias. Abra o Estrato."], null, false);

    /// <param name="falhas">As pastas dos mundos em que a última tentativa falhou; "" = a cópia inteira.</param>
    /// <param name="anterior">O último resultado. Vale durante a cópia, para o ícone não piscar.</param>
    public static Panorama De(Ajustes ajustes, IReadOnlyList<ItemDaLista> itens, bool discoLigado, Estado estado,
        IReadOnlyCollection<string> falhas, bool nuvemFalhando, Panorama? anterior = null)
    {
        var automatica = ajustes.CopiaAutomatica;   // desligada, a vigia para, e o estado dela já não diz nada
        if (automatica && discoLigado && anterior is not null && estado is (Estado.EsperandoArquivos or Estado.Copiando))
            return anterior with { Jogando = false, Guardando = true };

        var jogando = automatica && estado == Estado.Jogando;
        var doJogo = itens.Where(i => i.NoJogo && i.Protecao != Protecoes.Fora).ToList();
        var naNuvem = nuvemFalhando && ajustes.DestinoExtra != "";
        var faltas = new List<string>();
        void Cada(IEnumerable<ItemDaLista> quais, Func<string, string> texto) => faltas.AddRange(quais.Select(i => texto(Curto(i.Titulo))));

        var semDisco = !discoLigado || itens.Any(i => i.Protecao == Protecoes.SemDisco);
        if (semDisco) faltas.Add("O disco das cópias está desligado.");
        if (!automatica) faltas.Add("A cópia automática está desligada.");
        Cada(itens.Where(i => i.Protecao == Protecoes.Quebrado), n => $"{n} perdeu o arquivo principal.");
        // Sem o disco, as falhas e os mundos sem cópia são consequência dele
        if (!semDisco)
        {
            var falharam = doJogo.Where(i => falhas.Any(f => f != "" && Arquivos.MesmoCaminho(f, i.Pasta))).ToList();
            var falhouTudo = falhas.Contains("");
            if (falhouTudo) faltas.Add("A última cópia não foi feita.");
            Cada(falharam, n => $"A última cópia de {n} não foi feita.");
            if (!jogando) Cada(doJogo.Where(i => i.Protecao == Protecoes.SemCopia && !falharam.Contains(i)), n => $"{n} ainda não tem cópia.");
            // Depois de uma queda de luz a cópia é suspeita por precaução. Não há o que fazer, então não é uma falta.
            Cada(doJogo.Where(i => i.Copias.Count > 0 && !i.Copias[0].Boa && !PorPrecaucao(i.Copias[0])), n => $"A última cópia de {n} tem um problema.");
            if (automatica && estado == Estado.TentandoDeNovo && !falhouTudo && falharam.Count == 0 && !naNuvem)
                faltas.Add("A última tentativa não deu certo. Vou tentar de novo.");
        }
        if (automatica && estado == Estado.EsperandoLauncher) faltas.Add("Feche o launcher para guardar o que você jogou.");
        if (naNuvem) faltas.Add("A nuvem está sem a cópia mais nova.");

        return new(faltas, doJogo.SelectMany(i => i.Copias).Select(c => (DateTime?)c.Data).Max(), jogando);
    }

    static bool PorPrecaucao(Copia c) => c.Problema == "" && c.Estragada == "" && c.Manifesto.motivo == "inicializacao";

    static string Curto(string nome) => nome.Length <= 30 ? nome : nome[..29].TrimEnd() + "…";
}
