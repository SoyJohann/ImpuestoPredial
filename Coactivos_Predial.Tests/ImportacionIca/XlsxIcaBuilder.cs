using System.IO.Compression;
using System.Security;
using System.Text;

namespace Coactivos_Predial.Tests;

/// <summary>
/// Genera un libro XLSX mínimo para las pruebas de importación, sin paquetes externos.
/// La cabecera se escribe en la fila 6, como en el reporte municipal real.
/// </summary>
internal sealed class XlsxIcaBuilder
{
    public static readonly string[] Cabeceras =
    [
        "Agrupación", "Tercero", "Tipo Documento", "Nit", "Dígito", "Contribuyente",
        "Persona", "Régimen", "Dirección", "RIT", "Email", "Teléfono", "Departamento",
        "Municipio", "Fecha Inscripción", "Fecha Inicio", "Consorcio Unión",
        "Consorcio Patrimonio", "Estado", "Tipo Actividad"
    ];

    private readonly List<string?[]> _filas = [];

    public XlsxIcaBuilder Agregar(params string?[] valores)
    {
        if (valores.Length > Cabeceras.Length)
        {
            throw new ArgumentException("La fila tiene más columnas que la cabecera.", nameof(valores));
        }

        var fila = new string?[Cabeceras.Length];
        Array.Copy(valores, fila, valores.Length);
        _filas.Add(fila);
        return this;
    }

    public byte[] Construir() => Construir(textosCompartidos: false);

    /// <summary>Genera el libro usando xl/sharedStrings.xml, como el reporte municipal real.</summary>
    public byte[] ConstruirConTextosCompartidos() => Construir(textosCompartidos: true);

    private byte[] Construir(bool textosCompartidos)
    {
        var compartidos = new List<string>();
        var posiciones = new Dictionary<string, int>(StringComparer.Ordinal);

        int Posicion(string valor)
        {
            if (!posiciones.TryGetValue(valor, out var posicion))
            {
                posicion = compartidos.Count;
                posiciones[valor] = posicion;
                compartidos.Add(valor);
            }

            return posicion;
        }

        var hoja = Hoja(textosCompartidos ? Posicion : null);

        using var memoria = new MemoryStream();

        using (var zip = new ZipArchive(memoria, ZipArchiveMode.Create, leaveOpen: true))
        {
            Escribir(zip, "[Content_Types].xml", ContentTypes(textosCompartidos));
            Escribir(zip, "xl/workbook.xml", Workbook);
            Escribir(zip, "xl/_rels/workbook.xml.rels", Relaciones);
            Escribir(zip, "xl/styles.xml", Estilos);
            Escribir(zip, "xl/worksheets/sheet1.xml", hoja);

            if (textosCompartidos)
            {
                Escribir(zip, "xl/sharedStrings.xml", TextosCompartidos(compartidos));
            }
        }

        return memoria.ToArray();
    }

    private string Hoja(Func<string, int>? posicionCompartida)
    {
        var constructor = new StringBuilder();
        constructor.Append("""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
            <sheetData>
            """);

        constructor.Append(Fila(6, Cabeceras, posicionCompartida));

        for (var indice = 0; indice < _filas.Count; indice++)
        {
            constructor.Append(Fila(7 + indice, _filas[indice], posicionCompartida));
        }

        constructor.Append("</sheetData></worksheet>");
        return constructor.ToString();
    }

    private static string Fila(int numero, string?[] valores, Func<string, int>? posicionCompartida)
    {
        var constructor = new StringBuilder();
        constructor.Append($"""<row r="{numero}">""");

        for (var columna = 0; columna < valores.Length; columna++)
        {
            var valor = valores[columna];
            if (string.IsNullOrEmpty(valor))
            {
                continue;
            }

            var referencia = $"{Letra(columna)}{numero}";
            if (valor.StartsWith("#serial:", StringComparison.Ordinal))
            {
                var serial = valor["#serial:".Length..];
                constructor.Append($"""<c r="{referencia}" s="1"><v>{serial}</v></c>""");
                continue;
            }

            if (posicionCompartida is not null)
            {
                constructor.Append($"""<c r="{referencia}" t="s"><v>{posicionCompartida(valor)}</v></c>""");
                continue;
            }

            constructor.Append($"""<c r="{referencia}" t="inlineStr"><is><t xml:space="preserve">""");
            constructor.Append(SecurityElement.Escape(valor));
            constructor.Append("</t></is></c>");
        }

        constructor.Append("</row>");
        return constructor.ToString();
    }

    private static string TextosCompartidos(IReadOnlyList<string> valores)
    {
        var constructor = new StringBuilder();
        constructor.Append("""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
            """);

        foreach (var valor in valores)
        {
            constructor.Append("""<si><t xml:space="preserve">""");
            constructor.Append(SecurityElement.Escape(valor));
            constructor.Append("</t></si>");
        }

        constructor.Append("</sst>");
        return constructor.ToString();
    }

    private static string Letra(int indice)
    {
        var letra = string.Empty;
        for (var valor = indice + 1; valor > 0; valor = (valor - 1) / 26)
        {
            letra = (char)('A' + (valor - 1) % 26) + letra;
        }

        return letra;
    }

    private static void Escribir(ZipArchive zip, string ruta, string contenido)
    {
        var entrada = zip.CreateEntry(ruta);
        using var flujo = entrada.Open();
        using var escritor = new StreamWriter(flujo, new UTF8Encoding(false));
        escritor.Write(contenido);
    }

    private static string ContentTypes(bool textosCompartidos)
    {
        const string compartidos = """<Override PartName="/xl/sharedStrings.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"/>""";

        return $"""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
          <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
          <Default Extension="xml" ContentType="application/xml"/>
          <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
          <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
          <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
          {(textosCompartidos ? compartidos : string.Empty)}
        </Types>
        """;
    }

    private const string Workbook = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                  xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
          <sheets>
            <sheet name="IND_006" sheetId="1" r:id="rId1"/>
          </sheets>
        </workbook>
        """;

    private const string Relaciones = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1"
                        Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"
                        Target="worksheets/sheet1.xml"/>
        </Relationships>
        """;

    private const string Estilos = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <cellXfs count="2">
            <xf numFmtId="0"/>
            <xf numFmtId="14"/>
          </cellXfs>
        </styleSheet>
        """;
}
