using InvertirOnlineApp.Services;
using InvertirOnlineApp.Services.Data;

var builder = WebApplication.CreateBuilder(args);

// Claves de API: NO van en appsettings.json (que se sube a GitHub).
// Ponelas en appsettings.Local.json (ignorado por git) o en variables de entorno
// (TwelveData__ApiKey, AlphaVantage__ApiKey) en el servidor.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);

builder.Services.AddHttpClient();
builder.Services.AddRazorPages();
builder.Services.AddTransient<CurrencyService>();
builder.Services.AddTransient<BancoInfoService>();
builder.Services.AddTransient<EconomiaService>();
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

builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(30);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.Cookie.SameSite = SameSiteMode.Lax;
});

var app = builder.Build();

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
app.UseStaticFiles();

app.UseRouting();
app.UseSession();

// Sin sesión → al login (los pedidos AJAX reciben 401 en vez de una redirección)
app.Use(async (context, next) =>
{
    if (string.IsNullOrEmpty(context.Session.GetString(IolClient.SessionToken)) && !context.Request.Path.StartsWithSegments("/Login"))
    {
        if (context.Request.Query.ContainsKey("handler") || context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        context.Response.Redirect("/Login");
        return;
    }
    // Renueva el token de IOL si está por vencer (dura ~15 min). Así todas las páginas
    // leen de la sesión un token vigente sin tener que cambiar cada una.
    if (!context.Request.Path.StartsWithSegments("/Login"))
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
app.MapFallbackToPage("/Login");

app.Run();
