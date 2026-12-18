using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using NoPlate.Api.Auth;
using NoPlate.Api.Data;
using NoPlate.Api.Hubs;
using NoPlate.Api.Middleware;
using NoPlate.Api.Services;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService();   // lets the exe run as a Windows service (no effect when run normally)

// ---------------------------------------------------------------- logging (console + rolling files in ./logs)
builder.Host.UseSerilog((ctx, lc) => lc
    .ReadFrom.Configuration(ctx.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File(Path.Combine(AppContext.BaseDirectory, "logs", "noplate-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30,
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}"));

// ---------------------------------------------------------------- configuration checks (fail fast, never run with placeholder secrets)
var jwtKey = builder.Configuration["Jwt:Key"] ?? "";
if (jwtKey.Length < 32 || jwtKey.StartsWith("CHANGE_ME"))
    throw new InvalidOperationException("Jwt:Key must be a random secret of at least 32 characters (set it in appsettings.Development.json or the environment).");
var conn = builder.Configuration.GetConnectionString("Default") ?? "";
if (conn.Contains("CHANGE_ME")) throw new InvalidOperationException("ConnectionStrings:Default still has the CHANGE_ME placeholder.");

// ---------------------------------------------------------------- services
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(conn).UseSnakeCaseNamingConvention());
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ISettingsService, SettingsService>();
builder.Services.AddScoped<IActivityLogger, ActivityLogger>();
builder.Services.AddScoped<IImageStorage, DbImageStorage>();      // swap this line to move photos to disk / MinIO / cloud
builder.Services.AddScoped<IMovementService, MovementService>();
builder.Services.AddScoped<IHistoryService, HistoryService>();
builder.Services.AddScoped<IInsideService, InsideService>();
builder.Services.AddScoped<IUnclearService, UnclearService>();
builder.Services.AddScoped<ILiveService, LiveService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IBackupService, BackupService>();
builder.Services.AddSingleton<BackupTicketStore>();
builder.Services.AddSingleton<ITokenService, TokenService>();
builder.Services.AddSingleton<ILiveNotifier, LiveNotifier>();
builder.Services.AddHostedService<ImageRetentionService>();

builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
});
builder.Services.Configure<ApiBehaviorOptions>(o => o.InvalidModelStateResponseFactory = ctx =>
{
    var first = ctx.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)) ?? "Invalid request.";
    return new BadRequestObjectResult(new ProblemDetails { Status = 400, Title = first, Extensions = { ["errors"] = ctx.ModelState.Where(m => m.Value!.Errors.Count > 0).ToDictionary(m => m.Key, m => m.Value!.Errors.Select(e => e.ErrorMessage)) } });
});
builder.Services.AddSignalR();
builder.Services.AddOpenApi();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidateAudience = true, ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ValidateLifetime = true, ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = System.Security.Claims.ClaimTypes.Name, RoleClaimType = System.Security.Claims.ClaimTypes.Role
        };
        o.MapInboundClaims = false;
        // browsers cannot set headers on WebSocket requests; SignalR sends the token in the query string
        o.Events = new JwtBearerEvents
        {
            OnMessageReceived = c =>
            {
                var token = c.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && c.HttpContext.Request.Path.StartsWithSegments("/hubs")) c.Token = token;
                return Task.CompletedTask;
            }
        };
    })
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.Scheme, _ => { });
builder.Services.AddAuthorization();

var origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials().WithExposedHeaders("X-Correlation-Id", "Content-Disposition")));

var app = builder.Build();

// ---------------------------------------------------------------- pipeline (order matters)
app.UseMiddleware<RequestLoggingMiddleware>();       // outermost: times everything, adds correlation id
app.UseMiddleware<ExceptionHandlingMiddleware>();    // turns errors into clean JSON
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(o => o.WithTitle("No.plate API"));
}

// Optional: serve the built Angular app from the same host (copy frontend dist/.../browser into wwwroot)
if (File.Exists(Path.Combine(app.Environment.WebRootPath ?? "", "index.html")))
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
    app.MapFallbackToFile("index.html");
}

app.MapControllers();
app.MapHub<LiveHub>("/hubs/live");
app.MapGet("/health", async (AppDbContext db) => await db.Database.CanConnectAsync() ? Results.Ok(new { status = "ok", time = DateTime.UtcNow }) : Results.StatusCode(503)).AllowAnonymous();

using (var scope = app.Services.CreateScope())
    await DbSeeder.RunAsync(scope.ServiceProvider, app.Configuration, app.Logger);

app.Run();
