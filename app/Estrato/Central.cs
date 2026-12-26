using Estrato.Core;

namespace Estrato;

public enum Protecoes { Protegido, SemCopia, Apagado, Fora }

/// <summary>Um mundo como aparece na lista: o que está no jogo e as cópias dele.</summary>
public sealed record ItemDaLista(string Nome, string Pasta, Protecoes Protecao, FichaDoMundo Ficha, List<Copia> Copias, bool NoJogo)
{
    public string Titulo => Ficha.Titulo is "" ? Nome : Ficha.Titulo;
}

/// <summary>Liga a janela ao motor: guarda os ajustes, roda a vigia e faz uma operação por vez.</summary>
public sealed class Central
{
    readonly string _dados;
    readonly SemaphoreSlim _umaPorVez = new(1);
    readonly Lock _dosAjustes = new();
    Ajustes _ajustes;
    CancellationTokenSource? _parar;

    public Diario Diario { get; }
    public Vigia? Vigia { get; private set; }
    public ISonda Sonda { get; init; } = new SondaDoWindows();
    public Ajustes Ajustes { get { lock (_dosAjustes) return _ajustes; } }
    public bool Ocupado => _umaPorVez.CurrentCount == 0;
    public string Dados => _dados;

    public event Action? Mudou;                          // a lista de mundos ou os ajustes mudaram
    public event Action<Progresso?>? Andou;              // nada = terminou
    public event Action<string, string, bool>? Avisou;   // título, texto, é importante?

    public Central(string dados)
    {
        _dados = dados;
        Diario = new Diario(Path.Combine(dados, "diario.log"));
        _ajustes = Ajustes.Ler(Path.Combine(dados, "ajustes.json"));
        if (_ajustes.Configurado) Launchers.Completar(_ajustes);
    }

    public void Salvar(Ajustes novos)
    {
        lock (_dosAjustes)
        {
            novos.Gravar(Path.Combine(_dados, "ajustes.json"));
            _ajustes = novos;
        }
        Mudou?.Invoke();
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
        catch (Exception e) when (e is Falha or IOException or UnauthorizedAccessException) { Diario.Anotar(Diario.Tipo.Erro, e.Message); }

        Vigia = new Vigia(Sonda, () => Ajustes, (motivo, minutos, sessao) => Copiar(motivo, minutos, sessao, null).GetAwaiter().GetResult(), _dados);
        Vigia.Avisou += t => Diario.Anotar(Diario.Tipo.Info, t);
        new Thread(() =>
        {
            while (true)
            {
                if (Ajustes is { Configurado: true, CopiaAutomatica: true }) Vigia.Passo();
                LimparPorTempo();
                Thread.Sleep(5000);
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Vigia" }.Start();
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
        catch (Exception e) when (e is Falha or IOException or UnauthorizedAccessException) { Diario.Anotar(Diario.Tipo.Info, $"A limpeza por tempo fica para depois. {e.Message}"); }
    }

    // ---------- Lista ----------

    public Task<List<ItemDaLista>> Listar() => Task.Run(() =>
    {
        var ajustes = Ajustes;
        var itens = new List<ItemDaLista>();
        List<Deposito> depositos;
        try { depositos = Deposito.Listar(ajustes.Destino); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { depositos = []; }
        foreach (var m in Mundos.Listar(ajustes))
        {
            var d = depositos.FirstOrDefault(d => Arquivos.MesmoCaminho(d.Origem, m.Pasta));
            var copias = d?.Copias() ?? [];
            var fora = ajustes.MundosFora.Any(f => Arquivos.MesmoCaminho(f, m.Pasta));
            itens.Add(new(m.Nome, m.Pasta, fora ? Protecoes.Fora : copias.Count > 0 ? Protecoes.Protegido : Protecoes.SemCopia,
                Mundos.LerFicha(m.Pasta), copias, true));
        }
        // Cópias de mundos que saíram do jogo continuam aqui, prontas para voltar
        foreach (var d in depositos.Where(d => !itens.Any(i => Arquivos.MesmoCaminho(i.Pasta, d.Origem))))
        {
            var copias = d.Copias();
            if (copias.Count == 0) continue;
            var nome = copias.FirstOrDefault(c => c.Problema == "")?.Manifesto.mundo ?? Path.GetFileName(d.Pasta);
            var existe = Directory.Exists(d.Origem);
            itens.Add(new(nome, d.Origem, existe ? Protecoes.Fora : Protecoes.Apagado,
                existe ? Mundos.LerFicha(d.Origem) : new FichaDoMundo { Titulo = nome, Versao = copias[0].Manifesto.versao }, copias, false));
        }
        return itens.OrderBy(i => i.Protecao switch { Protecoes.Apagado => 1, Protecoes.Fora => 2, _ => 0 }).ThenByDescending(i => i.Ficha.UltimaVez ?? i.Copias.FirstOrDefault()?.Data).ToList();
    });

    // ---------- Operações ----------

    async Task<T> Sozinho<T>(Func<IProgress<Progresso>, CancellationToken, T> tarefa, bool avisar = true)
    {
        await _umaPorVez.WaitAsync().ConfigureAwait(false);
        using var parar = _parar = new CancellationTokenSource();
        try { return await Task.Run(() => tarefa(new Repasse(this), parar.Token)).ConfigureAwait(false); }
        finally
        {
            _parar = null;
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
            foreach (var r in resultados) Contar(r, motivo);
            return resultados;
        }
        catch (Exception e) when (e is Falha or IOException or UnauthorizedAccessException)
        {
            Diario.Anotar(Diario.Tipo.Erro, $"A cópia não foi feita. {e.Message}");
            if (motivo != Motivo.Manual && e is not Falha { Tipo: TipoDeFalha.EmUso }) AvisarFalha(e.Message);
            throw;
        }
    });

    string _ultimaFalha = "";
    void AvisarFalha(string texto)   // a mesma falha repetida avisa uma vez só
    {
        if (_ultimaFalha == texto) return;
        _ultimaFalha = texto;
        Avisou?.Invoke("A cópia não foi feita", texto, true);
    }

    void Contar(Resultado r, Motivo motivo)
    {
        var nome = r.Mundo.Nome;
        switch (r.Situacao)
        {
            case Situacao.Copiou:
                _ultimaFalha = "";
                Diario.Anotar(r.Aviso == "" ? Diario.Tipo.Copia : Diario.Tipo.Aviso, $"{nome}: {r.Texto}{(r.Aviso == "" ? "" : " " + r.Aviso)}");
                if (r.Aviso != "") Avisou?.Invoke(nome, r.Aviso, true);
                else if (motivo != Motivo.Manual) Avisou?.Invoke("Nova camada guardada", $"{nome}. {r.Texto}", false);
                break;
            case Situacao.Pulou: Diario.Anotar(Diario.Tipo.Info, $"{nome}: sem cópia nova. {r.Texto} Conta para a próxima."); break;
            case Situacao.Falhou:
                Diario.Anotar(Diario.Tipo.Erro, $"{nome}: a cópia não foi feita. {r.Texto}");
                if (motivo != Motivo.Manual && !r.EmUso) AvisarFalha($"{nome}: {r.Texto}");
                break;
        }
        foreach (var c in r.Sairam) Diario.Anotar(Diario.Tipo.Info, $"{nome}: apaguei a cópia de {c.Data:dd/MM/yyyy 'às' HH:mm}, que passou do limite de dias.");
        if (r.FalhaExtra != "") Diario.Anotar(Diario.Tipo.Erro, $"{nome}: a cópia principal está boa, mas a da nuvem falhou. {r.FalhaExtra}");
    }

    public Task<string?> Restaurar(Copia copia, string mundo) => Sozinho((progresso, parar) =>
    {
        var guardado = new Restauracao(Sonda.JogoAberto).Restaurar(copia.Arquivo, Ajustes, progresso, parar);
        Diario.Anotar(Diario.Tipo.Copia, $"{mundo}: voltou para a cópia de {copia.Data:dd/MM/yyyy 'às' HH:mm}." + (guardado is null ? "" : $" O mundo que estava lá ficou guardado em {guardado}"));
        return guardado;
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
        var novos = Ajustes.Clonar();
        var pasta = Path.Combine(Path.GetDirectoryName(copia.Manifesto.origem)!, nome);
        if (!novos.MundosFora.Any(f => Arquivos.MesmoCaminho(f, pasta))) novos.MundosFora.Add(pasta);
        Salvar(novos);
        Diario.Anotar(Diario.Tipo.Copia, $"Criei o mundo {nome} a partir da cópia.");
        return nome;
    });

    public Task<bool> Conferir(Copia copia, string mundo) => Sozinho((progresso, parar) =>
    {
        FormatoDaCopia.Conferir(copia.Arquivo, progresso, parar);
        Diario.Anotar(Diario.Tipo.Info, $"{mundo}: conferi a cópia de {copia.Data:dd/MM/yyyy 'às' HH:mm} e ela está íntegra.");
        return true;
    });

    /// <summary>Muda a nota ou o "fixada" de uma cópia, com a trava, para não esbarrar em uma cópia em andamento.</summary>
    public Task<bool> Marcar(ItemDaLista item, Copia copia, bool? fixar = null, string? nota = null) => Sozinho((_, _) =>
    {
        using var trava = Trava.Pegar(Arquivos.CaminhoReal(Ajustes.Destino));
        var deposito = Deposito.Procurar(Ajustes.Destino, item.Pasta) ?? throw new Falha("Não achei a pasta das cópias deste mundo.");
        if (nota is not null) deposito.Anotar(copia.Nome, nota);
        if (fixar is { } f) deposito.Fixar(copia, f);
        ListaDeCopias.Atualizar(Ajustes);
        return true;
    }, avisar: fixar is not null);   // uma nota não muda a tela, que já mostra o que foi escrito

    /// <summary>Exclui uma cópia a pedido da pessoa. Vai para a Lixeira; a da nuvem, se houver, continua lá.</summary>
    public Task<bool> Excluir(ItemDaLista item, Copia copia) => Sozinho((_, _) =>
    {
        using var trava = Trava.Pegar(Arquivos.CaminhoReal(Ajustes.Destino));
        if (!File.Exists(copia.Arquivo)) throw new Falha("Esta cópia já não está na pasta.");
        Arquivos.MandarParaLixeira(copia.Arquivo);
        ListaDeCopias.Atualizar(Ajustes);
        Diario.Anotar(Diario.Tipo.Info, $"{item.Nome}: a cópia de {copia.Data:dd/MM/yyyy 'às' HH:mm} foi excluída a pedido.");
        return true;
    });
}
