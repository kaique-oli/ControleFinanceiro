using System.Globalization;
using System.Text;
using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using Microsoft.EntityFrameworkCore;
using static ControleFinanceiro.Api.Services.Importacao.Contas;

namespace ControleFinanceiro.Api.Services.Importacao;

public record ResultadoConciliacao(int Pares, int InternasSemPar);

/// <summary>
/// Consolida extratos das contas da família (o usuário e os membros da mesma <see cref="Familia"/>):
/// <list type="number">
/// <item><b>Pares:</b> débito numa conta e crédito de mesmo valor em outra conta da família (até 2 dias), com evidência —
///   a descrição cita o número da outra conta ou o nome de um titular. Ex.: Pix Itaú → Nubank do Kaique; Kaique → Gessica.</item>
/// <item><b>Internas sem par:</b> lançamento não classificado que cita o nome de um titular da família ou o número de outra conta
///   da família, cuja outra ponta não foi importada. Ex.: Gessica → Itaú dela; Kaique ← BMG dele.</item>
/// </list>
/// Ambos viram <see cref="ClassificacaoGasto.Transferencia"/>: não contam como receita nem despesa.
/// </summary>
public class ConciliacaoService(AppDbContext db)
{
    private const int ToleranciaDias = 2;
    public const string CategoriaTransferencia = "transferência entre contas";

    /// <summary>Ids do usuário e dos membros da família dele.</summary>
    public async Task<List<Guid>> MembrosAsync(Guid usuarioId, CancellationToken ct)
    {
        var familiaId = await db.Users.Where(u => u.Id == usuarioId).Select(u => u.FamiliaId).SingleOrDefaultAsync(ct);
        return familiaId is null
            ? [usuarioId]
            : await db.Users.Where(u => u.FamiliaId == familiaId).Select(u => u.Id).ToListAsync(ct);
    }

    public async Task<ResultadoConciliacao> ConciliarAsync(Guid usuarioId, CancellationToken ct)
    {
        var membros = await MembrosAsync(usuarioId, ct);
        var contas = await db.Contas.AsNoTracking().Where(c => membros.Contains(c.UsuarioId)).ToDictionaryAsync(c => c.Id, ct);
        if (contas.Count == 0) return new(0, 0);

        var candidatas = await db.Transacoes
            .Where(t => membros.Contains(t.UsuarioId) && t.ContaId != null && t.ArquivoImportadoId != null
                        && t.TransferenciaParId == null && !t.IgnorarConciliacao
                        && t.ArquivoImportado!.Formato != FormatoArquivo.Planilha
                        && (t.Classificacao == ClassificacaoGasto.NaoClassificado || t.Classificacao == ClassificacaoGasto.Transferencia))
            .ToListAsync(ct);

        var titulares = contas.Values.Select(c => Normalizar(c.Titular)).Where(n => n.Split(' ').Length >= 2).Distinct().ToList();
        var documentos = contas.Values.Select(c => c.DocumentoParcial).OfType<string>().ToHashSet();
        bool CitaFamilia(string texto) =>
            titulares.Any(Normalizar(texto).Contains) || DocumentosCitados(texto).Any(documentos.Contains);

        // 1) pares débito ⇄ crédito
        var creditos = candidatas.Where(t => t.Tipo == TipoTransacao.Credito).ToList();
        var pareadas = new HashSet<Guid>();
        var pares = 0;
        foreach (var d in candidatas.Where(t => t.Tipo == TipoTransacao.Debito).OrderBy(t => t.Data))
        {
            var contaD = contas[d.ContaId!.Value];
            var c = creditos
                .Where(c => !pareadas.Contains(c.Id) && c.ContaId != d.ContaId && c.Valor == d.Valor
                            && Math.Abs(c.Data.DayNumber - d.Data.DayNumber) <= ToleranciaDias
                            && TemEvidencia(d, contaD, c, contas[c.ContaId!.Value], CitaFamilia))
                .OrderBy(c => Math.Abs(c.Data.DayNumber - d.Data.DayNumber))
                .FirstOrDefault();
            if (c is null) continue;

            pareadas.Add(c.Id);
            pareadas.Add(d.Id);
            Parear(d, c);
            pares++;
        }

        // 2) internas sem par (a outra ponta não foi importada)
        var numeros = contas.Values.Select(c => (c.Id, Numero: Digitos(c.Numero))).Where(x => x.Numero.Length >= 6).ToList();
        var internas = 0;
        foreach (var t in candidatas.Where(t => !pareadas.Contains(t.Id) && t.Classificacao == ClassificacaoGasto.NaoClassificado))
        {
            var texto = t.DescricaoOriginal ?? t.Descricao;
            var digitos = SoDigitos(texto);
            if (CitaFamilia(texto) || numeros.Any(n => n.Id != t.ContaId && digitos.Contains(n.Numero)))
            {
                MarcarInterna(t);
                internas++;
            }
        }

        if (pares + internas > 0) await db.SaveChangesAsync(ct);
        return new(pares, internas);
    }

    public static void Parear(Transacao debito, Transacao credito)
    {
        foreach (var (t, outra) in new[] { (debito, credito), (credito, debito) })
        {
            t.TransferenciaParId = outra.Id;
            MarcarInterna(t);
        }
    }

    private static void MarcarInterna(Transacao t)
    {
        t.Classificacao = ClassificacaoGasto.Transferencia;
        t.Categoria ??= CategoriaTransferencia;
        t.AtualizadoEm = DateTime.UtcNow;
    }

    private static bool TemEvidencia(Transacao debito, Conta contaDebito, Transacao credito, Conta contaCredito, Func<string, bool> citaFamilia)
    {
        var descD = debito.DescricaoOriginal ?? debito.Descricao;
        var descC = credito.DescricaoOriginal ?? credito.Descricao;

        // uma ponta cita o número da outra conta
        if (CitaConta(descC, contaDebito.Numero) || CitaConta(descD, contaCredito.Numero)) return true;

        // uma ponta cita nome ou CPF parcial de um titular da família (Itaú: "PIX ENVIADO KAIQUE DE OLIVEIRA BISPO")
        return citaFamilia(descD) || citaFamilia(descC);
    }

    private static bool CitaConta(string descricao, string numeroConta)
    {
        var numero = Digitos(numeroConta);
        return numero.Length >= 5 && SoDigitos(descricao).Contains(numero);
    }
}

public static class Contas
{
    /// <summary>Maiúsculas, sem acentos e com espaços simples — para comparar nomes e descrições de extrato.</summary>
    public static string Normalizar(string? s)
    {
        var sb = new StringBuilder();
        foreach (var ch in (s ?? "").Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToUpperInvariant(ch));
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static string SoDigitos(string? s) => new((s ?? "").Where(char.IsDigit).ToArray());

    /// <summary>
    /// 6 dígitos centrais do primeiro CPF no texto: "146.532.337-64" ou "•••.532.337-••" ⇒ "532337".
    /// Não guarda o CPF completo (minimização — LGPD).
    /// </summary>
    public static string? DocumentoParcial(string? texto)
    {
        var m = System.Text.RegularExpressions.Regex.Match(texto ?? "", @"(?:\d{3}|[•*x]{3})\.(\d{3})\.(\d{3})-(?:\d{2}|[•*x]{2})");
        return m.Success ? m.Groups[1].Value + m.Groups[2].Value : null;
    }

    /// <summary>Todos os CPFs (parciais) citados numa descrição de extrato.</summary>
    public static IEnumerable<string> DocumentosCitados(string? texto) =>
        System.Text.RegularExpressions.Regex.Matches(texto ?? "", @"(?:\d{3}|[•*x]{3})\.(\d{3})\.(\d{3})-(?:\d{2}|[•*x]{2})")
            .Select(m => m.Groups[1].Value + m.Groups[2].Value);

    /// <summary>Dígitos sem zeros à esquerda: "0072482-0" e "72482-0" ⇒ "724820"; agência "0001" e "1" ⇒ "1".</summary>
    public static string Digitos(string? s)
    {
        var d = SoDigitos(s).TrimStart('0');
        return d.Length == 0 && !string.IsNullOrEmpty(s) ? "0" : d;
    }
}
