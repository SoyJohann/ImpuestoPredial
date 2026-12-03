using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Services.Document.Enums;
using Coactivos_Predial.Shared.Services.SDatabase;
using Dapper;

namespace Coactivos_Predial.Shared.Services.SPendientes;

/// <summary>
/// Bandeja de control de gestión: calcula, con los datos ya cargados,
/// los expedientes que quedan incompletos según reglas simples y verificables.
/// </summary>
public sealed class PendientesService(ITenantConnectionFactory connFactory) : IPendientesService
{
    public Task<Result<PendientesResumenDto>> GetResumenAsync(CancellationToken cancellationToken = default) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            await using var con = await connFactory.CreateOpenAsync();

            var prediosSinDocumentos = await con.ExecuteScalarAsync<int>(
                new CommandDefinition(Consultas.PrediosSinDocumentos.Count,
                    Parametros(PendientesCategorias.PrediosSinDocumentos), cancellationToken: cancellationToken));

            var contribuyentesSinDocumentos = await con.ExecuteScalarAsync<int>(
                new CommandDefinition(Consultas.ContribuyentesSinDocumentos.Count,
                    Parametros(PendientesCategorias.ContribuyentesSinDocumentos), cancellationToken: cancellationToken));

            var documentosSinClasificar = await con.ExecuteScalarAsync<int>(
                new CommandDefinition(Consultas.DocumentosSinClasificar.Count,
                    Parametros(PendientesCategorias.DocumentosSinClasificar), cancellationToken: cancellationToken));

            var prediosSinPropietario = await con.ExecuteScalarAsync<int>(
                new CommandDefinition(Consultas.PrediosSinPropietario.Count,
                    Parametros(PendientesCategorias.PrediosSinPropietario), cancellationToken: cancellationToken));

            return new PendientesResumenDto(
                prediosSinDocumentos,
                contribuyentesSinDocumentos,
                documentosSinClasificar,
                prediosSinPropietario);
        }, "No fue posible calcular los pendientes.");

    public Task<Result<PendientesPaginaDto>> GetAsync(
        string categoria,
        int pagina,
        int tamano,
        CancellationToken cancellationToken = default) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            var consulta = Resolver(categoria);
            var numeroPagina = Math.Max(1, pagina);
            var limite = Math.Clamp(tamano, 10, 100);

            var parametros = Parametros(categoria);
            parametros.Add("limite", limite);
            parametros.Add("salto", (numeroPagina - 1) * limite);

            await using var con = await connFactory.CreateOpenAsync();

            var total = await con.ExecuteScalarAsync<int>(
                new CommandDefinition(consulta.Count, parametros, cancellationToken: cancellationToken));

            var filas = (await con.QueryAsync<PendienteDto>(
                new CommandDefinition(consulta.Pagina, parametros, cancellationToken: cancellationToken))).ToList();

            AplicarUrl(categoria, filas);
            return new PendientesPaginaDto(filas, total);
        }, "No fue posible consultar los pendientes.");

    public Task<Result<IReadOnlyList<PendienteDto>>> GetTodosAsync(
        string categoria,
        CancellationToken cancellationToken = default) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            var consulta = Resolver(categoria);

            await using var con = await connFactory.CreateOpenAsync();
            var filas = (await con.QueryAsync<PendienteDto>(
                new CommandDefinition(consulta.Pagina, Parametros(categoria), cancellationToken: cancellationToken))).ToList();

            AplicarUrl(categoria, filas);
            return (IReadOnlyList<PendienteDto>)filas;
        }, "No fue posible exportar los pendientes.");

    /// <summary>
    /// Solo se pasan los parámetros que usa la consulta de la categoría;
    /// PostgreSQL rechaza parámetros declarados que no aparecen en el SQL.
    /// </summary>
    private static DynamicParameters Parametros(string categoria)
    {
        var parametros = new DynamicParameters();
        switch (categoria)
        {
            case PendientesCategorias.PrediosSinDocumentos:
            case PendientesCategorias.DocumentosSinClasificar:
                parametros.Add("predial", (int)Modulo.Predial);
                break;
            case PendientesCategorias.ContribuyentesSinDocumentos:
                parametros.Add("ica", (int)Modulo.IndustriaComercio);
                break;
        }
        return parametros;
    }

    private static void AplicarUrl(string categoria, IEnumerable<PendienteDto> filas)
    {
        foreach (var fila in filas)
        {
            var clave = fila.Clave;
            fila.Url = categoria switch
            {
                PendientesCategorias.ContribuyentesSinDocumentos =>
                    string.IsNullOrWhiteSpace(clave)
                        ? null
                        : $"/Consultacontribuyente?nit={Uri.EscapeDataString(clave)}",
                _ => string.IsNullOrWhiteSpace(clave)
                    ? null
                    : $"/Consultapage?codigo={Uri.EscapeDataString(clave)}"
            };
        }
    }

    private static Consulta Resolver(string categoria) => categoria switch
    {
        PendientesCategorias.PrediosSinDocumentos => Consultas.PrediosSinDocumentos,
        PendientesCategorias.ContribuyentesSinDocumentos => Consultas.ContribuyentesSinDocumentos,
        PendientesCategorias.DocumentosSinClasificar => Consultas.DocumentosSinClasificar,
        PendientesCategorias.PrediosSinPropietario => Consultas.PrediosSinPropietario,
        _ => throw new ArgumentOutOfRangeException(nameof(categoria),
            "La categoría de pendientes no es válida.")
    };

    private sealed record Consulta(string Count, string Pagina);

    private static class Consultas
    {
        public static readonly Consulta PrediosSinDocumentos = new(
            """
            SELECT count(*)::int
            FROM "Predio" p
            WHERE NOT EXISTS (
                SELECT 1
                FROM "Documentos" d
                WHERE d."PredioId" = p."Id"
                  AND d."Modulo" = @predial
                  AND d."IsActive" = true
                  AND d."EliminadoEn" IS NULL
            )
            """,
            """
            SELECT p."Codigo" AS Clave,
                   p."Codigo" AS Referencia,
                   COALESCE(p."Direccion", 'Sin dirección') AS Descripcion,
                   'Propietario: ' || COALESCE(pr."Nombre", 'no registrado') AS Detalle
            FROM "Predio" p
            LEFT JOIN "Propietarios" pr ON pr."Id" = p."PropietarioId"
            WHERE NOT EXISTS (
                SELECT 1
                FROM "Documentos" d
                WHERE d."PredioId" = p."Id"
                  AND d."Modulo" = @predial
                  AND d."IsActive" = true
                  AND d."EliminadoEn" IS NULL
            )
            ORDER BY p."Codigo"
            """);

        public static readonly Consulta ContribuyentesSinDocumentos = new(
            """
            SELECT count(*)::int
            FROM "Contribuyentes" c
            WHERE c."IsActive" = true
              AND NOT EXISTS (
                  SELECT 1
                  FROM "Documentos" d
                  WHERE d."ContribuyenteId" = c."Id"
                    AND d."Modulo" = @ica
                    AND d."IsActive" = true
                    AND d."EliminadoEn" IS NULL
              )
            """,
            """
            SELECT pr."Documento" AS Clave,
                   COALESCE(pr."Documento", c."MatriculaMercantil", c."Id"::text) AS Referencia,
                   COALESCE(c."NombreComercial", 'Sin nombre comercial') AS Descripcion,
                   'Matrícula: ' || COALESCE(c."MatriculaMercantil", 'no registrada')
                       || ' · Propietario: ' || COALESCE(pr."Nombre", 'no registrado') AS Detalle
            FROM "Contribuyentes" c
            LEFT JOIN "Propietarios" pr ON pr."Id" = c."PropietarioId"
            WHERE c."IsActive" = true
              AND NOT EXISTS (
                  SELECT 1
                  FROM "Documentos" d
                  WHERE d."ContribuyenteId" = c."Id"
                    AND d."Modulo" = @ica
                    AND d."IsActive" = true
                    AND d."EliminadoEn" IS NULL
              )
            ORDER BY c."Id"
            """);

        public static readonly Consulta DocumentosSinClasificar = new(
            """
            SELECT count(*)::int
            FROM "Documentos" d
            JOIN "TiposDocumento" t ON t."Id" = d."TipoDocumentoId"
            WHERE d."IsActive" = true
              AND d."EliminadoEn" IS NULL
              AND d."Modulo" = @predial
              AND t."Nombre" ILIKE '%clasificar%'
            """,
            """
            SELECT COALESCE(p."Codigo", d."CodigoPredial") AS Clave,
                   COALESCE(p."Codigo", d."CodigoPredial", 'Sin expediente') AS Referencia,
                   d."Nombre" AS Descripcion,
                   'Archivo: ' || COALESCE(d."NombreArchivo", d."Ruta", 'no registrado') AS Detalle
            FROM "Documentos" d
            JOIN "TiposDocumento" t ON t."Id" = d."TipoDocumentoId"
            LEFT JOIN "Predio" p ON p."Id" = d."PredioId"
            WHERE d."IsActive" = true
              AND d."EliminadoEn" IS NULL
              AND d."Modulo" = @predial
              AND t."Nombre" ILIKE '%clasificar%'
            ORDER BY d."Id" DESC
            """);

        public static readonly Consulta PrediosSinPropietario = new(
            """
            SELECT count(*)::int
            FROM "Predio" p
            LEFT JOIN "Propietarios" pr ON pr."Id" = p."PropietarioId"
            WHERE pr."Id" IS NULL
            """,
            """
            SELECT p."Codigo" AS Clave,
                   p."Codigo" AS Referencia,
                   COALESCE(p."Direccion", 'Sin dirección') AS Descripcion,
                   'Propietario no registrado' AS Detalle
            FROM "Predio" p
            LEFT JOIN "Propietarios" pr ON pr."Id" = p."PropietarioId"
            WHERE pr."Id" IS NULL
            ORDER BY p."Codigo"
            """);
    }
}
