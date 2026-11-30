using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ControleFinanceiro.Api.Auth;
using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Api.Endpoints;

public record ContaRequest(
    [Required, StringLength(120)] string Banco,
    [StringLength(10)] string? CodigoBanco,
    [Required, StringLength(20)] string Agencia,
    [Required, StringLength(40)] string Numero,
    TipoConta Tipo = TipoConta.ContaCorrente,
    [StringLength(80)] string? Apelido = null,
    bool Ativa = true,
    [StringLength(150)] string? Titular = null);

public record ContaResponse(Guid Id, string Banco, string? CodigoBanco, string Agencia, string Numero, TipoConta Tipo, string? Apelido, bool Ativa, string? Titular);

public record TagRequest([Required, StringLength(60)] string Nome, [StringLength(9)] string? Cor);

/// <summary>Contas bancárias e tags — cadastros de apoio a gastos, receitas e importação.</summary>
public static class CadastrosEndpoints
{
    public static void MapCadastros(this IEndpointRouteBuilder app)
    {
        var contas = app.MapGroup("/api/contas").WithTags("Contas").RequireAuthorization();

        contas.MapGet("/", (ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            db.Contas.AsNoTracking().Where(c => c.UsuarioId == u.UsuarioId())
                .OrderBy(c => c.Banco).ThenBy(c => c.Numero)
                .Select(c => new ContaResponse(c.Id, c.Banco, c.CodigoBanco, c.Agencia, c.Numero, c.Tipo, c.Apelido, c.Ativa, c.Titular))
                .ToListAsync(ct));

        contas.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            await db.Contas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id && c.UsuarioId == u.UsuarioId(), ct) is { } c
                ? Results.Ok(Map(c)) : Results.NotFound());

        contas.MapPost("/", async (ContaRequest req, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
        {
            var uid = u.UsuarioId();
            if (await Duplicada(db, uid, req, null, ct)) return Results.Conflict("Conta já cadastrada.");
            var c = new Conta { UsuarioId = uid };
            Aplicar(c, req);
            db.Contas.Add(c);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/contas/{c.Id}", Map(c));
        });

        contas.MapPut("/{id:guid}", async (Guid id, ContaRequest req, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
        {
            var uid = u.UsuarioId();
            var c = await db.Contas.SingleOrDefaultAsync(x => x.Id == id && x.UsuarioId == uid, ct);
            if (c is null) return Results.NotFound();
            if (await Duplicada(db, uid, req, id, ct)) return Results.Conflict("Conta já cadastrada.");
            Aplicar(c, req);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Map(c));
        });

        contas.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
        {
            var c = await db.Contas.SingleOrDefaultAsync(x => x.Id == id && x.UsuarioId == u.UsuarioId(), ct);
            if (c is null) return Results.NotFound();
            if (await db.ArquivosImportados.AnyAsync(a => a.ContaId == id, ct))
                return Results.Conflict("Conta possui extratos importados. Exclua as importações ou desative a conta.");
            db.Contas.Remove(c);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        var tags = app.MapGroup("/api/tags").WithTags("Tags").RequireAuthorization();

        tags.MapGet("/", (ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            db.Tags.AsNoTracking().Where(t => t.UsuarioId == u.UsuarioId()).OrderBy(t => t.Nome)
                .Select(t => new TagResponse(t.Id, t.Nome, t.Cor)).ToListAsync(ct));

        tags.MapPost("/", async (TagRequest req, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
        {
            var uid = u.UsuarioId();
            if (await db.Tags.AnyAsync(t => t.UsuarioId == uid && t.Nome.ToLower() == req.Nome.Trim().ToLower(), ct))
                return Results.Conflict("Tag já existe.");
            var t = new Tag { UsuarioId = uid, Nome = req.Nome.Trim(), Cor = req.Cor };
            db.Tags.Add(t);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/tags/{t.Id}", t.ParaResponse());
        });

        tags.MapPut("/{id:guid}", async (Guid id, TagRequest req, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
        {
            var uid = u.UsuarioId();
            var t = await db.Tags.SingleOrDefaultAsync(x => x.Id == id && x.UsuarioId == uid, ct);
            if (t is null) return Results.NotFound();
            if (await db.Tags.AnyAsync(x => x.UsuarioId == uid && x.Id != id && x.Nome.ToLower() == req.Nome.Trim().ToLower(), ct))
                return Results.Conflict("Já existe outra tag com esse nome.");
            t.Nome = req.Nome.Trim();
            t.Cor = req.Cor;
            await db.SaveChangesAsync(ct);
            return Results.Ok(t.ParaResponse());
        });

        tags.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
        {
            var n = await db.Tags.Where(x => x.Id == id && x.UsuarioId == u.UsuarioId()).ExecuteDeleteAsync(ct);
            return n == 0 ? Results.NotFound() : Results.NoContent();
        });
    }

    private static Task<bool> Duplicada(AppDbContext db, Guid uid, ContaRequest r, Guid? ignorar, CancellationToken ct) =>
        db.Contas.AnyAsync(c => c.UsuarioId == uid && c.Id != ignorar && c.CodigoBanco == r.CodigoBanco
                                && c.Agencia == r.Agencia && c.Numero == r.Numero, ct);

    private static void Aplicar(Conta c, ContaRequest r)
    {
        c.Banco = r.Banco.Trim();
        c.CodigoBanco = r.CodigoBanco?.Trim();
        c.Agencia = r.Agencia.Trim();
        c.Numero = r.Numero.Trim();
        c.Tipo = r.Tipo;
        c.Apelido = r.Apelido;
        c.Ativa = r.Ativa;
        c.Titular = r.Titular?.Trim();
    }

    private static ContaResponse Map(Conta c) => new(c.Id, c.Banco, c.CodigoBanco, c.Agencia, c.Numero, c.Tipo, c.Apelido, c.Ativa, c.Titular);
}
