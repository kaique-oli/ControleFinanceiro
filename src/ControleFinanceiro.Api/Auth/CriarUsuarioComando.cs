using ControleFinanceiro.Api.Domain;
using Microsoft.AspNetCore.Identity;

namespace ControleFinanceiro.Api.Auth;

/// <summary>
/// Cria (ou redefine) um usuário com senha TEMPORÁRIA — troca obrigatória no primeiro login.
/// A senha é lida da entrada padrão para não ficar em argumentos/histórico:
/// <code>echo "&lt;senha&gt;" | docker exec -i -u app controle-financeiro dotnet ControleFinanceiro.Api.dll criar-usuario --email x@y --nome "Nome" [--admin]</code>
/// A senha temporária só exige 8+ caracteres; a definitiva passa pela política completa na troca.
/// </summary>
public static class CriarUsuarioComando
{
    public const string Nome = "criar-usuario";

    public static async Task<int> ExecutarAsync(IServiceProvider services, string[] args)
    {
        string? Arg(string nome) => args.SkipWhile(a => a != nome).Skip(1).FirstOrDefault();
        var email = Arg("--email");
        var nome = Arg("--nome");
        var admin = args.Contains("--admin");
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(nome))
        {
            Console.Error.WriteLine("Uso: criar-usuario --email <email> --nome <nome> [--admin]  (senha temporária pela entrada padrão)");
            return 2;
        }

        // PowerShell envia BOM UTF-8 no pipe; sem remover, ele viraria parte da senha
        var senha = Console.In.ReadLine()?.Trim().TrimStart('﻿').Trim();
        if (string.IsNullOrEmpty(senha) || senha.Length < 8)
        {
            Console.Error.WriteLine("Senha temporária ausente ou com menos de 8 caracteres.");
            return 2;
        }

        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<Usuario>>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<Usuario>>();

        var usuario = await users.FindByEmailAsync(email);
        var novo = usuario is null;
        usuario ??= new Usuario { Email = email, UserName = email, EmailConfirmed = true };
        usuario.Nome = nome;
        usuario.DeveTrocarSenha = true;
        usuario.PasswordHash = hasher.HashPassword(usuario, senha);

        var r = novo ? await users.CreateAsync(usuario) : await users.UpdateAsync(usuario);
        if (r.Succeeded && !novo) r = await users.UpdateSecurityStampAsync(usuario);
        if (!r.Succeeded)
        {
            Console.Error.WriteLine("Falha: " + string.Join("; ", r.Errors.Select(e => e.Description)));
            return 1;
        }

        var papeis = admin ? new[] { Papel.Admin, Papel.Usuario } : [Papel.Usuario];
        var atuais = await users.GetRolesAsync(usuario);
        await users.AddToRolesAsync(usuario, papeis.Except(atuais));

        Console.WriteLine($"{(novo ? "Criado" : "Atualizado")}: {email} ({string.Join(", ", papeis)}) — troca de senha obrigatória no primeiro login.");
        return 0;
    }
}

/// <summary>
/// Coloca usuários numa família: <c>definir-familia --nome "Família Bispo" --emails a@x.com,b@y.com</c>.
/// Em seguida reprocessa a conciliação de cada membro.
/// </summary>
public static class DefinirFamiliaComando
{
    public const string Nome = "definir-familia";

    public static async Task<int> ExecutarAsync(IServiceProvider services, string[] args)
    {
        string? Arg(string n) => args.SkipWhile(a => a != n).Skip(1).FirstOrDefault();
        var nome = Arg("--nome");
        var emails = Arg("--emails")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        if (string.IsNullOrWhiteSpace(nome) || emails.Length == 0)
        {
            Console.Error.WriteLine("Uso: definir-familia --nome <nome> --emails <email1,email2>");
            return 2;
        }

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Data.AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<Usuario>>();
        var familia = await Endpoints.Familias.ObterOuCriarAsync(db, nome, CancellationToken.None);

        foreach (var email in emails)
        {
            var u = await users.FindByEmailAsync(email);
            if (u is null) { Console.Error.WriteLine($"Usuário não encontrado: {email}"); return 1; }
            u.FamiliaId = familia.Id;
            await users.UpdateAsync(u);
        }

        var conciliacao = scope.ServiceProvider.GetRequiredService<Services.Importacao.ConciliacaoService>();
        foreach (var email in emails)
        {
            var u = await users.FindByEmailAsync(email);
            var r = await conciliacao.ConciliarAsync(u!.Id, CancellationToken.None);
            if (r.Pares + r.InternasSemPar > 0) Console.WriteLine($"{email}: {r.Pares} pares, {r.InternasSemPar} internas reconciliadas");
        }
        Console.WriteLine($"Família '{familia.Nome}': {string.Join(", ", emails)}");
        return 0;
    }
}
