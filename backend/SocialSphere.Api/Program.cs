using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Infrastructure;
using SocialSphere.Api.Options;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services;
using SocialSphere.Api.Services.Analytics;
using SocialSphere.Api.Services.Media;
using SocialSphere.Api.Services.Plans;
using SocialSphere.Api.Services.Stories;
using SocialSphere.Api.Services.Studio;

// Read the .env file (database password, JWT key, OpenAI key) into environment variables before configuration is built.
// In Development that is the repository's .env. A published server (on IIS, for example) reads the .env next to it and looks
// nowhere else. Real environment variables take precedence.
var isDevelopment = string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT"), "Development", StringComparison.OrdinalIgnoreCase);
var dotEnvPath = isDevelopment ? DotEnv.Load(Directory.GetCurrentDirectory()) : DotEnv.Load(AppContext.BaseDirectory, maxLevelsUp: 0);

var builder = WebApplication.CreateBuilder(args);

// HttpClient logs request URLs at Information level; Graph API URLs can carry tokens, so keep it quiet.
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);

// ---------- Database ----------
var connectionString = builder.Configuration.GetConnectionString("Default") ?? "";
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString, npg => npg.EnableRetryOnFailure(3)));

// ---------- Web API ----------
builder.Services
    .AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();

// A body bigger than the upload ceiling is refused by the web server before the form can be read. Say so plainly
// (413, with the real limit) instead of the framework's "failed to read the request form" validation error.
builder.Services.Configure<ApiBehaviorOptions>(o =>
{
    var standard = o.InvalidModelStateResponseFactory;
    o.InvalidModelStateResponseFactory = ctx =>
    {
        var tooLarge = ctx.ModelState.Values.SelectMany(v => v.Errors)
            .Any(e => e.ErrorMessage.Contains("body too large", StringComparison.OrdinalIgnoreCase));
        if (!tooLarge) return standard(ctx);

        var media = ctx.HttpContext.RequestServices.GetRequiredService<IOptions<MediaOptions>>().Value;
        var isVideo = ctx.HttpContext.Request.Path.StartsWithSegments("/api/media/video");
        var title = isVideo
            ? $"That video is too large. Videos can be up to {media.EffectiveMaxVideoBytes / 1_048_576.0:0.#} MB (your plan may allow less)."
            : $"That file is too large. Images can be up to {media.EffectiveMaxBytes / 1_048_576.0:0.#} MB.";
        return new ObjectResult(new ProblemDetails { Status = StatusCodes.Status413PayloadTooLarge, Title = title })
        { StatusCode = StatusCodes.Status413PayloadTooLarge, ContentTypes = { "application/problem+json" } };
    };
});

// Swagger UI at /swagger for trying the API locally (with an Authorize button for the login token).
builder.Services.AddSwaggerWithBearer();

// ---------- Sign-in (JWT) ----------
// The signing key must be a secret of 32+ characters. A published server without one makes its own and keeps it (see SigningKey).
// In Development, or when it can't be kept, a temporary key is used: the app works, but every login ends when the API restarts.
var keysDir = new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys"));
var jwtSection = builder.Configuration.GetSection(JwtOptions.Section);
var configuredKey = jwtSection["SigningKey"];
var keyIsSet = builder.Environment.IsDevelopment() ? configuredKey?.Trim().Length >= SigningKey.MinimumLength : SigningKey.IsSecret(configuredKey);
var ownKey = keyIsSet || builder.Environment.IsDevelopment() ? null : SigningKey.KeptIn(keysDir.FullName);
var keyIsTemporary = !keyIsSet && ownKey is null;
if (keyIsTemporary) ownKey = SigningKey.New();
builder.Services.Configure<JwtOptions>(o =>
{
    jwtSection.Bind(o);
    if (ownKey is not null) o.SigningKey = ownKey;
});
builder.Services.Configure<DemoOptions>(builder.Configuration.GetSection(DemoOptions.Section));
builder.Services.Configure<RegistrationOptions>(builder.Configuration.GetSection(RegistrationOptions.Section));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddSingleton<LoginThrottle>();
builder.Services.AddSingleton<RegistrationThrottle>();
builder.Services.AddScoped<CurrentUser>();

builder.Services
    .AddAuthentication(JwtAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, JwtAuthenticationHandler>(JwtAuthenticationHandler.SchemeName, _ => { });

// Secure by default: every endpoint needs a signed-in user unless it is marked [AllowAnonymous]
// (login, demo sign-in and the health check).
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

// ---------- Meta accounts and publishing ----------
builder.Services.Configure<MetaOptions>(builder.Configuration.GetSection(MetaOptions.Section));
builder.Services.Configure<PublishingOptions>(builder.Configuration.GetSection(PublishingOptions.Section));

// Encryption keys for stored access tokens. Kept in App_Data (git-ignored).
// On Windows the key ring itself is additionally protected with DPAPI: for the current user in Development, and for this
// computer when published, because an IIS application pool may run without a user profile to keep it in.
var dp = builder.Services.AddDataProtection()
    .SetApplicationName("SocialSphere")
    .PersistKeysToFileSystem(keysDir);
if (OperatingSystem.IsWindows()) dp.ProtectKeysWithDpapi(protectToLocalMachine: !builder.Environment.IsDevelopment());

builder.Services.AddHttpClient<MetaGraphClient>(http =>
{
    // No overall timeout here: MetaGraphClient limits each request itself (a picture upload gets longer than a lookup).
    http.Timeout = Timeout.InfiniteTimeSpan;
});

// Everything below reads or writes the signed-in user's rows, so it lives for one request.
builder.Services.AddScoped<AccountStore>();
builder.Services.AddScoped<AccountStatusService>();
// Keeps the Facebook token alive: renews it, re-checks it when someone signs in, and every few hours in the background
// (Meta__TokenCheckHours, 0 = off). Only active while Meta__LivePublishingEnabled is true.
builder.Services.AddScoped<MetaTokenKeeper>();
builder.Services.AddSingleton<TokenKeepAliveService>();
// "Connect with Facebook": the one-time login state and the Pages on offer while the person picks one (memory only).
builder.Services.AddSingleton<FacebookLoginStore>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TokenKeepAliveService>());
builder.Services.AddScoped<PublishLog>();
builder.Services.AddScoped<PublishingService>();
builder.Services.AddScoped<PostPublisher>();
builder.Services.AddSingleton<PostPublishLock>();
// Changing or deleting a post after it is live.
builder.Services.AddScoped<LivePostService>();
// Puts a story up slide by slide.
builder.Services.AddScoped<StoryPublisher>();
// Of several running copies of the server, only one sends the scheduled posts.
builder.Services.AddSingleton<SchedulerTurn>();
// Sends videos in the background and picks up posts that were being sent when the app last stopped.
builder.Services.AddSingleton<PublishJobs>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PublishJobs>());
builder.Services.AddSingleton<TestPostThrottle>();
// Sends scheduled posts when their time comes (turn off with Publishing__BackgroundEnabled=false).
builder.Services.AddHostedService<ScheduledPublisherService>();
builder.Services.AddScoped<DashboardService>();
// Fetches the accounts' real numbers from Facebook and Instagram.
builder.Services.AddScoped<StatsSync>();
builder.Services.AddSingleton<StatsJobs>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<StatsJobs>());
builder.Services.AddScoped<AnalyticsService>();
builder.Services.AddScoped<AdvisorService>();
builder.Services.AddScoped<DemoDataService>();
builder.Services.AddScoped<PlanService>();

// ---------- AI Content Studio ----------
// OpenAI is called only from here (the key never reaches the browser). With no key, or when OpenAI fails,
// the built-in writer is used and the result is labeled as demo content.
builder.Services.Configure<OpenAiOptions>(builder.Configuration.GetSection(OpenAiOptions.Section));
builder.Services.AddHttpClient<OpenAiClient>((sp, http) =>
{
    var o = sp.GetRequiredService<IOptions<OpenAiOptions>>().Value;
    var baseUrl = string.IsNullOrWhiteSpace(o.BaseUrl) ? "https://api.openai.com/v1" : o.BaseUrl.Trim();
    http.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
    http.Timeout = TimeSpan.FromSeconds(Math.Clamp(o.TimeoutSeconds, 5, 120));
});
builder.Services.AddSingleton<StudioThrottle>();
builder.Services.AddScoped<StudioService>();
builder.Services.AddScoped<StoryAiService>();
builder.Services.AddScoped<AssistService>();
// The connected accounts' own profiles: the Facebook Page's details and settings, and the Instagram bio.
builder.Services.AddScoped<ProfileService>();
// Comments and messages from both channels. They are read live and never stored.
builder.Services.AddScoped<InboxService>();

// ---------- Picture and video uploads ----------
// Files live outside wwwroot (App_Data/uploads by default) and are served only through the signed-in API:
// GET /api/media/{name}, or for videos a short-lived signed link (GET /api/media/play/{ticket}).
builder.Services.Configure<MediaOptions>(builder.Configuration.GetSection(MediaOptions.Section));
builder.Services.AddSingleton<MediaStore>();
builder.Services.AddSingleton<MediaTicketService>();
// The short-lived public picture links Instagram downloads from (needs Meta__PublicBaseUrl).
builder.Services.AddSingleton<PublicImageLinks>();
builder.Services.AddScoped<MediaUsage>();

// CORS: only the local Angular dev server. (Normally unused, because the dev proxy makes requests same-origin.)
builder.Services.AddCors(o => o.AddPolicy("angular-dev", p => p
    .WithOrigins("http://localhost:4200")
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

if (dotEnvPath is not null)
    app.Logger.LogInformation("Loaded local settings from {Path}", dotEnvPath);
if (keyIsTemporary)
    app.Logger.LogWarning("Jwt__SigningKey is missing or shorter than 32 characters, so a temporary key is in use. " +
                          "Sign-ins will end whenever the API restarts. Set Jwt__SigningKey in .env to keep them{Hint}.",
                          app.Environment.IsDevelopment() ? "" : $", or let the server write to {keysDir.FullName} so it can keep its own");

app.UseExceptionHandler();

// On IIS the server is the application "api" inside the app's own site, so both share one address and one certificate. IIS takes
// that "/api" off the front of each address. The routes here start with it, so it goes back on.
app.Use((ctx, next) =>
{
    const string prefix = "/api";
    var site = ctx.Request.PathBase.Value ?? "";
    if (site.EndsWith(prefix, StringComparison.OrdinalIgnoreCase))
    {
        ctx.Request.PathBase = new PathString(site[..^prefix.Length]);
        ctx.Request.Path = new PathString(prefix + ctx.Request.Path.Value);
    }
    return next(ctx);
});
app.UseRouting();

if (app.Environment.IsDevelopment())
{
    app.UseCors("angular-dev");
    app.UseSwagger();
    app.UseSwaggerUI(o =>
    {
        o.DocumentTitle = "SocialSphere API";
        o.EnablePersistAuthorization();
    });
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapGet("/", () => Results.Redirect(app.Environment.IsDevelopment() ? "/swagger" : "/api/health"))
    .AllowAnonymous()
    .ExcludeFromDescription();

// Create/upgrade the schema (and wipe it first with --reset-db or Database__ResetOnStartup=true).
var reset = args.Contains("--reset-db", StringComparer.OrdinalIgnoreCase)
            || app.Configuration.GetValue<bool>("Database:ResetOnStartup");
await DatabaseInitializer.InitializeAsync(app, reset);

app.Run();

public partial class Program;
