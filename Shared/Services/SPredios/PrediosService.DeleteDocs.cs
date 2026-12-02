using Coactivos_Predial.Shared.Services.Common;
using Microsoft.EntityFrameworkCore;

namespace Coactivos_Predial.Shared.Services.SPredios;

public partial class PrediosService
{
    public Task<Result> DeleteDocs(int id) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            var documento = await tenantDbContext.Documentos!
                .FirstOrDefaultAsync(documento =>
                    documento.Id == id
                    && documento.IsActive
                    && documento.EliminadoEn == null);

            if (documento is null)
            {
                throw new KeyNotFoundException("El documento no existe o ya fue eliminado.");
            }

            var userId = await userContext.GetUserIdAsync();
            if (userId <= 0)
            {
                throw new UnauthorizedAccessException("No se pudo identificar al usuario autenticado.");
            }

            if (!await userContext.IsInRoleAsync("2"))
            {
                throw new UnauthorizedAccessException("No tiene permisos para eliminar documentos.");
            }

            // Único punto autorizado para cambiar la eliminación lógica.
            documento.IsActive = false;
            documento.EliminadoEn = DateTime.UtcNow;
            documento.EliminadoPor = userId;
            documento.UpdatedBy = userId;
            documento.UpdatedAt = DateTime.UtcNow;

            await tenantDbContext.SaveChangesAsync();

            await auditoria.RegistrarAsync("Eliminar", "Documento", documento.Id, documento.Nombre);
        }, "No fue posible eliminar el documento.");
}
