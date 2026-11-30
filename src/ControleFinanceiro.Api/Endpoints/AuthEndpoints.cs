using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ControleFinanceiro.Api.Auth;
using ControleFinanceiro.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Api.Endpoints;

public record RegistrarRequest(
    [Required, StringLength(150)] string Nome,
    [Required, EmailAddress] string Email,
    [Required, MinLength(8)] string Senha);

public record LoginRequest([Required, EmailAddress] string Email, [Required] string Senha);

public record RefreshRequest([Required] string RefreshToken);

public record AlterarSenhaRequest([Required] string SenhaAtual, [Required, MinLength(8)] string NovaSenha);

public record CriarUsuarioRequest(
    [Required, StringLength(150)] string Nome,
    [Required, EmailAddress] string Email,
    [Required, MinLength(8)] string Senha,
    string[]? Papeis);

public record AtualizarUsuarioRequest([Required, StringLength(150)] string Nome, [Required, EmailAddress] string Email, string[]? Papeis);

public record RedefinirSenhaRequest([Required, MinLength(8)] string NovaSenha);

public record DefinirFamiliaRequest([StringLength(100)] string? Nome);

public static class Familias
{
    public static async Task<Familia> ObterOuCriarAsync(Data.AppDbContext db, string nome, CancellationToken ct)
    {
        nome = nome.Trim();
        var f = await db.Familias.SingleOrDefaultAsync(x => x.Nome.ToLower() == nome.ToLower(), ct);
        if (f is not null) return f;
        f = new Familia { Nome = nome };
        db.Familias.Add(f);
        await db.SaveChangesAsync(ct);
        return f;
    }
}

public static class AuthEndpoints
{
    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");

        auth.MapPost("/registrar", async (RegistrarRequest req, UserManager<Usuario> users, TokenService tokens,
            IConfiguration config, CancellationToken ct) =>
        {
            if (!config.GetValue("Auth:PermitirRegistroPublico", false))
                return Results.Problem("Registro público desabilitado. Solicite a um administrador.", statusCode: StatusCodes.Status403Forbidden);

            var usuario = new Usuario { Nome = req.Nome, Email = req.Email, UserName = req.Email };
            var r = await users.CreateAsync(usuario, req.Senha);
            if (!r.Succeeded) return Erros(r);
            await users.AddToRoleAsync(usuario, Papel.Usuario);
            return Results.Ok(await tokens.EmitirAsync(usuario, ct));
        }).AllowAnonymous().WithSummary("Cria conta de usuário (se habilitado) e devolve tokens");

        auth.MapPost("/login", async (LoginRequest req, UserManager<Usuario> users, SignInManager<Usuario> signIn,
            TokenService tokens, CancellationToken ct) =>
        {
            var usuario = await users.FindByEmailAsync(req.Email);
            if (usuario is null) return Results.Unauthorized();

            var r = await signIn.CheckPasswordSignInAsync(usuario, req.Senha, lockoutOnFailure: true);
            if (r.IsLockedOut) return Results.Problem("Usuário bloqueado temporariamente.", statusCode: StatusCodes.Status423Locked);
            if (!r.Succeeded) return Results.Unauthorized();

            return Results.Ok(await tokens.EmitirAsync(usuario, ct));
        }).AllowAnonymous().WithSummary("Autentica e devolve access token (JWT) + refresh token");

        auth.MapPost("/refresh", async (RefreshRequest req, TokenService tokens, CancellationToken ct) =>
            await tokens.RenovarAsync(req.RefreshToken, ct) is { } resp ? Results.Ok(resp) : Results.Unauthorized())
            .AllowAnonymous().WithSummary("Troca o refresh token por um novo par de tokens (rotação)");

        auth.MapPost("/logout", async (RefreshRequest req, TokenService tokens, CancellationToken ct) =>
        {
            await tokens.RevogarAsync(req.RefreshToken, ct);
            return Results.NoContent();
        }).RequireAuthorization().WithSummary("Revoga o refresh token");

        auth.MapGet("/me", async (ClaimsPrincipal user, UserManager<Usuario> users) =>
        {
            var u = await users.FindByIdAsync(user.UsuarioId().ToString());
            return u is null ? Results.NotFound() : Results.Ok(await Response(u, users));
        }).RequireAuthorization();

        auth.MapPost("/alterar-senha", async (AlterarSenhaRequest req, ClaimsPrincipal user, UserManager<Usuario> users,
            TokenService tokens, CancellationToken ct) =>
        {
            var u = await users.FindByIdAsync(user.UsuarioId().ToString());
            if (u is null) return Results.NotFound();
            if (req.SenhaAtual == req.NovaSenha)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["novaSenha"] = ["A nova senha deve ser diferente da atual."] });
            var r = await users.ChangePasswordAsync(u, req.SenhaAtual, req.NovaSenha);
            if (!r.Succeeded) return Erros(r);
            u.DeveTrocarSenha = false;
            await users.UpdateAsync(u);
            await tokens.RevogarTodosAsync(u.Id, ct);
            return Results.Ok(await tokens.EmitirAsync(u, ct));
        }).RequireAuthorization()
          .WithSummary("Altera a senha (obrigatório no primeiro acesso), revoga as outras sessões e devolve novos tokens");

        // ------------------------------------------------------------ Gestão de usuários (Admin)
        var adm = app.MapGroup("/api/usuarios").WithTags("Usuários").RequireAuthorization(Papel.Admin);

        adm.MapGet("/", async (UserManager<Usuario> users, string? busca) =>
        {
            var q = users.Users.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(busca))
                q = q.Where(u => u.Nome.ToLower().Contains(busca.ToLower()) || u.Email!.ToLower().Contains(busca.ToLower()));
            var lista = await q.OrderBy(u => u.Nome).ToListAsync();
            var resp = new List<UsuarioResponse>();
            foreach (var u in lista) resp.Add(await Response(u, users));
            return Results.Ok(resp);
        });

        adm.MapGet("/{id:guid}", async (Guid id, UserManager<Usuario> users) =>
            await users.FindByIdAsync(id.ToString()) is { } u ? Results.Ok(await Response(u, users)) : Results.NotFound());

        adm.MapPost("/", async (CriarUsuarioRequest req, UserManager<Usuario> users, RoleManager<Papel> roles) =>
        {
            // senha definida pelo admin é temporária: o usuário troca no primeiro login
            var u = new Usuario { Nome = req.Nome, Email = req.Email, UserName = req.Email, EmailConfirmed = true, DeveTrocarSenha = true };
            var r = await users.CreateAsync(u, req.Senha);
            if (!r.Succeeded) return Erros(r);
            var papeis = req.Papeis is { Length: > 0 } ? req.Papeis : [Papel.Usuario];
            if (await PapeisInvalidos(papeis, roles) is { } inv) return inv;
            await users.AddToRolesAsync(u, papeis);
            return Results.Created($"/api/usuarios/{u.Id}", await Response(u, users));
        });

        adm.MapPut("/{id:guid}", async (Guid id, AtualizarUsuarioRequest req, UserManager<Usuario> users, RoleManager<Papel> roles) =>
        {
            var u = await users.FindByIdAsync(id.ToString());
            if (u is null) return Results.NotFound();
            u.Nome = req.Nome;
            u.Email = req.Email;
            u.UserName = req.Email;
            var r = await users.UpdateAsync(u);
            if (!r.Succeeded) return Erros(r);

            if (req.Papeis is not null)
            {
                if (await PapeisInvalidos(req.Papeis, roles) is { } inv) return inv;
                var atuais = await users.GetRolesAsync(u);
                await users.RemoveFromRolesAsync(u, atuais.Except(req.Papeis));
                await users.AddToRolesAsync(u, req.Papeis.Except(atuais));
            }
            return Results.Ok(await Response(u, users));
        });

        adm.MapPost("/{id:guid}/bloquear", async (Guid id, UserManager<Usuario> users, TokenService tokens, ClaimsPrincipal me, CancellationToken ct) =>
        {
            if (id == me.UsuarioId()) return Results.Problem("Você não pode bloquear a si mesmo.", statusCode: 400);
            var u = await users.FindByIdAsync(id.ToString());
            if (u is null) return Results.NotFound();
            await users.SetLockoutEnabledAsync(u, true);
            await users.SetLockoutEndDateAsync(u, DateTimeOffset.MaxValue);
            await tokens.RevogarTodosAsync(u.Id, ct);
            return Results.NoContent();
        });

        adm.MapPost("/{id:guid}/desbloquear", async (Guid id, UserManager<Usuario> users) =>
        {
            var u = await users.FindByIdAsync(id.ToString());
            if (u is null) return Results.NotFound();
            await users.SetLockoutEndDateAsync(u, null);
            await users.ResetAccessFailedCountAsync(u);
            return Results.NoContent();
        });

        adm.MapPost("/{id:guid}/redefinir-senha", async (Guid id, RedefinirSenhaRequest req, UserManager<Usuario> users,
            TokenService tokens, CancellationToken ct) =>
        {
            var u = await users.FindByIdAsync(id.ToString());
            if (u is null) return Results.NotFound();
            var token = await users.GeneratePasswordResetTokenAsync(u);
            var r = await users.ResetPasswordAsync(u, token, req.NovaSenha);
            if (!r.Succeeded) return Erros(r);
            u.DeveTrocarSenha = true;
            await users.UpdateAsync(u);
            await tokens.RevogarTodosAsync(u.Id, ct);
            return Results.NoContent();
        });

        adm.MapDelete("/{id:guid}", async (Guid id, UserManager<Usuario> users, ClaimsPrincipal me) =>
        {
            if (id == me.UsuarioId()) return Results.Problem("Você não pode excluir a si mesmo.", statusCode: 400);
            var u = await users.FindByIdAsync(id.ToString());
            if (u is null) return Results.NotFound();
            var r = await users.DeleteAsync(u);
            return r.Succeeded ? Results.NoContent() : Erros(r);
        }).WithSummary("Exclui o usuário e TODOS os seus dados financeiros (cascata)");

        adm.MapGet("/papeis", (RoleManager<Papel> roles) => roles.Roles.Select(r => r.Name).ToListAsync());

        adm.MapPut("/{id:guid}/familia", async (Guid id, DefinirFamiliaRequest req, UserManager<Usuario> users,
            Data.AppDbContext db, CancellationToken ct) =>
        {
            var u = await users.FindByIdAsync(id.ToString());
            if (u is null) return Results.NotFound();
            u.FamiliaId = string.IsNullOrWhiteSpace(req.Nome) ? null : (await Familias.ObterOuCriarAsync(db, req.Nome, ct)).Id;
            await users.UpdateAsync(u);
            return Results.Ok(await Response(u, users));
        }).WithSummary("Coloca o usuário numa família (criada se não existir) ou remove com nome vazio. " +
                       "Transferências entre membros não contam como receita/despesa");

        adm.MapGet("/familias", (Data.AppDbContext db, CancellationToken ct) =>
            db.Familias.AsNoTracking().OrderBy(f => f.Nome)
                .Select(f => new { f.Id, f.Nome, Membros = f.Membros.Select(m => new { m.Id, m.Nome, m.Email }) })
                .ToListAsync(ct));
    }

    private static async Task<UsuarioResponse> Response(Usuario u, UserManager<Usuario> users) =>
        new(u.Id, u.Nome, u.Email ?? "", await users.GetRolesAsync(u), u.LockoutEnd > DateTimeOffset.UtcNow, u.DeveTrocarSenha,
            u.FamiliaId is null ? null : await users.Users.Where(x => x.Id == u.Id).Select(x => x.Familia!.Nome).FirstOrDefaultAsync(),
            u.InicioExtratos);

    private static async Task<IResult?> PapeisInvalidos(IEnumerable<string> papeis, RoleManager<Papel> roles)
    {
        foreach (var p in papeis)
            if (!await roles.RoleExistsAsync(p))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["papeis"] = [$"Papel '{p}' não existe."] });
        return null;
    }

    private static IResult Erros(IdentityResult r) =>
        Results.ValidationProblem(r.Errors.GroupBy(e => e.Code).ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()));
}
