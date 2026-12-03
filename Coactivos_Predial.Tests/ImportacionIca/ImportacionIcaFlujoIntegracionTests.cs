using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Services.SAuditoria;
using Coactivos_Predial.Shared.Services.SDatabase;
using Coactivos_Predial.Shared.Services.SImportacionIca;
using Coactivos_Predial.Shared.Services.UserAccesor;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Coactivos_Predial.Tests.ImportacionIca;

/// <summary>
/// Prueba de extremo a extremo contra PostgreSQL: corrige una fila rechazada,
/// confirma la importación y reimporta el archivo sin duplicar.
/// Se ejecuta solo cuando ICA_TEST_CONNECTION apunta a una base de pruebas.
/// </summary>
public sealed class ImportacionIcaFlujoIntegracionTests(ITestOutputHelper salida)
{
    private const string VariableEntorno = "ICA_TEST_CONNECTION";

    [Fact]
    [Trait("Category", "Integracion")]
    public async Task EditarUnaRechazadaPermiteConfirmarlaYReimportarlaSinDuplicar()
    {
        var cadena = Environment.GetEnvironmentVariable(VariableEntorno);
        if (string.IsNullOrWhiteSpace(cadena))
        {
            salida.WriteLine($"Omitida: defina {VariableEntorno} para ejecutar la prueba de integración.");
            return;
        }

        var constructorCadena = new NpgsqlConnectionStringBuilder(cadena);
        var baseDatos = constructorCadena.Database ?? string.Empty;
        if (!baseDatos.Contains("test", StringComparison.OrdinalIgnoreCase)
            && !baseDatos.Contains("probe", StringComparison.OrdinalIgnoreCase))
        {
            salida.WriteLine($"Omitida: la base {baseDatos} no parece ser de pruebas.");
            return;
        }

        var sufijo = Random.Shared.Next(10_000, 100_000).ToString();
        var terceroRechazada = $"9{sufijo}";
        var terceroNueva = $"8{sufijo}";
        var documentoRechazada = $"99{sufijo}1";
        var documentoNueva = $"99{sufijo}2";

        await using var conexion = new NpgsqlConnection(cadena);

        var yaExiste = await conexion.ExecuteScalarAsync<int>(
            """
            SELECT count(*)
            FROM "Propietarios"
            WHERE "Documento" IN (@documentoRechazada, @documentoNueva)
            """,
            new { documentoRechazada, documentoNueva });

        if (yaExiste > 0)
        {
            salida.WriteLine("Omitida: los documentos de prueba ya existen en la base.");
            return;
        }

        var servicio = new ImportacionIcaService(
            new Fabrica(cadena),
            new UsuarioFalso(),
            new AuditoriaFalsa(),
            NullLogger<ImportacionIcaService>.Instance);

        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila(terceroRechazada, documentoRechazada, null))
            .Agregar(Fila(terceroNueva, documentoNueva, "TERCERO NUEVO"))
            .Construir();

        try
        {
            var inicial = await servicio.AnalizarAsync(archivo, "flujo.xlsx");
            Assert.True(inicial.IsSuccess, inicial.Error);
            var preview = inicial.Value!;
            Assert.Equal(1, preview.Resumen.Rechazadas);
            Assert.Equal(1, preview.Resumen.Nuevas);

            var rechazada = Assert.Single(preview.Rechazadas);
            var corregido = EditorXlsxIca.CorregirFila(archivo, rechazada.NumeroFila,
                new Dictionary<string, string?> { ["Contribuyente"] = "TERCERO CORREGIDO" });

            var reanalisis = await servicio.AnalizarAsync(corregido, "flujo.xlsx");
            Assert.True(reanalisis.IsSuccess, reanalisis.Error);
            Assert.Equal(0, reanalisis.Value!.Resumen.Rechazadas);
            Assert.Equal(2, reanalisis.Value.Resumen.Nuevas);

            var confirmacion = await servicio.ConfirmarAsync(
                corregido,
                "flujo.xlsx",
                preview.Filas.Select(fila => fila.NumeroFila).ToList());
            Assert.True(confirmacion.IsSuccess, confirmacion.Error);
            Assert.Equal(2, confirmacion.Value!.FilasImportadas);
            Assert.Equal(2, confirmacion.Value.PropietariosCreados);
            Assert.Equal(2, confirmacion.Value.ContribuyentesCreados);

            var reimportacion = await servicio.AnalizarAsync(corregido, "flujo.xlsx");
            Assert.True(reimportacion.IsSuccess, reimportacion.Error);
            var final = reimportacion.Value!;
            Assert.Equal(0, final.Resumen.Nuevas);
            Assert.Equal(0, final.Resumen.ContribuyentesNuevos);
            Assert.Equal(0, final.Resumen.ContribuyentesActualizados);
            Assert.Equal(2, final.Resumen.SinCambios);
            Assert.All(final.Filas, fila => Assert.Equal(GrupoFilaIca.Automatica, fila.Grupo));

            var enBase = await conexion.ExecuteScalarAsync<int>(
                """SELECT count(*) FROM "Contribuyentes" WHERE "CodigoTercero" IN (@terceroRechazada, @terceroNueva)""",
                new { terceroRechazada, terceroNueva });
            Assert.Equal(2, enBase);

            salida.WriteLine($"Flujo verificado: {confirmacion.Value}");
        }
        finally
        {
            await conexion.ExecuteAsync(
                """
                DELETE FROM "Contribuyentes" WHERE "CodigoTercero" IN (@terceroRechazada, @terceroNueva);
                DELETE FROM "Propietarios" WHERE "Documento" IN (@documentoRechazada, @documentoNueva);
                """,
                new { terceroRechazada, terceroNueva, documentoRechazada, documentoNueva });
        }
    }

    private static string?[] Fila(string tercero, string documento, string? nombre) =>
    [
        "001", tercero, "CC", documento, null, nombre, "NATURAL", "NO RESPONSABLE DE IVA",
        "CALLE 1 2 3", "RIT-1", "contacto@ejemplo.com", "3001234567", "SANTANDER",
        "CIMITARRA", "01/01/2020", "01/01/2020", "NO", "NO", "ACTIVO", "COMERCIAL"
    ];

    private sealed class Fabrica(string cadena) : ITenantConnectionFactory
    {
        public string ConnectionString => cadena;

        public async Task<NpgsqlConnection> CreateOpenAsync()
        {
            var conexion = new NpgsqlConnection(cadena);
            await conexion.OpenAsync();
            return conexion;
        }
    }

    private sealed class UsuarioFalso : IUserContextService
    {
        public string? GetUserMunicipio() => "Cimitarra";

        public Task<int> GetUserIdAsync() => Task.FromResult(1);

        public Task<string?> GetUserNameAsync() => Task.FromResult<string?>("prueba");

        public Task<bool> IsInRoleAsync(string role) => Task.FromResult(role == "2");
    }

    private sealed class AuditoriaFalsa : IAuditoriaService
    {
        public Task RegistrarAsync(
            string accion,
            string entidad,
            object? entidadId = null,
            string? detalle = null,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<Result<AuditoriaPaginaDto>> ConsultarAsync(
            AuditoriaFiltro filtro,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<AuditoriaPaginaDto>.Ok(
                new AuditoriaPaginaDto([], 0, filtro.Pagina, filtro.Tamano)));
    }
}
