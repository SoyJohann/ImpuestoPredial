using System.IO.Compression;
using Coactivos_Predial.Shared.Models;
using Coactivos_Predial.Shared.Services.SImportacionIca;
using Xunit;

namespace Coactivos_Predial.Tests.ImportacionIca;

public sealed class EditorXlsxIcaTests
{
    private const int TipoCedulaExtranjeria = 6;
    private static readonly DateTime Hoy = new(2026, 12, 3);

    private static readonly PropietarioIca[] Propietarios =
    [
        new(1, 1, "12345678", "ANA MARIA GOMEZ", null, null, TipoPersona.Natural),
        new(2, 4, "800215807", "INVIAS", null, null, TipoPersona.Juridica)
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CorregirElNombreConvierteUnaRechazadaEnNueva(bool textosCompartidos)
    {
        var constructor = new XlsxIcaBuilder()
            .Agregar(Fila("900001", "CC", "99000999", null));

        var archivo = textosCompartidos
            ? constructor.ConstruirConTextosCompartidos()
            : constructor.Construir();

        var rechazada = Assert.Single(Analizar(archivo).Filas);
        Assert.Equal(GrupoFilaIca.Rechazada, rechazada.Grupo);
        Assert.Contains("Sin nombre", rechazada.Motivo);

        var corregido = EditorXlsxIca.CorregirFila(archivo, rechazada.NumeroFila,
            new Dictionary<string, string?> { ["Contribuyente"] = "TERCERO CORREGIDO" });

        var fila = Assert.Single(Analizar(corregido).Filas);
        Assert.Equal(GrupoFilaIca.Nueva, fila.Grupo);
        Assert.Equal("TERCERO CORREGIDO", fila.Nombre);
        Assert.True(fila.PropietarioNuevo);
        Assert.Null(fila.PropietarioId);
    }

    [Fact]
    public void CorregirTipoYDocumentoConvierteUnaRechazadaEnAutomatica()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("900001", "XX", "12345678", "ANA MARIA GOMEZ"))
            .Construir();

        var rechazada = Assert.Single(Analizar(archivo).Filas);
        Assert.Equal(GrupoFilaIca.Rechazada, rechazada.Grupo);
        Assert.Contains("Tipo de documento", rechazada.Motivo);

        var corregido = EditorXlsxIca.CorregirFila(archivo, rechazada.NumeroFila,
            new Dictionary<string, string?>
            {
                ["TipoDocumento"] = "CC",
                ["Nit"] = "12345678"
            });

        var fila = Assert.Single(Analizar(corregido).Filas);
        Assert.Equal(GrupoFilaIca.Automatica, fila.Grupo);
        Assert.Equal(1, fila.PropietarioId);
        Assert.Equal("12345678", fila.Documento);
    }

    [Fact]
    public void CorregirElTerceroDuplicadoPermiteImportarLasDosFilas()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("900001", "CC", "99000999", "PRIMERO"))
            .Agregar(Fila("900001", "CC", "99000998", "SEGUNDO"))
            .Construir();

        var preview = Analizar(archivo);
        Assert.Equal(1, preview.Resumen.Nuevas);
        Assert.Equal(1, preview.Resumen.Rechazadas);
        var rechazada = Assert.Single(preview.Rechazadas);
        Assert.Contains("tercero duplicado", rechazada.Motivo, StringComparison.OrdinalIgnoreCase);

        var corregido = EditorXlsxIca.CorregirFila(archivo, rechazada.NumeroFila,
            new Dictionary<string, string?> { ["Tercero"] = "900002" });

        var despues = Analizar(corregido);
        Assert.Equal(2, despues.Resumen.Nuevas);
        Assert.Equal(0, despues.Resumen.Rechazadas);
        Assert.Contains(despues.Filas, fila => fila.CodigoTercero == "900002" && fila.Grupo == GrupoFilaIca.Nueva);
    }

    [Fact]
    public void CorregirElDocumentoDuplicadoPermiteImportarLasDosFilas()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("900001", "CC", "99000999", "PRIMERO"))
            .Agregar(Fila("900002", "CC", "99000999", "SEGUNDO"))
            .Construir();

        var rechazada = Assert.Single(Analizar(archivo).Rechazadas);
        Assert.Contains("Documento duplicado", rechazada.Motivo);

        var corregido = EditorXlsxIca.CorregirFila(archivo, rechazada.NumeroFila,
            new Dictionary<string, string?> { ["Nit"] = "99000998" });

        var despues = Analizar(corregido);
        Assert.Equal(2, despues.Resumen.Nuevas);
        Assert.Equal(0, despues.Resumen.Rechazadas);
        Assert.Contains(despues.Filas, fila => fila.Documento == "99000998" && fila.NumeroFila == rechazada.NumeroFila);
    }

    [Fact]
    public void AlCorregirUnaFilaSeConservanLasDemasIncluidasLasFechas()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("900001", "CC", "12345678", "ANA MARIA GOMEZ", fechaInscripcion: "#serial:39448"))
            .Agregar(Fila("900002", "CC", "99000999", null))
            .Construir();

        var inicial = Analizar(archivo);
        var automatica = Assert.Single(inicial.Filas, fila => fila.Grupo == GrupoFilaIca.Automatica);
        var rechazada = Assert.Single(inicial.Rechazadas);
        Assert.Equal(new DateTime(2008, 1, 1), automatica.FechaInscripcion);

        var corregido = EditorXlsxIca.CorregirFila(archivo, rechazada.NumeroFila,
            new Dictionary<string, string?> { ["Contribuyente"] = "NOMBRE NUEVO" });

        var despues = Analizar(corregido);
        Assert.Equal(inicial.Resumen.TotalFilas, despues.Resumen.TotalFilas);

        var mismaAutomatica = Assert.Single(despues.Filas, fila => fila.NumeroFila == automatica.NumeroFila);
        Assert.Equal(new DateTime(2008, 1, 1), mismaAutomatica.FechaInscripcion);
        Assert.Equal("ANA MARIA GOMEZ", mismaAutomatica.Nombre);
        Assert.Equal("12345678", mismaAutomatica.Documento);

        var corregida = Assert.Single(despues.Filas, fila => fila.NumeroFila == rechazada.NumeroFila);
        Assert.Equal(GrupoFilaIca.Nueva, corregida.Grupo);
        Assert.Equal("NOMBRE NUEVO", corregida.Nombre);
    }

    [Fact]
    public void VariasCorreccionesSucesivasSeAcumulanSobreElMismoArchivo()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("900001", "CC", "99000999", null))
            .Agregar(Fila("900002", "CC", "99000998", null))
            .Construir();

        var preview = Analizar(archivo);
        Assert.Equal(2, preview.Resumen.Rechazadas);

        var primero = preview.Rechazadas[0];
        var segundo = preview.Rechazadas[1];

        var unCorregido = EditorXlsxIca.CorregirFila(archivo, primero.NumeroFila,
            new Dictionary<string, string?> { ["Contribuyente"] = "PRIMERO CORREGIDO" });

        var dosCorregidos = EditorXlsxIca.CorregirFila(unCorregido, segundo.NumeroFila,
            new Dictionary<string, string?> { ["Contribuyente"] = "SEGUNDO CORREGIDO" });

        var despues = Analizar(dosCorregidos);
        Assert.Equal(2, despues.Resumen.Nuevas);
        Assert.Equal(0, despues.Resumen.Rechazadas);
        Assert.Contains(despues.Filas, fila => fila.Nombre == "PRIMERO CORREGIDO");
        Assert.Contains(despues.Filas, fila => fila.Nombre == "SEGUNDO CORREGIDO");
    }

    [Fact]
    public void CorregirUnaFilaInexistenteFalla()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("900001", "CC", "99000999", null))
            .Construir();

        var error = Assert.Throws<InvalidDataException>(() =>
            EditorXlsxIca.CorregirFila(archivo, 500, new Dictionary<string, string?>
            {
                ["Contribuyente"] = "NO EXISTE"
            }));

        Assert.Contains("500", error.Message);
    }

    [Fact]
    public void CorregirUnaColumnaDesconocidaFalla()
    {
        var archivo = new XlsxIcaBuilder()
            .Agregar(Fila("900001", "CC", "99000999", null))
            .Construir();

        var error = Assert.Throws<InvalidDataException>(() =>
            EditorXlsxIca.CorregirFila(archivo, 7, new Dictionary<string, string?>
            {
                ["ColumnaQueNoExiste"] = "X"
            }));

        Assert.Contains("ColumnaQueNoExiste", error.Message);
    }

    private static PreviewImportacionIca Analizar(byte[] archivo, IReadOnlyList<PropietarioIca>? propietarios = null)
    {
        var resultado = new ImportacionIcaAnalizador().Analizar(
            archivo,
            "reporte.xlsx",
            propietarios ?? Propietarios,
            [],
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
