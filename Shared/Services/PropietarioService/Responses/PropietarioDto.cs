using Coactivos_Predial.Shared.Models;

namespace Coactivos_Predial.Shared.Services.SPropietarios.Responses;

/// <summary>Datos de un propietario para creación, edición y consultas.</summary>
public sealed record PropietarioDto
{
    public int Id { get; set; }
    public string Documento { get; set; } = string.Empty;
    public int TipoId { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public TipoPersona? TipoPersona { get; set; }
    public string? EstadoCivil { get; set; }
    public string? Telefono { get; set; }
    public string? Correo { get; set; }
    public bool? Fallecido { get; set; }
    public string? TipoNombre { get; set; }
}