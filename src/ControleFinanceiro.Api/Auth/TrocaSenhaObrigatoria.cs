namespace ControleFinanceiro.Api.Auth;

/// <summary>
/// Enquanto o token tiver a claim <c>trocar_senha</c>, só as rotas de troca de senha/sessão ficam liberadas.
/// Demais rotas autenticadas respondem 403 com <c>codigo = "troca_senha_obrigatoria"</c> para o front redirecionar.
/// </summary>
public static class TrocaSenhaObrigatoria
{
    private static readonly string[] Liberadas =
        ["/api/auth/alterar-senha", "/api/auth/me", "/api/auth/logout", "/api/auth/login", "/api/auth/refresh", "/health"];

    public static IApplicationBuilder UseTrocaSenhaObrigatoria(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        if (ctx.User.HasClaim(ClaimTipos.TrocarSenha, "true")
            && !Liberadas.Any(r => ctx.Request.Path.StartsWithSegments(r, StringComparison.OrdinalIgnoreCase)))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new
            {
                type = "https://tools.ietf.org/html/rfc9110#section-15.5.4",
                title = "Troca de senha obrigatória",
                status = 403,
                detail = "Altere a senha temporária em POST /api/auth/alterar-senha para continuar.",
                codigo = "troca_senha_obrigatoria"
            });
            return;
        }
        await next();
    });
}
