using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Estrato.Core;

// A gravação do formato: lê o mundo uma vez só, em paralelo, e escreve sempre na mesma ordem
public static partial class FormatoDaCopia
{
    const long NaMemoria = 64L << 20;   // até este tamanho, o arquivo é lido de uma vez só

    sealed record Lido(EscritorDeZip.Pronto Pronto, string Sha256, int Danos);

    /// <summary>
    /// Grava o mundo inteiro em um zip, sem conferir: quem chama usa Deposito.Guardar, que confere.
    /// "manifestar" recebe quantos chunks danificados apareceram e devolve os dados que vão junto da cópia.
    /// </summary>
    public static void Gravar(string caminho, Mundo mundo, Inventario inv, IProgress<Progresso>? progresso,
        CancellationToken parar, Func<int, Manifesto> manifestar)
    {
        using var fluxo = new FileStream(caminho, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 20);
        using (var zip = new EscritorDeZip(fluxo))
        {
            foreach (var vazia in inv.Vazias) zip.Pasta($"{mundo.Nome}/{vazia}");
            var lista = new StringBuilder();
            var danos = 0;
            long feito = 0;
            // Vários arquivos são lidos e comprimidos ao mesmo tempo, mas gravados sempre na mesma ordem.
            // Deixa um núcleo livre, para o computador não travar durante a cópia.
            var ajudantes = Math.Clamp(Environment.ProcessorCount - 1, 1, 6);
            var fila = new Queue<(string Nome, ItemDoInventario Item, Task<Lido>? Tarefa)>();
            var itens = inv.Itens.GetEnumerator();
            try
            {
                while (true)
                {
                    while (fila.Count < ajudantes && itens.MoveNext())
                    {
                        var (n, i) = itens.Current;
                        fila.Enqueue((n, i, i.Tamanho > NaMemoria ? null : Task.Run(() => LerInteiro(n, i), parar)));
                    }
                    if (!fila.TryDequeue(out var vez)) break;
                    parar.ThrowIfCancellationRequested();
                    var (nome, item, tarefa) = vez;
                    var dentro = $"{mundo.Nome}/{nome}";
                    var data = new DateTime(item.Ticks, DateTimeKind.Utc).ToLocalTime();
                    string sha;
                    if (tarefa is not null)
                    {
                        var lido = tarefa.GetAwaiter().GetResult();
                        zip.Gravar(dentro, data, lido.Pronto);
                        (sha, danos) = (lido.Sha256, danos + lido.Danos);
                    }
                    else
                    {
                        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        zip.GravarAosPoucos(dentro, data, gravar =>
                        {
                            using var origem = Arquivos.Ler(item.Caminho);
                            var bloco = new byte[1 << 20];
                            long soma = 0;
                            for (int n; (n = origem.Read(bloco)) > 0; soma += n)
                            {
                                parar.ThrowIfCancellationRequested();
                                hash.AppendData(bloco, 0, n);
                                gravar(bloco.AsMemory(0, n));
                            }
                            return soma;
                        });
                        sha = Convert.ToHexStringLower(hash.GetHashAndReset());
                    }
                    lista.Append(sha).Append('\t').Append(item.Tamanho).Append('\t').Append(item.Ticks).Append('\t').Append(nome).Append('\n');
                    progresso?.Report(new(mundo.Nome, "Copiando", feito += item.Tamanho, inv.Total));
                }
            }
            finally
            {
                // Se parou no meio, espera as leituras já começadas, para não deixar arquivos do mundo abertos
                foreach (var t in fila.Select(x => x.Tarefa).OfType<Task>())
                    try { t.Wait(CancellationToken.None); } catch (AggregateException) { }
            }
            zip.Texto("arquivos.tsv", lista.ToString());
            zip.Texto("manifesto.json", JsonSerializer.Serialize(manifestar(danos), Arquivos.Json));
        }
        fluxo.Flush(true);   // força a gravação no disco, não só na memória
    }

    // Uma leitura só do original: calcula a impressão digital, procura danos no terreno e comprime
    static Lido LerInteiro(string nome, ItemDoInventario item)
    {
        var tudo = ArrayPool<byte>.Shared.Rent((int)item.Tamanho + 1);
        try
        {
            using var origem = Arquivos.Ler(item.Caminho);
            // Tenta ler 1 byte a mais: se vier, o arquivo cresceu, e a conferência vai perceber
            var dados = tudo.AsSpan(0, origem.ReadAtLeast(tudo.AsSpan(0, (int)item.Tamanho + 1), (int)item.Tamanho + 1, throwOnEndOfStream: false));
            return new(EscritorDeZip.Comprimir(dados), Convert.ToHexStringLower(SHA256.HashData(dados)), Regiao.EhRegiao(nome) ? Regiao.ContarDanos(dados) : 0);
        }
        finally { ArrayPool<byte>.Shared.Return(tudo); }
    }
}
