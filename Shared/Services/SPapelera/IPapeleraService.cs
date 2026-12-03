using Coactivos_Predial.Shared.Services.Common;

namespace Coactivos_Predial.Shared.Services.SPapelera;

/// <summary>Documento eliminado lógicamente que puede restaurarse.</summary>
public sealed class DocumentoPapeleraDto
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string? NombreArchivo { get; set; }
    public string? Tipo { get; set; }
    public string? Referencia { get; set; }
    public DateTime? Fecha { get; set; }
    public DateTime EliminadoEn { get; set; }
    public string? EliminadoPor { get; set; }
    public int Modulo { get; set; }
}

public sealed record PapeleraFiltro(string? Texto, int? Modulo, int Pagina, int Tamano);

public sealed record PapeleraPaginaDto(
    IReadOnlyList<DocumentoPapeleraDto> Documentos,
    int Total,
    int Pagina,
    int Tamano);

public interface IPapeleraService
{
    /// <summary>Consulta los documentos eliminados del municipio autenticado.</summary>
    Task<Result<PapeleraPaginaDto>> ConsultarAsync(PapeleraFiltro filtro, CancellationToken cancellationToken = default);

    /// <summary>Devuelve todos los documentos eliminados que cumplen el filtro, sin paginar.</summary>
    Task<Result<IReadOnlyList<DocumentoPapeleraDto>>> GetTodosAsync(
        PapeleraFiltro filtro, CancellationToken cancellationToken = default);

    /// <summary>Devuelve un documento eliminado a su expediente.</summary>
    Task<Result> RestaurarAsync(int documentoId, CancellationToken cancellationToken = default);
}
