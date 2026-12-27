using System.Runtime.InteropServices;
using System.Text.Json;

namespace Estrato.Core;

/// <summary>Como uma cópia saiu da conferência. SemResposta = não deu para ler agora, o que não quer dizer que ela esteja ruim.</summary>
public enum Saude { Integra, Estragada, SemResposta }

public sealed record Exame(Saude Saude, string Problema = "");

/// <summary>O que a ronda achou em uma cópia. OutraBoa = a cópia boa mais nova que sobra, se houver. NoJogo = o mundo ainda existe.</summary>
public sealed record Achado(string Mundo, Copia Copia, Exame Exame, Copia? OutraBoa, bool NoJogo)
{
    /// <summary>Só o que ainda não se sabia merece um aviso.</summary>
    public bool Novidade => Exame.Saude == Saude.Estragada && Copia.Estragada == "";
}

/// <summary>
/// A ronda das cópias: uma vez por dia, com o PC parado, relê do disco a cópia que está há mais tempo sem conferência.
/// Assim um disco com defeito aparece antes de a pessoa precisar da cópia. Só lê; o resultado fica no conferencias.json.
/// </summary>
public sealed class Ronda
{
    public static readonly TimeSpan DepoisDeAbrir = TimeSpan.FromMinutes(10), PcParado = TimeSpan.FromMinutes(5),
        SemEsperarParar = TimeSpan.FromDays(3), IdadeMinima = TimeSpan.FromDays(1), Pausa = TimeSpan.FromHours(1);

    /// <summary>Desde = quando a ronda foi ligada. Tentando = a cópia em leitura; se ficou preenchido, o PC desligou no meio.</summary>
    sealed record Anotacao(DateTime? Desde = null, DateTime? Ultima = null, string Tentando = "");

    readonly string _arquivo;
    readonly Func<Ajustes> _ajustes;
    readonly Func<bool> _livre;
    readonly Func<TimeSpan> _semUso;
    readonly TimeProvider _tempo;
    readonly Func<string, CancellationToken, Exame> _examinar;
    readonly long _abriu;
    readonly HashSet<string> _adiadas = new(StringComparer.OrdinalIgnoreCase);   // não deu para ler desta vez: a vez passa para as outras
    readonly HashSet<string> _contadas = new(StringComparer.OrdinalIgnoreCase);  // o que já virou aviso ou linha no diário sem poder ser guardado no disco
    DateTime _diaDasAdiadas;
    long? _descanso;

    /// <param name="livre">Nem jogo aberto nem outra tarefa? Perguntado também durante a leitura, que para se a resposta mudar.</param>
    /// <param name="semUso">Há quanto tempo ninguém mexe no teclado ou no mouse.</param>
    public Ronda(string pastaDeDados, Func<Ajustes> ajustes, Func<bool> livre, Func<TimeSpan> semUso,
        TimeProvider? tempo = null, Func<string, CancellationToken, Exame>? examinar = null)
    {
        _arquivo = Path.Combine(pastaDeDados, "ronda.json");
        (_ajustes, _livre, _semUso, _tempo) = (ajustes, livre, semUso, tempo ?? TimeProvider.System);
        _examinar = examinar ?? ((a, parar) => Examinar(a, null, parar, trabalhadores: 1));
        _abriu = _tempo.GetTimestamp();
    }

    /// <summary>Chamado de tempos em tempos. Confere uma cópia, se for a hora; nada se não for, ou se precisou parar.</summary>
    public Achado? Passo()
    {
        var ajustes = _ajustes();
        if (ajustes is not { Configurado: true, CopiaAutomatica: true } || ajustes.Destino == "" || _tempo.GetElapsedTime(_abriu) < DepoisDeAbrir) return null;
        if (_descanso is { } d && _tempo.GetElapsedTime(d) < Pausa) return null;
        var agora = _tempo.GetLocalNow().DateTime;
        var antes = Ler();
        if (antes.Desde is null || antes.Desde > agora) Gravar(antes = antes with { Desde = agora });
        if (antes.Ultima?.Date == agora.Date) return null;
        if (_diaDasAdiadas != agora.Date) { _adiadas.Clear(); _diaDasAdiadas = agora.Date; }   // a cada dia, todas têm outra chance
        // Quem nunca deixa o PC parado também precisa da ronda. Um relógio que voltou no tempo não a impede.
        var atrasada = (agora - (antes.Ultima ?? antes.Desde!.Value)).Duration() > SemEsperarParar;
        if (!atrasada && _semUso() < PcParado || !_livre() || !Discos.Ligado(ajustes.Destino)) return null;

        if (Escolher(Deposito.Listar(ajustes.Destino), agora, antes.Tentando) is not var (deposito, copia)) { _descanso = _tempo.GetTimestamp(); return null; }
        // Anota antes de ler: se o PC desligar no meio (o disco pode travar), amanhã a vez é de outra cópia
        Gravar(antes with { Ultima = agora, Tentando = copia.Arquivo });
        var feita = false;
        try
        {
            using var parar = new CancellationTokenSource();
            Exame exame;
            using (new Timer(_ => { if (!Seguir(ajustes)) Cancelar(parar); }, null, 500, 500))
                try { exame = _examinar(copia.Arquivo, parar.Token); }
                catch (OperationCanceledException) { return null; }
            if (parar.IsCancellationRequested || !_livre()) return null;
            if (exame.Saude != Saude.SemResposta && Anotar(ajustes, deposito, copia, exame, agora)) feita = true;
            else
            {
                Adiar(copia);
                // Um disco morrendo pode nem aceitar a anotação. O estrago tem de ser contado assim mesmo, uma vez só.
                if (exame.Saude == Saude.Integra || !_contadas.Add(copia.Arquivo + exame.Saude)) return null;
            }
            var outra = deposito.Copias().FirstOrDefault(c => c.Boa && c.Nome != copia.Nome);
            return new(copia.Problema == "" ? copia.Manifesto.mundo : Path.GetFileName(deposito.Pasta), copia, exame, outra, Directory.Exists(deposito.Origem));
        }
        catch (Exception) when (!feita) { Adiar(copia); throw; }   // sem isto, tentaria a mesma cópia a cada passo
        // Interrompida não conta como feita: tenta de novo assim que o PC ficar livre
        finally { Gravar(feita ? antes with { Ultima = agora, Tentando = "" } : antes); }
    }

    void Adiar(Copia copia)
    {
        _adiadas.Add(copia.Arquivo);
        _descanso = _tempo.GetTimestamp();
    }

    // Um erro aqui, fora da tarefa principal, fecharia o programa: na dúvida, para
    bool Seguir(Ajustes ajustes) { try { return _livre() && Discos.Ligado(ajustes.Destino); } catch (Exception) { return false; } }

    static void Cancelar(CancellationTokenSource parar) { try { parar.Cancel(); } catch (ObjectDisposedException) { } }

    // A que está há mais tempo sem conferência. Ao ficar pronta, a cópia já foi conferida, então a data dela conta.
    (Deposito, Copia)? Escolher(List<Deposito> depositos, DateTime agora, string interrompida)
    {
        var todas = depositos.SelectMany(d => d.Copias().Select(c => (Deposito: d, Copia: c)))
            .Where(x => agora - Vista(x.Copia) >= IdadeMinima && !_adiadas.Contains(x.Copia.Arquivo)).OrderBy(x => Vista(x.Copia)).ToList();
        var i = todas.FindIndex(x => !Arquivos.MesmoCaminho(x.Copia.Arquivo, interrompida));
        return todas.Count == 0 ? null : todas[Math.Max(0, i)];
    }

    static DateTime Vista(Copia c) => c.Conferida > c.Data ? c.Conferida.Value : c.Data;

    // Falso se a pasta está em uso: o resultado não foi guardado, e a ronda fica para depois
    static bool Anotar(Ajustes ajustes, Deposito deposito, Copia copia, Exame exame, DateTime quando)
    {
        try { Acervo.AnotarConferencia(ajustes, deposito, copia, exame.Problema, quando); return true; }
        catch (Exception e) when (Falha.Prevista(e)) { return false; }
    }

    /// <summary>
    /// Relê a cópia do disco e diz como ela está. Só fala em estrago se falhar duas vezes seguidas com o arquivo
    /// no lugar e livre: disco desligado, arquivo movido ou preso por outro programa não são estragos.
    /// </summary>
    public static Exame Examinar(string arquivo, IProgress<Progresso>? progresso = null, CancellationToken parar = default, int trabalhadores = 0,
        Action<string>? conferir = null)
    {
        conferir ??= a => FormatoDaCopia.Conferir(a, progresso, parar, doDisco: true, trabalhadores: trabalhadores);
        for (var tentativa = 1; ; tentativa++)
        {
            string problema;
            try { conferir(arquivo); return new(Saude.Integra); }
            // Um índice estragado pode dar qualquer erro ao ser lido, não só os do dia a dia
            catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
            {
                if (PorQueNaoLe(arquivo) is { } motivo) return new(Saude.SemResposta, motivo);
                if (e is Falha { Tipo: TipoDeFalha.EmUso }) return new(Saude.SemResposta, e.Message);
                problema = e is Falha ? e.Message : $"A cópia tem um problema: {e.Message}";
            }
            parar.ThrowIfCancellationRequested();
            if (tentativa == 2) return new(Saude.Estragada, problema);
        }
    }

    // Nada se o arquivo está ali e abre: aí o problema é o que há dentro dele
    static string? PorQueNaoLe(string arquivo)
    {
        if (!Discos.Ligado(arquivo)) return "O disco das cópias não está disponível.";
        if (!File.Exists(arquivo)) return "Esta cópia já não está na pasta.";
        try { using var f = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 0); return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"Não consegui abrir a cópia agora. {e.Message}"; }
    }

    Anotacao Ler()
    {
        try { return JsonSerializer.Deserialize<Anotacao>(File.ReadAllText(_arquivo)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    void Gravar(Anotacao a) => Arquivos.GravarSeguro(_arquivo, JsonSerializer.Serialize(a));
}

/// <summary>Há quanto tempo ninguém usa o teclado ou o mouse.</summary>
public static class Ociosidade
{
    struct Entrada { public uint Tamanho, Quando; }

    /// <summary>Zero se não der para saber.</summary>
    public static TimeSpan Agora()
    {
        if (!OperatingSystem.IsWindows()) return TimeSpan.Zero;
        var e = new Entrada { Tamanho = 8 };
        // O relógio do Windows aqui dá a volta a cada 49 dias; a conta sem sinal continua certa
        return GetLastInputInfo(ref e) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - e.Quando)) : TimeSpan.Zero;
    }

    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref Entrada e);
}
