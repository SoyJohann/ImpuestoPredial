using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Services.Document.Enums;
using Coactivos_Predial.Shared.Services.SDatabase;
using Dapper;

namespace Coactivos_Predial.Shared.Services.SEstadisticas;

public sealed class EstadisticasService(ITenantConnectionFactory connFactory) : IEstadisticasService
{
    public Task<Result<ResumenDocumentosDto>> GetResumenDocumentosAsync() =>
        ResultExecution.ExecuteAsync(async () =>
        {
            await using var con = await connFactory.CreateOpenAsync();
            const string query = """
                SELECT count(*)::int AS Predial
                FROM "Documentos"
                WHERE "Modulo" = @predial
                  AND "IsActive" = true
                """;
            var predial = await con.QueryFirstAsync<int>(query, new { predial = Modulo.Predial });
            return new ResumenDocumentosDto(predial);
        }, "No fue posible contar los documentos de predial.");

    public Task<Result<PanelDto>> GetPanelAsync(CancellationToken cancellationToken = default) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            await using var con = await connFactory.CreateOpenAsync();

            const string documentosPorModuloSql = """
                SELECT "Modulo" AS Modulo, count(*)::int AS Cantidad
                FROM "Documentos"
                WHERE "IsActive" = true
                  AND "EliminadoEn" IS NULL
                GROUP BY "Modulo"
                """;

            const string documentosPorTipoSql = """
                SELECT t."Nombre" AS Etiqueta, count(*)::int AS Cantidad
                FROM "Documentos" d
                JOIN "TiposDocumento" t ON t."Id" = d."TipoDocumentoId"
                WHERE d."Modulo" = @modulo
                  AND d."IsActive" = true
                  AND d."EliminadoEn" IS NULL
                GROUP BY t."Id", t."Nombre", t."Orden"
                ORDER BY count(*) DESC, t."Orden"
                """;

            const string cargasMensualesSql = """
                SELECT date_trunc('month', "CreatedAt") AS Mes, count(*)::int AS Cantidad
                FROM "Documentos"
                WHERE "IsActive" = true
                  AND "CreatedAt" >= date_trunc('month', now()) - interval '5 months'
                GROUP BY 1
                ORDER BY 1
                """;

            const string prediosSql = """
                SELECT count(*)::int
                FROM "Predio"
                """;

            const string prediosSinDocumentosSql = """
                SELECT count(*)::int
                FROM "Predio" p
                WHERE NOT EXISTS (
                    SELECT 1
                    FROM "Documentos" d
                    WHERE d."PredioId" = p."Id"
                      AND d."Modulo" = @modulo
                      AND d."IsActive" = true
                      AND d."EliminadoEn" IS NULL
                )
                """;

            const string procesosSql = """
                SELECT "TipoProceso" AS Tipo, count(*)::int AS Cantidad
                FROM "Procesos"
                GROUP BY "TipoProceso"
                """;

            const string actividadSql = """
                SELECT "UsuarioNombre" AS Usuario,
                       "Accion",
                       "Entidad",
                       "Detalle",
                       "Fecha"
                FROM "EventosAuditoria"
                ORDER BY "Fecha" DESC, "Id" DESC
                LIMIT 8
                """;

            var porModulo = (await con.QueryAsync<ModuloRow>(
                new CommandDefinition(documentosPorModuloSql, cancellationToken: cancellationToken))).ToList();

            var porTipoPredial = (await con.QueryAsync<ConteoDocumentoDto>(
                new CommandDefinition(documentosPorTipoSql, new { modulo = (int)Modulo.Predial }, cancellationToken: cancellationToken))).ToList();

            var porTipoIca = (await con.QueryAsync<ConteoDocumentoDto>(
                new CommandDefinition(documentosPorTipoSql, new { modulo = (int)Modulo.IndustriaComercio }, cancellationToken: cancellationToken))).ToList();

            var cargas = (await con.QueryAsync<MesRow>(
                new CommandDefinition(cargasMensualesSql, cancellationToken: cancellationToken))).ToList();

            var predios = await con.ExecuteScalarAsync<int>(
                new CommandDefinition(prediosSql, cancellationToken: cancellationToken));

            var prediosSinDocumentos = await con.ExecuteScalarAsync<int>(
                new CommandDefinition(prediosSinDocumentosSql, new { modulo = (int)Modulo.Predial }, cancellationToken: cancellationToken));

            var procesos = (await con.QueryAsync<ProcesoRow>(
                new CommandDefinition(procesosSql, cancellationToken: cancellationToken))).ToList();

            var actividad = (await con.QueryAsync<ActividadRecienteDto>(
                new CommandDefinition(actividadSql, cancellationToken: cancellationToken))).ToList();

            var predial = porModulo.FirstOrDefault(x => x.Modulo == (int)Modulo.Predial)?.Cantidad ?? 0;
            var ica = porModulo.FirstOrDefault(x => x.Modulo == (int)Modulo.IndustriaComercio)?.Cantidad ?? 0;

            var persuasivos = procesos.FirstOrDefault(x => x.Tipo == (int)Coactivos_Predial.Shared.Models.TipoProceso.Persuasivo)?.Cantidad ?? 0;
            var coactivos = procesos.FirstOrDefault(x => x.Tipo == (int)Coactivos_Predial.Shared.Models.TipoProceso.Coactivo)?.Cantidad ?? 0;

            return new PanelDto(
                predial,
                ica,
                predial + ica,
                predios,
                prediosSinDocumentos,
                persuasivos,
                coactivos,
                porTipoPredial,
                porTipoIca,
                CompletarMeses(cargas),
                actividad);
        }, "No fue posible construir el panel de control.");

    /// <summary>Devuelve siempre seis meses consecutivos, incluidos los que no tuvieron cargas.</summary>
    private static List<CargaMensualDto> CompletarMeses(List<MesRow> cargas)
    {
        var hoy = DateTime.UtcNow;
        var inicio = new DateTime(hoy.Year, hoy.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-5);
        var porMes = cargas.ToDictionary(x => new DateTime(x.Mes.Year, x.Mes.Month, 1), x => x.Cantidad);

        return Enumerable.Range(0, 6)
            .Select(i =>
            {
                var mes = inicio.AddMonths(i);
                return new CargaMensualDto(mes, porMes.TryGetValue(mes, out var cantidad) ? cantidad : 0);
            })
            .ToList();
    }

    private sealed class ModuloRow
    {
        public int Modulo { get; set; }
        public int Cantidad { get; set; }
    }

    private sealed class MesRow
    {
        public DateTime Mes { get; set; }
        public int Cantidad { get; set; }
    }

    private sealed class ProcesoRow
    {
        public int Tipo { get; set; }
        public int Cantidad { get; set; }
    }
}
