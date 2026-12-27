using Estrato.Core;

namespace Estrato;

/// <summary>
/// Diz ao ícone ao lado do relógio se está tudo guardado ou se falta algo. Uma linha de execução só faz as
/// leituras, então a última sempre vence. A lista de mundos é relida apenas quando algo muda, para não
/// acordar o disco das cópias à toa.
/// </summary>
public sealed class SinalDaBandeja(Central central, Action<bool, string> mostrar)
{
    public const int MaximoDoTexto = 120;   // o Windows corta a dica do ícone um pouco depois disso
    static readonly TimeSpan Volta = TimeSpan.FromSeconds(7);
    const int VoltasAteTentar = 9;          // depois de um erro, relê em cerca de um minuto

    readonly AutoResetEvent _mudou = new(true);
    List<ItemDaLista>? _itens;
    bool _ligado;
    int _erros;
    Panorama? _panorama;
    (bool, string)? _mostrado;

    public void Comecar()
    {
        central.Mudou += () => _mudou.Set();
        new Thread(() => { while (true) Olhar(_mudou.WaitOne(Volta)); })
        { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Sinal" }.Start();
    }

    /// <summary>Uma olhada. Um erro nunca derruba o programa nem deixa o ícone dizer que está tudo guardado.</summary>
    public void Olhar(bool reler)
    {
        var ajustes = central.Ajustes;
        if (!ajustes.Configurado) { Mostrar(false, "Estrato"); return; }
        try
        {
            var ligado = Discos.Ligado(ajustes.Destino);
            if (reler || ligado != _ligado || _itens is null && ++_erros >= VoltasAteTentar)
            {
                (_itens, _erros, _ligado) = (null, 0, ligado);
                _itens = Acervo.Listar(ajustes);
            }
            _panorama = _itens is null ? Panorama.SemResposta
                : Panorama.De(ajustes, _itens, ligado, central.Vigia?.Estado ?? Estado.Vigiando, central.Avisos.Falhas, central.Avisos.NuvemFalhando, _panorama);
        }
        catch (Exception) { (_itens, _panorama) = (null, Panorama.SemResposta); }
        Mostrar(!_panorama.TudoGuardado, Texto(_panorama));
    }

    void Mostrar(bool falta, string texto)
    {
        if (_mostrado == (falta, texto)) return;
        _mostrado = (falta, texto);
        mostrar(falta, texto);
    }

    public static string Texto(Panorama p)
    {
        if (p.TudoGuardado)
            return p.Guardando ? "Estrato: guardando o que você jogou."
                : p.Jogando ? "Estrato: jogo aberto. A cópia vem quando você fechar."
                : p.Ultima is { } d ? $"Estrato: tudo guardado. Última cópia: {Tema.DiaEHora(d)}." : "Estrato: nenhum mundo para guardar ainda.";
        var resto = p.Faltas.Count - 1;
        var fim = resto == 0 ? "" : resto == 1 ? " E mais 1 aviso." : $" E mais {resto} avisos.";
        var texto = $"Estrato: falta algo. {p.Faltas[0]}";
        if (texto.Length + fim.Length > MaximoDoTexto) texto = texto[..(MaximoDoTexto - fim.Length - 1)] + "…";
        return texto + fim;
    }
}
