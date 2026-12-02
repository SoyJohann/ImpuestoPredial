using System.Globalization;
using System.Text;
using Coactivos_Predial.Shared.Services.SAuditoria;
using Coactivos_Predial.Shared.Services.SDatabase;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coactivos_Predial.Controller;

/// <summary>
/// Exportaciones CSV de los listados del municipio autenticado.
/// El separador es punto y coma para que Excel en configuración regional
/// colombiana abra el archivo en columnas sin asistente de importación.
/// </summary>
[ApiController]
[Authorize]
[Route("api/exportar")]
public class ExportacionesController : ControllerBase
{
    private const string CsvContentType = "text/csv; charset=utf-8";
    private readonly ITenantConnectionFactory _connFactory;
    private readonly IAuditoriaService _auditoria;

    public ExportacionesController(ITenantConnectionFactory connFactory, IAuditoriaService auditoria)
    {
        _connFactory = connFactory;
        _auditoria = auditoria;
    }

    [HttpGet("documentos")]
    public async Task<IActionResult> Documentos(int? predioId, int? contribuyenteId, int? modulo)
    {
        var condiciones = new List<string> { "d.\"IsActive\" = true", "d.\"EliminadoEn\" IS NULL" };
        var parametros = new DynamicParameters();

        if (predioId is > 0)
        {
            condiciones.Add("d.\"PredioId\" = @predioId");
            parametros.Add("predioId", predioId);
        }

        if (contribuyenteId is > 0)
        {
            condiciones.Add("d.\"ContribuyenteId\" = @contribuyenteId");
            parametros.Add("contribuyenteId", contribuyenteId);
        }

        if (modulo is > 0)
        {
            condiciones.Add("d.\"Modulo\" = @modulo");
            parametros.Add("modulo", modulo);
        }

        var sql = $"""
            SELECT d."Id" AS Id,
                   t."Nombre" AS Tipo,
                   COALESCE(p."Codigo", d."CodigoPredial") AS Codigo,
                   d."Nombre" AS Detalle,
                   COALESCE(d."NombreArchivo", d."Ruta") AS Archivo,
                   d."Fecha" AS Fecha,
                   d."Size" AS Tamano,
                   d."CreatedAt" AS Creado
            FROM "Documentos" d
            JOIN "TiposDocumento" t ON t."Id" = d."TipoDocumentoId"
            LEFT JOIN "Predio" p ON p."Id" = d."PredioId"
            WHERE {string.Join(" AND ", condiciones)}
            ORDER BY d."Id"
            """;

        await using var con = await _connFactory.CreateOpenAsync();
        var filas = (await con.QueryAsync<DocumentoExportRow>(sql, parametros)).ToList();

        var csv = new StringBuilder();
        csv.AppendLine("Id;Tipo;Codigo predial;Detalle;Archivo;Fecha documento;Tamano (bytes);Fecha de carga");
        foreach (var f in filas)
        {
            csv.AppendLine(string.Join(';',
                f.Id.ToString(CultureInfo.InvariantCulture),
                Escapar(f.Tipo),
                Escapar(f.Codigo),
                Escapar(f.Detalle),
                Escapar(f.Archivo),
                FormatearFecha(f.Fecha),
                f.Tamano?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                FormatearFecha(f.Creado)));
        }

        await _auditoria.RegistrarAsync("Exportar", "Documento", predioId ?? contribuyenteId,
            $"CSV de documentos ({filas.Count} fila(s))");

        return ArchivoCsv(csv, $"documentos-{DateTime.Now:yyyyMMdd-HHmm}.csv");
    }

    [HttpGet("procesos")]
    public async Task<IActionResult> Procesos(string? tipo)
    {
        var esCoactivo = string.Equals(tipo, "coactivo", StringComparison.OrdinalIgnoreCase);
        var parametros = new { tipoProceso = esCoactivo ? 2 : 1 };

        const string sql = """
            SELECT "Id" AS Id,
                   "Codigo" AS Codigo,
                   "Cedula" AS Cedula,
                   "Nombres" AS Nombres,
                   "Infraccion" AS Infraccion,
                   "Direccion" AS Direccion,
                   "Telefono" AS Telefono,
                   "Ciudad" AS Ciudad,
                   "Fecha" AS Fecha,
                   "FechaVencimiento" AS Vencimiento,
                   "FechaSancion" AS Sancion,
                   "FechaMandamiento" AS Mandamiento,
                   "Estado" AS Estado,
                   "NombreEstado" AS NombreEstado,
                   "Resolucion" AS Resolucion,
                   "Valor" AS Valor,
                   "Vigencia" AS Vigencia,
                   "Pago" AS Pago
            FROM "Procesos"
            WHERE "TipoProceso" = @tipoProceso
            ORDER BY "Id"
            """;

        await using var con = await _connFactory.CreateOpenAsync();
        var filas = (await con.QueryAsync<ProcesoExportRow>(sql, parametros)).ToList();

        var csv = new StringBuilder();
        csv.AppendLine("Id;Codigo;Cedula;Nombres;Infraccion;Direccion;Telefono;Ciudad;Fecha;Vencimiento;Sancion;Mandamiento;Estado;Nombre estado;Resolucion;Valor;Vigencia;Pago");
        foreach (var f in filas)
        {
            csv.AppendLine(string.Join(';',
                f.Id.ToString(CultureInfo.InvariantCulture),
                Escapar(f.Codigo),
                Escapar(f.Cedula),
                Escapar(f.Nombres),
                Escapar(f.Infraccion),
                Escapar(f.Direccion),
                Escapar(f.Telefono),
                Escapar(f.Ciudad),
                FormatearFecha(f.Fecha),
                FormatearFecha(f.Vencimiento),
                FormatearFecha(f.Sancion),
                FormatearFecha(f.Mandamiento),
                Escapar(f.Estado),
                Escapar(f.NombreEstado),
                Escapar(f.Resolucion),
                f.Valor?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                f.Vigencia?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                f.Pago?.ToString() ?? string.Empty));
        }

        var etiqueta = esCoactivo ? "coactivos" : "persuasivos";
        await _auditoria.RegistrarAsync("Exportar", "Proceso", null, $"CSV de {etiqueta} ({filas.Count} fila(s))");

        return ArchivoCsv(csv, $"{etiqueta}-{DateTime.Now:yyyyMMdd-HHmm}.csv");
    }

    [HttpGet("predios-sin-documentos")]
    public async Task<IActionResult> PrediosSinDocumentos()
    {
        const string sql = """
            SELECT p."Id" AS Id,
                   p."Codigo" AS Codigo,
                   p."Direccion" AS Direccion,
                   p."Avaluo" AS Avaluo,
                   p."AreaTerreno" AS AreaTerreno,
                   p."AreaConstruida" AS AreaConstruida,
                   p."Zona" AS Zona,
                   p."Estrato" AS Estrato,
                   pr."Nombre" AS Propietario,
                   pr."Documento" AS Documento
            FROM "Predio" p
            LEFT JOIN "Propietarios" pr ON pr."Id" = p."PropietarioId"
            WHERE NOT EXISTS (
                SELECT 1
                FROM "Documentos" d
                WHERE d."PredioId" = p."Id"
                  AND d."Modulo" = 10
                  AND d."IsActive" = true
                  AND d."EliminadoEn" IS NULL
            )
            ORDER BY p."Codigo"
            """;

        await using var con = await _connFactory.CreateOpenAsync();
        var filas = (await con.QueryAsync<PredioExportRow>(sql)).ToList();

        var csv = new StringBuilder();
        csv.AppendLine("Id;Codigo;Direccion;Propietario;Documento;Avaluo;Area terreno;Area construida;Zona;Estrato");
        foreach (var f in filas)
        {
            csv.AppendLine(string.Join(';',
                f.Id.ToString(CultureInfo.InvariantCulture),
                Escapar(f.Codigo),
                Escapar(f.Direccion),
                Escapar(f.Propietario),
                Escapar(f.Documento),
                f.Avaluo?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                f.AreaTerreno?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                f.AreaConstruida?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                Escapar(f.Zona),
                Escapar(f.Estrato)));
        }

        await _auditoria.RegistrarAsync("Exportar", "Predio", null,
            $"CSV de predios sin documentos ({filas.Count} fila(s))");

        return ArchivoCsv(csv, $"predios-sin-documentos-{DateTime.Now:yyyyMMdd-HHmm}.csv");
    }

    [HttpGet("auditoria")]
    [Authorize(Roles = "2")]
    public async Task<IActionResult> Auditoria(DateTime? desde, DateTime? hasta, string? accion, string? entidad)
    {
        var condiciones = new List<string> { "1 = 1" };
        var parametros = new DynamicParameters();

        if (desde is { } d)
        {
            condiciones.Add("\"Fecha\" >= @desde");
            parametros.Add("desde", DateTime.SpecifyKind(d.Date, DateTimeKind.Utc));
        }

        if (hasta is { } h)
        {
            condiciones.Add("\"Fecha\" < @hasta");
            parametros.Add("hasta", DateTime.SpecifyKind(h.Date.AddDays(1), DateTimeKind.Utc));
        }

        if (!string.IsNullOrWhiteSpace(accion))
        {
            condiciones.Add("\"Accion\" = @accion");
            parametros.Add("accion", accion);
        }

        if (!string.IsNullOrWhiteSpace(entidad))
        {
            condiciones.Add("\"Entidad\" = @entidad");
            parametros.Add("entidad", entidad);
        }

        var sql = $"""
            SELECT "Id" AS Id, "UsuarioNombre" AS Usuario, "Accion" AS Accion,
                   "Entidad" AS Entidad, "EntidadId" AS EntidadId, "Detalle" AS Detalle,
                   "Ip" AS Ip, "Fecha" AS Fecha
            FROM "EventosAuditoria"
            WHERE {string.Join(" AND ", condiciones)}
            ORDER BY "Fecha" DESC, "Id" DESC
            LIMIT 10000
            """;

        await using var con = await _connFactory.CreateOpenAsync();
        var filas = (await con.QueryAsync<AuditoriaExportRow>(sql, parametros)).ToList();

        var csv = new StringBuilder();
        csv.AppendLine("Id;Fecha (UTC);Usuario;Accion;Entidad;EntidadId;Detalle;Ip");
        foreach (var f in filas)
        {
            csv.AppendLine(string.Join(';',
                f.Id.ToString(CultureInfo.InvariantCulture),
                FormatearFecha(f.Fecha),
                Escapar(f.Usuario),
                Escapar(f.Accion),
                Escapar(f.Entidad),
                Escapar(f.EntidadId),
                Escapar(f.Detalle),
                Escapar(f.Ip)));
        }

        await _auditoria.RegistrarAsync("Exportar", "Auditoria", null,
            $"CSV de auditoría ({filas.Count} fila(s))");

        return ArchivoCsv(csv, $"auditoria-{DateTime.Now:yyyyMMdd-HHmm}.csv");
    }

    private FileContentResult ArchivoCsv(StringBuilder contenido, string nombre)
    {
        var bytes = Encoding.UTF8.GetPreamble()
            .Concat(Encoding.UTF8.GetBytes(contenido.ToString()))
            .ToArray();
        return File(bytes, CsvContentType, nombre);
    }

    private static string Escapar(string? valor)
    {
        if (string.IsNullOrEmpty(valor)) return string.Empty;
        var limpio = valor.Replace('\r', ' ').Replace('\n', ' ');
        if (limpio.Contains(';') || limpio.Contains('"'))
            limpio = $"\"{limpio.Replace("\"", "\"\"")}\"";
        return limpio;
    }

    private static string FormatearFecha(DateTime? fecha) =>
        fecha?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? string.Empty;

    private sealed class DocumentoExportRow
    {
        public int Id { get; set; }
        public string? Tipo { get; set; }
        public string? Codigo { get; set; }
        public string? Detalle { get; set; }
        public string? Archivo { get; set; }
        public DateTime? Fecha { get; set; }
        public long? Tamano { get; set; }
        public DateTime? Creado { get; set; }
    }

    private sealed class ProcesoExportRow
    {
        public int Id { get; set; }
        public string? Codigo { get; set; }
        public string? Cedula { get; set; }
        public string? Nombres { get; set; }
        public string? Infraccion { get; set; }
        public string? Direccion { get; set; }
        public string? Telefono { get; set; }
        public string? Ciudad { get; set; }
        public DateTime? Fecha { get; set; }
        public DateTime? Vencimiento { get; set; }
        public DateTime? Sancion { get; set; }
        public DateTime? Mandamiento { get; set; }
        public string? Estado { get; set; }
        public string? NombreEstado { get; set; }
        public string? Resolucion { get; set; }
        public double? Valor { get; set; }
        public int? Vigencia { get; set; }
        public bool? Pago { get; set; }
    }

    private sealed class PredioExportRow
    {
        public int Id { get; set; }
        public string? Codigo { get; set; }
        public string? Direccion { get; set; }
        public string? Propietario { get; set; }
        public string? Documento { get; set; }
        public double? Avaluo { get; set; }
        public double? AreaTerreno { get; set; }
        public double? AreaConstruida { get; set; }
        public string? Zona { get; set; }
        public string? Estrato { get; set; }
    }

    private sealed class AuditoriaExportRow
    {
        public long Id { get; set; }
        public string? Usuario { get; set; }
        public string? Accion { get; set; }
        public string? Entidad { get; set; }
        public string? EntidadId { get; set; }
        public string? Detalle { get; set; }
        public string? Ip { get; set; }
        public DateTime Fecha { get; set; }
    }
}
