using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Estrato.Core;
using static Estrato.Tema;

namespace Estrato;

// "Aponte o lugar": a pessoa marca um ponto do mapa, e as camadas mostram quais cópias têm outra versão dele
public sealed partial class TelaDoMundo
{
    const string Dica = "Clique em um lugar do mapa, como a sua casa, para ver quais cópias têm outra versão dele. Ou digite as coordenadas X e Z do F3.";

    readonly TextBlock _doLugar = T(Dica, 14, Apagado);
    readonly TextBox _coordenadas = new TextBox { PlaceholderText = "X e Z, como 160 -48", Width = 190, MaxLength = 60 }.Descrito("Coordenadas X e Z do lugar");
    readonly List<(Copia Copia, RadioButton Botao, Camada Camada, TextBlock Titulo, TextBlock Texto)> _faixas = [];
    const string OQueJogou = "O cobre envelhece com a data da cópia. Quanto mais grossa a camada, mais tempo ela cobre. Ao lado, o que você jogou desde a anterior.";
    readonly TextBlock _aoLado = T(OQueJogou, 13, Apagado);
    Button? _tirar;
    CancellationTokenSource _comparando = new();

    /// <summary>O lugar marcado no mapa, para continuar marcado quando a tela é refeita.</summary>
    public Lugar? Marcado { get; private set; }

    Control EscolhaDoLugar()
    {
        _mapa.Apontou += p => { if (p.Dimensao == _dimensao) _ = Marcar(p); };   // o mapa da outra dimensão ainda pode estar na tela
        _coordenadas.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await MarcarDigitado(); } };
        _tirar = Botao("Tirar a marca", () => Desmarcar());
        _tirar.IsVisible = false;
        return Coluna(10, _doLugar, Quebra(_coordenadas, Botao("Marcar", MarcarDigitado), _tirar));
    }

    async Task MarcarDigitado()
    {
        if (Lugar.LerCoordenadas(_coordenadas.Text) is { } b) await Marcar(Lugar.DoBloco(_dimensao, b.X, b.Z), digitado: true);
        else Desmarcar("Escreva dois números, o X e o Z que o F3 mostra no jogo. Por exemplo: 160 -48.", manterTexto: true);
    }

    void Desmarcar(string? porque = null, bool manterTexto = false)
    {
        _comparando.Cancel();
        Marcado = _mapa.Marca = null;
        _tirar!.IsVisible = false;
        if (!manterTexto) _coordenadas.Text = "";
        _doLugar.Text = porque ?? Dica;
        MostrarNasCamadas(null);
    }

    async Task Marcar(Lugar lugar, bool digitado = false)
    {
        _comparando.Cancel();
        var comparando = _comparando = new CancellationTokenSource();
        Marcado = _mapa.Marca = lugar;
        _tirar!.IsVisible = true;
        if (!digitado) _coordenadas.Text = $"{lugar.Bloco.X} {lugar.Bloco.Z}";
        _doLugar.Text = "Comparando este lugar com as cópias.";
        MostrarNasCamadas(null);   // o resultado do lugar anterior não vale para este
        var (mundo, copias) = (Existe ? _item.Pasta : null, _item.Copias.ToList());
        try
        {
            var r = await Task.Run(() => lugar.Comparar(mundo, copias, comparando.Token), comparando.Token);
            if (comparando.IsCancellationRequested) return;
            var naoLidas = r.Copias.Values.Count(v => v == VersaoDoLugar.NaoLida);
            if (!r.Explorado && naoLidas == 0) { Desmarcar("Este lugar ainda não foi explorado. Escolha outro.", manterTexto: digitado); return; }
            MostrarNasCamadas(r);
            _doLugar.Text = Resumir(r, naoLidas);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (Falha.Prevista(e) || e is InvalidDataException)
        {
            if (!comparando.IsCancellationRequested) Desmarcar("Não consegui ler este lugar agora. Se o jogo estiver aberto, feche e tente de novo.", manterTexto: digitado);
        }
    }

    string Resumir(ComparacaoDoLugar r, int naoLidas)
    {
        var outras = _item.Copias.Where(c => r.Copias.GetValueOrDefault(c.Arquivo) == VersaoDoLugar.Diferente).ToList();
        var inteira = outras.FirstOrDefault(c => c.Estragada == "");   // não indica como caminho uma cópia que pode não abrir
        var texto = outras.Count switch
        {
            0 => "Nenhuma cópia tem outra versão deste lugar.",
            1 => $"1 cópia tem outra versão deste lugar: a de {DiaEHora(outras[0].Data)}{(inteira is null ? ", mas ela está estragada" : "")}.",
            _ => $"{outras.Count} cópias têm outra versão deste lugar"
                + (inteira is null ? ", mas todas estão estragadas." : $". A mais nova {(inteira == outras[0] ? "delas" : "que não está estragada")} é a de {DiaEHora(inteira.Data)}."),
        };
        if (outras.Count > 0 && !r.Existe) texto += " Hoje ele não existe mais no mundo.";
        if (naoLidas > 0) texto += naoLidas == 1 ? " 1 cópia não pôde ser comparada." : $" {naoLidas} cópias não puderam ser comparadas.";
        // O jogo regrava chunks sem que a pessoa tenha mudado nada neles
        return outras.Count == 0 ? texto : texto + " O jogo também regrava lugares por onde você só passou.";
    }

    // Só a cor não basta: o texto da camada também diz o que ela tem. Nada = volta ao normal.
    void MostrarNasCamadas(ComparacaoDoLugar? r)
    {
        _aoLado.Text = r is null ? OQueJogou : "O cobre envelhece com a data da cópia. As camadas apagadas não têm outra versão do lugar marcado.";
        for (var i = 0; i < _faixas.Count; i++)
        {
            var (c, botao, camada, titulo, texto) = _faixas[i];
            var (legenda, cor) = Etiqueta(i);
            var apagar = false;
            if (r is not null && c.Problema == "")
            {
                var versao = r.Copias.GetValueOrDefault(c.Arquivo, VersaoDoLugar.NaoLida);
                var referencia = c.Arquivo == r.Referencia?.Arquivo;
                var aqui = referencia ? (r.Existe ? (i == 0 ? "a mais nova, usada para comparar" : "usada para comparar") : "não tem este lugar") : versao switch
                {
                    VersaoDoLugar.Igual => r.Referencia is null ? "igual a hoje aqui" : (r.Referencia == _faixas[0].Copia ? "igual à mais nova aqui" : "igual à usada para comparar"),
                    VersaoDoLugar.Diferente => "outra versão deste lugar",
                    VersaoDoLugar.NaoExistia => "este lugar ainda não existia",
                    _ => "não deu para comparar",
                };
                apagar = !referencia && versao is VersaoDoLugar.Igual or VersaoDoLugar.NaoExistia;
                legenda = c.Estragada != "" ? $"Estragada, {aqui}" : c.Manifesto.suspeita ? $"Suspeita, {aqui}" : c.Fixada ? $"Fixada, {aqui}" : char.ToUpper(aqui[0], Aplicativo.Brasil) + aqui[1..];
                cor = apagar && c.Estragada == "" ? null : cor ?? (versao == VersaoDoLugar.Diferente ? Cobre : null);
            }
            (texto.Text, texto.Foreground) = (legenda, cor ?? Apagado);
            (camada.Opacity, titulo.Foreground) = apagar ? (.28, Apagado) : (1, Texto);
            botao.Descrito($"Cópia de {Quando(c.Data)}. {legenda}");
        }
    }
}
