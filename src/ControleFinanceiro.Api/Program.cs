using System.Text.Json.Serialization;
using ControleFinanceiro.Api.Auth;
using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using ControleFinanceiro.Api.Endpoints;
using ControleFinanceiro.Api.Services;
using ControleFinanceiro.Api.Services.Importacao;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("Postgres")))
    throw new InvalidOperationException(
        "ConnectionStrings:Postgres não configurada. Use o docker compose (.env) ou 'dotnet user-secrets set ConnectionStrings:Postgres ...'.");

// ---------------------------------------------------------------- Banco
builder.Services.AddDbContext<AppDbContext>(o => o
    .UseNpgsql(builder.Configuration.GetConnectionString("Postgres"))
    .UseSnakeCaseNamingConvention());

// ---------------------------------------------------------------- Identity + JWT
builder.Services
    .AddIdentityCore<Usuario>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.Password.RequiredLength = 8;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddRoles<Papel>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

var jwt = builder.Configuration.GetSection(JwtOptions.Secao).Get<JwtOptions>() ?? new JwtOptions();
if (System.Text.Encoding.UTF8.GetByteCount(jwt.Key) < 32)
    throw new InvalidOperationException("Jwt:Key deve ter ao menos 32 bytes. Defina via user-secrets ou variável de ambiente Jwt__Key.");
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.Secao));

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = jwt.ChaveAssinatura(),
            ValidateIssuerSigningKey = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = JwtRegisteredClaimNames.Name,
            RoleClaimType = ClaimTipos.Papel
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Papel.Admin, p => p.RequireRole(Papel.Admin));

// ---------------------------------------------------------------- API
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddValidation();
builder.Services.AddProblemDetails();

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origens").Get<string[]>() ?? ["http://localhost:5173"])
    .AllowAnyHeader()
    .AllowAnyMethod()
    .WithExposedHeaders("Content-Disposition")));

builder.Services.AddOpenApi(o => o.AddDocumentTransformer((doc, _, _) =>
{
    doc.Info.Title = "Controle Financeiro API";
    doc.Info.Description = "API da planilha financeira: gastos, receitas, financiamentos, importação de extratos e projeção.";
    doc.Components ??= new OpenApiComponents();
    doc.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
    doc.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Access token obtido em POST /api/auth/login"
    };
    doc.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", doc)] = [] }];
    return Task.CompletedTask;
}));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<FinanciamentoService>();
builder.Services.AddScoped<ConciliacaoService>();
builder.Services.AddScoped<ImportacaoService>();
builder.Services.AddScoped<ProjecaoService>();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Configuration.GetValue("Api:ExporDocumentacao", app.Environment.IsDevelopment()))
{
    app.MapOpenApi();
    app.MapScalarApiReference("/docs", o => o.WithTitle("Controle Financeiro API"));
}

app.UseCors();
app.UseAuthentication();
app.UseTrocaSenhaObrigatoria();
app.UseAuthorization();

// Front React (build em wwwroot): assets com hash ficam em cache; index.html sempre revalida.
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl =
        ctx.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache"
});

app.MapGet("/health", async (AppDbContext db) =>
    await db.Database.CanConnectAsync() ? Results.Ok(new { status = "ok" }) : Results.StatusCode(503)).AllowAnonymous();

app.MapAuth();
app.MapCadastros();
app.MapReceitas();
app.MapGastos();
app.MapDashboard();
app.MapFinanciamentos();
app.MapImportacao();

// Rotas do React (/gastos, /financiamentos/123…) caem no index.html; /api desconhecida continua 404.
app.MapFallback("/api/{**resto}", () => Results.NotFound()).ExcludeFromDescription();
if (File.Exists(Path.Combine(app.Environment.WebRootPath ?? "wwwroot", "index.html")))
    app.MapFallbackToFile("index.html", new StaticFileOptions
    {
        OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache"
    });

await DbInicializador.InicializarAsync(app.Services, app.Configuration, app.Logger);

if (args.FirstOrDefault() == CriarUsuarioComando.Nome)
    return await CriarUsuarioComando.ExecutarAsync(app.Services, args);
if (args.FirstOrDefault() == DefinirFamiliaComando.Nome)
    return await DefinirFamiliaComando.ExecutarAsync(app.Services, args);
if (args.FirstOrDefault() == ImportarPlanilhaComando.Nome)
    return await ImportarPlanilhaComando.ExecutarAsync(app.Services, args);
if (args.FirstOrDefault() == CadastrarFinanciamentoComando.Nome)
    return await CadastrarFinanciamentoComando.ExecutarAsync(app.Services, args);
if (args.FirstOrDefault() == RecalcularProjecaoComando.Nome)
    return await RecalcularProjecaoComando.ExecutarAsync(app.Services, args);

app.Run();
return 0;

public partial class Program;
