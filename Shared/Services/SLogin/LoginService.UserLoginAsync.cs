using System.Security.Claims;
using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;

namespace Coactivos_Predial.Shared.Services.SLogin;

public partial class LoginService
{
    public async Task<Result> UserLoginAsync(string username, string pass)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(pass))
            return Result.Fail("Ingrese el usuario y la clave.", ResultErrorType.Validation);

        var usuarioNormalizado = username.Trim().ToLowerInvariant();
        var claveIntentos = ClaveIntentos(usuarioNormalizado);

        if (cache.TryGetValue(claveIntentos, out int intentos) && intentos >= MaxIntentosFallidos)
        {
            logger.LogWarning("Ingreso bloqueado temporalmente para el usuario {Usuario}.", usuarioNormalizado);
            return Result.Fail(
                "Demasiados intentos fallidos. Espere unos minutos antes de volver a intentar.",
                ResultErrorType.Unauthorized);
        }

        try
        {
            Usuarios? user = await masterContext.usuarios
                .AsNoTracking()
                .FirstOrDefaultAsync(account =>
                    account.Login == usuarioNormalizado && account.Habilitado);

            if (user is null || !ValidatePasswordHash(pass, user.Clave))
            {
                RegistrarIntentoFallido(claveIntentos);
                return Result.Fail("Usuario o clave incorrectos.", ResultErrorType.Unauthorized);
            }

            cache.Remove(claveIntentos);

            var claims = new List<Claim>
            {
                new(ClaimTypes.Name, user.Nombre),
                new(ClaimTypes.Role, user.Nivel.ToString()),
                new("UserId", user.Id.ToString())
            };

            var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            var authProperties = new AuthenticationProperties
            {
                AllowRefresh = true,
                // Sin ExpiresUtc: manda la expiración deslizante configurada en la cookie.
                IsPersistent = false
            };

            await httpContext.HttpContext!.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(claimsIdentity),
                authProperties);
            return Result.Ok();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Ocurrió un error al validar el acceso del usuario.");
            return Result.Fail("No fue posible validar el acceso en este momento. Intente de nuevo más tarde.");
        }
    }

    private string ClaveIntentos(string usuario)
    {
        var ip = httpContext.HttpContext?.Connection.RemoteIpAddress?.ToString() ?? "sin-ip";
        return $"ingreso-fallido:{usuario}:{ip}";
    }

    private void RegistrarIntentoFallido(string clave)
    {
        var actuales = cache.TryGetValue(clave, out int valor) ? valor : 0;
        cache.Set(clave, actuales + 1, VentanaBloqueo);
    }
}
