using ControleFinanceiro.Api.Domain;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<Usuario, Papel, Guid>(options)
{
    public DbSet<Familia> Familias => Set<Familia>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Conta> Contas => Set<Conta>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<Transacao> Transacoes => Set<Transacao>();
    public DbSet<ArquivoImportado> ArquivosImportados => Set<ArquivoImportado>();
    public DbSet<Financiamento> Financiamentos => Set<Financiamento>();
    public DbSet<FinanciamentoLancamento> FinanciamentoLancamentos => Set<FinanciamentoLancamento>();
    public DbSet<ProjecaoMensal> Projecoes => Set<ProjecaoMensal>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<decimal>().HavePrecision(14, 2);
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
        builder.Properties<string>().HaveMaxLength(500);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        // Identity com nomes de tabela em português/snake_case
        b.Entity<Usuario>(e =>
        {
            e.ToTable("usuarios");
            e.Property(x => x.Nome).HasMaxLength(150);
            e.HasOne(x => x.Familia).WithMany(f => f.Membros).HasForeignKey(x => x.FamiliaId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<Familia>(e =>
        {
            e.ToTable("familias");
            e.Property(x => x.Nome).HasMaxLength(100);
            e.HasIndex(x => x.Nome).IsUnique();
        });
        b.Entity<Papel>().ToTable("papeis");
        b.Entity<Microsoft.AspNetCore.Identity.IdentityUserRole<Guid>>().ToTable("usuario_papeis");
        b.Entity<Microsoft.AspNetCore.Identity.IdentityUserClaim<Guid>>().ToTable("usuario_claims");
        b.Entity<Microsoft.AspNetCore.Identity.IdentityUserLogin<Guid>>().ToTable("usuario_logins");
        b.Entity<Microsoft.AspNetCore.Identity.IdentityUserToken<Guid>>().ToTable("usuario_tokens");
        b.Entity<Microsoft.AspNetCore.Identity.IdentityRoleClaim<Guid>>().ToTable("papel_claims");

        b.Entity<RefreshToken>(e =>
        {
            e.ToTable("refresh_tokens");
            e.Property(x => x.TokenHash).HasMaxLength(88);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne(x => x.Usuario).WithMany(u => u.RefreshTokens).HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.Ativo);
        });

        b.Entity<Conta>(e =>
        {
            e.ToTable("contas");
            e.Property(x => x.Banco).HasMaxLength(120);
            e.Property(x => x.CodigoBanco).HasMaxLength(10);
            e.Property(x => x.Agencia).HasMaxLength(20);
            e.Property(x => x.Numero).HasMaxLength(40);
            e.Property(x => x.Apelido).HasMaxLength(80);
            e.Property(x => x.Titular).HasMaxLength(150);
            e.Property(x => x.DocumentoParcial).HasMaxLength(6);
            e.HasIndex(x => new { x.UsuarioId, x.CodigoBanco, x.Agencia, x.Numero }).IsUnique();
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Tag>(e =>
        {
            e.ToTable("tags");
            e.Property(x => x.Nome).HasMaxLength(60);
            e.Property(x => x.Cor).HasMaxLength(9);
            e.HasIndex(x => new { x.UsuarioId, x.Nome }).IsUnique();
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Transacao>(e =>
        {
            e.ToTable("transacoes");
            e.Property(x => x.Descricao).HasMaxLength(250);
            e.Property(x => x.Categoria).HasMaxLength(120);
            e.Property(x => x.IdExterno).HasMaxLength(100);
            e.HasIndex(x => new { x.UsuarioId, x.Competencia });
            e.HasIndex(x => new { x.UsuarioId, x.Categoria });
            e.HasIndex(x => new { x.ContaId, x.IdExterno }).IsUnique().HasFilter("id_externo IS NOT NULL");
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Conta).WithMany().HasForeignKey(x => x.ContaId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.ArquivoImportado).WithMany(a => a.Transacoes).HasForeignKey(x => x.ArquivoImportadoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Financiamento).WithMany().HasForeignKey(x => x.FinanciamentoId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Transacao>().WithMany().HasForeignKey(x => x.TransferenciaParId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.ContaId, x.Data, x.Valor });
            e.HasMany(x => x.Tags).WithMany(t => t.Transacoes).UsingEntity(j => j.ToTable("transacao_tags"));
        });

        b.Entity<ArquivoImportado>(e =>
        {
            e.ToTable("arquivos_importados");
            e.Property(x => x.NomeArquivo).HasMaxLength(260);
            e.Property(x => x.HashSha256).HasMaxLength(64);
            e.HasIndex(x => new { x.UsuarioId, x.HashSha256 }).IsUnique();
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Conta).WithMany().HasForeignKey(x => x.ContaId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Financiamento>(e =>
        {
            e.ToTable("financiamentos");
            e.Property(x => x.Descricao).HasMaxLength(150);
            e.Property(x => x.Instituicao).HasMaxLength(120);
            e.Property(x => x.NumeroContrato).HasMaxLength(40);
            e.Property(x => x.IndiceCorrecao).HasMaxLength(20);
            e.Property(x => x.IdentificadorExtrato).HasMaxLength(120);
            e.Property(x => x.TaxaJurosNominalAnual).HasPrecision(9, 4);
            e.Property(x => x.TaxaJurosEfetivaAnual).HasPrecision(9, 4);
            e.HasIndex(x => new { x.UsuarioId, x.NumeroContrato }).IsUnique();
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Conta).WithMany().HasForeignKey(x => x.ContaId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Lancamentos).WithOne(l => l.Financiamento).HasForeignKey(l => l.FinanciamentoId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.TaxaMensal);
        });

        b.Entity<FinanciamentoLancamento>(e =>
        {
            e.ToTable("financiamento_lancamentos");
            e.HasIndex(x => new { x.FinanciamentoId, x.Data });
            e.HasOne(x => x.Transacao).WithMany().HasForeignKey(x => x.TransacaoId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<ProjecaoMensal>(e =>
        {
            e.ToTable("projecoes");
            e.Property(x => x.Descricao).HasMaxLength(250);
            e.Property(x => x.FatorInflacao).HasPrecision(12, 6);
            e.Property(x => x.TaxaInflacaoAnual).HasPrecision(9, 4);
            e.HasIndex(x => new { x.UsuarioId, x.Competencia });
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Financiamento>().WithMany().HasForeignKey(x => x.FinanciamentoId).OnDelete(DeleteBehavior.Cascade);
        });

        // Ids do domínio são gerados no código (Guid v7). Sem isso, entidades novas adicionadas via
        // navegação (ex.: financiamento.Lancamentos.Add) seriam tratadas como existentes (UPDATE).
        foreach (var tipo in new[] { typeof(Familia), typeof(RefreshToken), typeof(Conta), typeof(Tag), typeof(Transacao),
                     typeof(ArquivoImportado), typeof(Financiamento), typeof(FinanciamentoLancamento), typeof(ProjecaoMensal) })
            b.Entity(tipo).Property("Id").ValueGeneratedNever();
    }
}
