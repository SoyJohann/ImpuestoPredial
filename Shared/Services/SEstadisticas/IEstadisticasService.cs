using Coactivos_Predial.Shared.Services.Common;

namespace Coactivos_Predial.Shared.Services.SEstadisticas;

public sealed record ResumenDocumentosDto(int Predial);

public sealed record ConteoDocumentoDto(string Etiqueta, int Cantidad);

public sealed record CargaMensualDto(DateTime Mes, int Cantidad);

public sealed record ActividadRecienteDto(
    string? Usuario,
    string Accion,
    string Entidad,
    string? Detalle,
    DateTime Fecha);

public sealed record PanelDto(
    int DocumentosPredial,
    int DocumentosIca,
    int TotalDocumentos,
    int Predios,
    int PrediosSinDocumentos,
    int ProcesosPersuasivos,
    int ProcesosCoactivos,
    IReadOnlyList<ConteoDocumentoDto> DocumentosPorTipoPredial,
    IReadOnlyList<ConteoDocumentoDto> DocumentosPorTipoIca,
    IReadOnlyList<CargaMensualDto> CargasUltimosMeses,
    IReadOnlyList<ActividadRecienteDto> ActividadReciente);

public interface IEstadisticasService
{
    /// <summary>Obtiene el conteo de documentos activos del módulo predial.</summary>
    Task<Result<ResumenDocumentosDto>> GetResumenDocumentosAsync();

    /// <summary>Obtiene los indicadores del panel de control del municipio.</summary>
    Task<Result<PanelDto>> GetPanelAsync(CancellationToken cancellationToken = default);
}
