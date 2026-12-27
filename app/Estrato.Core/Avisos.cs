namespace Estrato.Core;

/// <summary>
/// Decide o que vale um aviso, para a pessoa saber de cada problema uma vez só, e o que já se resolveu.
/// Também conta tudo ao diário. Quem mostra o aviso na tela é a janela.
/// </summary>
public sealed class Avisos(Diario diario)
{
    // Os títulos ligam um aviso ao fim dele: Resolveu fecha o que tiver o mesmo título
    public const string SemCopia = "A cópia não foi feita", SemNuvem = "A nuvem ficou sem a cópia", AlgumSemCopia = "Algum mundo ficou sem cópia";

    readonly Lock _um = new();
    readonly Dictionary<string, string> _falhas = new(StringComparer.OrdinalIgnoreCase);   // já avisadas, pela pasta do mundo; "" = a cópia inteira
    readonly HashSet<string> _quebrados = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _respostas = [];   // problemas mostrados a quem pediu a cópia, ainda na tela
    int _semNuvem;                              // falhas seguidas na nuvem
    string? _nuvem;                             // a pasta em que essas falhas aconteceram

    public event Action<string, string, bool>? Avisou;   // título, texto, é importante?
    public event Action<string>? Resolveu;               // o aviso com este título não vale mais

    /// <summary>Os mundos em que a última cópia falhou, pela pasta; "" = a cópia inteira.</summary>
    public List<string> Falhas { get { lock (_um) return [.. _falhas.Keys]; } }
    public bool NuvemFalhando { get { lock (_um) return _semNuvem >= 2; } }

    public void Avisar(string titulo, string texto, bool importante = true) => Avisou?.Invoke(titulo, texto, importante);

    /// <summary>Uma rodada de cópias terminou. Completa = passou por todos os mundos protegidos.</summary>
    public void Terminou(List<Resultado> resultados, Motivo motivo, bool completa, Ajustes ajustes)
    {
        foreach (var r in resultados) Contar(r, motivo);
        var emDia = resultados.Where(r => r.Situacao != Situacao.Falhou).Select(r => r.Mundo.Pasta).Append("").ToList();
        // Sem nenhum mundo e sem nenhuma pasta de mundos (o disco do jogo saiu?), a rodada não provou nada: tudo continua como estava
        if (resultados.Count == 0 && !ajustes.PastasDeMundos().Any()) return;
        Resolver(onde => emDia.Contains(onde, StringComparer.OrdinalIgnoreCase)
            || completa && Saiu(ajustes, onde, resultados.Select(r => r.Mundo.Pasta)));
        if (completa && resultados.All(r => r.Situacao != Situacao.Falhou)) FecharRespostas();
        ContarDaNuvem(resultados, motivo, ajustes.DestinoExtra);
        if (completa) ProcurarQuebrados(ajustes);
    }

    // Um mundo que saiu do jogo ou da proteção: a falha dele não vai mais se resolver. Se a pasta "saves" dele também
    // sumiu, o disco pode só estar desligado, e a falha continua valendo.
    static bool Saiu(Ajustes ajustes, string onde, IEnumerable<string> protegidos) => onde != ""
        && (ajustes.EstaFora(onde) || Directory.Exists(Path.GetDirectoryName(onde)) && !protegidos.Any(p => Arquivos.MesmoCaminho(p, onde)));

    /// <summary>A rodada inteira não aconteceu.</summary>
    public void NaoTerminou(Exception e, Motivo motivo)
    {
        diario.Anotar(Diario.Tipo.Erro, $"A cópia não foi feita. {e.Message}");
        if (motivo != Motivo.Manual && e is not Falha { Tipo: TipoDeFalha.EmUso }) Falhou("", e.Message);
    }

    /// <summary>Avisa uma falha, uma vez, até ela se resolver. Onde = a pasta do mundo; "" = a cópia inteira.</summary>
    public void Falhou(string onde, string texto)
    {
        var igual = string.Concat(texto.Where(c => !char.IsDigit(c)));   // o espaço livre muda a cada tentativa, mas a falha é a mesma
        lock (_um)
        {
            if (_falhas.GetValueOrDefault(onde) == igual) return;
            _falhas[onde] = igual;
        }
        Avisar(SemCopia, texto);
    }

    /// <summary>Os ajustes mudaram: o que falhava em um mundo sem proteção, ou em uma nuvem que não é mais usada, deixou de valer.</summary>
    public void Conferir(Ajustes ajustes)
    {
        if (Falhas.Any(onde => onde != ""))
            try
            {
                var protegidos = Mundos.Listar(ajustes).Where(m => !ajustes.EstaFora(m.Pasta)).Select(m => m.Pasta).ToList();
                Resolver(onde => Saiu(ajustes, onde, protegidos));
            }
            catch (Exception e) when (Falha.Prevista(e)) { }   // não deu para olhar: a próxima cópia completa confere
        lock (_um)
        {
            if (_semNuvem == 0 || _nuvem == ajustes.DestinoExtra) return;
            _semNuvem = 0;
        }
        Resolveu?.Invoke(SemNuvem);
    }

    /// <summary>Responde a quem pediu a cópia de todos os mundos. Um problema mostrado aqui sai da tela quando se resolver.</summary>
    public void Responder(List<Resultado> r)
    {
        if (r.Any(x => x.Situacao == Situacao.Falhou)) Responder(AlgumSemCopia, Resumir(r));
        else if (r.Any(x => x.FalhaExtra != "")) Avisar(SemNuvem, Resumir(r));   // a nuvem já fecha o dela
        else Avisar(r.Count == 0 ? "Nenhum mundo para copiar" : "Cópias em dia", Resumir(r), false);
    }

    public void Responder(Exception e) => Responder(SemCopia, e.Message);

    void Responder(string titulo, string texto)
    {
        lock (_um) _respostas.Add(titulo);
        Avisar(titulo, texto);
    }

    void FecharRespostas()
    {
        string[] abertas;
        lock (_um) { abertas = [.. _respostas]; _respostas.Clear(); }
        foreach (var titulo in abertas) Resolveu?.Invoke(titulo);
    }

    public static string Resumir(List<Resultado> r)
    {
        if (r.Count == 0) return "Não achei nenhum mundo ligado em Ajustes. As cópias que você já tem continuam guardadas.";
        var falhou = r.FirstOrDefault(x => x.Situacao == Situacao.Falhou);
        if (falhou is not null) return $"{falhou.Mundo.Nome}: {falhou.Texto}";
        var n = r.Count(x => x.Situacao == Situacao.Copiou);
        var texto = n switch { 0 => "Nada mudou desde a última cópia.", 1 => "1 mundo copiado e conferido.", _ => $"{n} mundos copiados e conferidos." };
        return r.FirstOrDefault(x => x.FalhaExtra != "") is { } nuvem ? $"No computador: {texto} Na nuvem: {nuvem.FalhaExtra}" : texto;
    }

    /// <summary>Uma cópia que estava boa estragou.</summary>
    public void Estragou(string mundo, Copia copia, string problema, Copia? outra, bool noJogo)
    {
        var texto = $"A cópia de {copia.Data:dd/MM/yyyy 'às' HH:mm} estragou, e o disco das cópias pode estar com defeito. "
            + (outra is null ? "Não há outra cópia boa deste mundo. " + (noJogo ? "Abra o Estrato e clique em Copiar agora." : "Não a exclua, porque o mundo não está mais no jogo.") : $"A de {outra.Data:dd/MM/yyyy 'às' HH:mm} continua valendo.");
        diario.Anotar(Diario.Tipo.Erro, $"{mundo}: {texto} {problema}");
        Avisar(mundo, texto);
    }

    void Contar(Resultado r, Motivo motivo)
    {
        var nome = r.Mundo.Nome;
        switch (r.Situacao)
        {
            case Situacao.Copiou:
                diario.Anotar(r.Aviso == "" ? Diario.Tipo.Copia : Diario.Tipo.Aviso, $"{nome}: {r.Texto}{(r.Aviso == "" ? "" : " " + r.Aviso)}");
                if (r.Aviso != "") Avisar(nome, r.Aviso);
                else if (motivo != Motivo.Manual) Avisar("Nova camada guardada", $"{nome}. {r.Texto}", false);
                break;
            case Situacao.Pulou: diario.Anotar(Diario.Tipo.Info, $"{nome}: sem cópia nova. {r.Texto} Conta para a próxima."); break;
            case Situacao.Falhou:
                diario.Anotar(Diario.Tipo.Erro, $"{nome}: a cópia não foi feita. {r.Texto}");
                if (motivo != Motivo.Manual && !r.EmUso) Falhou(r.Mundo.Pasta, $"{nome}: {r.Texto}");
                break;
        }
        foreach (var c in r.Sairam) diario.Anotar(Diario.Tipo.Info, $"{nome}: apaguei a cópia de {c.Data:dd/MM/yyyy 'às' HH:mm}, que passou do limite de dias.");
        if (r.FalhaExtra != "") diario.Anotar(Diario.Tipo.Erro, $"{nome}: está guardado no computador, mas não na nuvem. {r.FalhaExtra}");
    }

    void Resolver(Func<string, bool> qual)
    {
        lock (_um)
        {
            var antes = _falhas.Count;
            foreach (var onde in _falhas.Keys.Where(qual).ToList()) _falhas.Remove(onde);
            if (_falhas.Count == antes || _falhas.Count > 0) return;   // o aviso é um só: sai quando não sobra nenhuma falha
        }
        Resolveu?.Invoke(SemCopia);
    }

    // A cópia fora do computador pode parar sem ninguém notar. Avisa na segunda falha seguida, porque ao ligar o PC
    // o aplicativo da nuvem demora a abrir, e a vigia tenta de novo um minuto depois. Na cópia manual, quem pediu já vê a resposta.
    void ContarDaNuvem(List<Resultado> resultados, Motivo motivo, string pasta)
    {
        if (resultados.FirstOrDefault(r => r.FalhaExtra != "") is { } falha)
        {
            lock (_um)
            {
                _nuvem = pasta;
                if (motivo == Motivo.Manual || ++_semNuvem != 2) return;
            }
            Avisar(SemNuvem, $"{falha.Mundo.Nome} está guardado no computador, mas não na nuvem. {falha.FalhaExtra}");
        }
        else if (resultados.Any(r => r.Situacao != Situacao.Falhou))
        {
            lock (_um) _semNuvem = 0;
            Resolveu?.Invoke(SemNuvem);
        }
    }

    void ProcurarQuebrados(Ajustes ajustes)
    {
        try
        {
            var agora = Acervo.Quebrados(ajustes);
            _quebrados.IntersectWith(agora);
            foreach (var nome in agora.Where(_quebrados.Add).Select(p => Path.GetFileName(p)))
            {
                var texto = "O arquivo principal deste mundo (level.dat) sumiu, e o Minecraft não o mostra mais. Abra o Estrato e volte para uma cópia.";
                diario.Anotar(Diario.Tipo.Aviso, $"{nome}: {texto}");
                Avisar(nome, texto);
            }
        }
        // As cópias já foram feitas; procura de novo na próxima vez
        catch (Exception e) when (Falha.Prevista(e)) { diario.Anotar(Diario.Tipo.Erro, $"Não consegui verificar se algum mundo perdeu o arquivo principal. {e.Message}"); }
    }
}
