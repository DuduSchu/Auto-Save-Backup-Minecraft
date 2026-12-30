using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Estrato.Core;

/// <summary>Um lugar onde ficam mundos. O caminho aceita variáveis (%APPDATA%) e * para "qualquer nome".</summary>
public sealed class Fonte
{
    public string Nome { get; set; } = "";
    public string Caminho { get; set; } = "";
    public bool Ativa { get; set; }
}

/// <summary>As escolhas da pessoa. Ficam em %LOCALAPPDATA%\Estrato\ajustes.json.</summary>
public sealed class Ajustes
{
    public bool Configurado { get; set; }
    public List<Fonte> Fontes { get; set; } = [];
    public string Destino { get; set; } = "";
    public int DiasGuardados { get; set; } = 5;
    public int DiasDeIdade { get; set; }                // apaga cópias mais antigas que isto; 0 = sem limite de tempo
    public string DestinoExtra { get; set; } = "";      // pasta do backup em nuvem; vazio = não usa
    public int DiasNoExtra { get; set; } = 3;
    public double MinutosMinimos { get; set; } = 10;    // 0 desliga a regra
    public double MudancaMinimaMB { get; set; } = 1;    // 0 desliga a regra
    public bool EsperarLauncher { get; set; } = true;
    public double EsperaLauncherMinutos { get; set; }   // 0 = sem limite
    public bool CopiaAutomatica { get; set; } = true;
    public List<string> MundosFora { get; set; } = [];  // pastas que a pessoa tirou da proteção
    public bool GuardarTodas { get; set; }              // falso = fica uma cópia por dia; verdadeiro = ficam todas as do dia
    public int CopiasGuardadas { get; set; } = 10;      // quantas ficam por mundo quando guarda todas

    /// <summary>A pasta do usuário do Windows (C:\Users\nome). Não é uma escolha nem vai para o arquivo; só os testes trocam.</summary>
    [JsonIgnore] public string Perfil { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // São métodos, e não propriedades, para não irem parar no ajustes.json

    /// <summary>A pessoa tirou este mundo da cópia automática?</summary>
    public bool EstaFora(string mundo) => MundosFora.Any(f => Arquivos.MesmoCaminho(f, mundo));

    public void TirarDaProtecao(string mundo) { if (!EstaFora(mundo)) MundosFora.Add(mundo); }
    public void PorNaProtecao(string mundo) => MundosFora.RemoveAll(f => Arquivos.MesmoCaminho(f, mundo));

    /// <summary>As pastas "saves" que existem hoje, das fontes ligadas ou de todas.</summary>
    public IEnumerable<string> PastasDeMundos(bool todas = false) =>
        Fontes.Where(f => todas || f.Ativa).SelectMany(f => Arquivos.Expandir(f.Caminho));

    /// <summary>Quantas cópias a limpeza deixa na pasta principal, mesmo que sejam do mesmo dia; 0 = vale só a regra dos dias.</summary>
    public int MinimoDeCopias() => GuardarTodas ? CopiasGuardadas : 0;

    /// <summary>Onde há cópias: a pasta principal e, se escolhida, a da nuvem.</summary>
    public IEnumerable<string> Destinos() => new[] { Destino, DestinoExtra }.Where(d => d != "");

    /// <summary>
    /// Passa a usar estas pastas (nada = fica a que está). Uma pasta que já tem cópias mantém pelo menos os dias que
    /// estão lá, e uma com várias cópias do mesmo dia liga "guardar todas": escolher não pode apagar nenhuma. Lê o disco antes de devolver a mudança; se não conseguir ler, nada muda.
    /// </summary>
    public static Action<Ajustes> UsarPastas(string? destino = null, string? nuvem = null)
    {
        int Ja(string? pasta) => pasta is null or "" ? 0 : Limpeza.DiasJaGuardados(pasta);
        var (dias, naNuvem) = (Ja(destino), Ja(nuvem));
        var copias = destino is null or "" ? 0 : Limpeza.CopiasJaGuardadas(destino);
        return a =>
        {
            (a.Destino, a.DestinoExtra) = (destino ?? a.Destino, nuvem ?? a.DestinoExtra);
            (a.DiasGuardados, a.DiasNoExtra) = (Math.Max(a.DiasGuardados, dias), Math.Max(a.DiasNoExtra, naNuvem));
            if (copias > 0) (a.GuardarTodas, a.CopiasGuardadas) = (true, Math.Max(a.CopiasGuardadas, copias));
        };
    }

    public Ajustes Clonar()
    {
        var copia = JsonSerializer.Deserialize<Ajustes>(JsonSerializer.Serialize(this))!;
        copia.Perfil = Perfil;
        return copia;
    }

    /// <summary>Lê os ajustes. Arquivo ilegível é guardado à parte, nunca sobrescrito em silêncio.</summary>
    public static Ajustes Ler(string arquivo)
    {
        if (!File.Exists(arquivo)) return new Ajustes();
        try { return JsonSerializer.Deserialize<Ajustes>(File.ReadAllText(arquivo), Arquivos.Json) ?? new Ajustes(); }
        catch (JsonException)
        {
            File.Move(arquivo, $"{arquivo}.ilegivel", overwrite: true);
            return new Ajustes();
        }
    }

    public void Gravar(string arquivo) => Arquivos.GravarSeguro(arquivo, JsonSerializer.Serialize(this, Arquivos.Json));

    /// <summary>Para antes de copiar se alguma pasta estiver errada.</summary>
    public void Validar()
    {
        if (!CaminhoCompleto(Destino)) throw new Falha("Escolha a pasta das cópias em Ajustes.", TipoDeFalha.Configuracao);
        if (DestinoExtra != "" && !CaminhoCompleto(DestinoExtra))
            throw new Falha("A pasta do backup em nuvem precisa do caminho completo, com a letra do disco.", TipoDeFalha.Configuracao);
        if (DiasGuardados < 1 || DiasNoExtra < 1 || DiasDeIdade < 0) throw new Falha("Guarde cópias de pelo menos 1 dia.", TipoDeFalha.Configuracao);
        if (CopiasGuardadas < 1) throw new Falha("Guarde pelo menos 1 cópia de cada mundo.", TipoDeFalha.Configuracao);
        var destinos = Destinos().Select(d => Arquivos.CaminhoReal(d)).ToList();
        if (destinos.Count == 2 && Arquivos.MesmoCaminho(destinos[0], destinos[1]))
            throw new Falha("A pasta do backup em nuvem é a mesma da pasta das cópias. Escolha outro lugar.", TipoDeFalha.Configuracao);
        foreach (var saves in PastasDeMundos())
            foreach (var destino in destinos)
                if (Arquivos.Dentro(destino, Arquivos.CaminhoReal(saves)))
                    throw new Falha($"A pasta das cópias não pode ficar dentro da pasta dos mundos: {destino}", TipoDeFalha.Configuracao);
    }

    // "D:pasta" e "\pasta" dependem de onde o programa foi aberto: exige o caminho completo
    static bool CaminhoCompleto(string caminho) => Regex.IsMatch(caminho, @"^([A-Za-z]:[\\/]|\\\\|/)");

    /// <summary>Aproveita o config.ini da ferramenta em PowerShell, para continuar as mesmas cópias.</summary>
    public static Ajustes DoConfigIni(string arquivo)
    {
        var valores = new Dictionary<string, string>();
        string secao = "", chave = "";
        foreach (var linha in File.ReadAllLines(arquivo, Encoding.UTF8))
        {
            var limpa = linha.Trim();
            if (limpa == "" || limpa[0] is ';' or '#') continue;
            if (limpa[0] == '[') { secao = limpa.Trim('[', ']').Trim().ToLowerInvariant(); chave = ""; }
            else if (char.IsWhiteSpace(linha[0]) && chave != "") valores[chave] += "\n" + limpa;
            else if (limpa.IndexOf('=') is var i and > 0)
            {
                chave = $"{secao}.{limpa[..i].Trim().ToLowerInvariant()}";
                valores[chave] = limpa[(i + 1)..].Trim();
            }
        }
        string Texto(string nome) => valores.GetValueOrDefault("backup." + nome, "").Trim();
        double Numero(string nome, double padrao) =>
            double.TryParse(Texto(nome).Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : padrao;

        var espera = Numero("espera_launcher_minutos", 0);
        var ajustes = new Ajustes
        {
            Destino = Environment.ExpandEnvironmentVariables(Texto("destino")),
            DestinoExtra = Environment.ExpandEnvironmentVariables(Texto("destino_extra")),
            DiasGuardados = Math.Max(1, (int)Numero("copias_para_guardar", 5)),
            DiasNoExtra = Math.Max(1, (int)Numero("copias_no_extra", 3)),
            MinutosMinimos = Numero("minutos_minimos", 10),
            MudancaMinimaMB = Numero("mudanca_minima_mb", 1),
            EsperaLauncherMinutos = espera,
        };
        foreach (var pasta in Texto("pastas_dos_saves").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            ajustes.Fontes.Add(new Fonte { Nome = Launchers.NomeDe(pasta), Caminho = pasta, Ativa = true });
        return ajustes;
    }
}
