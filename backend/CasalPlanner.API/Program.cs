using System.Globalization;
using System.Text;
using System.Net;
using Serilog;
using CasalPlanner.API.Middlewares;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using CasalPlanner.Domain.Entities;
using CasalPlanner.Infrastructure.Persistence;
using CasalPlanner.Application.Interfaces;
using CasalPlanner.Infrastructure.Services;
using CasalPlanner.Application.Services;
using CasalPlanner.API.Services;
using CasalPlanner.Infrastructure.Repositories;
using CasalPlanner.Infrastructure.Services.Providers;
using CasalPlanner.Application.DTOs;
using DotNetEnv;
using MongoDB.Driver;
using AspNetCoreRateLimit;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Http;

var builder = WebApplication.CreateBuilder(args);

// Force Invariant Culture to correctly parse decimals from JS form-data globally
var cultureInfo = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentCulture = cultureInfo;
CultureInfo.DefaultThreadCurrentUICulture = cultureInfo;

builder.Host.UseSerilog((context, configuration) =>
    configuration.ReadFrom.Configuration(context.Configuration)
                 .WriteTo.Console()
);

// ===== 1. ENV =====
if (builder.Environment.IsDevelopment())
{
    var envPath = Path.Combine(Directory.GetCurrentDirectory(), ".env");
    if (File.Exists(envPath)) { Env.Load(envPath); Console.WriteLine("✅ .env carregado (local)"); }
}
else
{
    Console.WriteLine("🌐 Ambiente: Produção");
}

builder.Configuration.AddEnvironmentVariables();

// ===== 2. CONFIG =====
var jwtKey      = Environment.GetEnvironmentVariable("JWT_SECRET_KEY")
    ?? throw new Exception("JWT_SECRET_KEY não configurada");
var jwtIssuer   = Environment.GetEnvironmentVariable("JWT_ISSUER")   ?? "CasalPlanner";
var jwtAudience = Environment.GetEnvironmentVariable("JWT_AUDIENCE") ?? "CasalPlannerUsers";

if (jwtKey.Length < 32)
    throw new Exception("JWT_SECRET_KEY deve ter no mínimo 32 caracteres");

var mongoConnection = Environment.GetEnvironmentVariable("MONGODB_CONNECTION_STRING")
    ?? throw new Exception("MONGODB_CONNECTION_STRING não configurada");

// ===== 2.5. CONFIGURAÇÃO DE CORS DINÂMICO =====
// Pega os IPs/URLs permitidos da variável de ambiente
var corsAllowedOriginsEnv = Environment.GetEnvironmentVariable("CORS_ALLOWED_ORIGINS") ?? "";
var allowedOriginsList = new List<string>();

if (!string.IsNullOrEmpty(corsAllowedOriginsEnv))
{
    // Se a variável existe, usa ela
    allowedOriginsList = corsAllowedOriginsEnv
        .Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(o => o.Trim())
        .ToList();
    Console.WriteLine($"📋 CORS: Usando origens da env: {string.Join(", ", allowedOriginsList)}");
}
else
{
    // Fallback para desenvolvimento local
    allowedOriginsList = new List<string>
    {
        "http://localhost:3000",
        "http://localhost:5173",
        "http://localhost:8081",
        "http://localhost:8080",
        "http://127.0.0.1:3000",
        "http://127.0.0.1:8080",
        "https://casalplanner.vercel.app",
        "https://casal-planner.vercel.app",
        "https://id-preview--faa54db4-4a66-4acd-b7a1-77156c4ecd8c.lovable.app"
    };
    Console.WriteLine("📋 CORS: Usando origens padrão (localhost)");
}

// Adiciona IPs da rede local automaticamente (opcional)
if (builder.Environment.IsDevelopment())
{
    try
    {
        var localIp = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(i => i.GetIPProperties().UnicastAddresses)
            .FirstOrDefault(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && 
                                 !System.Net.IPAddress.IsLoopback(a.Address))
            ?.Address.ToString();
        
        if (!string.IsNullOrEmpty(localIp))
        {
            allowedOriginsList.Add($"http://{localIp}:3000");
            allowedOriginsList.Add($"http://{localIp}:5173");
            Console.WriteLine($"🔍 IP Local detectado: {localIp}");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"⚠️ Não foi possível detectar IP local: {ex.Message}");
    }
}

// Remove duplicatas
allowedOriginsList = allowedOriginsList.Distinct().ToList();

// ===== 3. RATE LIMIT =====
builder.Services.AddMemoryCache();
builder.Services.Configure<IpRateLimitOptions>(options =>
{
    options.EnableEndpointRateLimiting = true;
    // RealIpHeader removido - usa fallback para HttpContext.Connection.RemoteIpAddress
    // que é preenchido corretamente pelo UseForwardedHeaders
    options.ClientIdHeader = "X-ClientId";
    var authLimit = builder.Environment.IsDevelopment() ? 100 : 10;
    options.GeneralRules = new List<RateLimitRule>
    {
        new() { Endpoint = "*",                          Period = "1m",  Limit = 100 },
        new() { Endpoint = "POST:/api/auth/*",           Period = "10m", Limit = authLimit },
        new() { Endpoint = "POST:/api/recuperarsenha/*", Period = "10m", Limit = authLimit },
        new() { Endpoint = "POST:/api/registropreco/analisar", Period = "1h", Limit = 50 },
        new() { Endpoint = "POST:/api/public/lista/*",   Period = "10m", Limit = 5 },
        new() { Endpoint = "GET:/api/public/lista/*",    Period = "10m", Limit = 60 },
    };
});
builder.Services.AddInMemoryRateLimiting();
builder.Services.AddSingleton<IRateLimitConfiguration, RateLimitConfiguration>();

// ===== 4. MONGO =====
builder.Services.Configure<MongoDBSettings>(opt =>
{
    opt.ConnectionString = mongoConnection;
    opt.DatabaseName     = Environment.GetEnvironmentVariable("MONGODB_DATABASE") ?? "CasalPlannerDB";
});
builder.Services.AddSingleton<MongoDbContext>();

// ===== 5. JWT =====
var key = Encoding.UTF8.GetBytes(jwtKey);

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme    = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
    options.SaveToken = true;

    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey         = new SymmetricSecurityKey(key),
        ValidateIssuer           = true,
        ValidIssuer              = jwtIssuer,
        ValidateAudience         = true,
        ValidAudience            = jwtAudience,
        ValidateLifetime         = true,
        ClockSkew                = TimeSpan.Zero
    };

    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            if (context.Request.Cookies.TryGetValue("cp_token", out var token))
            {
                context.Token = token;
            }

            return Task.CompletedTask;
        }
    };
});

builder.Services.AddAuthorization();

// ===== 6. CORS CONFIGURADO DINAMICAMENTE =====
builder.Services.AddCors(options =>
{
    options.AddPolicy("CasalPlannerPolicy", policy =>
    {
        policy.WithOrigins(allowedOriginsList.ToArray())
              .AllowAnyMethod()
              .AllowAnyHeader()
              .AllowCredentials();

        Console.WriteLine($"🔒 CORS ({builder.Environment.EnvironmentName}) - origens permitidas:");
        foreach (var origin in allowedOriginsList)
            Console.WriteLine($"   - {origin}");
    });
});

// ===== 7. SERVICES =====
builder.Services.AddHttpClient();
// Visão: Gemini (primário) e Groq Vision (fallback)
builder.Services.AddHttpClient<GeminiVisionService>(client =>
{
    client.BaseAddress = new Uri("https://generativelanguage.googleapis.com/");
    client.Timeout = TimeSpan.FromSeconds(60);
    client.DefaultRequestHeaders.Add("Accept", "application/json");
});
builder.Services.AddHttpClient<GroqVisionService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.Add("Accept", "application/json");
});
builder.Services.AddScoped<IVisionAnalysisService, VisionAnalysisService>();

// LLM Multi-Provider 100% gratuito sem cartão (Groq 14.4k RPD, Gemini 1.5k RPD, OpenRouter :free)
builder.Services.AddHttpClient<IIaService, IaService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.Add("Accept", "application/json");
});
builder.Services.AddHttpClient<GeocodingService>(client =>
{
    client.BaseAddress = new Uri("https://nominatim.openstreetmap.org/");
    client.Timeout = TimeSpan.FromSeconds(10);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("CasalPlanner/1.0 (price-photo-geocoding)");
    client.DefaultRequestHeaders.Add("Accept", "application/json");
});

builder.Services.AddHttpClient<IScrapeDoService, ScrapeDoService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});

builder.Services.AddHttpClient<IExtratorLinkService, ExtratorLinkService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
});

builder.Services.AddHttpClient<ITikTokPreviewService, TikTokPreviewService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(20);
    client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
});

// ===== 7.1. PRICE SEARCH - HttpClients com Resilience =====
builder.Services.AddHttpClient("MercadoLivreClient", client =>
{
    client.BaseAddress = new Uri("https://api.mercadolibre.com/");
    client.Timeout = TimeSpan.FromSeconds(20);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("CasalPlanner/1.0");
    client.DefaultRequestHeaders.Add("Accept", "application/json");
})
.AddStandardResilienceHandler(options =>
{
    options.Retry.MaxRetryAttempts = 2;
    options.Retry.Delay = TimeSpan.FromSeconds(1);
    options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(18);
    options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(40);
    options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(20);
});

builder.Services.AddHttpClient("GoogleShoppingClient", client =>
{
    client.BaseAddress = new Uri("https://serpapi.com/");
    client.Timeout = TimeSpan.FromSeconds(35);
    client.DefaultRequestHeaders.Add("Accept", "application/json");
})
.AddStandardResilienceHandler(options =>
{
    options.Retry.MaxRetryAttempts = 2;
    options.Retry.Delay = TimeSpan.FromSeconds(1);
    options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(30);
    options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(65);
    options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(35);
});

// ===== 7.3. DEMAIS SERVICES =====
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<ICacheService, RedisCacheService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IItemRepository, ItemRepository>();
builder.Services.AddScoped<IUsuarioRepository, UsuarioRepository>();
builder.Services.AddScoped<IItemService, ItemService>();
builder.Services.AddScoped<IResumoService, ResumoService>();
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddScoped<IRecuperarSenhaService, RecuperarSenhaService>();
builder.Services.AddScoped<IPushService, PushService>();
builder.Services.AddSingleton<CloudinaryService>();

// ===== Price Providers (SerpAPI + Mercado Livre) =====
builder.Services.AddScoped<IPriceProvider, GoogleShoppingProvider>();
builder.Services.AddScoped<IPriceProvider, MercadoLivreProvider>();
builder.Services.Configure<PriceSearchOptions>(options =>
{
    options.CacheExpirationMinutes = int.TryParse(Environment.GetEnvironmentVariable("PRICE_CACHE_MINUTES"), out var m) ? m : 30;
    options.TimeoutSeconds = int.TryParse(Environment.GetEnvironmentVariable("PRICE_TIMEOUT_SECONDS"), out var t) ? t : 20;
    options.RetryCount = 2;
});
builder.Services.AddScoped<IPesquisaPrecosService, PesquisaPrecosService>();

// Serviço de KeepAlive para evitar que a API durma no Render
builder.Services.AddHostedService<KeepAliveService>();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

// Swagger apenas em desenvolvimento
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSwaggerGen(c =>
    {
        c.SwaggerDoc("v1", new OpenApiInfo { Title = "CasalPlanner API", Version = "v1" });
        c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Description = "JWT Authorization header. Ex: Bearer {token}",
            Name = "Authorization",
            In = ParameterLocation.Header,
            Type = SecuritySchemeType.ApiKey,
            Scheme = "Bearer"
        });
        
        c.AddSecurityRequirement(new OpenApiSecurityRequirement
        {
            {
                new OpenApiSecurityScheme
                {
                    Reference = new OpenApiReference
                    {
                        Type = ReferenceType.SecurityScheme,
                        Id = "Bearer"
                    }
                },
                Array.Empty<string>()
            }
        });
    });
}

// ===== BUILD =====
var app = builder.Build();

// Configure trusted proxies for X-Forwarded-For / X-Forwarded-Proto before logging,
// rate limiting, HTTPS redirection, or exception handling.
if (!app.Environment.IsDevelopment())
{
    var forwardLimit = int.TryParse(Environment.GetEnvironmentVariable("FORWARDED_HEADERS_LIMIT"), out var fl) && fl > 0
        ? fl
        : 1;
    var forwardedOptions = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
        ForwardLimit = forwardLimit
    };
    forwardedOptions.KnownNetworks.Clear();
    forwardedOptions.KnownProxies.Clear();
    app.UseForwardedHeaders(forwardedOptions);
}

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseSerilogRequestLogging();


// ===== 9. HEADERS DE SEGURANÇA =====
app.Use(async (context, next) =>
{
    if (!app.Environment.IsDevelopment())
    {
        context.Response.Headers["Content-Security-Policy"] =
            "default-src 'self'; " +
            "connect-src 'self' https://*.vercel.app https://*.onrender.com https://*.railway.app; " +
            "script-src 'self'; " +
            "style-src 'self' 'unsafe-inline'; " +
            "img-src 'self' data: https:; " +
            "frame-ancestors 'none';";
        context.Response.Headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
    }

    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"]        = "DENY";
    context.Response.Headers["Referrer-Policy"]        = "strict-origin-when-cross-origin";
    context.Response.Headers["X-XSS-Protection"]       = "1; mode=block";

    await next();
});

// ===== PIPELINE =====
if (!app.Environment.IsDevelopment())
    app.UseHttpsRedirection();
else
    Console.WriteLine("🔧 Ambiente Dev: HTTP permitido");

app.UseCors("CasalPlannerPolicy");

app.Use(async (context, next) =>
{
    if (HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method) || HttpMethods.IsPatch(context.Request.Method) || HttpMethods.IsDelete(context.Request.Method))
    {
        var origin = context.Request.Headers.Origin.ToString();
        var referer = context.Request.Headers.Referer.ToString();
        var hasSessionCookie = context.Request.Cookies.ContainsKey("cp_token") || context.Request.Cookies.ContainsKey("cp_refresh_token");
        if (hasSessionCookie)
        {
            if (!string.IsNullOrEmpty(origin))
            {
                if (!allowedOriginsList.Contains(origin, StringComparer.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new { message = "Origem não permitida." });
                    return;
                }
            }
            else if (!string.IsNullOrEmpty(referer))
            {
                var refererOrigin = Uri.TryCreate(referer, UriKind.Absolute, out var refUri)
                    ? $"{refUri.Scheme}://{refUri.Authority}"
                    : string.Empty;
                if (string.IsNullOrEmpty(refererOrigin) || !allowedOriginsList.Contains(refererOrigin, StringComparer.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new { message = "Origem não permitida." });
                    return;
                }
            }
        }
    }

    await next();
});

app.UseIpRateLimiting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.MapGet("/", () => Results.Ok("CasalPlanner API está rodando! 🚀"));
app.MapGet("/api/health", () => Results.Ok(new { status = "Healthy", timestamp = DateTime.UtcNow }));

// ===== 10. SWAGGER =====
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "CasalPlanner API v1");
        c.RoutePrefix = "swagger";
    });
}


// ===== 11. SEED E ÍNDICES =====
try
{
    using var scope = app.Services.CreateScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();

    await dbContext.TestarConexaoAsync();

    if (app.Environment.IsDevelopment())
    {
        await dbContext.SeedDataAsync();
        await dbContext.VerificarUsuarioCasal();
        Console.WriteLine("🌱 Seed executado (dev)");
    }

    await dbContext.Itens.Indexes.CreateManyAsync(new[]
    {
        new CreateIndexModel<Item>(
            Builders<Item>.IndexKeys.Ascending(i => i.UsuarioId),
            new CreateIndexOptions { Name = "idx_itens_usuarioId", Background = true }),
        new CreateIndexModel<Item>(
            Builders<Item>.IndexKeys.Ascending(i => i.UsuarioId).Ascending(i => i.CategoriaId),
            new CreateIndexOptions { Name = "idx_itens_usuarioId_categoriaId", Background = true }),
        // Suporta o pipeline de aggregation do ResumoService (filtro por data)
        new CreateIndexModel<Item>(
            Builders<Item>.IndexKeys.Ascending(i => i.UsuarioId).Ascending(i => i.CreatedAt),
            new CreateIndexOptions { Name = "idx_itens_usuarioId_createdAt", Background = true }),
    });

    await dbContext.RegistrosPreco.Indexes.CreateOneAsync(new CreateIndexModel<RegistroPrecoFoto>(
        Builders<RegistroPrecoFoto>.IndexKeys.Ascending(r => r.UsuarioId).Descending(r => r.DataCompra),
        new CreateIndexOptions { Name = "idx_registros_preco_usuario_data", Background = true }));

    await dbContext.Categorias.Indexes.CreateManyAsync(new[]
    {
        new CreateIndexModel<Categoria>(
            Builders<Categoria>.IndexKeys.Ascending(c => c.UsuarioId),
            new CreateIndexOptions { Name = "idx_categorias_usuarioId", Background = true }),
        new CreateIndexModel<Categoria>(
            Builders<Categoria>.IndexKeys.Ascending(c => c.IsPadrao),
            new CreateIndexOptions { Name = "idx_categorias_isPadrao", Background = true }),
        // Suporta GetCategorias: filtro (UsuarioId | null) + sort (IsPadrao desc, Nome asc)
        new CreateIndexModel<Categoria>(
            Builders<Categoria>.IndexKeys
                .Ascending(c => c.UsuarioId)
                .Descending(c => c.IsPadrao)
                .Ascending(c => c.Nome),
            new CreateIndexOptions { Name = "idx_categorias_usuario_padrao_nome", Background = true }),
    });

    await dbContext.Itens.Indexes.CreateManyAsync(new[]
    {
        new CreateIndexModel<Item>(
            Builders<Item>.IndexKeys.Ascending(i => i.Origem),
            new CreateIndexOptions { Name = "idx_itens_origem", Background = true }),
    });

    // Índices da coleção Usuarios
    // Cobre: login individual, login casal, busca por email, recuperação de senha e convite
    await dbContext.Usuarios.Indexes.CreateManyAsync(new[]
    {
        // Login / registro individual — campo mais consultado
        new CreateIndexModel<Usuario>(
            Builders<Usuario>.IndexKeys.Ascending(u => u.Email),
            new CreateIndexOptions { Name = "idx_usuarios_email", Background = true }),

        // Login / busca por email casal — Sparse porque só casais têm CasalInfo
        new CreateIndexModel<Usuario>(
            Builders<Usuario>.IndexKeys.Ascending("CasalInfo.EmailPessoa1"),
            new CreateIndexOptions { Name = "idx_usuarios_casalinfo_email1", Background = true, Sparse = true }),

        new CreateIndexModel<Usuario>(
            Builders<Usuario>.IndexKeys.Ascending("CasalInfo.EmailPessoa2"),
            new CreateIndexOptions { Name = "idx_usuarios_casalinfo_email2", Background = true, Sparse = true }),

        // Recuperação de senha individual (ResetToken e ResetCode)
        new CreateIndexModel<Usuario>(
            Builders<Usuario>.IndexKeys.Ascending(u => u.ResetToken),
            new CreateIndexOptions { Name = "idx_usuarios_resetToken", Background = true, Sparse = true }),

        new CreateIndexModel<Usuario>(
            Builders<Usuario>.IndexKeys.Ascending(u => u.ResetCode),
            new CreateIndexOptions { Name = "idx_usuarios_resetCode", Background = true, Sparse = true }),

        // Convite de parceiro (token de convite)
        new CreateIndexModel<Usuario>(
            Builders<Usuario>.IndexKeys.Ascending(u => u.ConviteParceiroToken),
            new CreateIndexOptions { Name = "idx_usuarios_conviteToken", Background = true, Sparse = true }),
    });

    Console.WriteLine("✅ Índices verificados com sucesso");
}
catch (Exception ex)
{
    Console.WriteLine($"❌ Erro na inicialização: {ex.Message}");
    // Sem banco a API não funciona: derruba o processo em vez de subir "saudável"
    // e responder 500 em toda request. O orquestrador reinicia.
    if (!app.Environment.IsDevelopment()) throw;
}

// ===== 12. INICIAR SERVIDOR =====
Console.WriteLine("\n=========================================");
Console.WriteLine("🚀 CasalPlanner API Iniciada");
Console.WriteLine($"🔧 Ambiente: {app.Environment.EnvironmentName}");
Console.WriteLine("=========================================");
Console.WriteLine("📋 CORS - Origens permitidas:");
foreach (var origin in allowedOriginsList)
{
    Console.WriteLine($"   ✓ {origin}");
}
Console.WriteLine("=========================================\n");

var portEnv = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrEmpty(portEnv))
    app.Run($"http://0.0.0.0:{portEnv}");
else
    app.Run();
