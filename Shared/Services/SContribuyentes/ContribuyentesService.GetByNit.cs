using Coactivos_Predial.Shared.Models;
using Coactivos_Predial.Shared.Services.Common;
using Microsoft.EntityFrameworkCore;

namespace Coactivos_Predial.Shared.Services.SContribuyentes;

public partial class ContribuyentesService
{
    public async Task<Result<List<ContribuyenteDto>>> GetByNit(string nit)
    {
        if (string.IsNullOrWhiteSpace(nit))
        {
            return Result<List<ContribuyenteDto>>.Fail("El NIT no puede estar vacío.", ResultErrorType.Validation);
        }

        return await ResultExecution.ExecuteAsync(async () =>
        {
            // Se descarta el dígito de verificación escrito con guion (860016610-3 -> 860016610)
            var termino = nit.Split('-')[0].Trim();

            if (termino.Length == 0)
            {
                return new List<ContribuyenteDto>();
            }

            return await tenantDbContext.Contribuyentes
                .AsNoTracking()
                .Where(contribuyente =>
                    contribuyente.IsActive
                    && contribuyente.Propietario.Documento.StartsWith(termino))
                .OrderBy(contribuyente => contribuyente.Propietario.Documento)
                .ThenBy(contribuyente => contribuyente.Id)
                .Take(20)
                .Select(contribuyente => new ContribuyenteDto(
                    contribuyente.Id,
                    contribuyente.NombreComercial,
                    contribuyente.MatriculaMercantil,
                    contribuyente.ActividadEconomica,
                    contribuyente.Direccion,
                    contribuyente.FechaInicioActividad,
                    contribuyente.Estado,
                    contribuyente.Propietario.Nombre,
                    contribuyente.Propietario.Documento,
                    contribuyente.CodigoAgrupacion,
                    contribuyente.CodigoTercero,
                    contribuyente.DigitoLegacy,
                    contribuyente.Rit,
                    contribuyente.Regimen,
                    contribuyente.TipoActividad,
                    contribuyente.Departamento,
                    contribuyente.Municipio,
                    contribuyente.FechaInscripcion,
                    contribuyente.EsConsorcio,
                    contribuyente.EsPatrimonioAutonomo,
                    contribuyente.Propietario.Telefono,
                    contribuyente.Propietario.Correo,
                    contribuyente.Propietario.TipoPersona,
                    contribuyente.Propietario.TipoIdentificacion.Nombre))
                .ToListAsync();
        }, "No fue posible consultar los contribuyentes.");
    }

    /// <summary>
    /// Deja solo los dígitos del documento y elimina ceros a la izquierda, igual que
    /// la normalización usada al importar. También descarta un dígito de verificación
    /// escrito después de un guion.
    /// </summary>
    private static string NormalizarTerminoBusqueda(string? nit)
    {
        var baseDocumento = (nit ?? string.Empty).Split('-')[0];
        var digitos = new string(baseDocumento.Where(char.IsDigit).ToArray());
        return digitos.TrimStart('0');
    }
}
