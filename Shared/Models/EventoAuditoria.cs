using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Coactivos_Predial.Shared.Models;

/// <summary>
/// Registro inmutable de una acción realizada por un usuario sobre el sistema.
/// Permite responder quién consultó, cargó, descargó, reclasificó o eliminó un documento.
/// </summary>
[Table("EventosAuditoria")]
public class EventoAuditoria
{
    [Key]
    [Column("Id")]
    public long Id { get; set; }

    [Column("UsuarioId")]
    public int? UsuarioId { get; set; }

    [Column("UsuarioNombre")]
    public string? UsuarioNombre { get; set; }

    /// <summary>Acción realizada: Consultar, Crear, Ver, Descargar, Eliminar, Reclasificar.</summary>
    [Column("Accion")]
    public string Accion { get; set; } = string.Empty;

    /// <summary>Entidad afectada: Documento, Predio, Contribuyente, Usuario, Parametro.</summary>
    [Column("Entidad")]
    public string Entidad { get; set; } = string.Empty;

    [Column("EntidadId")]
    public string? EntidadId { get; set; }

    [Column("Detalle")]
    public string? Detalle { get; set; }

    [Column("Ip")]
    public string? Ip { get; set; }

    [Column("Fecha", TypeName = "timestamp with time zone")]
    public DateTime Fecha { get; set; } = DateTime.UtcNow;
}
