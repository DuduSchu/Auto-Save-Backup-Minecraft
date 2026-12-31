using System.Text.Json;

namespace Estrato.Core;

public enum Estado { Vigiando, Jogando, EsperandoLauncher, EsperandoArquivos, Copiando, TentandoDeNovo }

/// <summary>Responde se o jogo e o launcher estão abertos. Trocada nos testes por uma de mentira.</summary>
public interface ISonda
{
    bool JogoAberto();
    bool LauncherAberto(Ajustes ajustes);
}

/// <summary>Sessão de jogo que ainda não teve cópia. Fica no disco para sobreviver a uma queda de luz.</summary>
public sealed class Sessao
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public double Minutos { get; set; }      // -1 = não se sabe quando o jogo abriu
    public bool Fechada { get; set; }        // o jogo fechou normalmente
}

/// <summary>
/// A cópia automática. A cada passo olha o jogo e decide: jogo e launcher fechados, arquivos
/// parados, então copia. Só lê a pasta do jogo.
/// </summary>
public sealed class Vigia
{
    public static readonly TimeSpan SemGravacao = TimeSpan.FromSeconds(10), Pausa = TimeSpan.FromMinutes(1), PausaLonga = TimeSpan.FromMinutes(30);

    readonly ISonda _sonda;
    readonly TimeProvider _tempo;
    readonly Func<Ajustes> _ajustes;
    readonly Func<Motivo, double, string, List<Resultado>> _copiar;
    readonly Func<Ajustes, string> _retratar;
    readonly string _arquivoDaSessao;

    Sessao? _sessao;
    Motivo? _falta;                 // a cópia que falta fazer
    bool _jogando, _primeiro = true;
    string? _aoComecar;
    long _abriu;                    // quando o jogo abriu, no relógio que não muda com o horário do PC
    long? _launcherDesde, _paradoDesde;
    string _retrato = "";
    DateTimeOffset _proxima;
    int _falhas;

    public Estado Estado { get; private set; } = Estado.Vigiando;
    /// <summary>A pessoa pediu para não esperar o launcher desta vez.</summary>
    public bool IgnorarLauncher { get; set; }
    /// <summary>Quando o jogo que está aberto abriu; nada se está fechado ou se já estava aberto antes do Estrato.</summary>
    public DateTime? AbriuEm { get; private set; }
    public event Action<string>? Avisou, Falhou;

    public Vigia(ISonda sonda, Func<Ajustes> ajustes, Func<Motivo, double, string, List<Resultado>> copiar, string pastaDeDados,
        TimeProvider? tempo = null, Func<Ajustes, string>? retratar = null)
    {
        (_sonda, _ajustes, _copiar, _tempo) = (sonda, ajustes, copiar, tempo ?? TimeProvider.System);
        _retratar = retratar ?? Retratar;
        _arquivoDaSessao = Path.Combine(pastaDeDados, "sessao.json");
        _sessao = LerSessao();
        // O jogo fechou bem, mas o PC foi desligado antes da cópia: é uma cópia normal, não suspeita.
        // Sem sessão pendente, confere uma vez se algo mudou com o Estrato fechado.
        _falta = _sessao is { Fechada: false } ? Motivo.Inicializacao : Motivo.Fechamento;
        // Quem escuta os avisos só se liga depois de criar a vigia: este espera o primeiro passo
        if (_falta == Motivo.Inicializacao) _aoComecar = "A última sessão terminou sem o jogo fechar direito. Vou guardar o mundo como está, sem apagar nenhuma cópia.";
        _proxima = _tempo.GetUtcNow();
    }

    Sessao? LerSessao()
    {
        if (!File.Exists(_arquivoDaSessao)) return null;
        try { return JsonSerializer.Deserialize<Sessao>(File.ReadAllText(_arquivoDaSessao)); }
        catch (Exception e) when (e is IOException or JsonException) { return new Sessao { Minutos = -1 }; }   // ilegível = interrompida
    }

    void GravarSessao() => Arquivos.GravarSeguro(_arquivoDaSessao, JsonSerializer.Serialize(_sessao));

    void Avisar(string texto) => Avisou?.Invoke(texto);
    void Ir(Estado e) => Estado = e;

    /// <summary>Um passo da vigia. Chamado a cada poucos segundos. Um erro inesperado não encerra a proteção.</summary>
    public void Passo()
    {
        try { Pensar(); }
        catch (Exception e)
        {
            Falhou?.Invoke($"Erro inesperado na cópia automática. Ela continua ligada e vai tentar de novo. {e.Message}");
            _proxima = _tempo.GetUtcNow() + Pausa;
        }
    }

    void Pensar()
    {
        if (_aoComecar is { } aviso) { _aoComecar = null; Avisar(aviso); }
        var ajustes = _ajustes();
        var aberto = _sonda.JogoAberto();
        if (aberto && !_jogando)
        {
            _jogando = true;
            _sessao ??= new Sessao();                    // sem cópia desde a anterior: continua a mesma, somando os minutos
            if (_primeiro) _sessao.Minutos = -1;         // já estava aberto: duração desconhecida
            _sessao.Fechada = false;
            GravarSessao();                              // se faltar luz agora, saberemos ao religar
            _abriu = _tempo.GetTimestamp();
            AbriuEm = _primeiro ? null : _tempo.GetLocalNow().DateTime.AddMinutes(-1);   // a vigia percebe alguns segundos depois
            IgnorarLauncher = false;
            Avisar("Minecraft aberto.");
        }
        else if (!aberto && _jogando)
        {
            (_jogando, AbriuEm) = (false, null);
            if (_sessao!.Minutos >= 0) _sessao.Minutos += _tempo.GetElapsedTime(_abriu).TotalMinutes;
            _sessao.Fechada = true;
            GravarSessao();
            (_falta, _falhas, _proxima) = (Motivo.Fechamento, 0, _tempo.GetUtcNow());
            Avisar(_sessao.Minutos >= 0 ? $"Minecraft fechado depois de {_sessao.Minutos:N0} min." : "Minecraft fechado.");
        }
        _primeiro = false;
        if (aberto) { (_launcherDesde, _paradoDesde) = (null, null); Ir(Estado.Jogando); return; }
        if (_falta is null) { Ir(Estado.Vigiando); return; }

        // A cópia só começa com o launcher fechado
        if (ajustes.EsperarLauncher && !IgnorarLauncher && _sonda.LauncherAberto(ajustes))
        {
            _launcherDesde ??= _tempo.GetTimestamp();
            if (ajustes.EsperaLauncherMinutos == 0 || _tempo.GetElapsedTime(_launcherDesde.Value).TotalMinutes < ajustes.EsperaLauncherMinutos)
            {
                _paradoDesde = null;
                Ir(Estado.EsperandoLauncher);
                return;
            }
        }
        else _launcherDesde = null;

        if (_tempo.GetUtcNow() < _proxima) { Ir(Estado.TentandoDeNovo); return; }

        // Espera os arquivos ficarem parados
        var retrato = _retratar(ajustes);
        if (_paradoDesde is null || retrato != _retrato)
        {
            (_retrato, _paradoDesde) = (retrato, _tempo.GetTimestamp());
            Ir(Estado.EsperandoArquivos);
            return;
        }
        if (_tempo.GetElapsedTime(_paradoDesde.Value) < SemGravacao) return;
        _paradoDesde = null;

        Ir(Estado.Copiando);
        List<Resultado> r;
        bool emUso = false, falhou = false;
        var minutos = _falta == Motivo.Fechamento ? _sessao?.Minutos ?? -1 : -1;
        try
        {
            r = _copiar(_falta.Value, minutos, _sessao?.Id ?? "");
            emUso = r.Any(x => x.EmUso);
            falhou = r.Any(x => x.Situacao == Situacao.Falhou && !x.EmUso || x.FalhaExtra != "");
        }
        catch (OperationCanceledException)
        {
            // Quem cancelou não quer que ela recomece sozinha. A sessão continua anotada e soma para a próxima.
            Avisar("Cópia cancelada. A próxima vem depois que você jogar de novo, ou pelo botão Copiar agora.");
            (_falta, _falhas) = (null, 0);
            Ir(Estado.Vigiando);
            return;
        }
        // Quem copia já anotou o motivo no diário
        catch (Falha e) { emUso = e.Tipo == TipoDeFalha.EmUso; falhou = !emUso; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { falhou = true; }

        if (!emUso && !falhou)
        {
            File.Delete(_arquivoDaSessao);
            (_sessao, _falta, _falhas, IgnorarLauncher) = (null, null, 0, false);
            Ir(Estado.Vigiando);
            return;
        }
        if (falhou && ++_falhas == 3) Avisar("Três falhas seguidas. Vou tentar de novo a cada 30 minutos até conseguir.");
        _sessao ??= new Sessao { Minutos = -1, Fechada = _falta == Motivo.Fechamento };
        GravarSessao();
        _proxima = _tempo.GetUtcNow() + (_falhas >= 3 ? PausaLonga : Pausa);
        Ir(Estado.TentandoDeNovo);
    }

    /// <summary>Tenta agora em vez de esperar o próximo horário.</summary>
    public void TentarAgora() { _proxima = _tempo.GetUtcNow(); _falhas = 0; IgnorarLauncher = true; }

    /// <summary>A cópia automática está desligada: sem olhar o jogo, a hora em que ele abriu deixa de valer.</summary>
    public void Descansar() => AbriuEm = null;

    /// <summary>O disco das cópias voltou: a próxima tentativa não precisa esperar a pausa longa.</summary>
    public void DiscoVoltou() => (_proxima, _falhas) = (_tempo.GetUtcNow(), 0);

    // Quantidade, tamanho e última gravação dos arquivos: se mudar, ainda há gravação
    static string Retratar(Ajustes ajustes)
    {
        long quantos = 0, tamanho = 0, ultima = 0;
        var opcoes = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var saves in ajustes.PastasDeMundos())
            foreach (var a in new DirectoryInfo(saves).EnumerateFiles("*", opcoes))
            {
                quantos++;
                tamanho += a.Length;
                ultima = Math.Max(ultima, a.LastWriteTimeUtc.Ticks);
            }
        return $"{quantos}|{tamanho}|{ultima}";
    }
}
