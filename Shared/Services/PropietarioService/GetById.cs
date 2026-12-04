using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Services.SPropietarios.Responses;
using Microsoft.EntityFrameworkCore;

namespace Coactivos_Predial.Shared.Services.PropietarioService;

public partial class PropietariosManager
{
    public Task<Result<PropietarioDto?>> GetById(int id) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            return await context.Propietarios
                .AsNoTracking()
                .Where(p => p.Id == id)
                .Select(p => new PropietarioDto
                {
                    Id = p.Id,
                    Documento = p.Documento,
                    TipoId = p.TipoId,
                    Nombre = p.Nombre,
                    TipoPersona = p.TipoPersona,
                    EstadoCivil = p.EstadoCivil,
                    Telefono = p.Telefono,
                    Correo = p.Correo,
                    Fallecido = p.Fallecido,
                    TipoNombre = p.TipoIdentificacion.Nombre
                })
                .FirstOrDefaultAsync();
        }, "No fue posible consultar el propietario.");
}
