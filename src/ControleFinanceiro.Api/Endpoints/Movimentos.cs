using System.ComponentModel.DataAnnotations;
using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Api.Endpoints;

/// <summary>Lançamento de extrato: débito (gasto) ou crédito (receita).</summary>
public record MovimentoResponse(
    Guid Id, TipoTransacao Tipo, DateOnly Data, int Ano, int Mes, string Descricao, string? DescricaoOriginal,
    string? Categoria, ClassificacaoGasto Classificacao, decimal Valor, bool Pago, bool ExcluirDaProjecao,
    Guid? ContaId, string? Conta, Guid? ArquivoImportadoId, Guid? FinanciamentoId, Guid? TransferenciaParId, string? Observacao,
    IEnumerable<TagResponse> Tags);

/// <summary>
/// Edição/classificação de um lançamento. Valor, data e conta vêm do extrato e não mudam.
/// Campos nulos não são alterados; <c>Tags</c> substitui o conjunto atual.
/// Crédito com classificação <c>Recorrente</c> = receita fixa (entra na projeção); <c>Transferencia</c> = não é receita/despesa.
/// </summary>
public record ClassificarLinhaRequest(
    [StringLength(250)] string? Descricao = null,
    [StringLength(120)] string? Categoria = null,
    ClassificacaoGasto? Classificacao = null,
    string[]? Tags = null,
    [Range(2000, 2100)] int? Ano = null,
    [Range(1, 12)] int? Mes = null,
    bool? ExcluirDaProjecao = null,
    Guid? FinanciamentoId = null,
    [StringLength(500)] string? Observacao = null,
    bool AplicarEmSemelhantes = false);

public static class Movimentos
{
    public static IQueryable<MovimentoResponse> Projetar(IQueryable<Transacao> q) => q.Select(x => new MovimentoResponse(
        x.Id, x.Tipo, x.Data, x.Competencia.Year, x.Competencia.Month, x.Descricao, x.DescricaoOriginal,
        x.Categoria, x.Classificacao, x.Valor, x.Pago, x.ExcluirDaProjecao,
        x.ContaId, x.Conta != null ? x.Conta.Banco + " " + x.Conta.Numero : null,
        x.ArquivoImportadoId, x.FinanciamentoId, x.TransferenciaParId, x.Observacao,
        x.Tags.OrderBy(tg => tg.Nome).Select(tg => new TagResponse(tg.Id, tg.Nome, tg.Cor))));

    public static Task<MovimentoResponse> Buscar(AppDbContext db, Guid id, CancellationToken ct) =>
        Projetar(db.Transacoes.AsNoTracking().Where(x => x.Id == id)).SingleAsync(ct);

    /// <summary>Filtros comuns de listagem (competência, classificação, categoria, tag, conta, busca).</summary>
    public static IQueryable<Transacao> Filtrar(IQueryable<Transacao> q, int? ano, int? mes, ClassificacaoGasto? classificacao,
        string? categoria, string? tag, Guid? contaId, string? busca, bool incluirTransferencias)
    {
        if (ano is not null && mes is not null) { var c = Comum.Competencia(ano.Value, mes.Value); q = q.Where(x => x.Competencia == c); }
        else if (ano is not null) q = q.Where(x => x.Competencia.Year == ano);
        if (classificacao is not null) q = q.Where(x => x.Classificacao == classificacao);
        else if (!incluirTransferencias) q = q.Where(x => x.Classificacao != ClassificacaoGasto.Transferencia);
        if (!string.IsNullOrWhiteSpace(categoria)) q = q.Where(x => x.Categoria != null && x.Categoria.ToLower() == categoria.ToLower());
        if (!string.IsNullOrWhiteSpace(tag)) q = q.Where(x => x.Tags.Any(tg => tg.Nome.ToLower() == tag.ToLower()));
        if (contaId is not null) q = q.Where(x => x.ContaId == contaId);
        if (!string.IsNullOrWhiteSpace(busca))
        {
            var b = busca.ToLower();
            q = q.Where(x => x.Descricao.ToLower().Contains(b) || (x.Categoria != null && x.Categoria.ToLower().Contains(b))
                             || (x.DescricaoOriginal != null && x.DescricaoOriginal.ToLower().Contains(b)));
        }
        return q;
    }

    /// <summary>Aplica a edição a um lançamento (opcionalmente restrito a débito ou crédito) e às linhas semelhantes.</summary>
    public static async Task<IResult> EditarAsync(Guid id, ClassificarLinhaRequest req, Guid uid, AppDbContext db,
        TipoTransacao? tipo, CancellationToken ct)
    {
        var t = await db.Transacoes.Include(x => x.Tags)
            .SingleOrDefaultAsync(x => x.Id == id && x.UsuarioId == uid && (tipo == null || x.Tipo == tipo), ct);
        if (t is null) return Results.NotFound();
        if ((req.Ano is null) != (req.Mes is null))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["competencia"] = ["Informe ano e mês juntos."] });
        if (req.FinanciamentoId is not null && !await db.Financiamentos.AnyAsync(f => f.Id == req.FinanciamentoId && f.UsuarioId == uid, ct))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["financiamentoId"] = ["Financiamento não encontrado."] });

        var tags = req.Tags is null ? null : await Comum.ResolverTagsAsync(db, uid, req.Tags, ct);
        var descricaoAnterior = t.Descricao;
        Aplicar(t, req, tags);

        var semelhantes = 0;
        if (req.AplicarEmSemelhantes)
        {
            var outras = await db.Transacoes.Include(x => x.Tags)
                .Where(x => x.UsuarioId == uid && x.Id != t.Id && x.Tipo == t.Tipo
                            && x.Classificacao == ClassificacaoGasto.NaoClassificado && x.Descricao == descricaoAnterior)
                .ToListAsync(ct);
            foreach (var o in outras) Aplicar(o, req with { Ano = null, Mes = null }, tags);
            semelhantes = outras.Count;
        }

        await db.SaveChangesAsync(ct);
        return Results.Ok(new { Linha = await Buscar(db, t.Id, ct), SemelhantesAtualizadas = semelhantes });
    }

    private static void Aplicar(Transacao t, ClassificarLinhaRequest r, List<Tag>? tags)
    {
        if (!string.IsNullOrWhiteSpace(r.Descricao)) t.Descricao = r.Descricao.Trim();
        if (r.Categoria is not null) t.Categoria = r.Categoria.Trim().Length == 0 ? null : r.Categoria.Trim();
        if (r.Classificacao is not null) t.Classificacao = r.Classificacao.Value;
        if (r.Ano is not null && r.Mes is not null) t.Competencia = Comum.Competencia(r.Ano.Value, r.Mes.Value);
        if (r.ExcluirDaProjecao is not null) t.ExcluirDaProjecao = r.ExcluirDaProjecao.Value;
        if (r.FinanciamentoId is not null) t.FinanciamentoId = r.FinanciamentoId;
        if (r.Observacao is not null) t.Observacao = r.Observacao;
        if (tags is not null)
        {
            t.Tags.Clear();
            foreach (var tag in tags) t.Tags.Add(tag);
        }
        t.AtualizadoEm = DateTime.UtcNow;
    }
}
