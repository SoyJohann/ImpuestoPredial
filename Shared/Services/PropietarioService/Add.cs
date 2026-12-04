using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Services.SPropietarios.Responses;

namespace Coactivos_Predial.Shared.Services.PropietarioService;

public partial class PropietariosManager
{
    public Task<Result> Add(PropietarioDto propietario) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            var entity = new Propietarios
            {
                Documento = propietario.Documento.Trim(),
                TipoId = propietario.TipoId,
                Nombre = propietario.Nombre.Trim(),
                TipoPersona = propietario.TipoPersona,
                EstadoCivil = propietario.EstadoCivil,
                Telefono = propietario.Telefono,
                Correo = propietario.Correo,
                Fallecido = propietario.Fallecido
            };

            context.Propietarios.Add(entity);
            await context.SaveChangesAsync();
        }, "No fue posible guardar el propietario.");
}