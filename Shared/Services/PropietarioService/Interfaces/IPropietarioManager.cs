using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Services.SPropietarios.Responses;

namespace Coactivos_Predial.Shared.Services.PropietarioService.Interfaces;

public interface IPropietarioManager
{
    Task<Result> Add(PropietarioDto infractor);

    Task<Result<List<PropietarioDto>>> GetByDocumento(string cedula);

    Task<Result<List<PropietarioDto>>> GetByCodigoPredial(string codigo);
    
    Task<Result<PropietarioDto?>> GetById(int id);

    Task<Result<List<PropietarioDto>>> GetAll();
    Task<Result> Update(PropietarioDto infractor);
}
