using System.IO.Compression;
using System.Threading.RateLimiting;
using InvertirOnlineApp.Services;
using InvertirOnlineApp.Services.Data;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;

// Misma cultura en todas las máquinas (Render corre en Linux sin cultura; en Windows sería es-AR):
// los números de los formularios llegan con punto decimal y los textos se formatean con es-AR a mano.
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = System.Globalization.CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);

// Claves de API: NO van en appsettings.json (que se sube a GitHub).
// Ponelas en appsettings.Local.json (ignorado por git) o en variables de entorno
// (TwelveData__ApiKey, AlphaVantage__ApiKey) en el servidor.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);

builder.Services.AddHttpClient();
builder.Services.AddRazorPages();
builder.Services.AddTransient<CurrencyService>();
// Fuentes públicas (tasas, BCRA, riesgo país): con tiempo límite para que una caída no cuelgue la página
builder.Services.AddHttpClient<BancoInfoService>(c => c.Timeout = TimeSpan.FromSeconds(8));
builder.Services.AddHttpClient<EconomiaService>(c => c.Timeout = TimeSpan.FromSeconds(8));
builder.Services.AddHttpClient<LetrasService>(c => c.Timeout = TimeSpan.FromSeconds(8));
builder.Services.AddHttpClient<FciService>(c => c.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddHttpClient<CryptoDataService>(c => c.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddHttpClient<DividendService>(c => c.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddScoped<BondQuotesService>();
builder.Services.AddScoped<PriceLookupService>();
builder.Services.AddHttpClient<NewsService>(c => c.Timeout = TimeSpan.FromSeconds(8));
builder.Services.AddHttpClient<TranslationService>(c => c.Timeout = TimeSpan.FromSeconds(6));
builder.Services.AddTransient<BonosService>();
builder.Services.AddTransient<IolService>();

// Datos de mercado y análisis
builder.Services.AddSingleton<DataCache>();
builder.Services.AddSingleton<ApiQuota>();
builder.Services.AddHttpClient<IolClient>(c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddHttpClient<MarketDataService>(c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddHttpClient<FundamentalAnalysisService>(c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddHttpClient<MarketQuotesService>(c =>
{
    c.Timeout = TimeSpan.FromSeconds(10);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("CapitalLoop/1.0");
});
// SEC EDGAR: estados contables oficiales, sin cupo diario. Pide User-Agent con nombre y email (Sec__UserAgent).
builder.Services.AddHttpClient<SecEdgarClient>(c => c.Timeout = TimeSpan.FromSeconds(60))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate,
    });
builder.Services.AddScoped<TechnicalAnalysisService>();

// Páginas y archivos comprimidos (Render sirve todo por HTTPS)
builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.Providers.Add<BrotliCompressionProvider>();
    o.Providers.Add<GzipCompressionProvider>();
    o.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(new[] { "image/svg+xml" });
});
builder.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);

// Render pone un proxy adelante: así se ve la IP real del visitante y que la conexión es HTTPS
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownNetworks.Clear();
    o.KnownProxies.Clear();
});

// Límite de intentos de ingreso: 8 por minuto por IP (frena a quien prueba contraseñas)
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        HttpMethods.IsPost(ctx.Request.Method) && ctx.Request.Path.StartsWithSegments("/Login")
            ? RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "?",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 8, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
            : RateLimitPartition.GetNoLimiter("libre"));
});

builder.Services.AddSession(options =>
{
    options.Cookie.Name = "CapitalLoop.Session";
    options.IdleTimeout = TimeSpan.FromMinutes(30);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.Cookie.SameSite = SameSiteMode.Lax;
});

var app = builder.Build();

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseResponseCompression();

// Encabezados de seguridad básicos
app.Use(async (context, next) =>
{
    var h = context.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "SAMEORIGIN";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    await next();
});

app.UseStaticFiles(new StaticFileOptions
{
    // Los archivos con ?v= (asp-append-version) cambian de nombre cuando cambian: se pueden guardar un año
    OnPrepareResponse = ctx =>
    {
        var req = ctx.Context.Request;
        ctx.Context.Response.Headers.CacheControl = req.Query.ContainsKey("v") || req.Path.StartsWithSegments("/lib")
            ? "public, max-age=31536000, immutable"
            : "public, max-age=3600";
    },
});
app.UseStatusCodePagesWithReExecute("/Estado", "?code={0}");

app.UseRouting();
app.UseRateLimiter();
app.UseSession();

// Sin sesión → al login (los pedidos AJAX reciben 401 en vez de una redirección)
app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    // Páginas públicas: ingreso, chequeo de salud de Render y la página de errores (404, 429...)
    if (path.StartsWithSegments("/Login") || path.StartsWithSegments("/healthz") || path.StartsWithSegments("/Estado"))
    {
        await next();
        return;
    }
    if (string.IsNullOrEmpty(context.Session.GetString(IolClient.SessionToken)))
    {
        if (context.Request.Query.ContainsKey("handler") || context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        context.Response.Redirect("/Login");
        return;
    }
    // Sesión de demo (solo en desarrollo): no hay token de IOL que renovar
    if (context.Session.GetString("IsDemo") == "true") { await next(); return; }
    // Renueva el token de IOL si está por vencer (dura ~15 min). Así todas las páginas
    // leen de la sesión un token vigente sin tener que cambiar cada una.
    {
        var (_, state) = await context.RequestServices.GetRequiredService<IolClient>().GetTokenAsync(context);
        if (state == IolClient.TokenState.Expired)
        {
            // Venció y IOL no lo renovó: mejor pedir login que mostrar todo vacío.
            IolClient.Forget(context.Session);
            context.Session.Clear();
            if (context.Request.Query.ContainsKey("handler") || context.Request.Path.StartsWithSegments("/api")) { context.Response.StatusCode = StatusCodes.Status401Unauthorized; return; }
            context.Response.Redirect("/Login?expired=1");
            return;
        }
    }
    await next();
});

app.UseAuthorization();

app.MapRazorPages();
app.MapGet("/", () => Results.Redirect("/Home"));
app.MapGet("/healthz", () => Results.Ok("ok"));

// Dólar y bitcoin para la franja del menú (se pide desde el navegador; guardado 5 minutos).
app.MapGet("/api/mercado", async (MarketQuotesService q) =>
{
    var s = await q.GetAsync();
    return Results.Json(new
    {
        dolares = s.Dolares.Select(d => new { d.Casa, d.Nombre, d.Compra, d.Venta, d.Fecha }),
        mep = s.Mep,
        btc = s.Btc,
        btcChange = s.BtcChange24h,
        asOf = s.AsOfUtc,
        stale = s.Stale,
    });
});

// Precios en vivo para las alertas (se piden desde el navegador cada pocos minutos).
// ?iol=GGAL,AAPL&cripto=BTC,ETH  — el dólar va siempre.
app.MapGet("/api/precios", async (HttpContext ctx, PriceLookupService prices, string? iol, string? cripto) =>
{
    var r = await prices.GetAsync(ctx, iol, cripto);
    return Results.Json(r);
});

app.Run();
