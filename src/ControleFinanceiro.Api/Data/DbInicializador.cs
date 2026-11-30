using ControleFinanceiro.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Api.Data;

public static class DbInicializador
{
    /// <summary>
    /// Aplica migrations (se configurado), cria os papéis e, se AdminSeed:Email/Senha estiverem definidos
    /// (user-secrets ou variável de ambiente), cria o administrador inicial.
    /// </summary>
    public static async Task InicializarAsync(IServiceProvider services, IConfiguration config, ILogger logger)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (config.GetValue("Database:AplicarMigrationsNaInicializacao", false))
            await db.Database.MigrateAsync();

        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<Papel>>();
        foreach (var nome in new[] { Papel.Admin, Papel.Usuario })
            if (!await roles.RoleExistsAsync(nome))
                await roles.CreateAsync(new Papel(nome));

        var email = config["AdminSeed:Email"];
        var senha = config["AdminSeed:Senha"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(senha)) return;

        var users = scope.ServiceProvider.GetRequiredService<UserManager<Usuario>>();
        if (await users.FindByEmailAsync(email) is not null) return;

        var admin = new Usuario { Nome = config["AdminSeed:Nome"] ?? "Administrador", Email = email, UserName = email, EmailConfirmed = true };
        var r = await users.CreateAsync(admin, senha);
        if (!r.Succeeded)
        {
            logger.LogWarning("Falha ao criar admin inicial: {Erros}", string.Join("; ", r.Errors.Select(e => e.Description)));
            return;
        }
        await users.AddToRolesAsync(admin, [Papel.Admin, Papel.Usuario]);
        logger.LogInformation("Administrador inicial criado: {Email}", email);
    }
}
