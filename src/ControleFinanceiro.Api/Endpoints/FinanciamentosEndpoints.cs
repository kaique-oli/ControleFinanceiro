using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ControleFinanceiro.Api.Auth;
using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using ControleFinanceiro.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Api.Endpoints;

public record FinanciamentoRequest(
    [Required, StringLength(150)] string Descricao,
    [Required, StringLength(120)] string Instituicao,
    [Required, StringLength(40)] string NumeroContrato,
    SistemaAmortizacao Sistema,
    [Range(0.01, 999_999_999)] decimal ValorFinanciado,
    [Range(1, 600)] int PrazoContratadoMeses,
    [Range(0, 100)] decimal TaxaJurosNominalAnual,
    [Range(0, 100)] decimal TaxaJurosEfetivaAnual,
    [Range(0, 999_999_999)] decimal SaldoDevedor,
    [Range(0, 600)] int PrazoRestanteMeses,
    DateOnly DataReferenciaSaldo,
    decimal? EncargosMensais = null,
    // Se informado e EncargosMensais for nulo, os encargos são deduzidos: parcela − (juros + amortização).
    decimal? ValorParcelaAtual = null,
    [StringLength(20)] string? IndiceCorrecao = "TR",
    DateOnly? DataContratacao = null,
    [Range(1, 31)] int? DiaVencimento = null,
    Guid? ContaId = null,
    bool Ativo = true,
    // Texto do pagamento no extrato. Nulo + instituição Caixa ⇒ "CAIXA - HABITACAO"; "" desliga o vínculo automático.
    [StringLength(120)] string? IdentificadorExtrato = null);

public record FinanciamentoResponse(
    Guid Id, string Descricao, string Instituicao, string NumeroContrato, SistemaAmortizacao Sistema, string? IndiceCorrecao,
    decimal ValorFinanciado, int PrazoContratadoMeses, decimal TaxaJurosNominalAnual, decimal TaxaJurosEfetivaAnual, decimal TaxaMensal,
    DateOnly? DataContratacao, int? DiaVencimento, decimal EncargosMensais, decimal SaldoDevedor, int PrazoRestanteMeses,
    DateOnly DataReferenciaSaldo, Guid? ContaId, bool Ativo, string? IdentificadorExtrato,
    decimal PercentualQuitado, ComposicaoParcela ProximaParcela, DateOnly? PrevisaoQuitacao, decimal JurosRestantesEstimados,
    decimal TotalPago, decimal TotalAmortizadoExtra, IEnumerable<LancamentoResponse>? Lancamentos);

public record LancamentoResponse(
    Guid Id, TipoLancamentoFinanciamento Tipo, ModoAmortizacao? Modo, DateOnly Data, int? NumeroParcela,
    decimal ValorPago, decimal ValorAmortizado, decimal ValorJuros, decimal ValorEncargos,
    decimal SaldoDevedorAnterior, decimal SaldoDevedorPosterior, int PrazoRestanteAnterior, int PrazoRestantePosterior,
    Guid? TransacaoId, string? Observacao);

/// <summary>Pagamento de parcela. Valores não informados são calculados pelo sistema de amortização do contrato.</summary>
public record PagarParcelaRequest(
    DateOnly Data,
    decimal? ValorAmortizado = null,
    decimal? ValorJuros = null,
    decimal? ValorEncargos = null,
    int? NumeroParcela = null,
    Guid? TransacaoId = null,
    [StringLength(500)] string? Observacao = null);

public record AmortizacaoRequest(
    DateOnly Data,
    [Range(0.01, 999_999_999)] decimal Valor,
    ModoAmortizacao Modo = ModoAmortizacao.ReduzirPrazo,
    Guid? TransacaoId = null,
    [StringLength(500)] string? Observacao = null);

public record SimulacaoAmortizacaoResponse(
    decimal Valor, ModoAmortizacao Modo,
    int PrazoAtual, int NovoPrazo, decimal ParcelaAtual, decimal NovaParcela,
    decimal JurosRestantesAtual, decimal JurosRestantesNovo, decimal EconomiaJuros,
    DateOnly? QuitacaoAtual, DateOnly? NovaQuitacao);

public static class FinanciamentosEndpoints
{
    public static void MapFinanciamentos(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/financiamentos").WithTags("Financiamentos").RequireAuthorization();

        g.MapGet("/", async (ClaimsPrincipal u, AppDbContext db, bool? ativos, CancellationToken ct) =>
        {
            var q = db.Financiamentos.AsNoTracking().Include(f => f.Lancamentos).Where(f => f.UsuarioId == u.UsuarioId());
            if (ativos is not null) q = q.Where(f => f.Ativo == ativos);
            var lista = await q.OrderBy(f => f.Descricao).ToListAsync(ct);
            return Results.Ok(new
            {
                SaldoDevedorTotal = lista.Where(f => f.Ativo).Sum(f => f.SaldoDevedor),
                ParcelaMensalTotal = lista.Where(f => f.Ativo).Sum(f => Proxima(f).Total),
                Itens = lista.Select(f => Map(f, incluirLancamentos: false))
            });
        });

        g.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            await Carregar(db, id, u.UsuarioId(), ct, tracking: false) is { } f ? Results.Ok(Map(f, true)) : Results.NotFound());

        g.MapPost("/", async (FinanciamentoRequest req, ClaimsPrincipal u, AppDbContext db, FinanciamentoService svc, CancellationToken ct) =>
        {
            var uid = u.UsuarioId();
            if (await db.Financiamentos.AnyAsync(f => f.UsuarioId == uid && f.NumeroContrato == req.NumeroContrato, ct))
                return Results.Conflict("Contrato já cadastrado.");
            if (await Invalido(db, uid, req, ct) is { } erro) return erro;
            var f = new Financiamento { UsuarioId = uid };
            Aplicar(f, req);
            db.Financiamentos.Add(f);
            await db.SaveChangesAsync(ct);
            await svc.VincularExtratosAsync(uid, ct);
            return Results.Created($"/api/financiamentos/{f.Id}", Map((await Carregar(db, f.Id, uid, ct, tracking: false))!, true));
        }).WithSummary("Cadastra o contrato e vincula os pagamentos já importados dos extratos");

        g.MapPut("/{id:guid}", async (Guid id, FinanciamentoRequest req, ClaimsPrincipal u, AppDbContext db, FinanciamentoService svc, CancellationToken ct) =>
        {
            var uid = u.UsuarioId();
            var f = await Carregar(db, id, uid, ct);
            if (f is null) return Results.NotFound();
            if (await db.Financiamentos.AnyAsync(x => x.UsuarioId == uid && x.Id != id && x.NumeroContrato == req.NumeroContrato, ct))
                return Results.Conflict("Outro financiamento já usa esse número de contrato.");
            if (await Invalido(db, uid, req, ct) is { } erro) return erro;
            Aplicar(f, req);
            f.AtualizadoEm = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            await svc.VincularExtratosAsync(uid, ct);
            return Results.Ok(Map((await Carregar(db, id, uid, ct, tracking: false))!, true));
        }).WithSummary("Atualiza o contrato (use para corrigir o saldo devedor conforme o extrato do banco)");

        g.MapPost("/vincular-extratos", async (ClaimsPrincipal u, FinanciamentoService svc, CancellationToken ct) =>
        {
            var (vinculados, parcelas) = await svc.VincularExtratosAsync(u.UsuarioId(), ct);
            return Results.Ok(new { PagamentosVinculados = vinculados, ParcelasRegistradas = parcelas });
        }).WithSummary("Vincula aos financiamentos os pagamentos de parcela encontrados nos extratos importados");

        g.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            await db.Financiamentos.Where(f => f.Id == id && f.UsuarioId == u.UsuarioId()).ExecuteDeleteAsync(ct) == 0
                ? Results.NotFound() : Results.NoContent());

        g.MapGet("/{id:guid}/tabela", async (Guid id, ClaimsPrincipal u, AppDbContext db, int? meses, CancellationToken ct) =>
        {
            var f = await Carregar(db, id, u.UsuarioId(), ct, tracking: false);
            if (f is null) return Results.NotFound();
            return Results.Ok(Tabela(f, meses));
        }).WithSummary("Tabela de amortização projetada a partir do saldo devedor atual");

        g.MapGet("/{id:guid}/simular-amortizacao", async (Guid id, decimal valor, ModoAmortizacao? modo, ClaimsPrincipal u,
            AppDbContext db, CancellationToken ct) =>
        {
            var f = await Carregar(db, id, u.UsuarioId(), ct, tracking: false);
            if (f is null) return Results.NotFound();
            if (valor <= 0 || valor > f.SaldoDevedor)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["valor"] = ["Valor deve ser positivo e até o saldo devedor."] });
            return Results.Ok(Simular(f, valor, modo ?? ModoAmortizacao.ReduzirPrazo));
        }).WithSummary("Compara o contrato atual com uma amortização extraordinária hipotética");

        g.MapGet("/{id:guid}/lancamentos", async (Guid id, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            await Carregar(db, id, u.UsuarioId(), ct, tracking: false) is { } f
                ? Results.Ok(f.Lancamentos.OrderByDescending(l => l.Data).ThenByDescending(l => l.CriadoEm).Select(MapLanc))
                : Results.NotFound());

        g.MapPost("/{id:guid}/parcelas", async (Guid id, PagarParcelaRequest req, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
        {
            var uid = u.UsuarioId();
            var f = await Carregar(db, id, uid, ct);
            if (f is null) return Results.NotFound();
            if (f.SaldoDevedor <= 0 || f.PrazoRestanteMeses <= 0) return Results.Problem("Financiamento já quitado.", statusCode: 400);
            if (await TransacaoInvalida(db, uid, req.TransacaoId, ct) is { } erro) return erro;

            var l = FinanciamentoService.RegistrarParcela(f, req.Data, amortizacao: req.ValorAmortizado, juros: req.ValorJuros,
                encargos: req.ValorEncargos, numeroParcela: req.NumeroParcela, transacaoId: req.TransacaoId, observacao: req.Observacao);

            await VincularTransacao(db, req.TransacaoId, f.Id, ct);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/financiamentos/{f.Id}/lancamentos", MapLanc(l));
        }).WithSummary("Registra o pagamento de uma parcela e atualiza saldo devedor e prazo");

        g.MapPost("/{id:guid}/amortizacoes", async (Guid id, AmortizacaoRequest req, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
        {
            var uid = u.UsuarioId();
            var f = await Carregar(db, id, uid, ct);
            if (f is null) return Results.NotFound();
            if (req.Valor > f.SaldoDevedor)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["valor"] = ["Valor maior que o saldo devedor."] });
            if (await TransacaoInvalida(db, uid, req.TransacaoId, ct) is { } erro) return erro;

            var novoSaldo = CalculadoraFinanciamento.Arredondar(f.SaldoDevedor - req.Valor);
            var novoPrazo = req.Modo == ModoAmortizacao.ReduzirPrazo
                ? CalculadoraFinanciamento.PrazoAposAmortizacao(f.Sistema, f.SaldoDevedor, novoSaldo, f.PrazoRestanteMeses, f.TaxaMensal)
                : (novoSaldo <= 0 ? 0 : f.PrazoRestanteMeses);

            var l = new FinanciamentoLancamento
            {
                Tipo = TipoLancamentoFinanciamento.AmortizacaoExtraordinaria,
                Modo = req.Modo,
                Data = req.Data,
                ValorPago = req.Valor,
                ValorAmortizado = req.Valor,
                SaldoDevedorAnterior = f.SaldoDevedor,
                PrazoRestanteAnterior = f.PrazoRestanteMeses,
                TransacaoId = req.TransacaoId,
                Observacao = req.Observacao
            };
            f.SaldoDevedor = novoSaldo;
            f.PrazoRestanteMeses = novoPrazo;
            FinanciamentoService.Finalizar(f, l, req.Data);

            await VincularTransacao(db, req.TransacaoId, f.Id, ct);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/financiamentos/{f.Id}/lancamentos", MapLanc(l));
        }).WithSummary("Registra amortização extraordinária (reduzir prazo ou reduzir parcela)");

        g.MapDelete("/{id:guid}/lancamentos/{lancamentoId:guid}", async (Guid id, Guid lancamentoId, ClaimsPrincipal u,
            AppDbContext db, CancellationToken ct) =>
        {
            var f = await Carregar(db, id, u.UsuarioId(), ct);
            if (f is null) return Results.NotFound();
            var ultimo = f.Lancamentos.OrderByDescending(l => l.CriadoEm).FirstOrDefault();
            if (ultimo is null || ultimo.Id != lancamentoId)
                return Results.Problem("Somente o lançamento mais recente pode ser estornado.", statusCode: 409);

            f.SaldoDevedor = ultimo.SaldoDevedorAnterior;
            f.PrazoRestanteMeses = ultimo.PrazoRestanteAnterior;
            f.DataReferenciaSaldo = ultimo.DataReferenciaAnterior;
            f.Ativo = true;
            f.AtualizadoEm = DateTime.UtcNow;
            db.FinanciamentoLancamentos.Remove(ultimo);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).WithSummary("Estorna o último lançamento, restaurando saldo e prazo anteriores");
    }

    // ---------------------------------------------------------------- helpers

    private static Task<Financiamento?> Carregar(AppDbContext db, Guid id, Guid uid, CancellationToken ct, bool tracking = true)
    {
        var q = db.Financiamentos.Include(f => f.Lancamentos).Where(f => f.Id == id && f.UsuarioId == uid);
        return (tracking ? q : q.AsNoTracking()).SingleOrDefaultAsync(ct);
    }

    private static ComposicaoParcela Proxima(Financiamento f) => FinanciamentoService.Proxima(f);

    private static IReadOnlyList<ParcelaSimulada> Tabela(Financiamento f, int? meses = null) =>
        CalculadoraFinanciamento.Simular(f.Sistema, f.SaldoDevedor, f.PrazoRestanteMeses, f.TaxaMensal, f.EncargosMensais,
            new DateOnly(f.DataReferenciaSaldo.Year, f.DataReferenciaSaldo.Month, 1).AddMonths(1), meses);

    private static SimulacaoAmortizacaoResponse Simular(Financiamento f, decimal valor, ModoAmortizacao modo)
    {
        var atual = Tabela(f);
        var novoSaldo = f.SaldoDevedor - valor;
        var novoPrazo = modo == ModoAmortizacao.ReduzirPrazo
            ? CalculadoraFinanciamento.PrazoAposAmortizacao(f.Sistema, f.SaldoDevedor, novoSaldo, f.PrazoRestanteMeses, f.TaxaMensal)
            : f.PrazoRestanteMeses;

        var inicio = new DateOnly(f.DataReferenciaSaldo.Year, f.DataReferenciaSaldo.Month, 1).AddMonths(1);
        var nova = CalculadoraFinanciamento.Simular(f.Sistema, novoSaldo, novoPrazo, f.TaxaMensal, f.EncargosMensais, inicio);

        var jurosAtual = atual.Sum(p => p.Juros);
        var jurosNovo = nova.Sum(p => p.Juros);
        return new SimulacaoAmortizacaoResponse(valor, modo,
            f.PrazoRestanteMeses, novoPrazo,
            atual.FirstOrDefault()?.ValorParcela ?? 0, nova.FirstOrDefault()?.ValorParcela ?? 0,
            jurosAtual, jurosNovo, jurosAtual - jurosNovo,
            atual.LastOrDefault()?.Competencia, nova.LastOrDefault()?.Competencia);
    }

    private static async Task<IResult?> TransacaoInvalida(AppDbContext db, Guid uid, Guid? transacaoId, CancellationToken ct) =>
        transacaoId is not null && !await db.Transacoes.AnyAsync(t => t.Id == transacaoId && t.UsuarioId == uid && t.Tipo == TipoTransacao.Debito, ct)
            ? Results.ValidationProblem(new Dictionary<string, string[]> { ["transacaoId"] = ["Gasto não encontrado."] })
            : null;

    /// <summary>Marca o gasto como pertencente ao financiamento — ele passa a ser ignorado na base da projeção.</summary>
    private static async Task VincularTransacao(AppDbContext db, Guid? transacaoId, Guid financiamentoId, CancellationToken ct)
    {
        if (transacaoId is null) return;
        var t = await db.Transacoes.SingleAsync(x => x.Id == transacaoId, ct);
        t.FinanciamentoId = financiamentoId;
        t.Classificacao = ClassificacaoGasto.Investimento;
        t.AtualizadoEm = DateTime.UtcNow;
    }

    internal static async Task<IResult?> Invalido(AppDbContext db, Guid uid, FinanciamentoRequest r, CancellationToken ct)
    {
        var erros = new Dictionary<string, string[]>();
        if (r.PrazoRestanteMeses > r.PrazoContratadoMeses) erros["prazoRestanteMeses"] = ["Prazo restante maior que o contratado."];
        if (r.SaldoDevedor > 0 && r.PrazoRestanteMeses == 0) erros["prazoRestanteMeses"] = ["Informe o prazo restante."];
        if (r.ContaId is not null && !await db.Contas.AnyAsync(c => c.Id == r.ContaId && c.UsuarioId == uid, ct))
            erros["contaId"] = ["Conta não encontrada."];
        return erros.Count > 0 ? Results.ValidationProblem(erros) : null;
    }

    internal static void Aplicar(Financiamento f, FinanciamentoRequest r)
    {
        f.Descricao = r.Descricao.Trim();
        f.Instituicao = r.Instituicao.Trim();
        f.NumeroContrato = r.NumeroContrato.Trim();
        f.Sistema = r.Sistema;
        f.IndiceCorrecao = r.IndiceCorrecao;
        f.ValorFinanciado = r.ValorFinanciado;
        f.PrazoContratadoMeses = r.PrazoContratadoMeses;
        f.TaxaJurosNominalAnual = r.TaxaJurosNominalAnual;
        f.TaxaJurosEfetivaAnual = r.TaxaJurosEfetivaAnual;
        f.DataContratacao = r.DataContratacao;
        f.DiaVencimento = r.DiaVencimento;
        f.SaldoDevedor = r.SaldoDevedor;
        f.PrazoRestanteMeses = r.PrazoRestanteMeses;
        f.DataReferenciaSaldo = r.DataReferenciaSaldo;
        f.ContaId = r.ContaId;
        f.Ativo = r.Ativo && r.SaldoDevedor > 0;
        f.IdentificadorExtrato = r.IdentificadorExtrato is not null
            ? (r.IdentificadorExtrato.Trim().Length == 0 ? null : r.IdentificadorExtrato.Trim())
            : f.IdentificadorExtrato ?? (f.Instituicao.Contains("Caixa", StringComparison.OrdinalIgnoreCase) ? "CAIXA - HABITACAO" : null);

        if (r.EncargosMensais is not null) f.EncargosMensais = r.EncargosMensais.Value;
        else if (r.ValorParcelaAtual is not null)
        {
            var semEncargos = CalculadoraFinanciamento.ProximaParcela(f.Sistema, f.SaldoDevedor, f.PrazoRestanteMeses, f.TaxaMensal, 0).Total;
            f.EncargosMensais = Math.Max(0, CalculadoraFinanciamento.Arredondar(r.ValorParcelaAtual.Value - semEncargos));
        }
    }

    private static FinanciamentoResponse Map(Financiamento f, bool incluirLancamentos)
    {
        var tabela = Tabela(f);
        return new FinanciamentoResponse(
            f.Id, f.Descricao, f.Instituicao, f.NumeroContrato, f.Sistema, f.IndiceCorrecao,
            f.ValorFinanciado, f.PrazoContratadoMeses, f.TaxaJurosNominalAnual, f.TaxaJurosEfetivaAnual, Math.Round(f.TaxaMensal * 100, 4),
            f.DataContratacao, f.DiaVencimento, f.EncargosMensais, f.SaldoDevedor, f.PrazoRestanteMeses,
            f.DataReferenciaSaldo, f.ContaId, f.Ativo, f.IdentificadorExtrato,
            f.ValorFinanciado == 0 ? 0 : Math.Round((1 - f.SaldoDevedor / f.ValorFinanciado) * 100, 2),
            Proxima(f),
            tabela.LastOrDefault()?.Competencia,
            tabela.Sum(p => p.Juros),
            f.Lancamentos.Sum(l => l.ValorPago),
            f.Lancamentos.Where(l => l.Tipo == TipoLancamentoFinanciamento.AmortizacaoExtraordinaria).Sum(l => l.ValorAmortizado),
            incluirLancamentos ? f.Lancamentos.OrderByDescending(l => l.Data).ThenByDescending(l => l.CriadoEm).Select(MapLanc).ToList() : null);
    }

    private static LancamentoResponse MapLanc(FinanciamentoLancamento l) => new(
        l.Id, l.Tipo, l.Modo, l.Data, l.NumeroParcela, l.ValorPago, l.ValorAmortizado, l.ValorJuros, l.ValorEncargos,
        l.SaldoDevedorAnterior, l.SaldoDevedorPosterior, l.PrazoRestanteAnterior, l.PrazoRestantePosterior, l.TransacaoId, l.Observacao);
}
