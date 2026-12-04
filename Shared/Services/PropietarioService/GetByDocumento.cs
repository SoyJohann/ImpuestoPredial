using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Services.SPropietarios.Responses;
using Microsoft.EntityFrameworkCore;

namespace Coactivos_Predial.Shared.Services.PropietarioService;

public partial class PropietariosManager
{
    public Task<Result<List<PropietarioDto>>> GetPropietarioByDocumento(string documento) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(documento))
                return [];

            var filtro = $"{documento.Trim()}%";

            return await context.Propietarios
                .AsNoTracking()
                .Where(p => EF.Functions.ILike(p.Documento, filtro))
                .OrderBy(p => p.Documento)
                .Take(20)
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
        }, "No fue posible consultar los propietarios por documento.");
}
