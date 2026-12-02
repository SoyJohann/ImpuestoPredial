using Coactivos_Predial.Shared.AppDbContext;
using Coactivos_Predial.Shared.Models;
using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Services.UserAccesor;
using Microsoft.EntityFrameworkCore;

namespace Coactivos_Predial.Shared.Services.SAuditoria;

/// <summary>
/// Escribe y consulta la bitácora de eventos del municipio autenticado.
/// La escritura es tolerante a fallos: auditar no debe impedir la operación principal.
/// </summary>
public sealed class AuditoriaService(
    TenantDbContext tenantDb,
    IUserContextService userContext,
    IHttpContextAccessor httpContextAccessor,
    ILogger<AuditoriaService> logger) : IAuditoriaService
{
    public async Task RegistrarAsync(
        string accion,
        string entidad,
        object? entidadId = null,
        string? detalle = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var usuarioId = await userContext.GetUserIdAsync();
            var usuarioNombre = await userContext.GetUserNameAsync();
            var ip = httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

            tenantDb.EventosAuditoria.Add(new EventoAuditoria
            {
                UsuarioId = usuarioId > 0 ? usuarioId : null,
                UsuarioNombre = string.IsNullOrWhiteSpace(usuarioNombre) ? null : usuarioNombre,
                Accion = accion,
                Entidad = entidad,
                EntidadId = entidadId?.ToString(),
                Detalle = detalle,
                Ip = ip,
                Fecha = DateTime.UtcNow
            });

            await tenantDb.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // No se propaga: un fallo de auditoría no debe tumbar la operación de negocio.
            logger.LogWarning(ex, "No fue posible registrar el evento de auditoría {Accion}/{Entidad}.", accion, entidad);
        }
    }

    public Task<Result<AuditoriaPaginaDto>> ConsultarAsync(
        AuditoriaFiltro filtro,
        CancellationToken cancellationToken = default) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            var pagina = Math.Max(1, filtro.Pagina);
            var tamano = Math.Clamp(filtro.Tamano, 10, 100);

            var query = tenantDb.EventosAuditoria.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(filtro.Accion))
                query = query.Where(e => e.Accion == filtro.Accion);

            if (!string.IsNullOrWhiteSpace(filtro.Entidad))
                query = query.Where(e => e.Entidad == filtro.Entidad);

            if (!string.IsNullOrWhiteSpace(filtro.Texto))
            {
                var texto = filtro.Texto.Trim();
                query = query.Where(e =>
                    (e.UsuarioNombre != null && e.UsuarioNombre.Contains(texto))
                    || (e.Detalle != null && e.Detalle.Contains(texto))
                    || (e.EntidadId != null && e.EntidadId.Contains(texto)));
            }

            if (filtro.Desde is { } desde)
            {
                var inicio = DateTime.SpecifyKind(desde.Date, DateTimeKind.Utc);
                query = query.Where(e => e.Fecha >= inicio);
            }

            if (filtro.Hasta is { } hasta)
            {
                var fin = DateTime.SpecifyKind(hasta.Date.AddDays(1), DateTimeKind.Utc);
                query = query.Where(e => e.Fecha < fin);
            }

            var total = await query.CountAsync(cancellationToken);

            var eventos = await query
                .OrderByDescending(e => e.Fecha)
                .ThenByDescending(e => e.Id)
                .Skip((pagina - 1) * tamano)
                .Take(tamano)
                .Select(e => new EventoAuditoriaDto(
                    e.Id,
                    e.UsuarioNombre,
                    e.Accion,
                    e.Entidad,
                    e.EntidadId,
                    e.Detalle,
                    e.Ip,
                    e.Fecha))
                .ToListAsync(cancellationToken);

            return new AuditoriaPaginaDto(eventos, total, pagina, tamano);
        }, "No fue posible consultar la bitácora.");
}
