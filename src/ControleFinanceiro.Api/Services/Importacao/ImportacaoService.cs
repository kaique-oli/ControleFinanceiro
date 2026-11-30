using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using ControleFinanceiro.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Api.Services.Importacao;

public record ResultadoImportacao(
    Guid ArquivoId,
    Guid ContaId,
    string Conta,
    FormatoArquivo Formato,
    DateOnly? PeriodoInicio,
    DateOnly? PeriodoFim,
    int LinhasNoArquivo,
    int LinhasImportadas,
    int Debitos,
    int Creditos,
    int DuplicadasIgnoradas,
    int ClassificadasAutomaticamente,
    int TransferenciasConciliadas,
    int TransferenciasInternasSemPar,
    int AnterioresAoInicioIgnoradas,
    int PagamentosFinanciamentoVinculados,
    int ParcelasFinanciamentoRegistradas);

public class ImportacaoException(string mensagem, int status = StatusCodes.Status400BadRequest) : Exception(mensagem)
{
    public int Status { get; } = status;
}

/// <summary>
/// Importa extratos (OFX, CSV, PDF Itaú/Nubank) como fonte única dos lançamentos.
/// <para><b>Sem duplicidade:</b> por conta, cada par (data, valor com sinal) só entra quantas vezes ainda faltar.
/// Se o arquivo tem N linhas de um par e já existem E linhas importadas desse par na conta, entram N − E.
/// Isso cobre o mesmo extrato em formatos diferentes (OFX × PDF), períodos sobrepostos e dias parciais.</para>
/// </summary>
public class ImportacaoService(AppDbContext db, ConciliacaoService conciliacao, FinanciamentoService financiamentos)
{
    public const long TamanhoMaximo = 5 * 1024 * 1024;

    public async Task<ResultadoImportacao> ImportarAsync(Guid usuarioId, string nomeArquivo, byte[] conteudo, Guid? contaId, CancellationToken ct)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(conteudo));
        if (await db.ArquivosImportados.AnyAsync(a => a.UsuarioId == usuarioId && a.HashSha256 == hash, ct))
            throw new ImportacaoException("Este arquivo já foi importado.", StatusCodes.Status409Conflict);

        ExtratoLido extrato;
        try
        {
            extrato = ExtratoParser.Ler(nomeArquivo, conteudo);
        }
        catch (FormatoNaoSuportadoException ex)
        {
            throw new ImportacaoException(ex.Message, StatusCodes.Status415UnsupportedMediaType);
        }
        catch (Exception ex) when (ex is not ImportacaoException)
        {
            throw new ImportacaoException($"Não foi possível ler o arquivo: {ex.Message}");
        }

        if (extrato.Linhas.Count == 0)
            throw new ImportacaoException("Nenhum lançamento encontrado no arquivo.", StatusCodes.Status422UnprocessableEntity);

        // período anterior ao início do controle por extratos vem do histórico da planilha
        var inicio = await db.Users.Where(u => u.Id == usuarioId).Select(u => u.InicioExtratos).SingleAsync(ct);
        var todas = IdsComSentido(extrato.Linhas);
        var linhas = inicio is null ? todas : todas.Where(l => l.Data >= inicio).ToList();
        var anteriores = todas.Count - linhas.Count;
        if (linhas.Count == 0)
            throw new ImportacaoException(
                $"Todos os lançamentos do arquivo são anteriores a {inicio:dd/MM/yyyy}, início do controle por extratos (esse período vem da planilha).",
                StatusCodes.Status422UnprocessableEntity);

        var conta = await ResolverContaAsync(usuarioId, contaId, extrato.Conta, ct);
        var novas = await FiltrarNovasAsync(conta.Id, linhas, ct);
        var sugestoes = await CarregarSugestoesAsync(usuarioId, ct);

        var arquivo = new ArquivoImportado
        {
            UsuarioId = usuarioId,
            ContaId = conta.Id,
            NomeArquivo = Path.GetFileName(nomeArquivo),
            Formato = extrato.Formato,
            HashSha256 = hash,
            TamanhoBytes = conteudo.LongLength,
            Conteudo = conteudo,
            PeriodoInicio = extrato.Inicio,
            PeriodoFim = extrato.Fim
        };

        var auto = 0;
        foreach (var l in novas)
        {
            var descricao = Limitar(l.DescricaoCurta ?? ExtratoParser.DescricaoCurta(l.Descricao), 250);
            var t = new Transacao
            {
                UsuarioId = usuarioId,
                ContaId = conta.Id,
                ArquivoImportado = arquivo,
                Tipo = l.Valor < 0 ? TipoTransacao.Debito : TipoTransacao.Credito,
                Valor = Math.Abs(l.Valor),
                Data = l.Data,
                Competencia = new DateOnly(l.Data.Year, l.Data.Month, 1),
                Descricao = descricao,
                DescricaoOriginal = Limitar(l.Descricao, 500),
                IdExterno = l.IdExterno,
                Pago = true
            };

            if (sugestoes.TryGetValue(ChaveSugestao(t.Tipo, descricao), out var s))
            {
                t.Categoria = s.Categoria;
                t.Classificacao = s.Classificacao;
                foreach (var tag in s.Tags) t.Tags.Add(tag);
                auto++;
            }
            else if (RegraAutomatica(l.Descricao, t.Tipo) is { } regra)
            {
                t.Classificacao = regra;
                auto++;
            }

            arquivo.Transacoes.Add(t);
        }

        arquivo.QuantidadeLinhas = arquivo.Transacoes.Count;
        arquivo.QuantidadeDuplicadas = linhas.Count - novas.Count;
        db.ArquivosImportados.Add(arquivo);
        await db.SaveChangesAsync(ct);

        // após inserir: as duas pontas se referenciam (FK circular), então o par é gravado num segundo passo
        ParearEstornos(arquivo.Transacoes.ToList());
        await db.SaveChangesAsync(ct);

        var transferencias = await conciliacao.ConciliarAsync(usuarioId, ct);
        var (vinculados, parcelas) = await financiamentos.VincularExtratosAsync(usuarioId, ct);

        return new ResultadoImportacao(
            arquivo.Id, conta.Id, $"{conta.Banco} ag {conta.Agencia} cc {conta.Numero}", arquivo.Formato,
            arquivo.PeriodoInicio, arquivo.PeriodoFim, extrato.Linhas.Count, arquivo.QuantidadeLinhas,
            arquivo.Transacoes.Count(t => t.Tipo == TipoTransacao.Debito),
            arquivo.Transacoes.Count(t => t.Tipo == TipoTransacao.Credito),
            arquivo.QuantidadeDuplicadas, auto, transferencias.Pares, transferencias.InternasSemPar, anteriores, vinculados, parcelas);
    }

    /// <summary>
    /// Importa o histórico da planilha (até <paramref name="ultimaCompetencia"/>) numa conta "Histórico da planilha".
    /// Fica registrado como importação (formato Planilha): aparece na tela de Importação e pode ser desfeito.
    /// </summary>
    public async Task<ResultadoImportacao> ImportarPlanilhaAsync(Guid usuarioId, string nomeArquivo, byte[] conteudo,
        DateOnly ultimaCompetencia, CancellationToken ct)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(conteudo));
        if (await db.ArquivosImportados.AnyAsync(a => a.UsuarioId == usuarioId && a.HashSha256 == hash, ct))
            throw new ImportacaoException("Esta planilha já foi importada. Para reimportar, desfaça a importação anterior.", StatusCodes.Status409Conflict);

        List<LinhaPlanilha> linhas;
        try { linhas = PlanilhaParser.Ler(conteudo, ultimaCompetencia); }
        catch (Exception ex) when (ex is not ImportacaoException) { throw new ImportacaoException($"Não foi possível ler a planilha: {ex.Message}"); }
        if (linhas.Count == 0) throw new ImportacaoException("Nenhum lançamento encontrado na planilha.", StatusCodes.Status422UnprocessableEntity);

        var conta = await db.Contas.SingleOrDefaultAsync(c => c.UsuarioId == usuarioId && c.CodigoBanco == null && c.Numero == "planilha", ct);
        if (conta is null)
        {
            conta = new Conta
            {
                UsuarioId = usuarioId, Banco = "Planilha financeiro gk", Agencia = "", Numero = "planilha",
                Tipo = TipoConta.Outro, Apelido = "Histórico da planilha"
            };
            db.Contas.Add(conta);
        }

        var arquivo = new ArquivoImportado
        {
            UsuarioId = usuarioId, Conta = conta, ContaId = conta.Id, NomeArquivo = Path.GetFileName(nomeArquivo),
            Formato = FormatoArquivo.Planilha, HashSha256 = hash, TamanhoBytes = conteudo.LongLength, Conteudo = conteudo,
            PeriodoInicio = linhas.Min(l => l.Competencia),
            PeriodoFim = ultimaCompetencia.AddMonths(1).AddDays(-1)
        };
        foreach (var l in linhas)
        {
            arquivo.Transacoes.Add(new Transacao
            {
                UsuarioId = usuarioId,
                ContaId = conta.Id,
                ArquivoImportado = arquivo,
                Tipo = l.Tipo,
                Valor = l.Valor,
                Data = l.Competencia,           // a planilha só tem mês/ano
                Competencia = l.Competencia,
                Descricao = Limitar(l.Descricao, 250),
                DescricaoOriginal = $"Planilha · aba {l.Aba} · linha {l.Linha}",
                Categoria = Limitar(l.Descricao, 120),
                Classificacao = l.Classificacao,
                Pago = true,
                IdExterno = $"planilha:{l.Aba}:{l.Linha}:{(l.Tipo == TipoTransacao.Debito ? "D" : "C")}"
            });
        }
        arquivo.QuantidadeLinhas = arquivo.Transacoes.Count;
        db.ArquivosImportados.Add(arquivo);
        await db.SaveChangesAsync(ct);

        return new ResultadoImportacao(arquivo.Id, conta.Id, conta.Apelido!, arquivo.Formato, arquivo.PeriodoInicio, arquivo.PeriodoFim,
            linhas.Count, arquivo.QuantidadeLinhas,
            arquivo.Transacoes.Count(t => t.Tipo == TipoTransacao.Debito), arquivo.Transacoes.Count(t => t.Tipo == TipoTransacao.Credito),
            0, 0, 0, 0, 0, 0, 0);
    }

    /// <summary>
    /// O Nubank reusa o mesmo FITID no débito e no estorno de uma ordem não executada; o id externo passa a ser
    /// "FITID:D" / "FITID:C" (e ":2", ":3"… se ainda repetir) — determinístico entre importações do mesmo extrato.
    /// </summary>
    private static List<LinhaExtrato> IdsComSentido(IReadOnlyList<LinhaExtrato> linhas)
    {
        var vistos = new Dictionary<string, int>();
        return linhas.Select(l =>
        {
            if (l.IdExterno is null) return l;
            var id = $"{l.IdExterno}:{(l.Valor < 0 ? "D" : "C")}";
            var n = vistos[id] = vistos.GetValueOrDefault(id) + 1;
            return l with { IdExterno = n == 1 ? id : $"{id}:{n}" };
        }).ToList();
    }

    /// <summary>
    /// Compra e estorno no mesmo extrato não são despesa nem receita: débito e crédito de mesmo valor com a mesma descrição
    /// no mesmo dia (ordem de ações não executada) ou crédito "Estorno - X" até 5 dias após o débito "X".
    /// </summary>
    private static void ParearEstornos(List<Transacao> transacoes)
    {
        static string Chave(Transacao t) =>
            Contas.Normalizar(Regex.Replace(t.DescricaoOriginal ?? t.Descricao, @"^\s*Estorno\s*-\s*", "", RegexOptions.IgnoreCase));

        var usados = new HashSet<Guid>();
        foreach (var c in transacoes.Where(t => t.Tipo == TipoTransacao.Credito))
        {
            var estorno = Regex.IsMatch(c.DescricaoOriginal ?? "", @"^\s*Estorno\b", RegexOptions.IgnoreCase);
            var d = transacoes.FirstOrDefault(d => d.Tipo == TipoTransacao.Debito && !usados.Contains(d.Id) && d.Valor == c.Valor
                && Chave(d) == Chave(c)
                && (estorno ? c.Data.DayNumber - d.Data.DayNumber is >= 0 and <= 5 : c.Data == d.Data));
            if (d is null) continue;

            usados.Add(d.Id);
            foreach (var (t, par) in new[] { (d, c), (c, d) })
            {
                t.TransferenciaParId = par.Id;
                t.Classificacao = ClassificacaoGasto.Transferencia;
                t.Categoria = "estorno";
            }
        }
    }

    /// <summary>Remove do arquivo as linhas que a conta já tem (por FITID ou pela contagem de data + valor).</summary>
    private async Task<List<LinhaExtrato>> FiltrarNovasAsync(Guid contaId, IReadOnlyList<LinhaExtrato> linhas, CancellationToken ct)
    {
        var inicio = linhas.Min(l => l.Data);
        var fim = linhas.Max(l => l.Data);
        var existentes = await db.Transacoes.AsNoTracking()
            .Where(t => t.ContaId == contaId && t.ArquivoImportadoId != null && t.Data >= inicio && t.Data <= fim)
            .Select(t => new { t.Data, Valor = t.Tipo == TipoTransacao.Debito ? -t.Valor : t.Valor, t.IdExterno })
            .ToListAsync(ct);

        var idsExistentes = existentes.Where(e => e.IdExterno != null).Select(e => e.IdExterno!).ToHashSet();
        var qtdExistente = existentes.GroupBy(e => (e.Data, e.Valor)).ToDictionary(g => g.Key, g => g.Count());

        var novas = new List<LinhaExtrato>();
        foreach (var grupo in linhas.GroupBy(l => (l.Data, l.Valor)))
        {
            var faltam = grupo.Count() - qtdExistente.GetValueOrDefault(grupo.Key);
            if (faltam <= 0) continue;
            // Prioriza linhas cujo FITID ainda não existe (as que existem são justamente as já importadas)
            novas.AddRange(grupo.Where(l => l.IdExterno is null || !idsExistentes.Contains(l.IdExterno)).Take(faltam));
        }
        return novas.OrderBy(l => l.Data).ToList();
    }

    private async Task<Conta> ResolverContaAsync(Guid usuarioId, Guid? contaId, ContaExtrato? doArquivo, CancellationToken ct)
    {
        if (contaId is not null)
        {
            var informada = await db.Contas.SingleOrDefaultAsync(c => c.Id == contaId && c.UsuarioId == usuarioId, ct)
                            ?? throw new ImportacaoException("Conta informada não encontrada.", StatusCodes.Status404NotFound);
            if (doArquivo?.Numero is not null && Contas.Digitos(doArquivo.Numero) != Contas.Digitos(informada.Numero))
                throw new ImportacaoException($"O arquivo é da conta {doArquivo.Numero}, não da conta informada ({informada.Numero}).", StatusCodes.Status409Conflict);
            informada.Titular ??= doArquivo?.Titular;
            informada.DocumentoParcial ??= doArquivo?.DocumentoParcial;
            return informada;
        }

        if (doArquivo?.Numero is null)
            throw new ImportacaoException("O arquivo não identifica a conta. Informe o parâmetro contaId.");

        // Compara só dígitos sem zeros à esquerda: OFX traz agência "1" e o PDF "0001"
        var mesmoBanco = await db.Contas.Where(c => c.UsuarioId == usuarioId && c.CodigoBanco == doArquivo.CodigoBanco).ToListAsync(ct);
        var existente = mesmoBanco.FirstOrDefault(c =>
            Contas.Digitos(c.Numero) == Contas.Digitos(doArquivo.Numero) && Contas.Digitos(c.Agencia) == Contas.Digitos(doArquivo.Agencia));
        if (existente is not null)
        {
            existente.Titular ??= doArquivo.Titular;
            existente.DocumentoParcial ??= doArquivo.DocumentoParcial;
            return existente;
        }

        var nova = new Conta
        {
            UsuarioId = usuarioId,
            Banco = doArquivo.Banco ?? "Banco não identificado",
            CodigoBanco = doArquivo.CodigoBanco,
            Agencia = doArquivo.Agencia ?? "",
            Numero = doArquivo.Numero,
            Tipo = doArquivo.Tipo,
            Titular = doArquivo.Titular,
            DocumentoParcial = doArquivo.DocumentoParcial
        };
        db.Contas.Add(nova);
        return nova;
    }

    /// <summary>Classificação por palavra-chave para lançamentos sem histórico.</summary>
    private static ClassificacaoGasto? RegraAutomatica(string descricao, TipoTransacao tipo)
    {
        if (Regex.IsMatch(descricao, @"\b(Aplica[cç][aã]o|Resgate)\s+RDB\b|APLIC AUT", RegexOptions.IgnoreCase))
            return ClassificacaoGasto.Transferencia; // dinheiro guardado/resgatado na própria conta
        if (Regex.IsMatch(descricao, @"Compra de (FII|A[cç][oõ]es)", RegexOptions.IgnoreCase))
            // débito = aporte; crédito = sobra/estorno da compra devolvida à conta (não é receita)
            return tipo == TipoTransacao.Debito ? ClassificacaoGasto.Investimento : ClassificacaoGasto.Transferencia;
        if (tipo == TipoTransacao.Debito && Regex.IsMatch(descricao, @"Pagamento de fatura", RegexOptions.IgnoreCase))
            return ClassificacaoGasto.CartaoCredito;
        if (tipo == TipoTransacao.Debito && Regex.IsMatch(descricao, @"\bIPTU\b|taxa (do|de) lixo|\bIPVA\b|licenciamento", RegexOptions.IgnoreCase))
            return ClassificacaoGasto.Anual;
        return null;
    }

    private record Sugestao(string? Categoria, ClassificacaoGasto Classificacao, List<Tag> Tags);

    /// <summary>Usa a classificação mais recente dada a uma mesma descrição como sugestão para novas linhas.</summary>
    private async Task<Dictionary<string, Sugestao>> CarregarSugestoesAsync(Guid usuarioId, CancellationToken ct)
    {
        var classificadas = await db.Transacoes
            .Where(t => t.UsuarioId == usuarioId && t.ArquivoImportadoId != null && t.TransferenciaParId == null
                        && t.ArquivoImportado!.Formato != FormatoArquivo.Planilha
                        && (t.Classificacao != ClassificacaoGasto.NaoClassificado || t.Categoria != null))
            .OrderByDescending(t => t.AtualizadoEm ?? t.CriadoEm)
            .Take(3000)
            .Select(t => new { t.Tipo, t.Descricao, t.Categoria, t.Classificacao, t.Tags })
            .ToListAsync(ct);

        var dic = new Dictionary<string, Sugestao>();
        foreach (var c in classificadas)
            dic.TryAdd(ChaveSugestao(c.Tipo, c.Descricao), new Sugestao(c.Categoria, c.Classificacao, c.Tags.ToList()));
        return dic;
    }

    /// <summary>Débito e crédito com a mesma descrição podem ter naturezas diferentes (aporte × sobra devolvida).</summary>
    private static string ChaveSugestao(TipoTransacao tipo, string descricao) => $"{tipo}|{descricao.ToLowerInvariant()}";

    private static string Limitar(string s, int max) => s.Length <= max ? s : s[..max];
}
