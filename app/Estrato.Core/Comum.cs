using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Estrato.Core;

/// <summary>Por que algo não pôde ser feito. EmUso = basta tentar de novo mais tarde.</summary>
public enum TipoDeFalha { Geral, Configuracao, EmUso }

/// <summary>Erro com mensagem pronta para mostrar à pessoa.</summary>
public sealed class Falha(string mensagem, TipoDeFalha tipo = TipoDeFalha.Geral) : Exception(mensagem)
{
    public TipoDeFalha Tipo { get; } = tipo;

    /// <summary>
    /// É um problema que acontece no dia a dia (disco desligado, arquivo preso, falta de permissão)?
    /// A mensagem dele pode ir para a pessoa. Qualquer outro erro é defeito do programa.
    /// </summary>
    public static bool Prevista(Exception e) => e is Falha or IOException or UnauthorizedAccessException;
}

/// <summary>Andamento de uma cópia ou restauração, para a barra de progresso.</summary>
public sealed record Progresso(string Mundo, string Etapa, long Feito, long Total)
{
    public double Fracao => Total <= 0 ? 0 : Math.Clamp((double)Feito / Total, 0, 1);
}

public static class Arquivos
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // acentos legíveis no arquivo
    };

    /// <summary>Grava por inteiro ou não grava: uma queda de luz não deixa o arquivo pela metade.</summary>
    public static void GravarSeguro(string caminho, string texto, bool comBom = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        var provisorio = caminho + ".novo";
        using (var fluxo = new FileStream(provisorio, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fluxo.Write(new UTF8Encoding(comBom).GetPreamble());
            fluxo.Write(Encoding.UTF8.GetBytes(texto));
            fluxo.Flush(true);
        }
        for (var tentativa = 1; ; tentativa++)   // alguém pode estar lendo o arquivo neste instante
            try { File.Move(provisorio, caminho, overwrite: true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && tentativa < 10) { Thread.Sleep(50); }
    }

    /// <summary>Apaga de vez. Um arquivo em uso (aberto no Explorador, por exemplo) fica para a próxima limpeza.</summary>
    public static bool Apagar(string caminho)
    {
        try { File.Delete(caminho); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Manda para a Lixeira do Windows. Em outros sistemas, só nos testes, apaga.</summary>
    public static void MandarParaLixeira(string caminho)
    {
        if (OperatingSystem.IsWindows())
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(caminho, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        else File.Delete(caminho);
        if (File.Exists(caminho)) throw new Falha("O Windows não conseguiu excluir o arquivo. Veja se ele está aberto em outro programa.");
    }

    /// <summary>Abre para leitura sem impedir o jogo de usar o arquivo.</summary>
    public static FileStream Ler(string caminho) =>
        new(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);

    /// <summary>Segue atalhos de pasta (junctions) para saber onde os arquivos ficam de verdade.</summary>
    public static string CaminhoReal(string caminho, int nivel = 0)
    {
        if (nivel > 20) throw new Falha($"Atalhos de pasta em círculo: {caminho}");
        var completo = Path.GetFullPath(caminho);
        var atual = Path.GetPathRoot(completo)!;
        foreach (var parte in completo[atual.Length..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            var pai = atual;
            atual = Path.Combine(atual, parte);
            var alvo = Directory.Exists(atual) ? new DirectoryInfo(atual).LinkTarget
                : File.Exists(atual) ? new FileInfo(atual).LinkTarget : null;
            if (alvo is not null) atual = CaminhoReal(Path.Combine(pai, alvo), nivel + 1);
        }
        return atual;
    }

    /// <summary>Troca cada * do caminho pelas pastas que existem.</summary>
    public static List<string> Expandir(string caminho)
    {
        caminho = Environment.ExpandEnvironmentVariables(caminho);
        var raiz = Path.GetPathRoot(caminho);
        if (string.IsNullOrEmpty(raiz)) return [];
        var achadas = new List<string> { raiz };
        foreach (var parte in caminho[raiz.Length..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
            achadas = parte.Contains('*')
                ? [.. achadas.Where(Directory.Exists).SelectMany(p => PastasDe(p, parte))]
                : [.. achadas.Select(p => Path.Combine(p, parte))];
        return [.. achadas.Where(Directory.Exists)];
    }

    static string[] PastasDe(string pasta, string filtro)
    {
        try { return Directory.GetDirectories(pasta, filtro); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public static bool MesmoCaminho(string a, string b) =>
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>A pasta está dentro da outra (ou é a própria)?</summary>
    public static bool Dentro(string pasta, string de) =>
        (pasta.TrimEnd('\\', '/') + Path.DirectorySeparatorChar).StartsWith(
            de.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    public static string Tamanho(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):N1} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):N0} MB",
        _ => $"{Math.Ceiling(bytes / 1024.0):N0} KB",
    };
}
