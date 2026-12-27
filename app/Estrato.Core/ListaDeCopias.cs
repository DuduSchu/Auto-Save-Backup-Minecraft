using System.Text;

namespace Estrato.Core;

/// <summary>O arquivo "LISTA DE COPIAS.txt", para quem abrir a pasta sem o programa.</summary>
public static class ListaDeCopias
{
    /// <summary>Refaz a lista na pasta das cópias e na da nuvem. É só uma ajuda: se falhar, as cópias continuam valendo.</summary>
    public static void Atualizar(Ajustes ajustes)
    {
        foreach (var destino in ajustes.Destinos().Where(Directory.Exists))
            try { Gravar(destino, destino == ajustes.Destino ? [] : Deposito.Listar(ajustes.Destino)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // principais = os depósitos do computador, para não abrir na nuvem o que já se conhece por eles
    static void Gravar(string destino, List<Deposito> principais)
    {
        var texto = new StringBuilder("CÓPIAS DO MINECRAFT, da mais nova para a mais antiga\r\n")
            .Append("Cada cópia é um arquivo .zip, dentro da pasta com o nome do mundo.\r\n")
            .Append("Lista feita pelo programa a cada cópia. Para voltar a uma delas, abra o Estrato.\r\n");
        foreach (var d in Deposito.Listar(destino))
        {
            texto.Append($"\r\nMundo: {Path.GetFileName(d.Pasta)}\r\n");
            foreach (var c in d.Copias(Deposito.Do(principais, d.Origem)?.Copias()))
                texto.Append($"  {c.Data:dd/MM/yyyy 'às' HH:mm:ss}   {c.Tamanho / 1048576.0,9:N1} MB   {(c.Fixada ? FormatoDaCopia.PastaDasFixadas + "\\" : "")}{c.Nome}")
                    .Append(c.Condicao switch { Condicao.Ilegivel => "   [COM PROBLEMA: não pôde ser lida]", Condicao.Estragada => "   [ESTRAGADA: prefira outra]", Condicao.Boa => "", _ => "   [SUSPEITA: prefira outra]" })
                    .Append(c.Nota != "" ? $"   ({c.Nota})" : "").Append("\r\n");
        }
        var arquivo = Path.Combine(destino, "LISTA DE COPIAS.txt");
        // Só regrava se mudou, para não reenviar à nuvem sem necessidade
        if (File.Exists(arquivo) && File.ReadAllText(arquivo) == texto.ToString()) return;
        Arquivos.GravarSeguro(arquivo, texto.ToString(), comBom: true);
    }
}
