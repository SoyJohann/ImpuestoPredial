using Coactivos_Predial.Shared.AppDbContext;
using Microsoft.Extensions.Caching.Memory;

namespace Coactivos_Predial.Shared.Services.SLogin;

/// <summary>Autenticación contra el catálogo maestro de usuarios.</summary>
public partial class LoginService : ILoginService
{
    private const int MaxIntentosFallidos = 5;
    private static readonly TimeSpan VentanaBloqueo = TimeSpan.FromMinutes(10);

    private readonly IHttpContextAccessor httpContext;
    private readonly ILogger<LoginService> logger;
    private readonly MasterDbContext masterContext;
    private readonly IMemoryCache cache;

    public LoginService(
        IHttpContextAccessor httpContext,
        ILogger<LoginService> logger,
        MasterDbContext masterContext,
        IMemoryCache cache)
    {
        this.httpContext = httpContext;
        this.logger = logger;
        this.masterContext = masterContext;
        this.cache = cache;
    }
}
