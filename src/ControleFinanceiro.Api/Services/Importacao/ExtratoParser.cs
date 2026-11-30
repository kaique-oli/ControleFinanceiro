using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ControleFinanceiro.Api.Domain;

namespace ControleFinanceiro.Api.Services.Importacao;

/// <param name="DescricaoCurta">Quando o parser já sabe a descrição amigável; senão é derivada de <paramref name="Descricao"/>.</param>
public record LinhaExtrato(DateOnly Data, decimal Valor, string Descricao, string? IdExterno, string? DescricaoCurta = null);

public record ContaExtrato(string? Banco, string? CodigoBanco, string? Agencia, string? Numero, TipoConta Tipo,
    string? Titular = null, string? DocumentoParcial = null);

public record ExtratoLido(FormatoArquivo Formato, ContaExtrato? Conta, DateOnly? Inicio, DateOnly? Fim, IReadOnlyList<LinhaExtrato> Linhas);

public class FormatoNaoSuportadoException(string mensagem) : Exception(mensagem);

public static partial class ExtratoParser
{
    private static readonly Dictionary<string, string> Bancos = new()
    {
        ["0001"] = "Banco do Brasil",
        ["0033"] = "Santander",
        ["0077"] = "Banco Inter",
        ["0104"] = "Caixa Econômica Federal",
        ["0237"] = "Bradesco",
        ["0260"] = "Nu Pagamentos",
        ["0336"] = "C6 Bank",
        ["0341"] = "Itaú Unibanco",
        ["0748"] = "Sicredi",
        ["0756"] = "Sicoob"
    };

    public static string? NomeBanco(string? codigo) =>
        codigo is null ? null : Bancos.GetValueOrDefault(codigo.PadLeft(4, '0'));

    public static ExtratoLido Ler(string nomeArquivo, byte[] conteudo)
    {
        var ext = Path.GetExtension(nomeArquivo).ToLowerInvariant();
        return ext switch
        {
            ".ofx" or ".qfx" => LerOfx(conteudo),
            ".csv" => LerCsv(conteudo),
            ".pdf" => PdfExtratoParser.Ler(conteudo),
            _ => throw new FormatoNaoSuportadoException($"Extensão '{ext}' não suportada. Use OFX, CSV ou PDF (Itaú/Nubank).")
        };
    }

    // ---------------------------------------------------------------- OFX (SGML 1.x e XML 2.x)

    public static ExtratoLido LerOfx(byte[] conteudo)
    {
        var texto = Decodificar(conteudo);

        var cartao = texto.Contains("<CCACCTFROM>", StringComparison.OrdinalIgnoreCase);
        var blocoConta = Bloco(texto, cartao ? "CCACCTFROM" : "BANKACCTFROM");
        ContaExtrato? conta = null;
        if (blocoConta is not null)
        {
            var codigo = Campo(blocoConta, "BANKID")?.PadLeft(4, '0');
            var org = Campo(texto, "ORG");
            conta = new ContaExtrato(
                NomeBanco(codigo) ?? org,
                codigo ?? (org is not null && org.Contains("NU ", StringComparison.OrdinalIgnoreCase) ? "0260" : null),
                Campo(blocoConta, "BRANCHID") ?? "",
                Campo(blocoConta, "ACCTID"),
                cartao ? TipoConta.CartaoCredito : TipoConta.ContaCorrente);
        }

        var linhas = new List<LinhaExtrato>();
        foreach (Match m in RegexTransacao().Matches(texto))
        {
            var bloco = m.Groups[1].Value;
            var data = DataOfx(Campo(bloco, "DTPOSTED"));
            var valor = decimal.Parse(Campo(bloco, "TRNAMT")!.Replace(',', '.'), CultureInfo.InvariantCulture);
            var memo = Campo(bloco, "MEMO") ?? Campo(bloco, "NAME") ?? "(sem descrição)";
            linhas.Add(new LinhaExtrato(data, valor, memo.Trim(), Campo(bloco, "FITID")));
        }

        var inicio = Campo(texto, "DTSTART") is { } s ? DataOfx(s) : (DateOnly?)null;
        var fim = Campo(texto, "DTEND") is { } e ? DataOfx(e) : (DateOnly?)null;
        return new ExtratoLido(FormatoArquivo.Ofx, conta, inicio ?? linhas.MinOrNull(), fim ?? linhas.MaxOrNull(), linhas);
    }

    private static string Decodificar(byte[] conteudo)
    {
        // Cabeçalho é ASCII; só então decide o encoding do corpo.
        var cabecalho = Encoding.ASCII.GetString(conteudo, 0, Math.Min(conteudo.Length, 400));
        var latin = cabecalho.Contains("CHARSET:1252") || cabecalho.Contains("ENCODING:USASCII") || cabecalho.Contains("windows-1252", StringComparison.OrdinalIgnoreCase);
        return latin ? Encoding.Latin1.GetString(conteudo) : Encoding.UTF8.GetString(conteudo);
    }

    private static string? Bloco(string texto, string tag)
    {
        var m = Regex.Match(texto, $"<{tag}>(.*?)</{tag}>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>Lê &lt;TAG&gt;valor — com ou sem tag de fechamento (SGML).</summary>
    private static string? Campo(string texto, string tag)
    {
        var m = Regex.Match(texto, $"<{tag}>([^<\\r\\n]*)", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var v = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value.Trim());
        return v.Length == 0 ? null : v;
    }

    private static DateOnly DataOfx(string? valor)
    {
        if (valor is null || valor.Length < 8) throw new FormatException("Data OFX inválida.");
        return DateOnly.ParseExact(valor[..8], "yyyyMMdd", CultureInfo.InvariantCulture);
    }

    [GeneratedRegex("<STMTTRN>(.*?)</STMTTRN>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex RegexTransacao();

    // ---------------------------------------------------------------- CSV (Nubank conta e cartão)

    /// <summary>
    /// Conta Nubank: <c>Data,Valor,Identificador,Descrição</c> (dd/MM/yyyy, débitos negativos).<br/>
    /// Cartão Nubank: <c>date,title,amount</c> (yyyy-MM-dd, compras positivas).
    /// </summary>
    public static ExtratoLido LerCsv(byte[] conteudo)
    {
        var texto = Encoding.UTF8.GetString(conteudo).TrimStart('﻿');
        var linhasTexto = texto.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (linhasTexto.Length == 0) throw new FormatoNaoSuportadoException("CSV vazio.");

        var sep = linhasTexto[0].Count(c => c == ';') > linhasTexto[0].Count(c => c == ',') ? ';' : ',';
        var cab = DividirCsv(linhasTexto[0], sep).Select(c => c.Trim().ToLowerInvariant()).ToArray();

        int Col(params string[] nomes) => Array.FindIndex(cab, c => nomes.Contains(c));
        var iData = Col("data", "date");
        var iValor = Col("valor", "amount");
        var iDesc = Col("descrição", "descricao", "title", "histórico", "historico");
        var iId = Col("identificador", "id");
        if (iData < 0 || iValor < 0 || iDesc < 0)
            throw new FormatoNaoSuportadoException("CSV sem as colunas esperadas (Data/Valor/Descrição ou date/title/amount).");

        var cartao = cab.Contains("amount") && cab.Contains("title");
        var linhas = new List<LinhaExtrato>();
        foreach (var l in linhasTexto.Skip(1))
        {
            var c = DividirCsv(l, sep);
            if (c.Count <= Math.Max(iData, Math.Max(iValor, iDesc))) continue;

            var data = DateOnly.ParseExact(c[iData].Trim(), ["dd/MM/yyyy", "yyyy-MM-dd"], CultureInfo.InvariantCulture);
            var valor = ParseValor(c[iValor]);
            if (cartao) valor = -valor; // no CSV de cartão a compra vem positiva
            linhas.Add(new LinhaExtrato(data, valor, c[iDesc].Trim(), iId >= 0 ? c[iId].Trim() : null));
        }

        var conta = cartao ? new ContaExtrato(null, null, null, null, TipoConta.CartaoCredito) : null;
        return new ExtratoLido(FormatoArquivo.Csv, conta, linhas.MinOrNull(), linhas.MaxOrNull(), linhas);
    }

    private static decimal ParseValor(string bruto)
    {
        var v = bruto.Trim().Replace("R$", "").Replace(" ", "");
        // "1.234,56" (pt-BR) ou "1234.56" (invariant)
        if (v.Contains(',') ) v = v.Replace(".", "").Replace(',', '.');
        return decimal.Parse(v, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
    }

    private static List<string> DividirCsv(string linha, char sep)
    {
        var campos = new List<string>();
        var sb = new StringBuilder();
        var aspas = false;
        for (var i = 0; i < linha.Length; i++)
        {
            var ch = linha[i];
            if (ch == '"')
            {
                if (aspas && i + 1 < linha.Length && linha[i + 1] == '"') { sb.Append('"'); i++; }
                else aspas = !aspas;
            }
            else if (ch == sep && !aspas) { campos.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(ch);
        }
        campos.Add(sb.ToString());
        return campos;
    }

    private static DateOnly? MinOrNull(this List<LinhaExtrato> l) => l.Count == 0 ? null : l.Min(x => x.Data);
    private static DateOnly? MaxOrNull(this List<LinhaExtrato> l) => l.Count == 0 ? null : l.Max(x => x.Data);

    // ---------------------------------------------------------------- Descrição amigável

    /// <summary>
    /// Extrai a contraparte do MEMO do Nubank: "Transferência enviada pelo Pix - FULANO - CPF - BANCO" ⇒ "FULANO".
    /// </summary>
    public static string DescricaoCurta(string memo)
    {
        var partes = memo.Split(" - ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (partes.Length >= 2 && Regex.IsMatch(partes[0], "(Pix|Transfer|Pagamento|Compra|TED|DOC|Boleto)", RegexOptions.IgnoreCase))
        {
            // Pix via Open Banking traz "Iniciada por: X" antes do nome
            var nome = partes.Skip(1).FirstOrDefault(p => !p.StartsWith("Iniciada por", StringComparison.OrdinalIgnoreCase)) ?? partes[1];
            return Limitar($"{partes[0]} - {nome}", 250);
        }
        return Limitar(memo, 250);
    }

    private static string Limitar(string s, int max) => s.Length <= max ? s : s[..max];
}
