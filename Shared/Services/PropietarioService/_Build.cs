using Coactivos_Predial.Shared.AppDbContext;
using Coactivos_Predial.Shared.Services.PropietarioService.Interfaces;

namespace Coactivos_Predial.Shared.Services.PropietarioService;

/// <summary>Acceso a los datos de propietarios. Solo resuelve la conexión del tenant.</summary>
public partial class PropietariosManager(TenantDbContext context) : IPropietarioManager;
