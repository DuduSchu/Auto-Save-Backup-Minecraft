using System.Text.Json;

namespace Estrato.Core;

/// <summary>Como foi a leitura. SemResposta = o arquivo existe, mas não deu para ler agora (preso, sem permissão, disco com falha).</summary>
public enum Resposta { Lida, Falta, Estragada, SemResposta }

/// <summary>
/// Um arquivo pequeno de anotações, em JSON, que fica junto das cópias. A regra vale para todos: não conseguir ler
/// não é o mesmo que estar vazio. Por isso, nada é gravado por cima do que não pôde ser lido, e um arquivo
/// estragado é guardado à parte antes de recomeçar.
/// </summary>
public sealed class Ficha<T>(string arquivo)
{
    /// <summary>Nunca dá erro. O valor só existe quando a resposta é Lida.</summary>
    public (Resposta Resposta, T? Valor) Ler()
    {
        for (var tentativa = 1; ; tentativa++)
            try
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllText(arquivo), Arquivos.Json) is { } valor ? (Resposta.Lida, valor) : (Resposta.Estragada, default);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return (Resposta.Falta, default); }
            catch (JsonException) { return (Resposta.Estragada, default); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (tentativa == 3) return (Resposta.SemResposta, default);
                Thread.Sleep(50);   // o antivírus ou o aplicativo da nuvem pode segurar o arquivo por instantes
            }
    }

    /// <summary>O que está anotado, ou o valor padrão se não houver ou não der para ler. Só para mostrar, não para decidir.</summary>
    public T Ou(T padrao) => Ler() is (Resposta.Lida, { } valor) ? valor : padrao;

    /// <summary>Muda a partir do que está anotado. Se não der para ler agora, não grava nada e explica.</summary>
    public void Mudar(T vazio, Func<T, T> mudar)
    {
        var (leitura, valor) = Ler();
        if (leitura == Resposta.SemResposta) throw new Falha($"Não consegui ler {arquivo} agora. Nada foi mudado. Tente de novo daqui a pouco.");
        Gravar(mudar(leitura == Resposta.Lida ? valor! : vazio), leitura);
    }

    /// <summary>Grava sem olhar o que havia, para o que não depende do valor anterior.</summary>
    public void Gravar(T valor) => Gravar(valor, Resposta.Lida);

    /// <summary>Recomeça um arquivo estragado, que fica guardado à parte com o final ".ilegivel".</summary>
    public void Refazer(T valor) => Gravar(valor, Resposta.Estragada);

    void Gravar(T valor, Resposta antes)
    {
        // Copia em vez de mover: se faltar luz entre os dois, o arquivo não some
        if (antes == Resposta.Estragada) File.Copy(arquivo, arquivo + ".ilegivel", overwrite: true);
        Arquivos.GravarSeguro(arquivo, JsonSerializer.Serialize(valor, Arquivos.Json));
    }

    public void Apagar() => Arquivos.Apagar(arquivo);
}
