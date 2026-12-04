using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Services.SPropietarios.Responses;
using Microsoft.EntityFrameworkCore;

namespace Coactivos_Predial.Shared.Services.PropietarioService;

public partial class PropietariosManager
{
    public Task<Result<List<PropietarioDto>>> GetAll() =>
        ResultExecution.ExecuteAsync(async () =>
        {
            return await context.Propietarios
                .AsNoTracking()
                .OrderByDescending(p => p.Id)
                .Take(10)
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
                .ToListAsync();
        }, "No fue posible consultar los propietarios.");
}
