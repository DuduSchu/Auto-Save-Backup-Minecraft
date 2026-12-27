using Estrato.Core;

namespace Estrato;

/// <summary>Liga a janela ao motor: guarda os ajustes, roda a vigia e faz uma operação por vez.</summary>
public sealed class Central
{
    readonly string _dados;
    readonly SemaphoreSlim _umaPorVez = new(1);
    readonly Lock _gravando = new();   // só quem muda os ajustes espera; ler nunca espera pelo disco
    volatile Ajustes _ajustes;
    CancellationTokenSource? _parar;

    public Diario Diario { get; }
    public Vigia? Vigia { get; private set; }
    public ISonda Sonda { get; init; } = new SondaDoWindows();
    /// <summary>Os ajustes que valem agora. Não altere este objeto: use <see cref="Mudar"/>.</summary>
    public Ajustes Ajustes => _ajustes;
    public bool Ocupado => _umaPorVez.CurrentCount == 0;
    public string Dados => _dados;

    public event Action? Mudou;                          // a lista de mundos ou os ajustes mudaram
    public event Action<Progresso?>? Andou;              // nada = terminou
    public event Action<string, string, bool>? Avisou;   // título, texto, é importante?
    public event Action<string>? Resolveu;               // o aviso com este título não vale mais

    public Central(string dados)
    {
        _dados = dados;
        Diario = new Diario(Path.Combine(dados, "diario.log"));
        _ajustes = Ajustes.Ler(Path.Combine(dados, "ajustes.json"));
        if (_ajustes.Configurado) Launchers.Completar(_ajustes);
    }

    /// <summary>
    /// O caminho para mudar um ajuste: altera uma cópia do que vale agora, grava e só então passa a valer.
    /// Uma mudança por vez, para duas ao mesmo tempo não se desfazerem. Se algo falhar, nada muda.
    /// </summary>
    public void Mudar(Action<Ajustes> mudar, bool validar = false)
    {
        lock (_gravando)
        {
            var novos = _ajustes.Clonar();
            mudar(novos);
            if (validar) novos.Validar();
            Trocar(novos);
        }
        Mudou?.Invoke();
    }

    /// <summary>Troca todos os ajustes de uma vez. É para a primeira abertura, quando ainda não há nenhum.</summary>
    public void Salvar(Ajustes novos)
    {
        lock (_gravando) Trocar(novos);
        Mudou?.Invoke();
    }

    void Trocar(Ajustes novos)
    {
        novos.Gravar(Path.Combine(_dados, "ajustes.json"));
        _ajustes = novos;
    }

    /// <summary>Começa a vigia. Roda até o programa fechar; só age quando a cópia automática está ligada.</summary>
    public void Vigiar()
    {
        if (Vigia is not null) return;
        try
        {
            foreach (var nome in Restauracao.DesfazerPendencias(Ajustes))
            {
                Diario.Anotar(Diario.Tipo.Aviso, $"Uma restauração parou no meio. Recoloquei o mundo {nome} como estava antes dela.");
                Avisou?.Invoke("Mundo recolocado", $"A restauração de {nome} parou no meio. O mundo voltou a ser o de antes.", true);
            }
        }
        catch (Exception e) when (Falha.Prevista(e))
        {
            Diario.Anotar(Diario.Tipo.Erro, e.Message);
            Avisou?.Invoke("Restauração interrompida", e.Message, true);
        }

        Vigia = new Vigia(Sonda, () => Ajustes, (motivo, minutos, sessao) => Copiar(motivo, minutos, sessao, null).GetAwaiter().GetResult(), _dados);
        Vigia.Avisou += t => Diario.Anotar(Diario.Tipo.Info, t);
        Vigia.Falhou += t => { Diario.Anotar(Diario.Tipo.Erro, t); AvisarFalha("", t); };
        new Thread(() =>
        {
            try { Restauracao.LimparPreparos(Ajustes); }
            catch (Exception e) when (Falha.Prevista(e)) { }   // só libera espaço; tenta de novo na próxima vez
            while (true)
            {
                if (Ajustes is { Configurado: true, CopiaAutomatica: true }) Vigia.Passo();
                LimparPorTempo();
                Thread.Sleep(5000);
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Vigia" }.Start();
        // A ronda lê uma cópia inteira, então fica à parte: não atrasa a vigia nem ocupa a vez de quem pedir algo
        var ronda = new Ronda(_dados, () => Ajustes, () => !Ocupado && Vigia.Estado == Estado.Vigiando && !Sonda.JogoAberto(), Ociosidade.Agora);
        new Thread(() => { while (true) { Rondar(ronda); Thread.Sleep(30_000); } }) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "Ronda" }.Start();
    }

    /// <summary>Um passo da ronda das cópias. Se achar um estrago novo, avisa.</summary>
    public void Rondar(Ronda ronda)
    {
        try
        {
            if (ronda.Passo() is not { } a) return;
            var dia = a.Copia.Data.ToString("dd/MM/yyyy 'às' HH:mm");
            if (a.Exame.Saude == Saude.Integra) Diario.Anotar(Diario.Tipo.Info, $"{a.Mundo}: na ronda, reli a cópia de {dia} e ela está íntegra.");
            else if (a.Exame.Saude == Saude.SemResposta) { Diario.Anotar(Diario.Tipo.Aviso, $"{a.Mundo}: a ronda não conseguiu ler a cópia de {dia} e tenta de novo depois. {a.Exame.Problema}"); return; }
            else if (a.Novidade) AvisarEstrago(a.Mundo, a.Copia, a.Exame.Problema, a.OutraBoa, a.NoJogo);
            Mudou?.Invoke();
        }
        catch (Exception e) { Diario.Anotar(Diario.Tipo.Erro, $"A ronda das cópias parou e tenta de novo depois. {e.Message}"); }   // nunca derruba o programa
    }

    void AvisarEstrago(string mundo, Copia copia, string problema, Copia? outra, bool noJogo)
    {
        var texto = $"A cópia de {copia.Data:dd/MM/yyyy 'às' HH:mm} estragou, e o disco das cópias pode estar com defeito. "
            + (outra is null ? "Não há outra cópia boa deste mundo. " + (noJogo ? "Abra o Estrato e clique em Copiar agora." : "Não a exclua, porque o mundo não está mais no jogo.") : $"A de {outra.Data:dd/MM/yyyy 'às' HH:mm} continua valendo.");
        Diario.Anotar(Diario.Tipo.Erro, $"{mundo}: {texto} {problema}");
        Avisou?.Invoke(mundo, texto, true);
    }

    long _proximaLimpeza;

    // Uma vez por hora confere se alguma cópia passou do limite de tempo. Nunca com o jogo aberto ou outra tarefa em andamento.
    void LimparPorTempo()
    {
        if (Ajustes is not { Configurado: true, DiasDeIdade: > 0 } || Environment.TickCount64 < _proximaLimpeza || Ocupado || Vigia!.Estado != Estado.Vigiando) return;
        _proximaLimpeza = Environment.TickCount64 + 3_600_000;
        try
        {
            if (!new RelogioDeConfianca(Path.Combine(_dados, "relogio.json")).Confiavel(DateTime.UtcNow)) return;
            var sairam = Sozinho((_, _) => Limpeza.ApagarVencidas(Ajustes, DateTime.Now), avisar: false).GetAwaiter().GetResult();
            foreach (var s in sairam)
                Diario.Anotar(Diario.Tipo.Info, $"{s.Mundo}: apaguei a cópia de {s.Copia.Data:dd/MM/yyyy 'às' HH:mm}{(s.NaNuvem ? " da nuvem" : "")}, que passou do limite de tempo.");
            if (sairam.Count > 0) Mudou?.Invoke();
        }
        catch (Exception e) when (Falha.Prevista(e)) { Diario.Anotar(Diario.Tipo.Info, $"A limpeza por tempo fica para depois. {e.Message}"); }
    }

    // ---------- Lista ----------

    public Task<List<ItemDaLista>> Listar() => Task.Run(() => Acervo.Listar(Ajustes));

    // ---------- Operações ----------

    async Task<T> Sozinho<T>(Func<IProgress<Progresso>, CancellationToken, T> tarefa, bool avisar = true)
    {
        await _umaPorVez.WaitAsync().ConfigureAwait(false);
        using var parar = _parar = new CancellationTokenSource();
        try { return await Task.Run(() => tarefa(new Repasse(this), parar.Token)).ConfigureAwait(false); }
        finally
        {
            _parar = null;
            // Copiar um mundo grande usa centenas de MB, e o programa fica aberto o dia todo: devolve ao Windows
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive);
            _umaPorVez.Release();
            Andou?.Invoke(null);
            if (avisar) Mudou?.Invoke();
        }
    }

    // Avisa a janela no máximo 20 vezes por segundo
    sealed class Repasse(Central central) : IProgress<Progresso>
    {
        long _ultima;
        public void Report(Progresso p)
        {
            var agora = Environment.TickCount64;
            if (agora - Interlocked.Read(ref _ultima) < 50 && p.Feito < p.Total) return;
            Interlocked.Exchange(ref _ultima, agora);
            central.Andou?.Invoke(p);
        }
    }

    public void Cancelar() { try { _parar?.Cancel(); } catch (ObjectDisposedException) { } }

    public Task<List<Resultado>> Copiar(Motivo motivo, double minutos = -1, string sessao = "", string? soEste = null) => Sozinho((progresso, parar) =>
    {
        try
        {
            var resultados = new Protecao(Ajustes).Copiar(motivo, minutos, sessao, soEste, progresso, parar);
            Resolver("");
            foreach (var r in resultados) Contar(r, motivo);
            ContarDaNuvem(resultados, motivo);
            if (soEste is null) ProcurarQuebrados();
            return resultados;
        }
        catch (Exception e) when (Falha.Prevista(e))
        {
            Diario.Anotar(Diario.Tipo.Erro, $"A cópia não foi feita. {e.Message}");
            if (motivo != Motivo.Manual && e is not Falha { Tipo: TipoDeFalha.EmUso }) AvisarFalha("", e.Message);
            throw;
        }
    });

    const string SemCopia = "A cópia não foi feita", SemNuvem = "A nuvem ficou sem a cópia";

    // As falhas já avisadas, por mundo ("" = a cópia inteira). Cada uma avisa uma vez, até aquele mundo ficar em dia.
    readonly Dictionary<string, string> _falhas = new(StringComparer.OrdinalIgnoreCase);

    void AvisarFalha(string onde, string texto)
    {
        var igual = string.Concat(texto.Where(c => !char.IsDigit(c)));   // o espaço livre muda a cada tentativa, mas a falha é a mesma
        lock (_falhas)
        {
            if (_falhas.GetValueOrDefault(onde) == igual) return;
            _falhas[onde] = igual;
        }
        Avisou?.Invoke(SemCopia, texto, true);
    }

    void Resolver(string onde)
    {
        lock (_falhas) if (!_falhas.Remove(onde) || _falhas.Count > 0) return;
        Resolveu?.Invoke(SemCopia);
    }

    /// <summary>Os mundos em que a última cópia falhou, pela pasta; "" = a cópia inteira.</summary>
    public List<string> FalhasDaCopia { get { lock (_falhas) return [.. _falhas.Keys]; } }
    public bool NuvemFalhando => Volatile.Read(ref _nuvemFalhou) >= 2;

    int _nuvemFalhou;   // quantas vezes seguidas
    // A cópia fora do computador pode parar sem ninguém notar. Avisa na segunda falha seguida, porque ao ligar o PC
    // o aplicativo da nuvem demora a abrir, e a vigia tenta de novo um minuto depois. Na cópia manual, quem pediu já vê a resposta.
    void ContarDaNuvem(List<Resultado> resultados, Motivo motivo)
    {
        if (resultados.FirstOrDefault(r => r.FalhaExtra != "") is { } falha)
        {
            if (motivo != Motivo.Manual && ++_nuvemFalhou == 2)
                Avisou?.Invoke(SemNuvem, $"{falha.Mundo.Nome} está guardado no computador, mas não na nuvem. {falha.FalhaExtra}", true);
        }
        else if (resultados.Any(r => r.Situacao != Situacao.Falhou))
        {
            _nuvemFalhou = 0;
            Resolveu?.Invoke(SemNuvem);
        }
    }

    readonly HashSet<string> _quebrados = new(StringComparer.OrdinalIgnoreCase);
    void ProcurarQuebrados()
    {
        try
        {
            var agora = Acervo.Quebrados(Ajustes);
            _quebrados.IntersectWith(agora);
            foreach (var nome in agora.Where(_quebrados.Add).Select(p => Path.GetFileName(p)))
            {
                var texto = "O arquivo principal deste mundo (level.dat) sumiu, e o Minecraft não o mostra mais. Abra o Estrato e volte para uma cópia.";
                Diario.Anotar(Diario.Tipo.Aviso, $"{nome}: {texto}");
                Avisou?.Invoke(nome, texto, true);
            }
        }
        // As cópias já foram feitas; procura de novo na próxima vez
        catch (Exception e) when (Falha.Prevista(e)) { Diario.Anotar(Diario.Tipo.Erro, $"Não consegui verificar se algum mundo perdeu o arquivo principal. {e.Message}"); }
    }

    void Contar(Resultado r, Motivo motivo)
    {
        var nome = r.Mundo.Nome;
        if (r.Situacao != Situacao.Falhou) Resolver(r.Mundo.Pasta);
        switch (r.Situacao)
        {
            case Situacao.Copiou:
                Diario.Anotar(r.Aviso == "" ? Diario.Tipo.Copia : Diario.Tipo.Aviso, $"{nome}: {r.Texto}{(r.Aviso == "" ? "" : " " + r.Aviso)}");
                if (r.Aviso != "") Avisou?.Invoke(nome, r.Aviso, true);
                else if (motivo != Motivo.Manual) Avisou?.Invoke("Nova camada guardada", $"{nome}. {r.Texto}", false);
                break;
            case Situacao.Pulou: Diario.Anotar(Diario.Tipo.Info, $"{nome}: sem cópia nova. {r.Texto} Conta para a próxima."); break;
            case Situacao.Falhou:
                Diario.Anotar(Diario.Tipo.Erro, $"{nome}: a cópia não foi feita. {r.Texto}");
                if (motivo != Motivo.Manual && !r.EmUso) AvisarFalha(r.Mundo.Pasta, $"{nome}: {r.Texto}");
                break;
        }
        foreach (var c in r.Sairam) Diario.Anotar(Diario.Tipo.Info, $"{nome}: apaguei a cópia de {c.Data:dd/MM/yyyy 'às' HH:mm}, que passou do limite de dias.");
        if (r.FalhaExtra != "") Diario.Anotar(Diario.Tipo.Erro, $"{nome}: está guardado no computador, mas não na nuvem. {r.FalhaExtra}");
    }

    public Task<string?> Restaurar(Copia copia, string mundo) => Sozinho((progresso, parar) =>
    {
        var guardado = new Restauracao(Sonda.JogoAberto).Restaurar(copia.Arquivo, Ajustes, progresso, parar);
        Diario.Anotar(Diario.Tipo.Copia, $"{mundo}: voltou para a cópia de {copia.Data:dd/MM/yyyy 'às' HH:mm}." + (guardado is null ? "" : $" O mundo que estava lá ficou guardado em {guardado}"));
        return guardado;
    });

    /// <summary>Traz de volta todos os mundos que têm cópia e não estão no jogo.</summary>
    public Task<List<Volta>> Reencontrar() => Sozinho((progresso, parar) =>
    {
        var voltas = Reencontro.Trazer(Ajustes, Sonda.JogoAberto, progresso, parar);
        foreach (var v in voltas)
            if (v.Problema == "") Diario.Anotar(Diario.Tipo.Copia, $"{v.Nome}: voltou para o jogo com a cópia de {v.Copia!.Data:dd/MM/yyyy 'às' HH:mm}.");
            else Diario.Anotar(Diario.Tipo.Aviso, $"{v.Nome}: não voltou para o jogo. Motivo: {v.Problema}");
        return voltas;
    });

    public Task<bool> Voltar(string pasta, string guardado) => Sozinho((_, _) =>
    {
        new Restauracao(Sonda.JogoAberto).Voltar(pasta, guardado);
        Diario.Anotar(Diario.Tipo.Copia, $"{Path.GetFileName(pasta)}: restauração desfeita.");
        return true;
    });

    public Task<string> AbrirComoNovo(Copia copia, string escolhido) => Sozinho((progresso, parar) =>
    {
        var nome = Restauracao.AbrirComoNovo(copia.Arquivo, escolhido, Ajustes, progresso, parar);
        // Um mundo tirado de uma cópia não precisa ser copiado de novo
        var pasta = Path.Combine(Restauracao.PastaDosMundos(copia.Arquivo, Ajustes), nome);
        Mudar(a => a.TirarDaProtecao(pasta));
        Diario.Anotar(Diario.Tipo.Copia, $"Criei o mundo {nome} a partir da cópia.");
        return nome;
    });

    /// <summary>Relê a cópia do disco e guarda o resultado. Devolve o problema achado, ou vazio se ela está íntegra.</summary>
    public Task<string> Conferir(ItemDaLista item, Copia copia) => Sozinho((progresso, parar) =>
    {
        var exame = Ronda.Examinar(copia.Arquivo, progresso, parar);
        if (exame.Saude == Saude.SemResposta) throw new Falha(exame.Problema);
        if (Deposito.Procurar(Ajustes.Destino, item.Pasta) is { } deposito)
            try { Acervo.AnotarConferencia(Ajustes, deposito, copia, exame.Problema); }
            catch (Exception e) when (Falha.Prevista(e)) { Diario.Anotar(Diario.Tipo.Aviso, $"Não consegui guardar o resultado da conferência. {e.Message}"); }   // a pessoa ainda vê a resposta
        if (exame.Problema != "") Diario.Anotar(Diario.Tipo.Erro, $"{item.Nome}: a cópia de {copia.Data:dd/MM/yyyy 'às' HH:mm} não passou na conferência. {exame.Problema}");
        else Diario.Anotar(Diario.Tipo.Info, $"{item.Nome}: conferi a cópia de {copia.Data:dd/MM/yyyy 'às' HH:mm} e ela está íntegra.");
        return exame.Problema;
    });

    /// <summary>Muda a nota ou o "fixada" de uma cópia, com a trava, para não esbarrar em uma cópia em andamento.</summary>
    public Task<bool> Marcar(ItemDaLista item, Copia copia, bool? fixar = null, string? nota = null) => Sozinho((_, _) =>
    {
        Acervo.Marcar(Ajustes, item.Pasta, copia, fixar, nota);
        return true;
    }, avisar: fixar is not null);   // uma nota não muda a tela, que já mostra o que foi escrito

    /// <summary>Exclui uma cópia a pedido da pessoa. Vai para a Lixeira; a da nuvem, se houver, continua lá.</summary>
    public Task<bool> Excluir(ItemDaLista item, Copia copia) => Sozinho((_, _) =>
    {
        Acervo.Excluir(Ajustes, copia);
        Diario.Anotar(Diario.Tipo.Info, $"{item.Nome}: a cópia de {copia.Data:dd/MM/yyyy 'às' HH:mm} foi excluída a pedido.");
        return true;
    });
}
