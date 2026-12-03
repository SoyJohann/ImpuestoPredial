using Coactivos_Predial.Shared.Models;
using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Services.SAuditoria;
using Coactivos_Predial.Shared.Services.SDatabase;
using Coactivos_Predial.Shared.Services.UserAccesor;
using Dapper;
using Npgsql;

namespace Coactivos_Predial.Shared.Services.SImportacionIca;

/// <summary>
/// Importa el reporte municipal de industria y comercio. El análisis nunca escribe;
/// la confirmación usa una única transacción y es idempotente por agrupación y tercero.
/// </summary>
public sealed class ImportacionIcaService(
    ITenantConnectionFactory connFactory,
    IUserContextService userContext,
    IAuditoriaService auditoria,
    ILogger<ImportacionIcaService> logger) : IImportacionIcaService
{
    private const string NombreCedulaExtranjeria = "CEDULA DE EXTRANJERIA";

    public Task<Result<PreviewImportacionIca>> AnalizarAsync(
        byte[] archivo,
        string nombreArchivo,
        CancellationToken cancellationToken = default) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            await ExigirRolAsync(cancellationToken);

            await using var conexion = await connFactory.CreateOpenAsync();
            var tipos = await CargarTiposAsync(conexion, cancellationToken);
            var propietarios = await CargarPropietariosAsync(conexion, cancellationToken);
            var contribuyentes = await CargarContribuyentesAsync(conexion, cancellationToken);

            var analizador = new ImportacionIcaAnalizador();
            var resultado = analizador.Analizar(
                archivo,
                nombreArchivo,
                propietarios,
                contribuyentes,
                tipos.CedulaExtranjeria);

            if (resultado.IsFailure)
            {
                throw new ArgumentException(resultado.Error);
            }

            return resultado.Value!;
        }, "No fue posible analizar el archivo de importación.");

    public Task<Result<ResultadoImportacionIca>> ConfirmarAsync(
        byte[] archivo,
        string nombreArchivo,
        IReadOnlyCollection<int> filasConfirmadas,
        CancellationToken cancellationToken = default) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            var usuarioId = await ExigirRolAsync(cancellationToken);

            await using var conexion = await connFactory.CreateOpenAsync();
            var tipos = await CargarTiposAsync(conexion, cancellationToken);
            var propietarios = await CargarPropietariosAsync(conexion, cancellationToken);
            var contribuyentes = await CargarContribuyentesAsync(conexion, cancellationToken);

            var analizador = new ImportacionIcaAnalizador();
            var analisis = analizador.Analizar(
                archivo,
                nombreArchivo,
                propietarios,
                contribuyentes,
                tipos.CedulaExtranjeria);

            if (analisis.IsFailure)
            {
                throw new ArgumentException(analisis.Error);
            }

            var preview = analisis.Value!;
            var confirmadas = filasConfirmadas.ToHashSet();
            var seleccionadas = preview.Filas
                .Where(fila => EsAplicable(fila, confirmadas))
                .ToList();

            if (seleccionadas.Count == 0)
            {
                throw new InvalidOperationException("No hay filas válidas para importar.");
            }

            await using var transaccion = await conexion.BeginTransactionAsync(cancellationToken);

            var creados = 0;
            var actualizados = 0;
            var sinCambios = 0;
            var propietariosNuevos = 0;
            var propietariosReutilizados = 0;

            foreach (var fila in seleccionadas)
            {
                var propietarioId = fila.PropietarioId;

                if (propietarioId is null)
                {
                    propietarioId = await InsertarPropietarioAsync(
                        conexion, transaccion, fila, usuarioId, cancellationToken);
                    propietariosNuevos++;
                }
                else
                {
                    await CompletarPropietarioAsync(
                        conexion, transaccion, propietarioId.Value, fila, cancellationToken);
                    propietariosReutilizados++;
                }

                if (fila.EsActualizacion)
                {
                    if (fila.SinCambios)
                    {
                        sinCambios++;
                        continue;
                    }

                    await ActualizarContribuyenteAsync(
                        conexion, transaccion, propietarioId.Value, fila, usuarioId, cancellationToken);
                    actualizados++;
                }
                else
                {
                    await InsertarContribuyenteAsync(
                        conexion, transaccion, propietarioId.Value, fila, usuarioId, cancellationToken);
                    creados++;
                }
            }

            await transaccion.CommitAsync(cancellationToken);

            var resultado = new ResultadoImportacionIca(
                seleccionadas.Count,
                preview.Filas.Count - seleccionadas.Count,
                propietariosNuevos,
                propietariosReutilizados,
                creados,
                actualizados,
                sinCambios,
                preview.HashSha256);

            logger.LogInformation(
                "Importación ICA confirmada: archivo {Hash}, filas {Filas}, propietarios nuevos {PropietariosNuevos}, contribuyentes nuevos {Creados}, actualizados {Actualizados}, sin cambios {SinCambios}.",
                preview.HashSha256[..12],
                seleccionadas.Count,
                propietariosNuevos,
                creados,
                actualizados,
                sinCambios);

            await auditoria.RegistrarAsync(
                "Importar",
                "Contribuyente",
                null,
                $"Archivo {preview.HashSha256[..12]}: {seleccionadas.Count} filas, {propietariosNuevos} propietarios nuevos, {creados} contribuyentes nuevos, {actualizados} actualizados.",
                cancellationToken);

            return resultado;
        }, "No fue posible confirmar la importación.");

    private static bool EsAplicable(FilaImportacionIcaDto fila, HashSet<int> confirmadas) =>
        fila.Grupo switch
        {
            GrupoFilaIca.Automatica => !fila.RequiereConfirmacion || confirmadas.Contains(fila.NumeroFila),
            GrupoFilaIca.Nueva => true,
            GrupoFilaIca.Revision => confirmadas.Contains(fila.NumeroFila) && fila.PropietarioId is not null,
            _ => false
        };

    private async Task<int> ExigirRolAsync(CancellationToken cancellationToken)
    {
        var usuarioId = await userContext.GetUserIdAsync();
        if (usuarioId <= 0)
        {
            throw new UnauthorizedAccessException("No se pudo identificar al usuario autenticado.");
        }

        if (!await userContext.IsInRoleAsync("2"))
        {
            throw new UnauthorizedAccessException("No tiene permisos para importar contribuyentes.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        return usuarioId;
    }

    private static async Task<TiposImportacionIca> CargarTiposAsync(
        NpgsqlConnection conexion,
        CancellationToken cancellationToken)
    {
        var cedulaExtranjeria = await conexion.ExecuteScalarAsync<int?>(
            new CommandDefinition(
                """
                SELECT "Id"
                FROM "TiposIdentificacion"
                WHERE upper("Nombre") = @nombre
                LIMIT 1
                """,
                new { nombre = NombreCedulaExtranjeria },
                cancellationToken: cancellationToken));

        if (cedulaExtranjeria is null or <= 0)
        {
            throw new InvalidOperationException(
                "No existe el tipo de identificación CEDULA DE EXTRANJERIA.");
        }

        return new TiposImportacionIca(cedulaExtranjeria.Value);
    }

    private static async Task<IReadOnlyList<PropietarioIca>> CargarPropietariosAsync(
        NpgsqlConnection conexion,
        CancellationToken cancellationToken)
    {
        var filas = await conexion.QueryAsync<PropietarioDb>(
            new CommandDefinition(
                """
                SELECT "Id" AS Id,
                       "TipoId" AS TipoId,
                       "Documento" AS Documento,
                       "Nombre" AS Nombre,
                       "Telefono" AS Telefono,
                       "Correo" AS Correo,
                       "TipoPersona" AS TipoPersona
                FROM "Propietarios"
                """,
                cancellationToken: cancellationToken));

        return filas
            .Select(fila => new PropietarioIca(
                fila.Id,
                fila.TipoId,
                fila.Documento,
                fila.Nombre,
                fila.Telefono,
                fila.Correo,
                (TipoPersona?)fila.TipoPersona))
            .ToList();
    }

    private static async Task<IReadOnlyList<ContribuyenteIca>> CargarContribuyentesAsync(
        NpgsqlConnection conexion,
        CancellationToken cancellationToken)
    {
        var filas = await conexion.QueryAsync<ContribuyenteDb>(
            new CommandDefinition(
                """
                SELECT "Id" AS Id,
                       "PropietarioId" AS PropietarioId,
                       "CodigoAgrupacion" AS CodigoAgrupacion,
                       "CodigoTercero" AS CodigoTercero,
                       "NombreComercial" AS NombreComercial,
                       "DigitoLegacy" AS DigitoLegacy,
                       "Rit" AS Rit,
                       "Direccion" AS Direccion,
                       "Regimen" AS Regimen,
                       "TipoActividad" AS TipoActividad,
                       "EsConsorcio" AS EsConsorcio,
                       "EsPatrimonioAutonomo" AS EsPatrimonioAutonomo,
                       "Departamento" AS Departamento,
                       "Municipio" AS Municipio,
                       "FechaInscripcion" AS FechaInscripcion,
                       "FechaInicioActividad" AS FechaInicioActividad,
                       "Estado" AS Estado,
                       "IsActive" AS IsActive
                FROM "Contribuyentes"
                """,
                cancellationToken: cancellationToken));

        return filas
            .Select(fila => new ContribuyenteIca(
                fila.Id,
                fila.PropietarioId,
                fila.CodigoAgrupacion,
                fila.CodigoTercero,
                fila.NombreComercial,
                fila.DigitoLegacy,
                fila.Rit,
                fila.Direccion,
                (RegimenContribuyente?)fila.Regimen,
                (TipoActividad)fila.TipoActividad,
                fila.EsConsorcio,
                fila.EsPatrimonioAutonomo,
                fila.Departamento,
                fila.Municipio,
                fila.FechaInscripcion?.ToDateTime(TimeOnly.MinValue),
                fila.FechaInicioActividad?.ToDateTime(TimeOnly.MinValue),
                (EstadoContribuyente)fila.Estado,
                fila.IsActive))
            .ToList();
    }

    private static Task<int> InsertarPropietarioAsync(
        NpgsqlConnection conexion,
        NpgsqlTransaction transaccion,
        FilaImportacionIcaDto fila,
        int usuarioId,
        CancellationToken cancellationToken) =>
        conexion.ExecuteScalarAsync<int>(
            new CommandDefinition(
                """
                INSERT INTO "Propietarios"
                    ("Documento", "TipoId", "Nombre", "TipoPersona", "Telefono", "Correo")
                VALUES
                    (@documento, @tipoId, @nombre, @tipoPersona, @telefono, @correo)
                RETURNING "Id"
                """,
                new
                {
                    documento = fila.PropietarioDocumento ?? fila.Documento,
                    tipoId = fila.TipoId,
                    nombre = fila.PropietarioNombre ?? fila.Nombre,
                    tipoPersona = (int?)fila.TipoPersona,
                    telefono = fila.Telefono,
                    correo = fila.Correo
                },
                transaccion,
                cancellationToken: cancellationToken));

    private static Task CompletarPropietarioAsync(
        NpgsqlConnection conexion,
        NpgsqlTransaction transaccion,
        int propietarioId,
        FilaImportacionIcaDto fila,
        CancellationToken cancellationToken) =>
        conexion.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE "Propietarios"
                SET "Telefono" = COALESCE("Telefono", @telefono),
                    "Correo" = COALESCE("Correo", @correo),
                    "TipoPersona" = COALESCE("TipoPersona", @tipoPersona)
                WHERE "Id" = @id
                """,
                new
                {
                    id = propietarioId,
                    telefono = fila.Telefono,
                    correo = fila.Correo,
                    tipoPersona = (int?)fila.TipoPersona
                },
                transaccion,
                cancellationToken: cancellationToken));

    private static Task<int> InsertarContribuyenteAsync(
        NpgsqlConnection conexion,
        NpgsqlTransaction transaccion,
        int propietarioId,
        FilaImportacionIcaDto fila,
        int usuarioId,
        CancellationToken cancellationToken) =>
        conexion.ExecuteScalarAsync<int>(
            new CommandDefinition(
                """
                INSERT INTO "Contribuyentes"
                    ("PropietarioId", "CodigoAgrupacion", "CodigoTercero", "NombreComercial",
                     "DigitoLegacy", "Rit", "Direccion", "Regimen", "TipoActividad",
                     "EsConsorcio", "EsPatrimonioAutonomo", "Departamento", "Municipio",
                     "FechaInscripcion", "FechaInicioActividad", "Estado", "IsActive",
                     "CreatedBy", "CreatedAt")
                VALUES
                    (@propietarioId, @agrupacion, @tercero, @nombreComercial,
                     @digito, @rit, @direccion, @regimen, @tipoActividad,
                     @consorcio, @patrimonio, @departamento, @municipio,
                     @fechaInscripcion, @fechaInicio, @estado, @isActive,
                     @usuario, now())
                RETURNING "Id"
                """,
                ParametrosContribuyente(propietarioId, fila, usuarioId),
                transaccion,
                cancellationToken: cancellationToken));

    private static Task ActualizarContribuyenteAsync(
        NpgsqlConnection conexion,
        NpgsqlTransaction transaccion,
        int propietarioId,
        FilaImportacionIcaDto fila,
        int usuarioId,
        CancellationToken cancellationToken) =>
        conexion.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE "Contribuyentes"
                SET "PropietarioId" = @propietarioId,
                    "CodigoAgrupacion" = @agrupacion,
                    "CodigoTercero" = @tercero,
                    "NombreComercial" = @nombreComercial,
                    "DigitoLegacy" = @digito,
                    "Rit" = @rit,
                    "Direccion" = @direccion,
                    "Regimen" = @regimen,
                    "TipoActividad" = @tipoActividad,
                    "EsConsorcio" = @consorcio,
                    "EsPatrimonioAutonomo" = @patrimonio,
                    "Departamento" = @departamento,
                    "Municipio" = @municipio,
                    "FechaInscripcion" = @fechaInscripcion,
                    "FechaInicioActividad" = @fechaInicio,
                    "Estado" = @estado,
                    "IsActive" = @isActive,
                    "UpdatedBy" = @usuario,
                    "UpdatedAt" = now()
                WHERE "Id" = (
                    SELECT "Id"
                    FROM "Contribuyentes"
                    WHERE "CodigoAgrupacion" = @agrupacion
                      AND "CodigoTercero" = @tercero
                    LIMIT 1
                )
                """,
                ParametrosContribuyente(propietarioId, fila, usuarioId),
                transaccion,
                cancellationToken: cancellationToken));

    private static DynamicParameters ParametrosContribuyente(
        int propietarioId,
        FilaImportacionIcaDto fila,
        int usuarioId)
    {
        var parametros = new DynamicParameters();
        parametros.Add("propietarioId", propietarioId);
        parametros.Add("agrupacion", fila.CodigoAgrupacion);
        parametros.Add("tercero", fila.CodigoTercero);
        parametros.Add("nombreComercial", fila.NombreComercial);
        parametros.Add("digito", fila.DigitoLegacy);
        parametros.Add("rit", fila.Rit);
        parametros.Add("direccion", fila.Direccion);
        parametros.Add("regimen", (int?)fila.Regimen);
        parametros.Add("tipoActividad", (int)fila.TipoActividad);
        parametros.Add("consorcio", fila.EsConsorcio);
        parametros.Add("patrimonio", fila.EsPatrimonioAutonomo);
        parametros.Add("departamento", fila.Departamento);
        parametros.Add("municipio", fila.Municipio);
        parametros.Add("fechaInscripcion", fila.FechaInscripcion);
        parametros.Add("fechaInicio", fila.FechaInicioActividad);
        parametros.Add("estado", (int)fila.Estado);
        parametros.Add("isActive", fila.IsActive);
        parametros.Add("usuario", usuarioId);
        return parametros;
    }

    private sealed record TiposImportacionIca(int CedulaExtranjeria);

    private sealed class PropietarioDb
    {
        public int Id { get; set; }
        public int TipoId { get; set; }
        public string Documento { get; set; } = string.Empty;
        public string Nombre { get; set; } = string.Empty;
        public string? Telefono { get; set; }
        public string? Correo { get; set; }
        public int? TipoPersona { get; set; }
    }

    private sealed class ContribuyenteDb
    {
        public int Id { get; set; }
        public int PropietarioId { get; set; }
        public string? CodigoAgrupacion { get; set; }
        public string? CodigoTercero { get; set; }
        public string? NombreComercial { get; set; }
        public string? DigitoLegacy { get; set; }
        public string? Rit { get; set; }
        public string? Direccion { get; set; }
        public int? Regimen { get; set; }
        public int TipoActividad { get; set; }
        public bool? EsConsorcio { get; set; }
        public bool? EsPatrimonioAutonomo { get; set; }
        public string? Departamento { get; set; }
        public string? Municipio { get; set; }
        public DateOnly? FechaInscripcion { get; set; }
        public DateOnly? FechaInicioActividad { get; set; }
        public int Estado { get; set; }
        public bool IsActive { get; set; }
    }
}
