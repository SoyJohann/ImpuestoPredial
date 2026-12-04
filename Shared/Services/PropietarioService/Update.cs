using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Services.SPropietarios.Responses;
using Microsoft.EntityFrameworkCore;

namespace Coactivos_Predial.Shared.Services.PropietarioService;

public partial class PropietariosManager
{
    public Task<Result> Update(PropietarioDto propietario) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            var entity = await context.Propietarios
                             .FirstOrDefaultAsync(p => p.Id == propietario.Id)
                         ?? throw new InvalidOperationException("El propietario no existe.");

            entity.Documento = propietario.Documento.Trim();
            entity.TipoId = propietario.TipoId;
            entity.Nombre = propietario.Nombre.Trim();
            entity.TipoPersona = propietario.TipoPersona;
            entity.EstadoCivil = propietario.EstadoCivil;
            entity.Telefono = propietario.Telefono;
            entity.Correo = propietario.Correo;
            entity.Fallecido = propietario.Fallecido;

            await context.SaveChangesAsync();
        }, "No fue posible actualizar el propietario.");
}