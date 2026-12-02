using Coactivos_Predial.Shared.Services.Common;

namespace Coactivos_Predial.Shared.Services.SAuditoria;

/// <summary>Filtros de consulta de la bitácora.</summary>
public sealed record AuditoriaFiltro(
    string? Accion = null,
    string? Entidad = null,
    string? Texto = null,
    DateTime? Desde = null,
    DateTime? Hasta = null,
    int Pagina = 1,
    int Tamano = 25);

public sealed record EventoAuditoriaDto(
    long Id,
    string? Usuario,
    string Accion,
    string Entidad,
    string? EntidadId,
    string? Detalle,
    string? Ip,
    DateTime Fecha);

public sealed record AuditoriaPaginaDto(
    IReadOnlyList<EventoAuditoriaDto> Eventos,
    int Total,
    int Pagina,
    int Tamano);

public interface IAuditoriaService
{
    /// <summary>
    /// Registra un evento. Nunca lanza: si la bitácora falla, la operación de negocio continúa.
    /// </summary>
    Task RegistrarAsync(
        string accion,
        string entidad,
        object? entidadId = null,
        string? detalle = null,
        CancellationToken cancellationToken = default);

    Task<Result<AuditoriaPaginaDto>> ConsultarAsync(
        AuditoriaFiltro filtro,
        CancellationToken cancellationToken = default);
}
