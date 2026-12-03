using Coactivos_Predial.Shared.Services.Common;

namespace Coactivos_Predial.Shared.Services.SImportacionIca;

/// <summary>
/// Importación del reporte municipal de industria y comercio en dos pasos:
/// vista previa sin escribir y confirmación transaccional.
/// </summary>
public interface IImportacionIcaService
{
    /// <summary>Analiza el archivo y devuelve la clasificación por fila sin modificar la base.</summary>
    Task<Result<PreviewImportacionIca>> AnalizarAsync(
        byte[] archivo,
        string nombreArchivo,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Aplica en una sola transacción las filas válidas. Las filas de revisión solo se
    /// aplican si su número aparece en <paramref name="filasConfirmadas"/>.
    /// </summary>
    Task<Result<ResultadoImportacionIca>> ConfirmarAsync(
        byte[] archivo,
        string nombreArchivo,
        IReadOnlyCollection<int> filasConfirmadas,
        CancellationToken cancellationToken = default);
}
