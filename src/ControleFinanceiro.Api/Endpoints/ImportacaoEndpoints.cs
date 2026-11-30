using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ControleFinanceiro.Api.Auth;
using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using ControleFinanceiro.Api.Services.Importacao;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Api.Endpoints;

public record ArquivoImportadoResponse(
    Guid Id, string NomeArquivo, FormatoArquivo Formato, Guid ContaId, string Conta, DateOnly? PeriodoInicio, DateOnly? PeriodoFim,
    int QuantidadeLinhas, int QuantidadeDuplicadas, int NaoClassificadas, decimal TotalDebitos, decimal TotalCreditos, DateTime ImportadoEm);

public record ClassificarLoteRequest(
    [Required, MinLength(1)] Guid[] Ids,
    [StringLength(120)] string? Categoria = null,
    ClassificacaoGasto? Classificacao = null,
    string[]? AdicionarTags = null,
    string[]? RemoverTags = null,
    bool? ExcluirDaProjecao = null);

public record ParearTransferenciaRequest(Guid DebitoId, Guid CreditoId);

public static class ImportacaoEndpoints
{
    public static void MapImportacao(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/importacao").WithTags("Importação").RequireAuthorization();

        g.MapPost("/", async ([FromForm] IFormFile arquivo, [FromForm] Guid? contaId, ClaimsPrincipal u,
            ImportacaoService svc, CancellationToken ct) =>
        {
            if (arquivo.Length == 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["arquivo"] = ["Arquivo vazio."] });
            if (arquivo.Length > ImportacaoService.TamanhoMaximo)
                return Results.Problem("Arquivo maior que 5 MB.", statusCode: StatusCodes.Status413PayloadTooLarge);

            using var ms = new MemoryStream();
            await arquivo.CopyToAsync(ms, ct);
            try
            {
                var r = await svc.ImportarAsync(u.UsuarioId(), arquivo.FileName, ms.ToArray(), contaId, ct);
                return Results.Created($"/api/importacao/{r.ArquivoId}", r);
            }
            catch (ImportacaoException ex)
            {
                return Results.Problem(ex.Message, statusCode: ex.Status);
            }
        })
        .DisableAntiforgery()
        .Accepts<IFormFile>("multipart/form-data")
        .WithSummary("Importa extrato (OFX, CSV ou PDF Itaú/Nubank). Linhas já existentes na conta são ignoradas e " +
                     "transferências entre contas próprias são conciliadas automaticamente");

        // ------------------------------------------------------------ Consolidação entre contas da família
        g.MapPost("/conciliar", async (ClaimsPrincipal u, ConciliacaoService svc, CancellationToken ct) =>
            Results.Ok(await svc.ConciliarAsync(u.UsuarioId(), ct)))
            .WithSummary("Reprocessa a detecção de transferências entre contas da família (pares e internas sem par)");

        g.MapGet("/transferencias", async (ClaimsPrincipal u, AppDbContext db, int? ano, int? mes, CancellationToken ct) =>
        {
            if (Comum.ValidarMes(ano, mes) is { } erro) return erro;
            var uid = u.UsuarioId();
            var q = db.Transacoes.AsNoTracking().Where(t => t.UsuarioId == uid && t.Classificacao == ClassificacaoGasto.Transferencia);
            if (ano is not null && mes is not null) { var c = Comum.Competencia(ano.Value, mes.Value); q = q.Where(t => t.Competencia == c); }
            else if (ano is not null) q = q.Where(t => t.Competencia.Year == ano);
            var itens = await q.OrderByDescending(t => t.Data)
                .Select(t => new
                {
                    t.Id, t.Tipo, t.Data, t.Valor, t.Descricao,
                    Conta = t.Conta!.Banco + " " + t.Conta.Numero,
                    Par = db.Transacoes.Where(p => p.Id == t.TransferenciaParId)
                        .Select(p => new { p.Id, p.Data, p.Descricao, Conta = p.Conta!.Banco + " " + p.Conta.Numero, Titular = p.Usuario.Nome })
                        .FirstOrDefault()
                }).ToListAsync(ct);
            return Results.Ok(itens);
        }).WithSummary("Transferências entre contas da família: com par (outra ponta importada, inclusive de outro membro) ou internas sem par");

        g.MapPost("/transferencias", async (ParearTransferenciaRequest req, ClaimsPrincipal u, AppDbContext db,
            ConciliacaoService svc, CancellationToken ct) =>
        {
            var uid = u.UsuarioId();
            var membros = await svc.MembrosAsync(uid, ct);
            var d = await db.Transacoes.SingleOrDefaultAsync(t => t.Id == req.DebitoId && membros.Contains(t.UsuarioId), ct);
            var c = await db.Transacoes.SingleOrDefaultAsync(t => t.Id == req.CreditoId && membros.Contains(t.UsuarioId), ct);
            if (d is null || c is null || (d.UsuarioId != uid && c.UsuarioId != uid)) return Results.NotFound();
            if (d.Tipo != TipoTransacao.Debito || c.Tipo != TipoTransacao.Credito)
                return Results.Problem("Informe um débito e um crédito.", statusCode: 400);
            if (d.ContaId == c.ContaId) return Results.Problem("As duas pontas devem ser de contas diferentes.", statusCode: 400);
            if (d.TransferenciaParId is not null || c.TransferenciaParId is not null)
                return Results.Conflict("Uma das linhas já está pareada. Desfaça o par atual antes.");
            d.IgnorarConciliacao = c.IgnorarConciliacao = false;
            ConciliacaoService.Parear(d, c);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).WithSummary("Pareia manualmente um débito e um crédito (contas suas ou de membro da família)");

        g.MapDelete("/transferencias/{transacaoId:guid}", async (Guid transacaoId, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
        {
            var uid = u.UsuarioId();
            var t = await db.Transacoes.SingleOrDefaultAsync(x => x.Id == transacaoId && x.UsuarioId == uid
                                                                  && x.Classificacao == ClassificacaoGasto.Transferencia, ct);
            if (t is null) return Results.NotFound();
            var par = t.TransferenciaParId is null ? null : await db.Transacoes.SingleOrDefaultAsync(x => x.Id == t.TransferenciaParId, ct);
            foreach (var x in new[] { t, par }.OfType<Transacao>())
            {
                x.TransferenciaParId = null;
                x.Classificacao = ClassificacaoGasto.NaoClassificado;
                x.IgnorarConciliacao = true; // não volta a ser marcada automaticamente
                if (x.Categoria == ConciliacaoService.CategoriaTransferencia) x.Categoria = null;
                x.AtualizadoEm = DateTime.UtcNow;
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).WithSummary("Desfaz uma transferência identificada (par ou interna). As linhas voltam a contar e não são remarcadas");

        g.MapGet("/", (ClaimsPrincipal u, AppDbContext db, Guid? contaId, CancellationToken ct) =>
        {
            var q = db.ArquivosImportados.AsNoTracking().Where(a => a.UsuarioId == u.UsuarioId());
            if (contaId is not null) q = q.Where(a => a.ContaId == contaId);
            return Resumo(q.OrderByDescending(a => a.ImportadoEm)).ToListAsync(ct);
        });

        g.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            await Resumo(db.ArquivosImportados.AsNoTracking().Where(a => a.Id == id && a.UsuarioId == u.UsuarioId())).SingleOrDefaultAsync(ct)
                is { } r ? Results.Ok(r) : Results.NotFound());

        g.MapGet("/{id:guid}/linhas", async (Guid id, ClaimsPrincipal u, AppDbContext db, bool? somenteNaoClassificadas,
            TipoTransacao? tipo, CancellationToken ct) =>
        {
            var uid = u.UsuarioId();
            if (!await db.ArquivosImportados.AnyAsync(a => a.Id == id && a.UsuarioId == uid, ct)) return Results.NotFound();
            var q = db.Transacoes.AsNoTracking().Where(t => t.ArquivoImportadoId == id && t.UsuarioId == uid);
            if (somenteNaoClassificadas == true) q = q.Where(t => t.Classificacao == ClassificacaoGasto.NaoClassificado);
            if (tipo is not null) q = q.Where(t => t.Tipo == tipo);
            return Results.Ok(await Movimentos.Projetar(q.OrderBy(t => t.Data).ThenBy(t => t.Id)).ToListAsync(ct));
        }).WithSummary("Linhas do extrato importado");

        g.MapGet("/{id:guid}/download", async (Guid id, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
        {
            var a = await db.ArquivosImportados.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.UsuarioId == u.UsuarioId(), ct);
            return a is null ? Results.NotFound() : Results.File(a.Conteudo, "application/octet-stream", a.NomeArquivo);
        }).WithSummary("Baixa o arquivo original importado");

        g.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
        {
            var uid = u.UsuarioId();
            var a = await db.ArquivosImportados.SingleOrDefaultAsync(x => x.Id == id && x.UsuarioId == uid, ct);
            if (a is null) return Results.NotFound();
            db.ArquivosImportados.Remove(a); // linhas removidas em cascata
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).WithSummary("Desfaz a importação, removendo o arquivo e todas as suas linhas");

        // ------------------------------------------------------------ Classificação / tags das linhas
        g.MapPut("/linhas/{linhaId:guid}", (Guid linhaId, ClassificarLinhaRequest req, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            Movimentos.EditarAsync(linhaId, req, u.UsuarioId(), db, null, ct))
            .WithSummary("Classifica/edita uma linha importada (categoria, classificação, tags, competência). " +
                         "AplicarEmSemelhantes replica nas linhas não classificadas com a mesma descrição");

        g.MapPost("/linhas/classificar", async (ClassificarLoteRequest req, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
        {
            var uid = u.UsuarioId();
            var linhas = await db.Transacoes.Include(x => x.Tags)
                .Where(x => x.UsuarioId == uid && x.ArquivoImportadoId != null && req.Ids.Contains(x.Id))
                .ToListAsync(ct);
            if (linhas.Count == 0) return Results.NotFound();

            var adicionar = await Comum.ResolverTagsAsync(db, uid, req.AdicionarTags, ct);
            var remover = (req.RemoverTags ?? []).Select(n => n.Trim().ToLowerInvariant()).ToHashSet();

            foreach (var t in linhas)
            {
                if (req.Categoria is not null) t.Categoria = req.Categoria.Trim().Length == 0 ? null : req.Categoria.Trim();
                if (req.Classificacao is not null) t.Classificacao = req.Classificacao.Value;
                if (req.ExcluirDaProjecao is not null) t.ExcluirDaProjecao = req.ExcluirDaProjecao.Value;
                foreach (var tag in t.Tags.Where(x => remover.Contains(x.Nome.ToLowerInvariant())).ToList()) t.Tags.Remove(tag);
                foreach (var tag in adicionar.Where(a => t.Tags.All(x => x.Id != a.Id))) t.Tags.Add(tag);
                t.AtualizadoEm = DateTime.UtcNow;
            }
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { Atualizadas = linhas.Count, NaoEncontradas = req.Ids.Length - linhas.Count });
        }).WithSummary("Classifica várias linhas de uma vez e adiciona/remove tags");
    }

    private static IQueryable<ArquivoImportadoResponse> Resumo(IQueryable<ArquivoImportado> q) => q.Select(a => new ArquivoImportadoResponse(
        a.Id, a.NomeArquivo, a.Formato, a.ContaId, a.Conta.Banco + " ag " + a.Conta.Agencia + " cc " + a.Conta.Numero,
        a.PeriodoInicio, a.PeriodoFim, a.QuantidadeLinhas, a.QuantidadeDuplicadas,
        a.Transacoes.Count(t => t.Classificacao == ClassificacaoGasto.NaoClassificado),
        a.Transacoes.Where(t => t.Tipo == TipoTransacao.Debito).Sum(t => t.Valor),
        a.Transacoes.Where(t => t.Tipo == TipoTransacao.Credito).Sum(t => t.Valor),
        a.ImportadoEm));
}
