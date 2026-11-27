using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using MonitoraUFF_API.Application.Security;
using MonitoraUFF_API.BackgroundServices;
using MonitoraUFF_API.Controllers;
using MonitoraUFF_API.Core.Interfaces;
using MonitoraUFF_API.Infrastructure.Data;
using MonitoraUFF_API.Infrastructure.Repositories;
using MonitoraUFF_API.Infrastructure.Services;

// Utilitário para gerar o hash da senha de um operador:
//   dotnet run -- hash-password "senha"
if (args.Length == 2 && args[0] == "hash-password")
{
    Console.WriteLine(PasswordHasher.Hash(args[1]));
    return;
}

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseMySql(connectionString, ServerVersion.AutoDetect(connectionString))
);

// Configuração
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection("Auth"));
builder.Services.Configure<SyncOptions>(builder.Configuration.GetSection("Sync"));
builder.Services.Configure<ExportOptions>(builder.Configuration.GetSection("Export"));
builder.Services.AddSingleton(TimeProvider.System);

// Repositórios (ciclo por requisição, como o contexto do banco)
builder.Services.AddScoped<IZoneminderRepository, ZoneminderRepository>();
builder.Services.AddScoped<ICameraRepository, CameraRepository>();
builder.Services.AddScoped<IRecordingRepository, RecordingRepository>();

// Integração com as instâncias. O serviço é singleton para compartilhar o cache de tokens.
builder.Services.AddHttpClient();
builder.Services.AddHttpClient(ZoneMinderService.VideoClientName, client =>
{
    // Vídeos de vários minutos pela rede interna ultrapassam o limite padrão de 100 s.
    client.Timeout = TimeSpan.FromMinutes(10);
});
builder.Services.AddHttpClient(ZoneMinderService.LiveClientName, client =>
{
    // O fluxo ao vivo dura enquanto o operador estiver na tela.
    client.Timeout = Timeout.InfiniteTimeSpan;
});
builder.Services.AddSingleton<IZoneMinderService, ZoneMinderService>();
builder.Services.AddScoped<IRecordingCatalogService, RecordingCatalogService>();
builder.Services.AddHostedService<RecordingSyncService>();

// Chaves que protegem os tokens de sessão e os links de mídia. Sem um diretório
// persistente, reiniciar o serviço invalida as sessões abertas.
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("MonitoraUFF");
var keysDirectory = builder.Configuration["DataProtection:KeysDirectory"];
if (!string.IsNullOrWhiteSpace(keysDirectory))
{
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysDirectory));
}
builder.Services.AddSingleton<IMediaLinkService, MediaLinkService>();

// Autenticação dos operadores no próprio backend
var authOptions = builder.Configuration.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions();
builder.Services.AddSingleton<OperatorCredentialStore>();
builder.Services
    .AddAuthentication(BearerTokenDefaults.AuthenticationScheme)
    .AddBearerToken(options =>
    {
        options.BearerTokenExpiration = TimeSpan.FromMinutes(authOptions.AccessTokenMinutes);
        options.RefreshTokenExpiration = TimeSpan.FromHours(authOptions.RefreshTokenHours);
    });

// Toda rota exige sessão autenticada, exceto as marcadas com [AllowAnonymous].
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

const string CorsPolicy = "MonitoraUFFFrontend";
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(options =>
{
    options.AddPolicy(CorsPolicy, policy => policy
        .WithOrigins(allowedOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        // A interface lê o nome do arquivo exportado neste cabeçalho.
        .WithExposedHeaders("Content-Disposition"));
});

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

if (authOptions.Users.Count == 0)
{
    app.Logger.LogWarning("Nenhum operador configurado em Auth:Users; ninguém conseguirá entrar no sistema.");
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseCors(CorsPolicy);

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
