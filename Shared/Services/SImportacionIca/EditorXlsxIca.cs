using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace Coactivos_Predial.Shared.Services.SImportacionIca;

/// <summary>Aplica correcciones puntuales a una fila XLSX sin alterar las demás celdas.</summary>
public static class EditorXlsxIca
{
    private static readonly XNamespace Hoja = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelacionLibro = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace RelacionPaquete = "http://schemas.openxmlformats.org/package/2006/relationships";

    private static readonly IReadOnlyDictionary<string, string> Encabezados = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Agrupacion"] = "AGRUPACION",
        ["Tercero"] = "TERCERO",
        ["TipoDocumento"] = "TIPODOCUMENTO",
        ["Nit"] = "NIT",
        ["Contribuyente"] = "CONTRIBUYENTE"
    };

    public static byte[] CorregirFila(byte[] archivo, int numeroFila, IReadOnlyDictionary<string, string?> valores)
    {
        using var entrada = new MemoryStream(archivo, writable: false);
        using var zipEntrada = new ZipArchive(entrada, ZipArchiveMode.Read);

        var compartidos = LeerCompartidos(zipEntrada);
        var rutaHoja = UbicarPrimeraHoja(zipEntrada);
        var documentoHoja = CargarXml(zipEntrada, rutaHoja)
            ?? throw new InvalidDataException("No se encontró la hoja de datos del Excel.");
        var filas = documentoHoja.Descendants(Hoja + "row").ToList();
        var cabecera = DetectarCabecera(filas, compartidos)
            ?? throw new InvalidDataException("No se encontró la fila de encabezados del Excel.");
        var fila = filas.FirstOrDefault(elemento => NumeroFila(elemento) == numeroFila)
            ?? throw new InvalidDataException($"No se encontró la fila {numeroFila} en el Excel.");

        foreach (var (nombre, valor) in valores)
        {
            if (!Encabezados.TryGetValue(nombre, out var encabezado)
                || !cabecera.TryGetValue(encabezado, out var indiceColumna))
            {
                throw new InvalidDataException($"No se encontró la columna {nombre} en el Excel.");
            }

            EscribirCelda(fila, indiceColumna, valor ?? string.Empty);
        }

        using var salida = new MemoryStream();
        using (var zipSalida = new ZipArchive(salida, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var item in zipEntrada.Entries)
            {
                if (string.IsNullOrEmpty(item.Name))
                {
                    continue;
                }

                var copia = zipSalida.CreateEntry(item.FullName, CompressionLevel.Optimal);
                using var flujoOrigen = item.Open();
                using var flujoDestino = copia.Open();

                if (item.FullName.Equals(rutaHoja, StringComparison.OrdinalIgnoreCase))
                {
                    documentoHoja.Save(flujoDestino, SaveOptions.DisableFormatting);
                }
                else
                {
                    flujoOrigen.CopyTo(flujoDestino);
                }
            }
        }

        return salida.ToArray();
    }

    private static Dictionary<string, int>? DetectarCabecera(IEnumerable<XElement> filas, IReadOnlyList<string> compartidos)
    {
        foreach (var fila in filas)
        {
            var columnas = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var celda in fila.Elements(Hoja + "c"))
            {
                var indice = IndiceColumna(celda.Attribute("r")?.Value ?? string.Empty);
                var texto = LeerTexto(celda, compartidos);
                var clave = NormalizadorIca.Plegar(texto).Replace(" ", string.Empty, StringComparison.Ordinal);
                if (clave.Length > 0)
                {
                    columnas.TryAdd(clave, indice);
                }
            }

            if (columnas.ContainsKey("AGRUPACION"))
            {
                return columnas;
            }
        }

        return null;
    }

    private static string LeerTexto(XElement celda, IReadOnlyList<string> compartidos)
    {
        if (celda.Attribute("t")?.Value == "s"
            && int.TryParse(celda.Element(Hoja + "v")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var indice)
            && indice >= 0 && indice < compartidos.Count)
        {
            return compartidos[indice];
        }

        if (celda.Attribute("t")?.Value == "inlineStr")
        {
            return string.Concat(celda.Descendants(Hoja + "t").Select(nodo => nodo.Value));
        }

        return celda.Element(Hoja + "v")?.Value ?? string.Empty;
    }

    private static void EscribirCelda(XElement fila, int indiceColumna, string valor)
    {
        var numeroFila = NumeroFila(fila);
        var referencia = $"{NombreColumna(indiceColumna)}{numeroFila.ToString(CultureInfo.InvariantCulture)}";
        var celda = fila.Elements(Hoja + "c")
            .FirstOrDefault(elemento => string.Equals(elemento.Attribute("r")?.Value, referencia, StringComparison.OrdinalIgnoreCase));

        if (celda is null)
        {
            celda = new XElement(Hoja + "c", new XAttribute("r", referencia));
            var siguiente = fila.Elements(Hoja + "c")
                .FirstOrDefault(elemento => IndiceColumna(elemento.Attribute("r")?.Value ?? "") > indiceColumna);
            if (siguiente is null) fila.Add(celda); else siguiente.AddBeforeSelf(celda);
        }

        celda.Attribute("t")?.Remove();
        celda.SetAttributeValue("t", "inlineStr");
        celda.Elements().Remove();
        celda.Add(new XElement(Hoja + "is", new XElement(Hoja + "t",
            new XAttribute(XNamespace.Xml + "space", "preserve"), valor)));
    }

    private static List<string> LeerCompartidos(ZipArchive zip)
    {
        var xml = CargarXml(zip, "xl/sharedStrings.xml");
        return xml?.Descendants(Hoja + "si")
            .Select(item => string.Concat(item.Descendants(Hoja + "t").Select(texto => texto.Value)))
            .ToList() ?? [];
    }

    private static string UbicarPrimeraHoja(ZipArchive zip)
    {
        var libro = CargarXml(zip, "xl/workbook.xml");
        var id = libro?.Descendants(Hoja + "sheet").FirstOrDefault()?.Attribute(RelacionLibro + "id")?.Value;
        var relaciones = CargarXml(zip, "xl/_rels/workbook.xml.rels");
        var destino = relaciones?.Descendants(RelacionPaquete + "Relationship")
            .FirstOrDefault(relacion => relacion.Attribute("Id")?.Value == id)
            ?.Attribute("Target")?.Value;

        if (string.IsNullOrWhiteSpace(destino))
        {
            throw new InvalidDataException("No se pudo ubicar la hoja de datos del Excel.");
        }

        var ruta = destino.Replace('\\', '/');
        return ruta.StartsWith('/') ? ruta.TrimStart('/') : ruta.StartsWith("xl/", StringComparison.Ordinal) ? ruta : $"xl/{ruta}";
    }

    private static XDocument? CargarXml(ZipArchive zip, string ruta)
    {
        var item = zip.GetEntry(ruta);
        if (item is null) return null;
        using var flujo = item.Open();
        return XDocument.Load(flujo);
    }

    private static int NumeroFila(XElement fila) =>
        int.TryParse(fila.Attribute("r")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var valor) ? valor : 0;

    private static int IndiceColumna(string referencia)
    {
        var resultado = 0;
        foreach (var caracter in referencia)
        {
            if (!char.IsLetter(caracter)) break;
            resultado = resultado * 26 + char.ToUpperInvariant(caracter) - 'A' + 1;
        }
        return resultado - 1;
    }

    private static string NombreColumna(int indice)
    {
        var nombre = string.Empty;
        for (var valor = indice + 1; valor > 0; valor = (valor - 1) / 26)
        {
            nombre = (char)('A' + (valor - 1) % 26) + nombre;
        }
        return nombre;
    }
}
