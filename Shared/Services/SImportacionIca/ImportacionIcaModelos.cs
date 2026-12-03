using Coactivos_Predial.Shared.Models;

namespace Coactivos_Predial.Shared.Services.SImportacionIca;

/// <summary>Grupo exclusivo al que pertenece cada fila del archivo.</summary>
public enum GrupoFilaIca
{
    /// <summary>Coincide con un propietario existente y se puede importar.</summary>
    Automatica = 1,

    /// <summary>Requiere confirmación explícita antes de vincularse.</summary>
    Revision = 2,

    /// <summary>No existe el propietario y la fila trae nombre para crearlo.</summary>
    Nueva = 3,

    /// <summary>No se puede importar.</summary>
    Rechazada = 4
}

/// <summary>Códigos de advertencia que no impiden la importación.</summary>
public enum CodigoAdvertenciaIca
{
    FechaVacia,
    FechaInvalida,
    FechaFutura,
    CorreoInvalido,
    TelefonoInvalido,
    NombreDistinto,
    PosiblePersonaDistinta,
    TipoHeredado,
    TipoIdentificacionDistinto,
    ConsorcioDual,
    FueraDelMunicipio,
    TipoActividadDesconocida,
    RegimenDesconocido,
    PersonaDesconocida,
    EstadoDesconocido,
    SinRit,
    SinDireccion,
    SinActividad
}

/// <summary>Advertencia asociada a una fila. No contiene datos personales en el código.</summary>
public sealed record AdvertenciaIca(CodigoAdvertenciaIca Codigo, string Mensaje);

/// <summary>Fecha leída del archivo, con la causa cuando no se pudo interpretar.</summary>
public sealed record ValorFechaIca(DateTime? Fecha, bool Invalida, bool Vacia)
{
    public static ValorFechaIca SinValor() => new(null, false, true);

    public static ValorFechaIca Invalido() => new(null, true, false);

    public static ValorFechaIca ConValor(DateTime fecha) => new(fecha, false, false);
}

/// <summary>Propietario existente que participa en el cruce.</summary>
public sealed record PropietarioIca(
    int Id,
    int TipoId,
    string Documento,
    string Nombre,
    string? Telefono,
    string? Correo,
    TipoPersona? TipoPersona);

/// <summary>Contribuyente ya registrado, usado para la idempotencia.</summary>
public sealed record ContribuyenteIca(
    int Id,
    int PropietarioId,
    string? CodigoAgrupacion,
    string? CodigoTercero,
    string? NombreComercial,
    string? DigitoLegacy,
    string? Rit,
    string? Direccion,
    RegimenContribuyente? Regimen,
    TipoActividad TipoActividad,
    bool? EsConsorcio,
    bool? EsPatrimonioAutonomo,
    string? Departamento,
    string? Municipio,
    DateTime? FechaInscripcion,
    DateTime? FechaInicioActividad,
    EstadoContribuyente Estado,
    bool IsActive);

/// <summary>Detalle de una fila para la vista previa y los listados exportables.</summary>
public sealed record FilaImportacionIcaDto(
    int NumeroFila,
    string? CodigoAgrupacion,
    string? CodigoTercero,
    GrupoFilaIca Grupo,
    string Motivo,
    IReadOnlyList<AdvertenciaIca> Advertencias,
    bool RequiereConfirmacion,
    bool DiscrepanciaNombre,
    bool EsActualizacion,
    bool SinCambios,
    IReadOnlyList<string> Cambios,
    int? PropietarioId,
    string? PropietarioNombre,
    string? PropietarioDocumento,
    bool PropietarioNuevo,
    string? Documento,
    string? TipoDocumento,
    int TipoId,
    string? Nombre,
    string? NombreComercial,
    string? DigitoLegacy,
    string? Rit,
    RegimenContribuyente? Regimen,
    TipoActividad TipoActividad,
    bool? EsConsorcio,
    bool? EsPatrimonioAutonomo,
    string? Direccion,
    string? Departamento,
    string? Municipio,
    string? Telefono,
    string? Correo,
    TipoPersona? TipoPersona,
    DateTime? FechaInscripcion,
    DateTime? FechaInicioActividad,
    EstadoContribuyente Estado,
    bool IsActive)
{
    public bool TieneAdvertencias => Advertencias.Count > 0;
}

/// <summary>Conteos de la vista previa. Los cuatro grupos son exclusivos y suman el total.</summary>
public sealed record ResumenImportacionIca(
    int TotalFilas,
    int Automaticas,
    int Revision,
    int Nuevas,
    int Rechazadas,
    int DiscrepanciasNombre,
    int RequierenConfirmacion,
    int PropietariosReutilizados,
    int PropietariosNuevos,
    int ContribuyentesNuevos,
    int ContribuyentesActualizados,
    int SinCambios,
    int FilasConAdvertencias,
    int Advertencias)
{
    public bool Cuadra => Automaticas + Revision + Nuevas + Rechazadas == TotalFilas;
}

/// <summary>Resultado completo del análisis previo.</summary>
public sealed record PreviewImportacionIca(
    string NombreArchivo,
    string HashSha256,
    ResumenImportacionIca Resumen,
    IReadOnlyList<FilaImportacionIcaDto> Filas,
    IReadOnlyList<FilaImportacionIcaDto> Rechazadas,
    IReadOnlyList<FilaImportacionIcaDto> Revision,
    IReadOnlyList<FilaImportacionIcaDto> Discrepancias);

/// <summary>Resultado de la confirmación.</summary>
public sealed record ResultadoImportacionIca(
    int FilasImportadas,
    int FilasOmitidas,
    int PropietariosCreados,
    int PropietariosReutilizados,
    int ContribuyentesCreados,
    int ContribuyentesActualizados,
    int SinCambios,
    string HashSha256);

/// <summary>Fila leída del archivo, todavía sin normalizar.</summary>
public sealed record FilaCrudaIca(
    int NumeroFila,
    string Agrupacion,
    string Tercero,
    string TipoDocumento,
    string Nit,
    string Digito,
    string Contribuyente,
    string Persona,
    string Regimen,
    string Direccion,
    string Rit,
    string Email,
    string Telefono,
    string Departamento,
    string Municipio,
    ValorFechaIca FechaInscripcion,
    ValorFechaIca FechaInicio,
    string ConsorcioUnion,
    string ConsorcioPatrimonio,
    string Estado,
    string TipoActividad);

/// <summary>Contenido leído de la primera hoja del libro.</summary>
public sealed record LecturaXlsxIca(
    string NombreHoja,
    IReadOnlyList<FilaCrudaIca> Filas,
    IReadOnlyList<string> ColumnasIgnoradas);
