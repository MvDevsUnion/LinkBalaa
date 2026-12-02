using System.Threading.RateLimiting;
using LinkBalaa.Web.Api;
using LinkBalaa.Web.Configuration;
using LinkBalaa.Web.Data;
using LinkBalaa.Web.Domain;
using LinkBalaa.Web.Whitelist;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<LinkBalaaOptions>(
    builder.Configuration.GetSection(LinkBalaaOptions.SectionName));

builder.Services.AddRazorPages();
builder.Services.AddMemoryCache();

builder.Services.AddSingleton<AppDb>();
builder.Services.AddSingleton<ICheckStore>(sp => sp.GetRequiredService<AppDb>());
builder.Services.AddSingleton<WhitelistStore>();
builder.Services.AddSingleton<IUrlFetcher, SafeHttpFetcher>();
builder.Services.AddSingleton<LinkChecker>();
builder.Services.AddHostedService<WhitelistRefreshService>();

var permitPerMinute = builder.Configuration.GetValue("LinkBalaa:PermitPerMinute", 10);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy("check", context =>
    {
        // Page GETs are free; only submissions cost a token.
        if (!HttpMethods.IsPost(context.Request.Method))
        {
            return RateLimitPartition.GetNoLimiter("non-post");
        }

        var key = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true,
        });
    });
});

var allowedOrigins = builder.Configuration
    .GetSection("LinkBalaa:AllowedOrigins")
    .Get<string[]>() ?? Array.Empty<string>();

if (allowedOrigins.Length > 0)
{
    builder.Services.AddCors(options => options.AddPolicy("api", policy =>
        policy.WithOrigins(allowedOrigins)
            .WithMethods("POST")
            .WithHeaders("Content-Type")));
}

var app = builder.Build();

if (app.Configuration.GetValue("LinkBalaa:TrustForwardedHeaders", false))
{
    var forwarded = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
    };

    // Only safe because this is opt-in and documented as "behind a proxy you control".
    forwarded.KnownIPNetworks.Clear();
    forwarded.KnownProxies.Clear();
    app.UseForwardedHeaders(forwarded);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; img-src 'self' data:; style-src 'self' https://fonts.mv; " +
        "font-src 'self' https://fonts.mv; script-src 'self'; " +
        "form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
    await next();
});

app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();

if (allowedOrigins.Length > 0)
{
    app.UseCors("api");
}

app.MapRazorPages().RequireRateLimiting("check");
app.MapCheckEndpoint();

app.MapGet("/health", (WhitelistStore store) =>
{
    var status = store.Status;
    var healthy = status.EntryCount > 0;

    return Results.Json(
        new
        {
            status = healthy ? "ok" : "degraded",
            whitelist = new
            {
                refreshedAt = status.RefreshedAt,
                status.EntryCount,
                status.Source,
                status.LastError,
                status.LastAttemptAt,
            },
        },
        statusCode: healthy ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
});

var database = app.Services.GetRequiredService<AppDb>();
await database.InitializeAsync(CancellationToken.None);
await database.PurgeExpiredAsync(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), CancellationToken.None);

await app.RunAsync();
