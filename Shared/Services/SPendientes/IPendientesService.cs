using Coactivos_Predial.Shared.Services.Common;

namespace Coactivos_Predial.Shared.Services.SPendientes;

/// <summary>Fila de la bandeja de pendientes.</summary>
public sealed class PendienteDto
{
    /// <summary>Dato de navegación: código predial o NIT del propietario.</summary>
    public string? Clave { get; set; }
    public string? Referencia { get; set; }
    public string? Descripcion { get; set; }
    public string? Detalle { get; set; }
    public string? Url { get; set; }
}

public sealed record PendientesResumenDto(
    int PrediosSinDocumentos,
    int ContribuyentesSinDocumentos,
    int DocumentosSinClasificar,
    int PrediosSinPropietario)
{
    public int Total => PrediosSinDocumentos + ContribuyentesSinDocumentos
        + DocumentosSinClasificar + PrediosSinPropietario;
}

public sealed record PendientesPaginaDto(IReadOnlyList<PendienteDto> Items, int Total);

/// <summary>Categorías de la bandeja, en el orden en que se muestran.</summary>
public static class PendientesCategorias
{
    public const string PrediosSinDocumentos = "predios-sin-documentos";
    public const string ContribuyentesSinDocumentos = "contribuyentes-sin-documentos";
    public const string DocumentosSinClasificar = "documentos-sin-clasificar";
    public const string PrediosSinPropietario = "predios-sin-propietario";

    public static readonly IReadOnlyList<string> Todas =
    [
        PrediosSinDocumentos,
        ContribuyentesSinDocumentos,
        DocumentosSinClasificar,
        PrediosSinPropietario
    ];

    public static bool EsValida(string? categoria) =>
        !string.IsNullOrWhiteSpace(categoria)
        && Todas.Contains(categoria);

    public static string Etiqueta(string categoria) => categoria switch
    {
        PrediosSinDocumentos => "Predios sin documentos",
        ContribuyentesSinDocumentos => "Contribuyentes sin documentos",
        DocumentosSinClasificar => "Documentos sin clasificar",
        PrediosSinPropietario => "Predios sin propietario",
        _ => "Pendientes"
    };
}

public interface IPendientesService
{
    Task<Result<PendientesResumenDto>> GetResumenAsync(CancellationToken cancellationToken = default);

    Task<Result<PendientesPaginaDto>> GetAsync(
        string categoria, int pagina, int tamano, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<PendienteDto>>> GetTodosAsync(
        string categoria, CancellationToken cancellationToken = default);
}
