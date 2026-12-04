using Coactivos_Predial.Shared.Services.Common;
using Coactivos_Predial.Shared.Services.SPropietarios.Responses;

namespace Coactivos_Predial.Shared.Services.PropietarioService;

public partial class PropietariosManager
{
    public Task<Result<PropietarioDto?>> GetInfractorById(int id) =>
        ResultExecution.ExecuteAsync(async () =>
        {
            await using var con = await context.CreateOpenAsync();
            const string query = "SELECT * FROM propietarios WHERE id = @id";
            return await con.QueryFirstOrDefaultAsync<PropietarioDto>(query, new { id });
        }, "No fue posible consultar el propietario.");
}
