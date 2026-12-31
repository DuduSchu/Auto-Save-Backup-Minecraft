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
    readonly DiscoDasCopias _discos;
    readonly Ficha<List<Socorro>> _socorro;
    readonly List<Socorro> _pendentes;   // os pedidos de socorro que esperam o jogo fechar, um por mundo

    public Diario Diario { get; }
    public Avisos Avisos { get; }
    public Vigia? Vigia { get; private set; }
    public ISonda Sonda { get; init; } = new SondaDoWindows();
    /// <summary>Os ajustes que valem agora. Não altere este objeto: use <see cref="Mudar"/>.</summary>
    public Ajustes Ajustes => _ajustes;
    public bool Ocupado => _umaPorVez.CurrentCount == 0;
    public string Dados => _dados;

    public event Action? Mudou;                          // a lista de mundos ou os ajustes mudaram
    public event Action<Progresso?>? Andou;              // nada = terminou
    public event Action<Socorro>? Socorreu;              // o jogo fechou depois de um "Deu ruim!": hora de oferecer a volta

    public Central(string dados, Func<IReadOnlyList<Volume>>? volumes = null)
    {
        _dados = dados;
        Diario = new Diario(Path.Combine(dados, "diario.log"));
        Avisos = new Avisos(Diario);
        _discos = new(Path.Combine(dados, "discos.json"), volumes);
        _socorro = new(Path.Combine(dados, "socorro.json"));
        _pendentes = [.. (_socorro.Ou([]) ?? []).Where(s => s is { Mundo: not null, Nome: not null, Copia: not null })];   // o PC pode ter desligado antes de o jogo fechar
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
        Avisos.Conferir(Ajustes);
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
                Avisos.Avisar("Mundo recolocado", $"A restauração de {nome} parou no meio. O mundo voltou a ser o de antes.");
            }
        }
        catch (Exception e) when (Falha.Prevista(e))
        {
            Diario.Anotar(Diario.Tipo.Erro, e.Message);
            Avisos.Avisar("Restauração interrompida", e.Message);
        }

        Vigia = new Vigia(Sonda, () => Ajustes, (motivo, minutos, sessao) => Copiar(motivo, minutos, sessao, null).GetAwaiter().GetResult(), _dados);
        Vigia.Avisou += t => Diario.Anotar(Diario.Tipo.Info, t);
        Vigia.Falhou += t => { Diario.Anotar(Diario.Tipo.Erro, t); Avisos.Falhou("", t); };
        new Thread(() =>
        {
            try { Restauracao.LimparPreparos(Ajustes); }
            catch (Exception e) when (Falha.Prevista(e)) { }   // só libera espaço; tenta de novo na próxima vez
            while (true)
            {
                ProcurarDiscosDeVezEmQuando();
                OferecerSocorro();   // antes da vigia, que pode passar minutos copiando
                if (Ajustes is { Configurado: true, CopiaAutomatica: true }) Vigia.Passo();
                else Vigia.Descansar();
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
            else if (a.Novidade) Avisos.Estragou(a.Mundo, a.Copia, a.Exame.Problema, a.OutraBoa, a.NoJogo);
            Mudou?.Invoke();
        }
        catch (Exception e) { Diario.Anotar(Diario.Tipo.Erro, $"A ronda das cópias parou e tenta de novo depois. {e.Message}"); }   // nunca derruba o programa
    }

    // ---------- O disco das cópias ----------

    readonly Lock _procurando = new();
    readonly HashSet<string> _estranhos = new(StringComparer.OrdinalIgnoreCase);   // pastas em que já avisei que o disco é outro
    string _letras = "";
    int _procuras;
    long _proximaProcura;

    // Olhar as letras não acorda nenhum disco, então só procura quando elas mudam. Um disco que acabou de chegar pode
    // demorar a responder: se falta algum, tenta mais algumas vezes e depois deixa os outros discos dormirem.
    void ProcurarDiscosDeVezEmQuando()
    {
        if (!Ajustes.Configurado) return;
        try
        {
            var letras = Letras();
            if (letras != _letras) (_letras, _procuras, _proximaProcura) = (letras, 10, 0);
            if (_procuras == 0 || Environment.TickCount64 < _proximaProcura) return;
            (_procuras, _proximaProcura) = (_procuras - 1, Environment.TickCount64 + 30_000);
            if (ProcurarDiscos()) _procuras = 0;
        }
        catch (Exception e) when (Falha.Prevista(e)) { }   // o Windows não respondeu quais são as letras: olha de novo no próximo passo
    }

    static string Letras() => OperatingSystem.IsWindows() ? string.Concat(Environment.GetLogicalDrives()) : "/";

    /// <summary>
    /// Se o disco das cópias, ou o da segunda cópia, voltou com outra letra, passa a usar o endereço novo.
    /// Responde se todos estão ligados e no lugar.
    /// </summary>
    public bool ProcurarDiscos()
    {
        // É só uma ajuda: um erro aqui, qualquer que seja, não pode impedir uma cópia nem derrubar o programa
        try { lock (_procurando) return Procurar(); }
        catch (Exception e)
        {
            Diario.Anotar(Diario.Tipo.Erro, $"Não consegui procurar o disco das cópias. {e.Message}");
            return false;
        }
    }

    bool Procurar()
    {
        var (mudaram, todos) = (new List<(string De, string Para)>(), true);
        foreach (var pasta in Ajustes.Destinos().ToList())
            try
            {
                var (paradeiro, agora) = _discos.Procurar(pasta);
                if (paradeiro == Paradeiro.Mudou) mudaram.Add((pasta, agora));
                if (paradeiro is Paradeiro.Fora or Paradeiro.Outro) todos = false;
                if (paradeiro != Paradeiro.Outro) _estranhos.Remove(pasta);
                else if (_estranhos.Add(pasta))
                {
                    var texto = $"O disco em {Path.GetPathRoot(pasta)} não é o mesmo de antes, e suas cópias não estão nele. Se o disco certo estiver desligado, conecte-o. Senão, as próximas cópias ficam neste.";
                    Diario.Anotar(Diario.Tipo.Aviso, texto);
                    Avisos.Avisar("Este é outro disco", texto);
                }
            }
            catch (Exception e) when (Falha.Prevista(e)) { todos = false; }   // o disco pode ainda estar acordando
        if (mudaram.Count == 0) { _discos.Acompanhar([], Ajustes.Destinos()); return todos; }
        try
        {
            Mudar(a =>
            {
                // Os dois a partir do que valia: os discos podem ter trocado de letra entre si
                string Hoje(string pasta) => mudaram.FirstOrDefault(m => m.De == pasta).Para ?? pasta;
                (a.Destino, a.DestinoExtra) = (Hoje(a.Destino), Hoje(a.DestinoExtra));
            }, validar: true);
        }
        catch (Exception e) when (Falha.Prevista(e))
        {
            Diario.Anotar(Diario.Tipo.Erro, $"Achei o disco das cópias com outra letra, mas não consegui usar o endereço novo. {e.Message}");
            return false;
        }
        _discos.Acompanhar(mudaram, Ajustes.Destinos());
        foreach (var (de, para) in mudaram)
        {
            var texto = $"O disco das cópias mudou de letra. O que estava em {de} agora fica em {para}, com as mesmas cópias.";
            Diario.Anotar(Diario.Tipo.Aviso, texto);
            Avisos.Avisar("Achei o disco das cópias", texto, false);
        }
        Vigia?.DiscoVoltou();
        return todos;
    }

    // ---------- Deu ruim! ----------

    /// <summary>Fixa a última cópia boa do mundo que está sendo jogado e anota que, ao fechar o jogo, é para oferecer a volta.</summary>
    public Task<Socorro> DeuRuim() => Sozinho((_, _) =>
    {
        if (!Sonda.JogoAberto()) throw new Falha("Este botão é para usar com o Minecraft aberto. Com ele fechado, abra o Estrato e escolha a cópia para onde quer voltar.");
        var s = Socorro.Fixar(Ajustes, Vigia?.AbriuEm);
        lock (_pendentes)
        {
            _pendentes.RemoveAll(p => Arquivos.MesmoCaminho(p.Mundo, s.Mundo));
            _pendentes.Add(s);
            try { _socorro.Gravar(_pendentes); }
            catch (Exception e) when (Falha.Prevista(e)) { }   // só faz falta se o PC desligar antes de o jogo fechar
        }
        Diario.Anotar(Diario.Tipo.Aviso, $"{s.Nome}: deu ruim. Fixei a cópia de {s.Data:dd/MM/yyyy 'às' HH:mm} a pedido.");
        return s;
    });

    /// <summary>Se há pedidos de socorro e o jogo já fechou, oferece a volta de cada mundo, uma vez só.</summary>
    public void OferecerSocorro()
    {
        try
        {
            List<Socorro> pedidos;
            lock (_pendentes)
            {
                if (_pendentes.Count == 0 || !Ajustes.Configurado || Sonda.JogoAberto()) return;
                pedidos = [.. _pendentes];
                _pendentes.Clear();
                _socorro.Apagar();
            }
            foreach (var s in pedidos) Socorreu?.Invoke(s);
        }
        catch (Exception e) { Diario.Anotar(Diario.Tipo.Erro, $"Não consegui oferecer a volta. A cópia continua fixada. {e.Message}"); }   // nunca derruba o programa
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
            Andou?.Invoke(null);   // antes de dar a vez: senão apagaria o andamento de quem vem depois
            _umaPorVez.Release();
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
            if (_procuras > 0 || Letras() != _letras) ProcurarDiscos();   // a letra pode ter mudado há poucos segundos
            var resultados = new Protecao(Ajustes).Copiar(motivo, minutos, sessao, soEste, progresso, parar);
            if (!_discos.Conhece(Ajustes.Destinos())) ProcurarDiscos();   // com a primeira cópia pronta, já dá para guardar qual é o disco
            Avisos.Terminou(resultados, motivo, completa: soEste is null, Ajustes);
            return resultados;
        }
        catch (Exception e) when (Falha.Prevista(e))
        {
            Avisos.NaoTerminou(e, motivo);
            throw;
        }
    });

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
