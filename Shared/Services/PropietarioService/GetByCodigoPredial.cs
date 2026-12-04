using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Services.SPropietarios.Responses;

namespace Coactivos_Predial.Shared.Services.PropietarioService;

public partial class PropietariosManager
{
    public Task<Result<List<PropietarioDto>>> GetByCodigoPredial(string codigo) =>
        throw new NotImplementedException();
}
