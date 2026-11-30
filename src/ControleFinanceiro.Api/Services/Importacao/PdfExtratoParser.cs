using System.Globalization;
using System.Text.RegularExpressions;
using ControleFinanceiro.Api.Domain;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace ControleFinanceiro.Api.Services.Importacao;

/// <summary>
/// Lê extratos em PDF pela posição das palavras na página (colunas em fração da largura).
/// Suporta: Itaú (extrato conta corrente) e Nubank (extrato da conta).
/// </summary>
public static partial class PdfExtratoParser
{
    private sealed record Palavra(double X, string Texto);
    private sealed record Linha(double Y, List<Palavra> Palavras)
    {
        public string Texto => string.Join(" ", Palavras.Select(p => p.Texto));
        public string Entre(double de, double ate) => string.Join(" ", Palavras.Where(p => p.X >= de && p.X < ate).Select(p => p.Texto));
    }

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static ExtratoLido Ler(byte[] conteudo)
    {
        using var doc = PdfDocument.Open(conteudo);
        var paginas = doc.GetPages().Select(LinhasDaPagina).ToList();
        var inicio = string.Join(" ", paginas.FirstOrDefault()?.Take(15).Select(l => l.Texto) ?? []);

        if (Regex.IsMatch(inicio, @"agência:\s*\d+\s*conta:", RegexOptions.IgnoreCase) && inicio.Contains("Extrato conta corrente", StringComparison.OrdinalIgnoreCase))
            return LerItau(paginas, inicio);
        if (paginas.SelectMany(p => p).Any(l => l.Texto.Contains("nubank.com.br", StringComparison.OrdinalIgnoreCase) || l.Texto.Contains("Nu Pagamentos S.A.", StringComparison.OrdinalIgnoreCase)))
            return LerNubank(paginas, inicio);

        throw new FormatoNaoSuportadoException("PDF de banco não reconhecido. Suportados: Itaú (extrato conta corrente) e Nubank (conta). Para outros bancos, use OFX ou CSV.");
    }

    // ------------------------------------------------------------------ Itaú
    // Colunas: Data <0.12 | Lançamentos 0.15–0.42 | Descrição 0.42–0.66 | Valor 0.66–0.82 | Saldo ≥0.82
    private static ExtratoLido LerItau(List<List<Linha>> paginas, string inicio)
    {
        var mConta = Regex.Match(inicio, @"agência:\s*(\d+)\s*conta:\s*([\d-]+)", RegexOptions.IgnoreCase);
        var titular = Regex.Match(inicio, @"^(.*?)\s+CPF:", RegexOptions.IgnoreCase).Groups[1].Value.Trim();
        var mPeriodo = Regex.Match(inicio, @"(\d{2}/\d{2}/\d{4})\s*até\s*(\d{2}/\d{2}/\d{4})");

        var linhas = new List<(DateOnly Data, decimal Valor, string Lanc, string Desc)>();
        int? atual = null;
        var naTabela = false;

        foreach (var l in paginas.SelectMany(p => p))
        {
            var texto = l.Texto;
            if (texto.StartsWith("Data Lançamentos", StringComparison.OrdinalIgnoreCase)) { naTabela = true; atual = null; continue; }
            if (texto.StartsWith("Posição consolidada", StringComparison.OrdinalIgnoreCase)) break;
            if (!naTabela) continue;

            var dataTxt = l.Entre(0, 0.12);
            var valorTxt = l.Entre(0.66, 0.82);
            var lanc = l.Entre(0.15, 0.42);
            var desc = l.Entre(0.42, 0.66);

            if (DateOnly.TryParseExact(dataTxt, "dd/MM/yyyy", PtBr, DateTimeStyles.None, out var data))
            {
                if (EhValor(valorTxt))
                {
                    linhas.Add((data, ParseValor(valorTxt), lanc, desc));
                    atual = linhas.Count - 1;
                }
                else atual = null; // linha só de saldo do dia
            }
            else if (atual is int i)
            {
                var (d, v, la, de) = linhas[i];
                linhas[i] = (d, v, Juntar(la, lanc), Juntar(de, desc));
            }
        }

        var resultado = linhas.Select(x => new LinhaExtrato(x.Data, x.Valor, $"{x.Lanc} - {x.Desc}".Trim(' ', '-'), null,
            DescricaoCurta: $"{x.Lanc} - {x.Desc}".Trim(' ', '-'))).ToList();

        return new ExtratoLido(FormatoArquivo.Pdf,
            new ContaExtrato("Itaú Unibanco", "0341", mConta.Groups[1].Value, mConta.Groups[2].Value, TipoConta.ContaCorrente, Nulo(titular),
                Contas.DocumentoParcial(inicio)),
            mPeriodo.Success ? DateOnly.ParseExact(mPeriodo.Groups[1].Value, "dd/MM/yyyy", PtBr) : resultado.MinBy(x => x.Data)?.Data,
            mPeriodo.Success ? DateOnly.ParseExact(mPeriodo.Groups[2].Value, "dd/MM/yyyy", PtBr) : resultado.MaxBy(x => x.Data)?.Data,
            resultado);
    }

    // ------------------------------------------------------------------ Nubank
    // Colunas: Data <0.18 | Tipo 0.18–0.43 | Descrição 0.43–0.78 | Valor ≥0.78. O sinal vem do bloco "Total de entradas/saídas".
    private static ExtratoLido LerNubank(List<List<Linha>> paginas, string inicio)
    {
        var mConta = Regex.Match(inicio, @"Agência\s+(\d+)\s+Conta\s+([\d-]+)", RegexOptions.IgnoreCase);
        var titular = Regex.Match(inicio, @"^(.*?)\s+CPF", RegexOptions.IgnoreCase).Groups[1].Value.Trim();
        var mPeriodo = Regex.Match(inicio, @"(\d{2}) DE (\p{L}+) DE (\d{4}) a (\d{2}) DE (\p{L}+) DE (\d{4})", RegexOptions.IgnoreCase);

        var linhas = new List<(DateOnly Data, decimal Valor, string Tipo, string Desc)>();
        DateOnly? data = null;
        var sinal = 0;
        int? atual = null;

        for (var p = 0; p < paginas.Count; p++)
        {
            var ativo = false;
            foreach (var l in paginas[p])
            {
                var texto = l.Texto;
                if (!ativo)
                {
                    // 1ª página: tabela começa após "Movimentações"; demais: após o cabeçalho "VALORES EM R$"
                    if ((p == 0 && texto.StartsWith("Movimentações", StringComparison.OrdinalIgnoreCase))
                        || (p > 0 && texto.Contains("VALORES EM R$", StringComparison.OrdinalIgnoreCase)))
                        ativo = true;
                    continue;
                }
                if (texto.StartsWith("Tem alguma dúvida", StringComparison.OrdinalIgnoreCase)
                    || texto.StartsWith("O saldo líquido", StringComparison.OrdinalIgnoreCase)) break;

                var palavras = l.Palavras;
                var mData = RegexDataNubank().Match(l.Entre(0, 0.18));
                if (mData.Success)
                {
                    data = new DateOnly(int.Parse(mData.Groups[3].Value), Mes(mData.Groups[2].Value), int.Parse(mData.Groups[1].Value));
                    palavras = palavras.Where(x => x.X >= 0.18).ToList();
                }

                var corpo = string.Join(" ", palavras.Select(x => x.Texto));
                if (corpo.StartsWith("Total de entradas", StringComparison.OrdinalIgnoreCase)) { sinal = 1; atual = null; continue; }
                if (corpo.StartsWith("Total de saídas", StringComparison.OrdinalIgnoreCase)) { sinal = -1; atual = null; continue; }

                var valorTxt = l.Entre(0.78, 1.01);
                var tipo = l.Entre(0.18, 0.43);
                var desc = l.Entre(0.43, 0.78);

                if (EhValor(valorTxt) && data is not null && sinal != 0)
                {
                    linhas.Add((data.Value, sinal * ParseValor(valorTxt), tipo, desc));
                    atual = linhas.Count - 1;
                }
                else if (atual is int i)
                {
                    var (d, v, t, de) = linhas[i];
                    linhas[i] = (d, v, Juntar(t, tipo), Juntar(de, desc));
                }
            }
        }

        // Mesmo formato do MEMO do OFX ("Tipo - Descrição"), para descrições e sugestões coincidirem entre formatos
        var resultado = linhas.Select(x => new LinhaExtrato(x.Data, x.Valor,
            string.IsNullOrWhiteSpace(x.Desc) ? x.Tipo : $"{x.Tipo} - {x.Desc}", null)).ToList();

        DateOnly? Periodo(int g) => mPeriodo.Success
            ? new DateOnly(int.Parse(mPeriodo.Groups[g + 2].Value), Mes(mPeriodo.Groups[g + 1].Value), int.Parse(mPeriodo.Groups[g].Value))
            : null;

        return new ExtratoLido(FormatoArquivo.Pdf,
            new ContaExtrato("Nu Pagamentos", "0260", mConta.Groups[1].Value, mConta.Groups[2].Value, TipoConta.ContaCorrente, Nulo(titular),
                Contas.DocumentoParcial(inicio)),
            Periodo(1) ?? resultado.MinBy(x => x.Data)?.Data,
            Periodo(4) ?? resultado.MaxBy(x => x.Data)?.Data,
            resultado);
    }

    // ------------------------------------------------------------------ utilitários

    /// <summary>Agrupa palavras em linhas visuais (tolerância de 3pt — no Itaú a data fica 1–2pt acima do resto da linha).</summary>
    private static List<Linha> LinhasDaPagina(Page pagina)
    {
        var linhas = new List<Linha>();
        foreach (var w in pagina.GetWords().OrderByDescending(w => w.BoundingBox.Bottom))
        {
            var y = w.BoundingBox.Bottom;
            var linha = linhas.Count > 0 && Math.Abs(linhas[^1].Y - y) <= 3 ? linhas[^1] : null;
            if (linha is null) { linha = new Linha(y, []); linhas.Add(linha); }
            linha.Palavras.Add(new Palavra(w.BoundingBox.Left / pagina.Width, w.Text));
        }
        foreach (var l in linhas) l.Palavras.Sort((a, b) => a.X.CompareTo(b.X));
        return linhas;
    }

    private static bool EhValor(string s) => RegexValor().IsMatch(s.Replace(" ", ""));

    private static decimal ParseValor(string s) =>
        decimal.Parse(s.Replace(" ", "").Replace("+", ""), NumberStyles.Number | NumberStyles.AllowLeadingSign, PtBr);

    private static string Juntar(string a, string b) => string.IsNullOrWhiteSpace(b) ? a : string.IsNullOrWhiteSpace(a) ? b : $"{a} {b}";

    private static string? Nulo(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static int Mes(string nome)
    {
        var n = nome.ToUpperInvariant()[..3];
        string[] meses = ["JAN", "FEV", "MAR", "ABR", "MAI", "JUN", "JUL", "AGO", "SET", "OUT", "NOV", "DEZ"];
        var i = Array.IndexOf(meses, n);
        return i >= 0 ? i + 1 : throw new FormatException($"Mês inválido: {nome}");
    }

    [GeneratedRegex(@"^[+-]?\d{1,3}(\.\d{3})*,\d{2}$")]
    private static partial Regex RegexValor();

    [GeneratedRegex(@"^(\d{2})\s+([A-Z]{3})\s+(\d{4})$", RegexOptions.IgnoreCase)]
    private static partial Regex RegexDataNubank();
}
