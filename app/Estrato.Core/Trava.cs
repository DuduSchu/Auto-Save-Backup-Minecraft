namespace Estrato.Core;

/// <summary>Impede duas cópias ou restaurações ao mesmo tempo, também com a ferramenta em PowerShell.</summary>
public static class Trava
{
    /// <summary>Vale enquanto não for descartada. Aceita o destino por qualquer caminho: segue os atalhos até a pasta real.</summary>
    public static FileStream Pegar(string destino)
    {
        // O Windows solta a trava sozinho se o programa cair
        try { return new(Path.Combine(Arquivos.CaminhoReal(destino), ".backup.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) when (!Directory.Exists(destino))
        { throw new Falha($"Não achei a pasta das cópias: {destino}. O disco dela está ligado?", TipoDeFalha.Configuracao); }
        catch (IOException) { throw new Falha("Outra cópia ou restauração já está em andamento.", TipoDeFalha.EmUso); }
    }
}
