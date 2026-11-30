using System.Text.Json;
using System.Text.Json.Serialization;
using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using ControleFinanceiro.Api.Endpoints;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Api.Services;

/// <summary>
/// Cadastra (ou atualiza, pelo nº do contrato) um financiamento de um usuário e liga a ele lançamentos já existentes
/// pela categoria — ex.: as parcelas que vieram da planilha — para não contarem em dobro na projeção.
/// <code>docker exec -u app controle-financeiro dotnet ControleFinanceiro.Api.dll cadastrar-financiamento --email x@y.com --json /tmp/f.json [--vincular-categorias "cat 1;cat 2"]</code>
/// O JSON tem o mesmo formato do corpo de POST /api/financiamentos.
/// </summary>
/// <summary><c>recalcular-projecao --email x@y.com [--inflacao 4.5]</c> — recria a projeção do usuário.</summary>
public static class RecalcularProjecaoComando
{
    public const string Nome = "recalcular-projecao";

    public static async Task<int> ExecutarAsync(IServiceProvider services, string[] args)
    {
        string? Arg(string n) => args.SkipWhile(a => a != n).Skip(1).FirstOrDefault();
        var email = Arg("--email");
        var inflacao = decimal.TryParse(Arg("--inflacao"), System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var i) ? i : 4.5m;
        if (string.IsNullOrWhiteSpace(email)) { Console.Error.WriteLine("Uso: recalcular-projecao --email <email> [--inflacao 4.5]"); return 2; }

        using var scope = services.CreateScope();
        var usuario = await scope.ServiceProvider.GetRequiredService<UserManager<Usuario>>().FindByEmailAsync(email);
        if (usuario is null) { Console.Error.WriteLine($"Usuário não encontrado: {email}"); return 1; }

        var r = await scope.ServiceProvider.GetRequiredService<ProjecaoService>()
            .RecalcularAsync(usuario.Id, new ParametrosProjecao(inflacao), CancellationToken.None);
        Console.WriteLine($"Base até {r.BaseAte:MM/yyyy} · inflação {inflacao}% · itens encerrados: {r.ItensEncerrados} · gastos eventuais/mês: {r.GastosEventuaisMensal:N2}");
        foreach (var a in r.PorAno)
            Console.WriteLine($"  {a.Ano}: receitas {a.Receitas,12:N2} | despesas {a.Despesas,12:N2} | saldo {a.Saldo,12:N2} | financ. {a.DespesasFinanciamentos,10:N2} | anuais {a.DespesasAnuais,8:N2}");
        return 0;
    }
}

public static class CadastrarFinanciamentoComando
{
    public const string Nome = "cadastrar-financiamento";

    public static async Task<int> ExecutarAsync(IServiceProvider services, string[] args)
    {
        string? Arg(string n) => args.SkipWhile(a => a != n).Skip(1).FirstOrDefault();
        var email = Arg("--email");
        var json = Arg("--json");
        if (string.IsNullOrWhiteSpace(email) || json is null || !File.Exists(json))
        {
            Console.Error.WriteLine("Uso: cadastrar-financiamento --email <email> --json <arquivo.json> [--vincular-categorias \"a;b\"]");
            return 2;
        }
        var categorias = (Arg("--vincular-categorias") ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.ToLowerInvariant()).ToList();

        var opcoes = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        var req = JsonSerializer.Deserialize<FinanciamentoRequest>(await File.ReadAllTextAsync(json), opcoes)
                  ?? throw new InvalidOperationException("JSON vazio.");

        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<Usuario>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var usuario = await users.FindByEmailAsync(email);
        if (usuario is null) { Console.Error.WriteLine($"Usuário não encontrado: {email}"); return 1; }

        if (await FinanciamentosEndpoints.Invalido(db, usuario.Id, req, CancellationToken.None) is not null)
        {
            Console.Error.WriteLine("Dados inválidos (confira prazo restante × contratado e conta).");
            return 1;
        }

        var f = await db.Financiamentos.Include(x => x.Lancamentos)
                    .SingleOrDefaultAsync(x => x.UsuarioId == usuario.Id && x.NumeroContrato == req.NumeroContrato);
        var novo = f is null;
        f ??= new Financiamento { UsuarioId = usuario.Id };
        FinanciamentosEndpoints.Aplicar(f, req);
        if (novo) db.Financiamentos.Add(f); else f.AtualizadoEm = DateTime.UtcNow;
        await db.SaveChangesAsync();

        var ligados = 0;
        if (categorias.Count > 0)
            ligados = await db.Transacoes
                .Where(t => t.UsuarioId == usuario.Id && t.Tipo == TipoTransacao.Debito && t.Categoria != null
                            && categorias.Contains(t.Categoria.ToLower()))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.FinanciamentoId, f.Id)
                    .SetProperty(t => t.Classificacao, ClassificacaoGasto.Investimento)
                    .SetProperty(t => t.AtualizadoEm, DateTime.UtcNow));

        var (vinculados, parcelas) = await scope.ServiceProvider.GetRequiredService<FinanciamentoService>()
            .VincularExtratosAsync(usuario.Id, CancellationToken.None);

        var p = FinanciamentoService.Proxima(f);
        Console.WriteLine($"{(novo ? "Cadastrado" : "Atualizado")}: {f.Descricao} ({f.NumeroContrato}) — saldo {f.SaldoDevedor:N2}, " +
                          $"{f.PrazoRestanteMeses} meses, próxima parcela {p.Total:N2} (juros {p.Juros:N2}, amortização {p.Amortizacao:N2}, encargos {p.Encargos:N2}).");
        Console.WriteLine($"Lançamentos ligados por categoria: {ligados}; pagamentos de extrato vinculados: {vinculados}; parcelas registradas: {parcelas}.");
        return 0;
    }
}
