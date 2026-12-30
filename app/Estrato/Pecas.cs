using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Estrato.Core;
using static Estrato.Tema;

namespace Estrato;

/// <summary>
/// Campo de número com botões de menos e mais. Cada clique anda exatamente 1, mesmo com o botão
/// segurado, e a roda do mouse não muda o valor sem querer.
/// </summary>
public sealed class CampoDeNumero : UserControl
{
    readonly TextBox _texto = new() { Width = 64, TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 6 };
    readonly double _minimo, _maximo;
    readonly Func<double, Task> _mudou;
    readonly bool _esperar;
    IDisposable? _agendado;
    double _entregue;

    public double Valor { get; private set; }

    /// <param name="esperar">Só entrega o valor depois de uma pausa nos cliques, para quem faz uma pergunta ao mudar.</param>
    public CampoDeNumero(string antes, string depois, double valor, double minimo, double maximo, Func<double, Task> mudou, bool esperar = false)
    {
        (_minimo, _maximo, _mudou, _esperar) = (minimo, maximo, mudou, esperar);
        Valor = _entregue = valor;
        _texto.Descrito($"{antes} ({depois})");
        _texto.LostFocus += async (_, _) => await Ler();
        _texto.KeyDown += async (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Up or Key.Down)) return;
            e.Handled = true;
            await (e.Key == Key.Enter ? Ler() : Andar(e.Key == Key.Up ? 1 : -1));
        };
        Content = Linha(10, NoMeio(T(antes, 15)), Linha(4, Passo("−", -1, $"Diminuir: {antes}"), _texto, Passo("+", 1, $"Aumentar: {antes}")), NoMeio(T(depois, 15)));
        Mostrar();
    }

    Button Passo(string sinal, int passo, string nome)
    {
        // Sem foco: clicar aqui não tira a pessoa do campo nem grava duas vezes
        var b = Botao(sinal, () => Andar(passo)).Descrito(nome);
        (b.Focusable, b.Width, b.HorizontalContentAlignment) = (false, 38, HorizontalAlignment.Center);
        return b;
    }

    static T NoMeio<T>(T c) where T : Control { c.VerticalAlignment = VerticalAlignment.Center; return c; }

    void Mostrar() => _texto.Text = Valor.ToString("0.##", Aplicativo.Brasil);

    double Digitado() => double.TryParse((_texto.Text ?? "").Trim().Replace('.', ','), NumberStyles.AllowDecimalPoint, Aplicativo.Brasil, out var v) ? v : Valor;

    Task Ler() => Trocar(Digitado());

    // Um valor quebrado, como 2,5, vai primeiro para o número inteiro mais próximo naquela direção
    Task Andar(int passo) => Trocar(passo > 0 ? Math.Floor(Digitado()) + 1 : Math.Ceiling(Digitado()) - 1);

    async Task Trocar(double novo)
    {
        novo = Math.Round(Math.Clamp(novo, _minimo, _maximo), 2);
        var mudou = novo != Valor;
        Valor = novo;
        Mostrar();
        if (!mudou) return;
        _agendado?.Dispose();
        if (_esperar) _agendado = DispatcherTimer.RunOnce(async () => await Entregar(), TimeSpan.FromMilliseconds(700));
        else await Entregar();
    }

    async Task Entregar()
    {
        if (Valor == _entregue) return;   // foi e voltou ao mesmo número
        _entregue = Valor;
        await _mudou(Valor);
    }
}

/// <summary>Escolha da pasta do backup em nuvem. Usada na primeira abertura e em Ajustes.</summary>
public sealed class EscolhaDaNuvem : UserControl
{
    const string Nenhuma = "Não usar", Outra = "Outra pasta";
    readonly JanelaPrincipal _janela;
    readonly Func<string, Task<bool>> _mudou;
    readonly List<Nuvem> _nuvens = Nuvens.Procurar();
    readonly List<RadioButton> _botoes = [];
    readonly TextBlock _explicacao = T("", 14, Apagado);
    string _pasta;

    public EscolhaDaNuvem(JanelaPrincipal janela, string pasta, Func<string, Task<bool>> mudou)
    {
        (_janela, _pasta, _mudou) = (janela, pasta, mudou);
        var opcoes = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        foreach (var nome in (string[])[Nenhuma, .. _nuvens.Select(n => n.Nome), Outra])
        {
            var b = new RadioButton { GroupName = "nuvem", Content = T(nome, 15), Tag = nome }.Descrito($"Backup em nuvem: {nome}");
            b.Classes.Add("linha");
            b.Classes.Add("opcao");
            b.Click += async (_, _) => { await Escolher(nome); Mostrar(); };
            _botoes.Add(b);
            opcoes.Children.Add(b);
        }
        Content = Coluna(8, opcoes, _explicacao);
        Mostrar();
    }

    async Task Escolher(string nome)
    {
        string? nova;
        if (nome == Nenhuma) nova = "";
        else if (nome == Outra) nova = await _janela.EscolherPasta("Pasta do backup em nuvem");
        else
        {
            var nuvem = _nuvens.First(n => n.Nome == nome);
            if (Nuvens.De(_pasta, [nuvem]) is not null) return;   // já é ela, talvez em outra subpasta
            nova = nuvem.Destino;
            if (nova is null)
                await _janela.Avisar($"Não achei o {nome} neste computador", $"Instale o aplicativo do {nome} para Windows, entre na sua conta e abra o Estrato de novo. Se ele já estiver instalado, clique em {Outra} e escolha a pasta dele.");
        }
        if (nova is null || nova == _pasta || !await AceitaUmaPorDia(nova)) return;
        if (await _mudou(nova)) _pasta = nova;
    }

    // Uma pasta que já guardou todas as cópias do dia, usada como nuvem, perderia as repetidas: isso não pode ser surpresa
    async Task<bool> AceitaUmaPorDia(string pasta)
    {
        bool varias;
        try { varias = await Task.Run(() => Limpeza.VariasNoMesmoDia(pasta)); }
        catch (Exception e) when (Falha.Prevista(e)) { return true; }   // quem vai usar a pasta também a lê, e explica o que houve
        return !varias || await _janela.Perguntar("Usar esta pasta na nuvem?",
            $"{pasta} já tem mais de uma cópia do mesmo dia. Na nuvem fica só uma por dia: as outras são apagadas quando a próxima cópia chegar lá, sem ir para a Lixeira. Para manter todas, escolha outra pasta.", "Usar assim mesmo", "perigo");
    }

    void Mostrar()
    {
        var nuvem = Nuvens.De(_pasta, _nuvens);
        var atual = _pasta == "" ? Nenhuma : nuvem?.Nome ?? Outra;
        foreach (var b in _botoes) b.IsChecked = Equals(b.Tag, atual);
        _explicacao.Text = _pasta == "" ? "As cópias ficam só na pasta das cópias."
            : $"A cópia mais nova de cada mundo também vai para {_pasta}." + (nuvem is null ? "" : $" Quem envia para a internet é o aplicativo do {nuvem.Nome}; confira se há espaço na sua conta.");
    }
}
