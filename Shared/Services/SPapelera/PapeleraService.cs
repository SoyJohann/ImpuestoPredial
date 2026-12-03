using Coactivos_Predial.Shared.AppDbContext;
using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Services.SAuditoria;
using Coactivos_Predial.Shared.Services.SDatabase;
using Coactivos_Predial.Shared.Services.UserAccesor;
using Dapper;
using Microsoft.EntityFrameworkCore;

namespace Coactivos_Predial.Shared.Services.SPapelera;

/// <summary>
/// Papelera del municipio. La eliminación del sistema es lógica, de modo que
/// restaurar solo vuelve a marcar el documento como activo y deja rastro en auditoría.
/// </summary>
public sealed class PapeleraService(
    ITenantConnectionFactory connFactory,
    TenantDbContext tenantDb,
    IUserContextService userContext,
    IAuditoriaService auditoria) : IPapeleraService
{
    public Task<Result<PapeleraPaginaDto>> ConsultarAsync(
        PapeleraFiltro filtro,
        CancellationToken cancellationToken = default) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            var pagina = Math.Max(1, filtro.Pagina);
            var tamano = Math.Clamp(filtro.Tamano, 10, 100);
            var consulta = ConstruirConsulta(filtro, paginar: true);
            consulta.Parametros.Add("limite", tamano);
            consulta.Parametros.Add("salto", (pagina - 1) * tamano);

            await using var con = await connFactory.CreateOpenAsync();

            var documentos = (await con.QueryAsync<DocumentoPapeleraDto>(
                new CommandDefinition(consulta.Sql, consulta.Parametros, cancellationToken: cancellationToken))).ToList();

            var total = await con.ExecuteScalarAsync<int>(
                new CommandDefinition(consulta.Conteo, consulta.Parametros, cancellationToken: cancellationToken));

            return new PapeleraPaginaDto(documentos, total, pagina, tamano);
        }, "No fue posible consultar la papelera.");

    public Task<Result<IReadOnlyList<DocumentoPapeleraDto>>> GetTodosAsync(
        PapeleraFiltro filtro,
        CancellationToken cancellationToken = default) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            var consulta = ConstruirConsulta(filtro, paginar: false);

            await using var con = await connFactory.CreateOpenAsync();
            var documentos = (await con.QueryAsync<DocumentoPapeleraDto>(
                new CommandDefinition(consulta.Sql, consulta.Parametros, cancellationToken: cancellationToken))).ToList();

            return (IReadOnlyList<DocumentoPapeleraDto>)documentos;
        }, "No fue posible exportar la papelera.");

    public Task<Result> RestaurarAsync(int documentoId, CancellationToken cancellationToken = default) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            var userId = await userContext.GetUserIdAsync();
            if (userId <= 0)
                throw new UnauthorizedAccessException("No se pudo identificar al usuario autenticado.");

            if (!await userContext.IsInRoleAsync("2"))
                throw new UnauthorizedAccessException("No tiene permisos para restaurar documentos.");

            var documento = await tenantDb.Documentos!
                .FirstOrDefaultAsync(d => d.Id == documentoId && d.EliminadoEn != null, cancellationToken);

            if (documento is null)
                throw new KeyNotFoundException("El documento no existe o no está en la papelera.");

            documento.IsActive = true;
            documento.EliminadoEn = null;
            documento.EliminadoPor = null;
            documento.UpdatedBy = userId;
            documento.UpdatedAt = DateTime.UtcNow;

            await tenantDb.SaveChangesAsync(cancellationToken);

            await auditoria.RegistrarAsync("Restaurar", "Documento", documento.Id, documento.Nombre,
                cancellationToken);
        }, "No fue posible restaurar el documento.");

    private static ConsultaPapelera ConstruirConsulta(PapeleraFiltro filtro, bool paginar)
    {
        var condiciones = new List<string> { "d.\"EliminadoEn\" IS NOT NULL" };
        var parametros = new DynamicParameters();

        if (!string.IsNullOrWhiteSpace(filtro.Texto))
        {
            condiciones.Add("""
                (d."Nombre" ILIKE @texto
                 OR d."NombreArchivo" ILIKE @texto
                 OR p."Codigo" ILIKE @texto
                 OR d."CodigoPredial" ILIKE @texto)
                """);
            parametros.Add("texto", $"%{filtro.Texto.Trim()}%");
        }

        if (filtro.Modulo is > 0)
        {
            condiciones.Add("d.\"Modulo\" = @modulo");
            parametros.Add("modulo", filtro.Modulo);
        }

        var donde = string.Join(" AND ", condiciones);

        var sql = $"""
            SELECT d."Id" AS Id,
                   d."Nombre" AS Nombre,
                   d."NombreArchivo" AS NombreArchivo,
                   t."Nombre" AS Tipo,
                   COALESCE(p."Codigo", d."CodigoPredial") AS Referencia,
                   d."Fecha" AS Fecha,
                   d."EliminadoEn" AS EliminadoEn,
                   e."UsuarioNombre" AS EliminadoPor,
                   d."Modulo" AS Modulo
            FROM "Documentos" d
            JOIN "TiposDocumento" t ON t."Id" = d."TipoDocumentoId"
            LEFT JOIN "Predio" p ON p."Id" = d."PredioId"
            LEFT JOIN LATERAL (
                SELECT ev."UsuarioNombre"
                FROM "EventosAuditoria" ev
                WHERE ev."Entidad" = 'Documento'
                  AND ev."EntidadId" = d."Id"::text
                  AND ev."Accion" = 'Eliminar'
                ORDER BY ev."Fecha" DESC, ev."Id" DESC
                LIMIT 1
            ) e ON TRUE
            WHERE {donde}
            ORDER BY d."EliminadoEn" DESC, d."Id" DESC
            {(paginar ? "LIMIT @limite OFFSET @salto" : string.Empty)}
            """;

        var conteo = $"""
            SELECT count(*)::int
            FROM "Documentos" d
            LEFT JOIN "Predio" p ON p."Id" = d."PredioId"
            WHERE {donde}
            """;

        return new ConsultaPapelera(sql, conteo, parametros);
    }

    private sealed record ConsultaPapelera(string Sql, string Conteo, DynamicParameters Parametros);
}
