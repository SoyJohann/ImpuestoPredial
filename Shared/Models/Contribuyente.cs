using System.ComponentModel.DataAnnotations;
using Coactivos_Predial.Shared.Models;

namespace Coactivos_Predial.Shared.Models;

/// <summary>
/// Registro municipal de industria y comercio de un propietario.
/// Los datos de identidad (documento, tipo, nombre, teléfono y correo) viven en
/// <see cref="Propietarios"/>; aquí se guarda la información propia del registro ICA
/// que trae el reporte municipal: códigos de origen, RIT, régimen, actividad,
/// domicilio, fechas, consorcios y estado.
/// </summary>
public class Contribuyente : EntityWithTraceability
{
    public int PropietarioId { get; set; }

    public Propietarios Propietario { get; set; } = null!;

    /// <summary>Código de agrupación del reporte municipal de origen (columna Agrupación).</summary>
    [StringLength(3)]
    public string? CodigoAgrupacion { get; set; }

    /// <summary>Código interno de tercero del sistema municipal; clave de la importación (columna Tercero).</summary>
    [StringLength(6)]
    public string? CodigoTercero { get; set; }

    /// <summary>Dígito heredado del reporte municipal (columna Dígito). No es el dígito de verificación de la DIAN.</summary>
    [StringLength(2)]
    public string? DigitoLegacy { get; set; }

    /// <summary>
    /// Nombre del contribuyente tal como viene en el reporte (columna Contribuyente).
    /// Se conserva también en <see cref="Propietarios.Nombre"/>; si el reporte no trae
    /// nombre se usa el del propietario. No es el nombre comercial del establecimiento.
    /// </summary>
    [StringLength(150)]
    public string? NombreComercial { get; set; }

    /// <summary>Matrícula de cámara de comercio. El reporte ICA no la trae; queda para registro manual.</summary>
    [StringLength(30)]
    public string? MatriculaMercantil { get; set; }

    /// <summary>Código CIIU de la actividad económica. El reporte ICA no lo trae; la columna Tipo actividad se guarda en <see cref="TipoActividad"/>.</summary>
    [StringLength(10)]
    public string? ActividadEconomica { get; set; }   // código CIIU

    /// <summary>Categorías de actividad declaradas ante el municipio (columna Tipo actividad).</summary>
    public TipoActividad TipoActividad { get; set; } = TipoActividad.Ninguna;

    /// <summary>Régimen tributario declarado ante el municipio (columna Régimen).</summary>
    public RegimenContribuyente? Regimen { get; set; }

    /// <summary>Registro de Información Tributaria municipal (columna Rit). No es RUT ni matrícula mercantil.</summary>
    [StringLength(10)]
    public string? Rit { get; set; }

    /// <summary>Domicilio del tercero registrado para industria y comercio (columna Dirección).</summary>
    [StringLength(200)]
    public string? Direccion { get; set; }

    [StringLength(60)]
    public string? Departamento { get; set; }

    [StringLength(120)]
    public string? Municipio { get; set; }

    /// <summary>Fecha de inscripción del registro municipal de industria y comercio.</summary>
    public DateTime? FechaInscripcion { get; set; }

    public DateTime? FechaInicioActividad { get; set; }

    /// <summary>Indica si el tercero es una unión temporal o consorcio.</summary>
    public bool? EsConsorcio { get; set; }

    /// <summary>Indica si el tercero es un patrimonio autónomo.</summary>
    public bool? EsPatrimonioAutonomo { get; set; }

    public EstadoContribuyente Estado { get; set; } = EstadoContribuyente.Activo;

    public ICollection<Documentos> Documentos { get; set; } = new List<Documentos>();
}

/// <summary>
/// Estados posibles de un contribuyente.
/// </summary>
public enum EstadoContribuyente
{
    /// <summary>Contribuyente activo y operando.</summary>
    Activo = 1,

    /// <summary>Contribuyente dado de bajo o cerrado.</summary>
    Cerrado = 2,

    /// <summary>Inscripción inactiva en el registro municipal.</summary>
    Inactivo = 3
}

/// <summary>
/// Naturaleza de la persona propietaria o contribuyente.
/// </summary>
public enum TipoPersona
{
    /// <summary>Persona natural.</summary>
    Natural = 1,

    /// <summary>Persona jurídica.</summary>
    Juridica = 2
}

/// <summary>
/// Régimen tributario declarado ante el municipio.
/// </summary>
public enum RegimenContribuyente
{
    /// <summary>No responsable de IVA.</summary>
    NoResponsableIva = 1,

    /// <summary>Responsable de IVA.</summary>
    ResponsableIva = 2,

    /// <summary>Gran contribuyente.</summary>
    GranContribuyente = 3,

    /// <summary>Régimen simple de tributación (RST).</summary>
    SimpleTributacion = 4
}

/// <summary>
/// Categorías de actividad de industria y comercio. Se combinan como banderas.
/// </summary>
[Flags]
public enum TipoActividad
{
    /// <summary>Sin categoría declarada.</summary>
    Ninguna = 0,

    /// <summary>Actividad industrial.</summary>
    Industrial = 1,

    /// <summary>Actividad comercial.</summary>
    Comercial = 2,

    /// <summary>Actividad de servicios.</summary>
    Servicios = 4
}

/// <summary>
/// Modelo de transferencia para contribuyentes (solo datos de la vista).
/// </summary>
public sealed record ContribuyenteDto(
    int Id,
    string? NombreComercial,
    string? MatriculaMercantil,
    string? ActividadEconomica,
    string? Direccion,
    DateTime? FechaInicioActividad,
    EstadoContribuyente Estado,
    string PropietarioNombre,
    string PropietarioDocumento,
    string? CodigoAgrupacion = null,
    string? CodigoTercero = null,
    string? DigitoLegacy = null,
    string? Rit = null,
    RegimenContribuyente? Regimen = null,
    TipoActividad TipoActividad = TipoActividad.Ninguna,
    string? Departamento = null,
    string? Municipio = null,
    DateTime? FechaInscripcion = null,
    bool? EsConsorcio = null,
    bool? EsPatrimonioAutonomo = null,
    string? PropietarioTelefono = null,
    string? PropietarioCorreo = null,
    TipoPersona? PropietarioTipoPersona = null,
    string? PropietarioTipoDocumento = null
);