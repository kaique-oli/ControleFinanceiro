using System.Globalization;
using ControleFinanceiro.Api.Domain;
using Microsoft.AspNetCore.Identity;

namespace ControleFinanceiro.Api.Services.Importacao;

/// <summary>
/// Carga do histórico da planilha:
/// <code>docker cp "financeiro gk.ods" controle-financeiro:/tmp/planilha.ods
/// docker exec -u app controle-financeiro dotnet ControleFinanceiro.Api.dll importar-planilha --email x@y.com --arquivo /tmp/planilha.ods [--ate 2026-10] [--inicio-extratos 2026-11-01]</code>
/// <para>--ate: último mês do histórico (padrão: mês passado). --inicio-extratos: a partir desta data valem só os extratos
/// (padrão: dia 1º do mês atual); é gravado para o usuário e os membros da família dele.</para>
/// </summary>
public static class ImportarPlanilhaComando
{
    public const string Nome = "importar-planilha";

    public static async Task<int> ExecutarAsync(IServiceProvider services, string[] args)
    {
        string? Arg(string n) => args.SkipWhile(a => a != n).Skip(1).FirstOrDefault();
        var email = Arg("--email");
        var caminho = Arg("--arquivo");
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(caminho) || !File.Exists(caminho))
        {
            Console.Error.WriteLine("Uso: importar-planilha --email <email> --arquivo <caminho.ods> [--ate AAAA-MM] [--inicio-extratos AAAA-MM-DD]");
            return 2;
        }

        var hoje = DateOnly.FromDateTime(DateTime.Now);
        var mesAtual = new DateOnly(hoje.Year, hoje.Month, 1);
        var ate = Arg("--ate") is { } a ? DateOnly.ParseExact(a + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture) : mesAtual.AddMonths(-1);
        var inicio = Arg("--inicio-extratos") is { } i ? DateOnly.ParseExact(i, "yyyy-MM-dd", CultureInfo.InvariantCulture) : ate.AddMonths(1);

        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<Usuario>>();
        var usuario = await users.FindByEmailAsync(email);
        if (usuario is null) { Console.Error.WriteLine($"Usuário não encontrado: {email}"); return 1; }

        var importacao = scope.ServiceProvider.GetRequiredService<ImportacaoService>();
        try
        {
            var r = await importacao.ImportarPlanilhaAsync(usuario.Id, caminho, await File.ReadAllBytesAsync(caminho), ate, CancellationToken.None);
            Console.WriteLine($"Histórico importado para {email}: {r.LinhasImportadas} lançamentos ({r.Debitos} gastos, {r.Creditos} receitas), " +
                              $"de {r.PeriodoInicio:MM/yyyy} a {ate:MM/yyyy}.");
        }
        catch (ImportacaoException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        // início do controle por extratos: usuário + família
        var conciliacao = scope.ServiceProvider.GetRequiredService<ConciliacaoService>();
        foreach (var id in await conciliacao.MembrosAsync(usuario.Id, CancellationToken.None))
        {
            var u = await users.FindByIdAsync(id.ToString());
            if (u is null) continue;
            u.InicioExtratos = inicio;
            await users.UpdateAsync(u);
            Console.WriteLine($"Extratos de {u.Email} valem a partir de {inicio:dd/MM/yyyy}.");
        }
        return 0;
    }
}
