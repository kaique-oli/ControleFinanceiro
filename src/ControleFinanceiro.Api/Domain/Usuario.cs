using Microsoft.AspNetCore.Identity;

namespace ControleFinanceiro.Api.Domain;

public class Usuario : IdentityUser<Guid>
{
    public string Nome { get; set; } = string.Empty;
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    /// <summary>Senha temporária: enquanto verdadeiro, o token só permite trocar a senha.</summary>
    public bool DeveTrocarSenha { get; set; }

    /// <summary>Usuários da mesma família têm as contas reconhecidas entre si: transferências entre eles não são receita/despesa.</summary>
    /// <summary>
    /// Início do controle por extratos: lançamentos de extrato anteriores a esta data são ignorados
    /// (o período anterior vem do histórico da planilha).
    /// </summary>
    public DateOnly? InicioExtratos { get; set; }

    public Guid? FamiliaId { get; set; }
    public Familia? Familia { get; set; }

    public ICollection<RefreshToken> RefreshTokens { get; set; } = [];
}

public class Familia
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Nome { get; set; } = string.Empty;
    public DateTime CriadaEm { get; set; } = DateTime.UtcNow;

    public ICollection<Usuario> Membros { get; set; } = [];
}

public class Papel : IdentityRole<Guid>
{
    public const string Admin = "Admin";
    public const string Usuario = "Usuario";

    public Papel() { }
    public Papel(string nome) : base(nome) { }
}

public class RefreshToken
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UsuarioId { get; set; }
    public Usuario Usuario { get; set; } = null!;

    /// <summary>SHA-256 (base64) do token. O valor em claro nunca é persistido.</summary>
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public DateTime ExpiraEm { get; set; }
    public DateTime? RevogadoEm { get; set; }
    public Guid? SubstituidoPorId { get; set; }

    public bool Ativo => RevogadoEm is null && DateTime.UtcNow < ExpiraEm;
}
