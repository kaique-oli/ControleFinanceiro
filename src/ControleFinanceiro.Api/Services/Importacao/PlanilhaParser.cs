using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ControleFinanceiro.Api.Domain;

namespace ControleFinanceiro.Api.Services.Importacao;

public record LinhaPlanilha(string Aba, int Linha, DateOnly Competencia, TipoTransacao Tipo, string Descricao, ClassificacaoGasto Classificacao, decimal Valor);

/// <summary>
/// Lê o histórico da planilha "financeiro gk" (.ods):
/// <list type="bullet">
/// <item><c>entrada_de_dados</c>: A id · B ano · C mês · D classificação · E valor receita (total do mês) · F despesa · G valor despesa · H checklist</item>
/// <item><c>receita</c>: A ano · B mês · C item · D valor (itens de receita; existe a partir de 2026)</item>
/// </list>
/// Receitas: itens da aba <c>receita</c> quando o mês existe nela; senão o total do mês de <c>entrada_de_dados</c> (anos antigos).
/// </summary>
public static partial class PlanilhaParser
{
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    private static readonly string[] Meses = ["janeiro", "fevereiro", "marco", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"];

    public static List<LinhaPlanilha> Ler(byte[] ods, DateOnly ultimaCompetencia)
    {
        var abas = LerAbas(ods);
        if (!abas.TryGetValue("entrada_de_dados", out var entrada) || !abas.TryGetValue("receita", out var receita))
            throw new FormatoNaoSuportadoException("Planilha sem as abas 'entrada_de_dados' e 'receita'.");

        var resultado = new List<LinhaPlanilha>();

        // ---- despesas
        var despesas = new List<(int linha, DateOnly comp, string nome, string? classe, decimal valor)>();
        var totaisReceita = new List<(int linha, DateOnly comp, decimal valor)>();
        foreach (var (num, c) in entrada.Skip(1))
        {
            if (Competencia(c, 1, 2) is not { } comp || comp > ultimaCompetencia) continue;
            if (Numero(c, 4) is { } rec and > 0) totaisReceita.Add((num, comp, rec));
            var nome = Texto(c, 5);
            if (Numero(c, 6) is { } val and > 0 && !string.IsNullOrWhiteSpace(nome) && !nome.StartsWith('#'))
                despesas.Add((num, comp, nome.Trim(), Texto(c, 3), val));
        }

        // classificação herdada por nome (anos antigos não tinham a coluna)
        var porNome = despesas
            .Select(d => (chave: Contas.Normalizar(d.nome), classe: Classificar(d.classe)))
            .Where(x => x.classe is not null)
            .GroupBy(x => x.chave)
            .ToDictionary(g => g.Key, g => g.GroupBy(x => x.classe!.Value).OrderByDescending(x => x.Count()).First().Key);

        foreach (var d in despesas)
        {
            var classe = Classificar(d.classe)
                         ?? porNome.GetValueOrDefault(Contas.Normalizar(d.nome), ClassificacaoGasto.Recorrente);
            resultado.Add(new LinhaPlanilha("entrada_de_dados", d.linha, d.comp, TipoTransacao.Debito, d.nome, classe, d.valor));
        }

        // ---- receitas
        var itensReceita = new List<LinhaPlanilha>();
        foreach (var (num, c) in receita.Skip(1))
        {
            if (Competencia(c, 0, 1) is not { } comp || comp > ultimaCompetencia) continue;
            var item = Texto(c, 2);
            if (Numero(c, 3) is { } val and > 0 && !string.IsNullOrWhiteSpace(item))
                itensReceita.Add(new LinhaPlanilha("receita", num, comp, TipoTransacao.Credito, item.Trim(),
                    RegexReceitaFixa().IsMatch(item) ? ClassificacaoGasto.Recorrente : ClassificacaoGasto.Pontual, val));
        }
        var mesesComItens = itensReceita.Select(i => i.Competencia).ToHashSet();
        resultado.AddRange(itensReceita);
        resultado.AddRange(totaisReceita
            .Where(t => !mesesComItens.Contains(t.comp))
            .Select(t => new LinhaPlanilha("entrada_de_dados", t.linha, t.comp, TipoTransacao.Credito, "receita do mês", ClassificacaoGasto.Recorrente, t.valor)));

        return resultado.OrderBy(r => r.Competencia).ThenBy(r => r.Tipo).ThenBy(r => r.Linha).ToList();
    }

    private static ClassificacaoGasto? Classificar(string? texto) => Contas.Normalizar(texto) switch
    {
        "RECORRENTE" => ClassificacaoGasto.Recorrente,
        "INVESTIMENTO" => ClassificacaoGasto.Investimento,
        "PONTUAL" => ClassificacaoGasto.Pontual,
        "CARTAO DE CREDITO" => ClassificacaoGasto.CartaoCredito,
        "" or "0" => null,
        _ => ClassificacaoGasto.Pontual // "diversao", "saidas/diversao", "antiga"…
    };

    private static DateOnly? Competencia(string?[] c, int colAno, int colMes)
    {
        if (!int.TryParse(Texto(c, colAno), out var ano) || ano is < 2000 or > 2100) return null;
        var mes = Array.IndexOf(Meses, Contas.Normalizar(Texto(c, colMes)).ToLowerInvariant().Replace("ç", "c")) + 1;
        return mes > 0 ? new DateOnly(ano, mes, 1) : null;
    }

    private static string? Texto(string?[] c, int i) => i < c.Length ? c[i] : null;

    private static decimal? Numero(string?[] c, int i) =>
        decimal.TryParse(Texto(c, i), NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v)
            ? Math.Round(v, 2) : null;

    /// <summary>
    /// Abas → linhas (nº da linha, células). Valor numérico (office:value) tem prioridade sobre o texto exibido.
    /// </summary>
    private static Dictionary<string, List<(int num, string?[] celulas)>> LerAbas(byte[] ods)
    {
        using var zip = new ZipArchive(new MemoryStream(ods));
        var entrada = zip.GetEntry("content.xml") ?? throw new FormatoNaoSuportadoException("Arquivo .ods inválido (sem content.xml).");
        using var leitor = new StreamReader(entrada.Open());
        // planilhas exportadas pelo Excel podem repetir este atributo na mesma célula (XML inválido)
        var xml = RegexValidacaoDuplicada().Replace(leitor.ReadToEnd(), "");
        var doc = XDocument.Parse(xml);

        var abas = new Dictionary<string, List<(int, string?[])>>();
        foreach (var aba in doc.Descendants(Table + "table"))
        {
            var linhas = new List<(int, string?[])>();
            var num = 0;
            foreach (var row in aba.Elements(Table + "table-row"))
            {
                var repete = int.TryParse((string?)row.Attribute(Table + "number-rows-repeated"), out var r) ? r : 1;
                num++;
                var celulas = new List<string?>();
                foreach (var cel in row.Elements().Where(e => e.Name == Table + "table-cell" || e.Name == Table + "covered-table-cell"))
                {
                    var rep = int.TryParse((string?)cel.Attribute(Table + "number-columns-repeated"), out var n) ? Math.Min(n, 50) : 1;
                    var valor = (string?)cel.Attribute(Office + "value")
                                ?? string.Join(" ", cel.Descendants(Text + "p").Select(p => p.Value)).Trim();
                    for (var i = 0; i < rep; i++) celulas.Add(string.IsNullOrEmpty(valor) ? null : valor);
                }
                if (celulas.Any(x => x is not null)) linhas.Add((num, celulas.ToArray()));
                num += repete - 1;
            }
            abas[(string?)aba.Attribute(Table + "name") ?? $"aba{abas.Count}"] = linhas;
        }
        return abas;
    }

    [GeneratedRegex(@"\s+table:content-validation-name=""[^""]*""")]
    private static partial Regex RegexValidacaoDuplicada();

    [GeneratedRegex(@"salario|alimentacao|aluguel", RegexOptions.IgnoreCase)]
    private static partial Regex RegexReceitaFixa();
}
