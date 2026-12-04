using System;
using System.Globalization;
using Coactivos_Predial.Auth;
using Coactivos_Predial;
using Coactivos_Predial.Shared.AppDbContext;
using Coactivos_Predial.Shared.Components;
using Coactivos_Predial.Shared.Services.Document;
using Coactivos_Predial.Shared.Services.Document.Endpoints;
using Coactivos_Predial.Shared.Services.Document.Interfaces;
using Coactivos_Predial.Shared.Services.FileHandler;
using Coactivos_Predial.Shared.Services.FontResolver;
using Coactivos_Predial.Shared.Services.PropietarioService;
using Coactivos_Predial.Shared.Services.PropietarioService.Interfaces;
using Coactivos_Predial.Shared.Services.SCoactivos;
using Coactivos_Predial.Shared.Services.SContribuyentes;
using Coactivos_Predial.Shared.Services.SAuditoria;
using Coactivos_Predial.Shared.Services.SDatabase;
using Coactivos_Predial.Shared.Services.SImportados;
using Coactivos_Predial.Shared.Services.SLogin;
using Coactivos_Predial.Shared.Services.SParametros;
using Coactivos_Predial.Shared.Services.Spersuasivo;
using Coactivos_Predial.Shared.Services.SPredios;
using Coactivos_Predial.Shared.Services.SPropietarios;
using Coactivos_Predial.Shared.Services.SEstadisticas;
using Coactivos_Predial.Shared.Services.SUser;
using Coactivos_Predial.Shared.Services.UserAccesor;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using PdfSharp.Fonts;
using Radzen;
using ArchivoService = Coactivos_Predial.Shared.Services.SArchivo.ArchivoService;

var builder = WebApplication.CreateBuilder(args);

// En Linux el contenedor no hereda una cultura regional: sin esto ToString("C")
// devuelve el signo genérico "¤" en lugar de "$". Fijamos es-CO explícitamente.
var culturaColombia = CultureInfo.GetCultureInfo("es-CO");
CultureInfo.DefaultThreadCurrentCulture = culturaColombia;
CultureInfo.DefaultThreadCurrentUICulture = culturaColombia;

if (args.Contains("--migrate-legacy-data", StringComparer.Ordinal))
{
    await Coactivos_Predial.Database.LegacyDataMigration.RunAsync(builder.Configuration);
    return;
}

if (args.Contains("--seed-demo", StringComparer.Ordinal))
{
    await Coactivos_Predial.Database.DemoSeeder.RunAsync(builder.Configuration);
    return;
}

builder.Services.AddRazorPages();
builder.Services.AddControllers();
builder.Services.AddHttpClient();
builder.Services.AddRadzenComponents();
builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();

// DbContext Maestra (cadena fija)
builder.Services.AddDbContextFactory<MasterDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("MasterConnection")));
builder.Services.AddScoped(sp =>
    sp.GetRequiredService<IDbContextFactory<MasterDbContext>>().CreateDbContext());

// Tenant Provider (Scoped por circuito de Blazor)
builder.Services.AddScoped<ITenantProvider, TenantProvider>();

// Tenant DbContext (cadena dinámica por circuito)
// EF design-time usa TenantDbContextFactory; se omite este registro al generar migraciones.
if (!EF.IsDesignTime)
{
    builder.Services.AddDbContext<TenantDbContext>((sp, options) =>
    {
        var tenant = sp.GetRequiredService<ITenantProvider>();
        if (tenant.Municipio is null)
            throw new InvalidOperationException("Tenant no inicializado");

        var template = builder.Configuration.GetConnectionString("DefaultConnectionTemplate")!;
        options.UseNpgsql(template.Replace("{Database}", tenant.Municipio));
    });
}

// Fábrica de conexiones de tenant para Dapper
builder.Services.AddScoped<ITenantConnectionFactory, TenantConnectionFactory>();

// Servicios de conexión y usuario
builder.Services.AddScoped<IConnectionService, ConnectionService>();
builder.Services.AddScoped<IUserContextService, UserContextService>();
builder.Services.AddScoped<IAuditoriaService, AuditoriaService>();
builder.Services.AddScoped<IDocumentoStorageService, DocumentoStorageService>();
builder.Services.AddScoped<IDocumentoFileService, DocumentoFileService>();
builder.Services.AddScoped<IDocumentoLinkService, DocumentoLinkService>();
builder.Services.AddScoped<ITiposDocumentoService, TiposDocumentoService>();

// Servicios de negocio
builder.Services.AddScoped<ICoactivosService, CoactivosService>();
builder.Services.AddScoped<IArchivoService, ArchivoService>();
builder.Services.AddScoped<IPersuasivoService, PersuasivoService>();
builder.Services.AddScoped<IPrediosService, PrediosService>();
builder.Services.AddScoped<IContribuyentesService, ContribuyentesService>();
builder.Services.AddScoped<Coactivos_Predial.Shared.Services.SDocumentos.SDocumentosService>();
builder.Services.AddScoped<IParametroService, ParametroService>();
builder.Services.AddScoped<IimportadosService, ImportadosService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IPropietarioManager, PropietariosManager>();
builder.Services.AddScoped<ILoginService, LoginService>();
builder.Services.AddScoped<IEstadisticasService, EstadisticasService>();
builder.Services.AddScoped<TokenProvider>();
builder.Services.AddSingleton<BusquedaService>();

GlobalFontSettings.FontResolver = new CustomFontResolver();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        // Sesión deslizante de 8 horas: se renueva con la actividad del funcionario
        // y no con un vencimiento absoluto de diez minutos.
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.AccessDeniedPath = "/";
        options.LoginPath = "/";
        options.Events.OnRedirectToLogin = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            }
            context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            }
            context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };
    });

builder.Services.AddAuthorization(options =>
{
    // Toda página, controlador y endpoint exige sesión salvo los marcados
    // explícitamente con [AllowAnonymous] (ingreso, registro y salida).
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

builder.Services.AddDataProtection()
    .SetApplicationName("myapp");

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

// Cabeceras de seguridad para toda respuesta.
app.Use(async (context, next) =>
{
    context.Response.Headers.TryAdd("X-Content-Type-Options", "nosniff");
    context.Response.Headers.TryAdd("X-Frame-Options", "SAMEORIGIN");
    context.Response.Headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
    context.Response.Headers.TryAdd("Permissions-Policy", "camera=(), microphone=(), geolocation=()");
    await next();
});

app.UseHttpsRedirection();
app.UseStaticFiles(DocumentoEndpoints.PdfJsStaticFileOptions());
app.UseAuthentication();
app.UseAntiforgery();
app.UseAuthorization();
// Los recursos estáticos (CSS, JS, fuentes) deben poder cargarse también en el ingreso.
app.MapStaticAssets().AllowAnonymous();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api") && context.User.Identity?.IsAuthenticated == true)
    {
        var tenant = context.RequestServices.GetRequiredService<ITenantProvider>();
        await tenant.InitializeAsync();
        if (tenant.Municipio is null)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }
    await next();
});
app.MapRazorPages();
app.MapControllers();
app.MapDocumentoEndpoints();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

var cookiePolicyOptions = new CookiePolicyOptions
{
    MinimumSameSitePolicy = SameSiteMode.Lax,
};

app.UseCookiePolicy(cookiePolicyOptions);

app.Run();

public partial class Program { }
