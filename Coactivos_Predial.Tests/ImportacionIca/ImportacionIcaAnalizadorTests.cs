using Coactivos_Predial.Shared.Models;
using Coactivos_Predial.Shared.Services.SImportacionIca;
using Xunit;

namespace Coactivos_Predial.Tests.ImportacionIca;

public sealed class ImportacionIcaAnalizadorTests
{
    private const int TipoCedulaExtranjeria = 6;
    private static readonly DateTime Hoy = new(2026, 12, 2);

    private static readonly PropietarioIca[] Propietarios =
    [
        new(1, 1, "12345678", "ANA MARIA GOMEZ", null, null, TipoPersona.Natural),
        new(2, 1, "63253083", "DEISY BETANCUR", null, null, TipoPersona.Natural),
        new(3, 4, "800215807", "INVIAS", null, null, TipoPersona.Juridica),
        new(4, 4, "9009056198", "INVERSIONES JARALZA", null, null, TipoPersona.Juridica),
        new(5, 1, "65745149", "ANA MARIA GOMEZ", null, null, TipoPersona.Natural),
        new(6, 1, "1", "OTRO TERCERO", null, null, TipoPersona.Natural),
        new(7, 1, "11111111", "LUIS PEREZ", null, null, TipoPersona.Natural),
        new(8, 0, "555555", "PEDRO HEREDADO", null, null, null)
    ];

    [Fact]
    public void ClasificaCadaFilaEnUnSoloGrupoYLosGruposSumanElTotal()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("1", "CC", "63253083", "JOSE PEREZ"))
            .Agregar(Fila("2", "CC", "12345678", "ANA MARIA GOMEZ"))
            .Agregar(Fila("3", "CC", "99999999", "NUEVO TERCERO"))
            .Agregar(Fila("4", "NIT", "00900905619", null))
            .Agregar(Fila("5", "CC", "12345", null))
            .Agregar(Fila("6", "CC", "12345678", "OTRO NOMBRE"))
            .Agregar(Fila("7", "NIT", "65745149", "ANA MARIA GOMEZ"))
            .Agregar(Fila("8", "NIT", "1", null))
            .Agregar(Fila("9", "NIT", "800215807", "INVIAS"))
            .Agregar(Fila("10", "CE", "123456", "CARLOS RUIZ"))
            .Agregar(Fila("2", "CC", "77777777", "ANA MARIA GOMEZ"))
            .Agregar(Fila("11", "CC", "11111111", "LUIS PEREZ",
                fechaInscripcion: "31/12/2088", email: "correo-malo", telefono: "XXXX"))
            .Construir();

        var preview = Analizar(archivo);

        Assert.True(preview.Resumen.Cuadra);
        Assert.Equal(12, preview.Resumen.TotalFilas);
        Assert.Equal(preview.Filas.Count, preview.Resumen.TotalFilas);
        Assert.Equal(4, preview.Resumen.Automaticas);
        Assert.Equal(2, preview.Resumen.Revision);
        Assert.Equal(2, preview.Resumen.Nuevas);
        Assert.Equal(4, preview.Resumen.Rechazadas);
        Assert.Equal(
            preview.Resumen.TotalFilas,
            preview.Resumen.Automaticas + preview.Resumen.Revision
            + preview.Resumen.Nuevas + preview.Resumen.Rechazadas);
        Assert.All(preview.Filas, fila => Assert.True(Enum.IsDefined(fila.Grupo)));
    }

    [Fact]
    public void FilaSetecientosOchentaYDosRequiereConfirmacionExplicita()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("1", "CC", "63253083", "JOSE PEREZ"))
            .Construir();

        var fila = Assert.Single(Analizar(archivo).Filas);

        Assert.Equal(GrupoFilaIca.Automatica, fila.Grupo);
        Assert.True(fila.RequiereConfirmacion);
        Assert.True(fila.DiscrepanciaNombre);
        Assert.Equal(2, fila.PropietarioId);
    }

    [Fact]
    public void FilaSinNombreUsaElNombreDelPropietarioEnElContribuyente()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("1", "CC", "63253083", null))
            .Construir();

        var fila = Assert.Single(Analizar(archivo).Filas);

        Assert.Equal(GrupoFilaIca.Automatica, fila.Grupo);
        Assert.Null(fila.Nombre);
        Assert.Equal("DEISY BETANCUR", fila.NombreComercial);
    }

    [Fact]
    public void FilaSinNombreConCandidatoPorDigitoQuedaEnRevisionYNoSeRechaza()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("4", "NIT", "00900905619", null))
            .Construir();

        var fila = Assert.Single(Analizar(archivo).Filas);

        Assert.Equal(GrupoFilaIca.Revision, fila.Grupo);
        Assert.True(fila.RequiereConfirmacion);
        Assert.Equal(4, fila.PropietarioId);
        Assert.Equal("9009056198", fila.PropietarioDocumento);
        Assert.Null(fila.Nombre);
    }

    [Fact]
    public void NitUnoNoSeCruzaConCedulaUno()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("1", "NIT", "1", null))
            .Construir();

        var fila = Assert.Single(Analizar(archivo).Filas);

        Assert.NotEqual(GrupoFilaIca.Automatica, fila.Grupo);
        Assert.NotEqual(GrupoFilaIca.Revision, fila.Grupo);
        Assert.Null(fila.PropietarioId);
    }

    [Fact]
    public void FechaFueraDeRangoEsAdvertenciaYNuloSinRechazarLaFila()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("1", "CC", "11111111", "LUIS PEREZ",
                fechaInscripcion: "31/12/2088", email: "correo-malo", telefono: "XXXX"))
            .Construir();

        var fila = Assert.Single(Analizar(archivo).Filas);

        Assert.Equal(GrupoFilaIca.Automatica, fila.Grupo);
        Assert.Null(fila.FechaInscripcion);
        Assert.Contains(fila.Advertencias, advertencia => advertencia.Codigo == CodigoAdvertenciaIca.FechaFutura);
        Assert.Contains(fila.Advertencias, advertencia => advertencia.Codigo == CodigoAdvertenciaIca.CorreoInvalido);
        Assert.Contains(fila.Advertencias, advertencia => advertencia.Codigo == CodigoAdvertenciaIca.TelefonoInvalido);
    }

    [Fact]
    public void InterpretaElSerialDeExcelComoFecha()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("1", "CC", "11111111", "LUIS PEREZ", fechaInscripcion: "#serial:39448"))
            .Construir();

        var fila = Assert.Single(Analizar(archivo).Filas);

        Assert.Equal(new DateTime(2008, 1, 1), fila.FechaInscripcion);
    }

    [Fact]
    public void TipoHeredadoCeroSoloCruzaSiElNombreCoincide()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("1", "CC", "555555", "PEDRO HEREDADO"))
            .Construir();

        var coincidente = Assert.Single(Analizar(archivo).Filas);

        Assert.Equal(GrupoFilaIca.Automatica, coincidente.Grupo);
        Assert.Contains(
            coincidente.Advertencias,
            advertencia => advertencia.Codigo == CodigoAdvertenciaIca.TipoHeredado);

        var distinto = new XlsxIcaBuilder()
            .Agregar(Fila("2", "CC", "555555", "OTRA PERSONA"))
            .Construir();

        var sinCruce = Assert.Single(Analizar(distinto).Filas);
        Assert.NotEqual(GrupoFilaIca.Automatica, sinCruce.Grupo);
        Assert.Null(sinCruce.PropietarioId);
    }

    [Fact]
    public void ReimportarElMismoArchivoQuedaSinCambios()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("1", "CC", "88888888", "NUEVA EMPRESA"))
            .Construir();

        var primera = Assert.Single(Analizar(archivo, []).Filas);
        Assert.Equal(GrupoFilaIca.Nueva, primera.Grupo);

        var propietario = new PropietarioIca(
            900,
            1,
            "88888888",
            "NUEVA EMPRESA",
            null,
            null,
            TipoPersona.Natural);

        var contribuyente = new ContribuyenteIca(
            500,
            900,
            primera.CodigoAgrupacion,
            primera.CodigoTercero,
            primera.NombreComercial,
            primera.DigitoLegacy,
            primera.Rit,
            primera.Direccion,
            primera.Regimen,
            primera.TipoActividad,
            primera.EsConsorcio,
            primera.EsPatrimonioAutonomo,
            primera.Departamento,
            primera.Municipio,
            primera.FechaInscripcion,
            primera.FechaInicioActividad,
            primera.Estado,
            primera.IsActive);

        var segunda = Assert.Single(Analizar(archivo, [propietario], [contribuyente]).Filas);

        Assert.Equal(GrupoFilaIca.Automatica, segunda.Grupo);
        Assert.True(segunda.EsActualizacion);
        Assert.True(segunda.SinCambios);
        Assert.Empty(segunda.Cambios);
    }

    [Fact]
    public void ReimportarUnaRevisionPorDigitoConfirmadaNoLaRechaza()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("4", "NIT", "00900905619", null))
            .Construir();

        var primera = Assert.Single(Analizar(archivo).Filas);
        Assert.Equal(GrupoFilaIca.Revision, primera.Grupo);

        var propietario = Propietarios.Single(p => p.Id == 4);
        var segunda = Assert.Single(Analizar(
            archivo,
            [propietario],
            [ContribuyenteDesde(500, propietario.Id, primera)]).Filas);

        Assert.Equal(GrupoFilaIca.Automatica, segunda.Grupo);
        Assert.True(segunda.EsActualizacion);
        Assert.True(segunda.SinCambios);
    }

    [Fact]
    public void ReimportarUnaRevisionPorTipoDistintoConfirmadaNoLaRechaza()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("7", "NIT", "65745149", "ANA MARIA GOMEZ"))
            .Construir();

        var primera = Assert.Single(Analizar(archivo).Filas);
        Assert.Equal(GrupoFilaIca.Revision, primera.Grupo);

        var propietario = Propietarios.Single(p => p.Id == 5);
        var segunda = Assert.Single(Analizar(
            archivo,
            [propietario],
            [ContribuyenteDesde(501, propietario.Id, primera)]).Filas);

        Assert.Equal(GrupoFilaIca.Automatica, segunda.Grupo);
        Assert.True(segunda.EsActualizacion);
        Assert.True(segunda.SinCambios);
    }

    [Fact]
    public void ReimportarUnContribuyenteConTipoDeIdentificacionDistintoLoActualizaSinRechazarlo()
    {
        var propietario = Propietarios.Single(p => p.Id == 5);
        var existente = new ContribuyenteIca(
            502,
            propietario.Id,
            "001",
            "000007",
            "ANA MARIA GOMEZ",
            null,
            "RIT-1",
            "CALLE 1 2 3",
            RegimenContribuyente.NoResponsableIva,
            TipoActividad.Comercial,
            false,
            false,
            "SANTANDER",
            "CIMITARRA",
            new DateTime(2020, 1, 1),
            new DateTime(2020, 1, 1),
            EstadoContribuyente.Activo,
            true);

        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("7", "NIT", "65745149", null))
            .Construir();

        var fila = Assert.Single(Analizar(archivo, [propietario], [existente]).Filas);

        Assert.Equal(GrupoFilaIca.Automatica, fila.Grupo);
        Assert.True(fila.EsActualizacion);
        Assert.Contains(fila.Advertencias,
            advertencia => advertencia.Codigo == CodigoAdvertenciaIca.TipoIdentificacionDistinto);
    }

    [Fact]
    public void NormalizaDocumentoNombreYCatalogos()
    {
        Assert.Equal("63253083", NormalizadorIca.NormalizarDocumento(" 00063253083 "));
        Assert.Equal("9000595587", NormalizadorIca.NormalizarDocumento("900059558-7"));
        Assert.Equal("900059558", NormalizadorIca.DocumentoAntesDeGuion("900059558-7"));
        Assert.Equal("900059558", NormalizadorIca.DocumentoSinUltimoDigito("9000595587"));
        Assert.Equal("MUNOZ DE LA PENA", NormalizadorIca.Plegar("  MUÑOZ de la Peña "));
        Assert.True(NormalizadorIca.NombresCoinciden("MUÑOZ", "MUNOZ"));

        var (actividad, desconocida) = NormalizadorIca.InterpretarTipoActividad("Industrial, Comercial");
        Assert.Equal(TipoActividad.Industrial | TipoActividad.Comercial, actividad);
        Assert.False(desconocida);

        Assert.Equal(RegimenContribuyente.SimpleTributacion,
            NormalizadorIca.InterpretarRegimen("Régimen Simple de Tributación (RST)"));
        Assert.Equal(EstadoContribuyente.Inactivo, NormalizadorIca.InterpretarEstado("INACTIVO"));
        Assert.Equal(TipoPersona.Juridica, NormalizadorIca.InterpretarPersona("JURIDICA"));
        Assert.True(NormalizadorIca.InterpretarSiNo("SI"));
    }

    private static ContribuyenteIca ContribuyenteDesde(
        int id,
        int propietarioId,
        FilaImportacionIcaDto fila) =>
        new(
            id,
            propietarioId,
            fila.CodigoAgrupacion,
            fila.CodigoTercero,
            fila.NombreComercial,
            fila.DigitoLegacy,
            fila.Rit,
            fila.Direccion,
            fila.Regimen,
            fila.TipoActividad,
            fila.EsConsorcio,
            fila.EsPatrimonioAutonomo,
            fila.Departamento,
            fila.Municipio,
            fila.FechaInscripcion,
            fila.FechaInicioActividad,
            fila.Estado,
            fila.IsActive);

    private static PreviewImportacionIca Analizar(
        byte[] archivo,
        IReadOnlyList<PropietarioIca>? propietarios = null,
        IReadOnlyList<ContribuyenteIca>? contribuyentes = null)
    {
        var resultado = new ImportacionIcaAnalizador().Analizar(
            archivo,
            "reporte.xlsx",
            propietarios ?? Propietarios,
            contribuyentes ?? [],
            TipoCedulaExtranjeria,
            Hoy);

        Assert.True(resultado.IsSuccess, resultado.Error);
        return resultado.Value!;
    }

    private static string?[] Fila(
        string tercero,
        string tipo,
        string nit,
        string? nombre,
        string agrupacion = "001",
        string persona = "NATURAL",
        string regimen = "NO RESPONSABLE DE IVA",
        string direccion = "CALLE 1 2 3",
        string rit = "RIT-1",
        string email = "contacto@ejemplo.com",
        string telefono = "3001234567",
        string departamento = "SANTANDER",
        string municipio = "CIMITARRA",
        string fechaInscripcion = "01/01/2020",
        string fechaInicio = "01/01/2020",
        string consorcio = "NO",
        string patrimonio = "NO",
        string estado = "ACTIVO",
        string actividad = "COMERCIAL") =>
    [
        agrupacion, tercero, tipo, nit, null, nombre, persona, regimen, direccion, rit,
        email, telefono, departamento, municipio, fechaInscripcion, fechaInicio,
        consorcio, patrimonio, estado, actividad
    ];
}
