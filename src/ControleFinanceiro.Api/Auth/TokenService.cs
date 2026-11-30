using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace ControleFinanceiro.Api.Auth;

public class JwtOptions
{
    public const string Secao = "Jwt";
    public string Issuer { get; set; } = "ControleFinanceiro";
    public string Audience { get; set; } = "ControleFinanceiro.Web";
    /// <summary>Chave HMAC com no mínimo 32 bytes. Em produção, defina via variável de ambiente/secret.</summary>
    public string Key { get; set; } = string.Empty;
    public int AccessTokenMinutos { get; set; } = 30;
    public int RefreshTokenDias { get; set; } = 7;

    public SymmetricSecurityKey ChaveAssinatura() => new(Encoding.UTF8.GetBytes(Key));
}

public record TokenResponse(string AccessToken, DateTime ExpiraEm, string RefreshToken, DateTime RefreshExpiraEm, UsuarioResponse Usuario);

/// <param name="DeveTrocarSenha">Se verdadeiro, o front deve levar o usuário à troca de senha: o token só permite /api/auth/alterar-senha, /me e /logout.</param>
public record UsuarioResponse(Guid Id, string Nome, string Email, IEnumerable<string> Papeis, bool Bloqueado, bool DeveTrocarSenha,
    string? Familia, DateOnly? InicioExtratos);

public class TokenService(AppDbContext db, UserManager<Usuario> userManager, IOptions<JwtOptions> opcoes)
{
    private readonly JwtOptions _jwt = opcoes.Value;

    public async Task<TokenResponse> EmitirAsync(Usuario usuario, CancellationToken ct)
    {
        var papeis = await userManager.GetRolesAsync(usuario);
        var expira = DateTime.UtcNow.AddMinutes(_jwt.AccessTokenMinutos);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, usuario.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, usuario.Email ?? string.Empty),
            new(JwtRegisteredClaimNames.Name, usuario.Nome),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        claims.AddRange(papeis.Select(p => new Claim(ClaimTipos.Papel, p)));
        if (usuario.DeveTrocarSenha) claims.Add(new Claim(ClaimTipos.TrocarSenha, "true"));

        var token = new JwtSecurityToken(
            issuer: _jwt.Issuer,
            audience: _jwt.Audience,
            claims: claims,
            expires: expira,
            signingCredentials: new SigningCredentials(_jwt.ChaveAssinatura(), SecurityAlgorithms.HmacSha256));

        var (refreshClaro, refresh) = NovoRefreshToken(usuario.Id);
        db.RefreshTokens.Add(refresh);
        await db.SaveChangesAsync(ct);

        return new TokenResponse(
            new JwtSecurityTokenHandler().WriteToken(token),
            expira,
            refreshClaro,
            refresh.ExpiraEm,
            new UsuarioResponse(usuario.Id, usuario.Nome, usuario.Email ?? "", papeis, usuario.LockoutEnd > DateTimeOffset.UtcNow,
                usuario.DeveTrocarSenha, await db.Familias.Where(f => f.Id == usuario.FamiliaId).Select(f => f.Nome).FirstOrDefaultAsync(ct),
                usuario.InicioExtratos));
    }

    /// <summary>Valida e rotaciona o refresh token. Reuso de token revogado revoga toda a cadeia do usuário.</summary>
    public async Task<TokenResponse?> RenovarAsync(string refreshToken, CancellationToken ct)
    {
        var hash = Hash(refreshToken);
        var atual = await db.RefreshTokens.Include(r => r.Usuario).SingleOrDefaultAsync(r => r.TokenHash == hash, ct);
        if (atual is null) return null;

        if (!atual.Ativo)
        {
            if (atual.RevogadoEm is not null)
                await RevogarTodosAsync(atual.UsuarioId, ct); // possível roubo de token
            return null;
        }

        var usuario = atual.Usuario;
        if (await userManager.IsLockedOutAsync(usuario)) return null;

        var resposta = await EmitirAsync(usuario, ct);
        var novo = await db.RefreshTokens.SingleAsync(r => r.TokenHash == Hash(resposta.RefreshToken), ct);
        atual.RevogadoEm = DateTime.UtcNow;
        atual.SubstituidoPorId = novo.Id;
        await db.SaveChangesAsync(ct);
        return resposta;
    }

    public async Task RevogarAsync(string refreshToken, CancellationToken ct)
    {
        var hash = Hash(refreshToken);
        var token = await db.RefreshTokens.SingleOrDefaultAsync(r => r.TokenHash == hash, ct);
        if (token is { RevogadoEm: null })
        {
            token.RevogadoEm = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
    }

    public Task RevogarTodosAsync(Guid usuarioId, CancellationToken ct) =>
        db.RefreshTokens
            .Where(r => r.UsuarioId == usuarioId && r.RevogadoEm == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.RevogadoEm, DateTime.UtcNow), ct);

    private (string claro, RefreshToken entidade) NovoRefreshToken(Guid usuarioId)
    {
        var claro = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));
        return (claro, new RefreshToken
        {
            UsuarioId = usuarioId,
            TokenHash = Hash(claro),
            ExpiraEm = DateTime.UtcNow.AddDays(_jwt.RefreshTokenDias)
        });
    }

    private static string Hash(string valor) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(valor)));
}

public static class ClaimTipos
{
    public const string Papel = "role";
    public const string Nome = JwtRegisteredClaimNames.Name;
    public const string TrocarSenha = "trocar_senha";
}

public static class ClaimsPrincipalExtensions
{
    public static Guid UsuarioId(this ClaimsPrincipal user)
    {
        var sub = user.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return Guid.TryParse(sub, out var id) ? id : throw new UnauthorizedAccessException("Token sem identificador de usuário.");
    }
}
