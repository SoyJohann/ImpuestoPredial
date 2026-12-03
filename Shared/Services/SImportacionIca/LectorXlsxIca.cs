using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Coactivos_Predial.Shared.Services.Common;

namespace Coactivos_Predial.Shared.Services.SImportacionIca;

/// <summary>
/// Lee la primera hoja de un libro XLSX con las clases del marco de trabajo.
/// No requiere paquetes de terceros y no ejecuta macros.
/// </summary>
public static partial class LectorXlsxIca
{
    private const int MaximoFilas = 5_000;
    private const long MaximoDescomprimido = 100L * 1024 * 1024;

    private static readonly XNamespace Hoja = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelacionLibro = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace RelacionPaquete = "http://schemas.openxmlformats.org/package/2006/relationships";

    private static readonly HashSet<int> FormatosFecha =
    [
        14, 15, 16, 17, 18, 19, 20, 21, 22,
        27, 28, 29, 30, 31, 32, 33, 34, 35, 36,
        45, 46, 47,
        50, 51, 52, 53, 54, 55, 56, 57, 58
    ];

    private static readonly Dictionary<string, string> ColumnasConocidas = new(StringComparer.Ordinal)
    {
        ["AGRUPACION"] = "Agrupacion",
        ["TERCERO"] = "Tercero",
        ["TIPODOCUMENTO"] = "TipoDocumento",
        ["NIT"] = "Nit",
        ["DIGITO"] = "Digito",
        ["CONTRIBUYENTE"] = "Contribuyente",
        ["PERSONA"] = "Persona",
        ["REGIMEN"] = "Regimen",
        ["DIRECCION"] = "Direccion",
        ["RIT"] = "Rit",
        ["EMAIL"] = "Email",
        ["TELEFONO"] = "Telefono",
        ["DEPARTAMENTO"] = "Departamento",
        ["MUNICIPIO"] = "Municipio",
        ["FECHAINSCRIPCION"] = "FechaInscripcion",
        ["FECHAINICIO"] = "FechaInicio",
        ["CONSORCIOUNION"] = "ConsorcioUnion",
        ["CONSORCIOPATRIMONIO"] = "ConsorcioPatrimonio",
        ["ESTADO"] = "Estado",
        ["TIPOACTIVIDAD"] = "TipoActividad"
    };

    private static readonly string[] ColumnasObligatorias =
    [
        "AGRUPACION", "TERCERO", "TIPODOCUMENTO", "NIT", "CONTRIBUYENTE", "ESTADO"
    ];

    public static Result<LecturaXlsxIca> Leer(byte[] archivo)
    {
        try
        {
            return Result<LecturaXlsxIca>.Ok(LeerInterno(archivo));
        }
        catch (InvalidDataException)
        {
            return Result<LecturaXlsxIca>.Fail(
                "El archivo no es un libro XLSX válido o está dañado.", ResultErrorType.Validation);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Result<LecturaXlsxIca>.Fail(
                "No fue posible leer el archivo XLSX.", ResultErrorType.Validation);
        }
    }

    private static LecturaXlsxIca LeerInterno(byte[] archivo)
    {
        using var memoria = new MemoryStream(archivo, writable: false);
        using var zip = new ZipArchive(memoria, ZipArchiveMode.Read, leaveOpen: false);

        if (zip.Entries.Sum(entrada => entrada.Length) > MaximoDescomprimido)
        {
            throw new InvalidDataException("El libro descomprimido excede el tamaño permitido.");
        }

        var compartidos = LeerTextosCompartidos(zip);
        var estilos = LeerEstilos(zip);
        var (rutaHoja, nombreHoja) = UbicarPrimeraHoja(zip);
        var documento = CargarXml(zip, rutaHoja)
            ?? throw new InvalidDataException("El libro no contiene una hoja de cálculo.");

        var filas = documento.Descendants(Hoja + "row").ToList();
        var cabecera = DetectarCabecera(filas, compartidos);
        if (cabecera is null)
        {
            throw new InvalidDataException("No se encontró la fila de cabeceras con la columna Agrupación.");
        }

        var (numeroCabecera, columnas, ignoradas) = cabecera.Value;

        var faltantes = ColumnasObligatorias.Where(clave => !columnas.ContainsKey(clave)).ToList();
        if (faltantes.Count > 0)
        {
            throw new InvalidDataException(
                $"Faltan columnas obligatorias: {string.Join(", ", faltantes.Select(NombreVisible))}.");
        }

        var datos = new List<FilaCrudaIca>();
        var despuesDeCabecera = false;

        foreach (var fila in filas)
        {
            var numero = NumeroFila(fila);
            if (!despuesDeCabecera)
            {
                if (numero <= numeroCabecera)
                {
                    continue;
                }

                despuesDeCabecera = true;
            }

            var celdas = LeerCeldas(fila, compartidos, estilos);
            if (celdas.Values.All(celda => string.IsNullOrWhiteSpace(celda.Texto)))
            {
                continue;
            }

            if (datos.Count >= MaximoFilas)
            {
                throw new InvalidDataException($"El archivo supera el máximo de {MaximoFilas} filas.");
            }

            datos.Add(ConvertirFila(numero, celdas, columnas));
        }

        return new LecturaXlsxIca(nombreHoja, datos, ignoradas);
    }

    private static LecturaXlsxIca LecturaXlsxIcaVacia(string mensaje) =>
        throw new InvalidDataException(mensaje);

    private static FilaCrudaIca ConvertirFila(
        int numero,
        IReadOnlyDictionary<int, CeldaXlsx> celdas,
        IReadOnlyDictionary<string, int> columnas)
    {
        string Texto(string clave) =>
            columnas.TryGetValue(clave, out var indice) && celdas.TryGetValue(indice, out var celda)
                ? celda.Texto.Trim()
                : string.Empty;

        ValorFechaIca Fecha(string clave)
        {
            if (!columnas.TryGetValue(clave, out var indice) || !celdas.TryGetValue(indice, out var celda))
            {
                return ValorFechaIca.SinValor();
            }

            if (celda.SerialFecha is { } serial)
            {
                return NormalizadorIca.InterpretarFecha(null, serial);
            }

            var texto = celda.Texto.Trim();
            return texto.Length == 0
                ? ValorFechaIca.SinValor()
                : NormalizadorIca.InterpretarFecha(texto, null);
        }

        return new FilaCrudaIca(
            numero,
            Texto("AGRUPACION"),
            Texto("TERCERO"),
            Texto("TIPODOCUMENTO"),
            Texto("NIT"),
            Texto("DIGITO"),
            Texto("CONTRIBUYENTE"),
            Texto("PERSONA"),
            Texto("REGIMEN"),
            Texto("DIRECCION"),
            Texto("RIT"),
            Texto("EMAIL"),
            Texto("TELEFONO"),
            Texto("DEPARTAMENTO"),
            Texto("MUNICIPIO"),
            Fecha("FECHAINSCRIPCION"),
            Fecha("FECHAINICIO"),
            Texto("CONSORCIOUNION"),
            Texto("CONSORCIOPATRIMONIO"),
            Texto("ESTADO"),
            Texto("TIPOACTIVIDAD"));
    }

    private static (int Numero, Dictionary<string, int> Columnas, List<string> Ignoradas)? DetectarCabecera(
        IEnumerable<XElement> filas,
        IReadOnlyList<string> compartidos)
    {
        foreach (var fila in filas)
        {
            var celdas = LeerCeldas(fila, compartidos, []);
            var textos = celdas.ToDictionary(
                par => par.Key,
                par => NormalizadorIca.Plegar(par.Value.Texto).Replace(" ", string.Empty));

            if (!textos.Values.Contains("AGRUPACION", StringComparer.Ordinal))
            {
                continue;
            }

            var columnas = new Dictionary<string, int>(StringComparer.Ordinal);
            var ignoradas = new List<string>();

            foreach (var (indice, clave) in textos)
            {
                if (ColumnasConocidas.ContainsKey(clave))
                {
                    columnas.TryAdd(clave, indice);
                }
                else if (clave.Length > 0)
                {
                    ignoradas.Add(clave);
                }
            }

            return (NumeroFila(fila), columnas, ignoradas);
        }

        return null;
    }

    private static Dictionary<int, CeldaXlsx> LeerCeldas(
        XElement fila,
        IReadOnlyList<string> compartidos,
        IReadOnlyList<bool> estilos)
    {
        var celdas = new Dictionary<int, CeldaXlsx>();
        var secuencial = 0;

        foreach (var celda in fila.Elements(Hoja + "c"))
        {
            var referencia = celda.Attribute("r")?.Value;
            var indice = referencia is null
                ? secuencial
                : IndiceColumna(referencia);

            secuencial = indice + 1;

            var tipo = celda.Attribute("t")?.Value;
            var valor = celda.Element(Hoja + "v")?.Value;
            var texto = tipo switch
            {
                "s" when int.TryParse(valor, NumberStyles.Integer, CultureInfo.InvariantCulture, out var posicion)
                    && posicion >= 0 && posicion < compartidos.Count => compartidos[posicion],
                "inlineStr" => string.Concat(celda.Descendants(Hoja + "t").Select(nodo => nodo.Value)),
                "str" => valor ?? string.Empty,
                "b" => valor == "1" ? "SI" : "NO",
                _ => valor ?? string.Empty
            };

            double? serial = null;
            if (tipo is null or "n"
                && double.TryParse(valor, NumberStyles.Float, CultureInfo.InvariantCulture, out var numero)
                && EsFecha(celda, estilos))
            {
                serial = numero;
            }

            celdas[indice] = new CeldaXlsx(texto, serial);
        }

        return celdas;
    }

    private static bool EsFecha(XElement celda, IReadOnlyList<bool> estilos)
    {
        var atributo = celda.Attribute("s")?.Value;
        return int.TryParse(atributo, NumberStyles.Integer, CultureInfo.InvariantCulture, out var indice)
               && indice >= 0
               && indice < estilos.Count
               && estilos[indice];
    }

    private static int IndiceColumna(string referencia)
    {
        var indice = 0;
        foreach (var caracter in referencia)
        {
            if (!char.IsLetter(caracter))
            {
                break;
            }

            indice = indice * 26 + (char.ToUpperInvariant(caracter) - 'A' + 1);
        }

        return indice - 1;
    }

    private static int NumeroFila(XElement fila) =>
        int.TryParse(fila.Attribute("r")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numero)
            ? numero
            : 0;

    private static List<string> LeerTextosCompartidos(ZipArchive zip)
    {
        var documento = CargarXml(zip, "xl/sharedStrings.xml");
        if (documento is null)
        {
            return [];
        }

        return documento.Descendants(Hoja + "si")
            .Select(elemento => string.Concat(elemento.Descendants(Hoja + "t").Select(nodo => nodo.Value)))
            .ToList();
    }

    private static IReadOnlyList<bool> LeerEstilos(ZipArchive zip)
    {
        var documento = CargarXml(zip, "xl/styles.xml");
        if (documento is null)
        {
            return [];
        }

        var formatosPersonalizados = documento.Descendants(Hoja + "numFmt")
            .Where(formato => int.TryParse(formato.Attribute("numFmtId")?.Value, out _))
            .Where(formato => EsCodigoFecha(formato.Attribute("formatCode")?.Value))
            .Select(formato => int.Parse(formato.Attribute("numFmtId")!.Value, CultureInfo.InvariantCulture))
            .ToHashSet();

        var estilos = documento.Descendants(Hoja + "cellXfs")
            .Elements(Hoja + "xf")
            .Select(xf =>
            {
                var valor = xf.Attribute("numFmtId")?.Value;
                if (!int.TryParse(valor, NumberStyles.Integer, CultureInfo.InvariantCulture, out var formato))
                {
                    return false;
                }

                return FormatosFecha.Contains(formato) || formatosPersonalizados.Contains(formato);
            })
            .ToList();

        return estilos;
    }

    private static bool EsCodigoFecha(string? codigo)
    {
        if (string.IsNullOrWhiteSpace(codigo))
        {
            return false;
        }

        var limpio = LiteralRegex().Replace(codigo, string.Empty);
        limpio = ColorRegex().Replace(limpio, string.Empty);
        return FechaRegex().IsMatch(limpio);
    }

    private static (string Ruta, string Nombre) UbicarPrimeraHoja(ZipArchive zip)
    {
        var libro = CargarXml(zip, "xl/workbook.xml");
        var hoja = libro?.Descendants(Hoja + "sheet").FirstOrDefault();
        var nombre = hoja?.Attribute("name")?.Value ?? "Hoja1";
        var relacionId = hoja?.Attribute(RelacionLibro + "id")?.Value;

        if (relacionId is not null)
        {
            var relaciones = CargarXml(zip, "xl/_rels/workbook.xml.rels");
            var destino = relaciones?
                .Descendants(RelacionPaquete + "Relationship")
                .FirstOrDefault(relacion => relacion.Attribute("Id")?.Value == relacionId)
                ?.Attribute("Target")?.Value;

            if (!string.IsNullOrWhiteSpace(destino))
            {
                return (NormalizarRuta(destino), nombre);
            }
        }

        var primera = zip.Entries
            .FirstOrDefault(entrada => HojaRegex().IsMatch(entrada.FullName))
            ?? throw new InvalidDataException("El libro no contiene hojas de cálculo.");

        return (primera.FullName, nombre);
    }

    private static string NormalizarRuta(string destino)
    {
        var ruta = destino.Replace('\\', '/');
        if (ruta.StartsWith('/'))
        {
            return ruta.TrimStart('/');
        }

        return ruta.StartsWith("xl/", StringComparison.Ordinal) ? ruta : $"xl/{ruta}";
    }

    private static XDocument? CargarXml(ZipArchive zip, string ruta)
    {
        var entrada = zip.GetEntry(ruta);
        if (entrada is null)
        {
            return null;
        }

        using var flujo = entrada.Open();
        return XDocument.Load(flujo);
    }

    private static string NombreVisible(string clave) => clave switch
    {
        "AGRUPACION" => "Agrupación",
        "TERCERO" => "Tercero",
        "TIPODOCUMENTO" => "Tipo documento",
        "NIT" => "Nit",
        "CONTRIBUYENTE" => "Contribuyente",
        "ESTADO" => "Estado",
        _ => clave
    };

    [GeneratedRegex("\"[^\"]*\"")]
    private static partial Regex LiteralRegex();

    [GeneratedRegex(@"\[[^\]]*\]")]
    private static partial Regex ColorRegex();

    [GeneratedRegex("[ydhs]", RegexOptions.IgnoreCase)]
    private static partial Regex FechaRegex();

    [GeneratedRegex(@"^xl/worksheets/sheet\d+\.xml$", RegexOptions.IgnoreCase)]
    private static partial Regex HojaRegex();

    private sealed record CeldaXlsx(string Texto, double? SerialFecha);
}
