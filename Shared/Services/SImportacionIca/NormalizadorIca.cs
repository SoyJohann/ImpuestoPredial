using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Coactivos_Predial.Shared.Models;

namespace Coactivos_Predial.Shared.Services.SImportacionIca;

/// <summary>
/// Normaliza los valores del reporte municipal. Las tildes y la eñe se pliegan
/// solo para comparar; los textos que se guardan conservan su escritura original.
/// </summary>
public static partial class NormalizadorIca
{
    private static readonly string[] FormatosFecha =
    [
        "dd/MM/yyyy",
        "d/M/yyyy",
        "dd-MM-yyyy",
        "d-M-yyyy",
        "yyyy-MM-dd",
        "yyyy/MM/dd"
    ];

    /// <summary>Deja solo dígitos y quita los ceros a la izquierda.</summary>
    public static string? NormalizarDocumento(string? valor)
    {
        var digitos = SoloDigitos(valor);
        digitos = digitos.TrimStart('0');
        return digitos.Length == 0 ? null : digitos;
    }

    /// <summary>Documento sin su último dígito, candidato a dígito de verificación.</summary>
    public static string? DocumentoSinUltimoDigito(string? valor)
    {
        var digitos = SoloDigitos(valor).TrimStart('0');
        if (digitos.Length < 10)
        {
            return null;
        }

        var recortado = digitos[..^1];
        return recortado.Length == 0 ? null : recortado;
    }

    /// <summary>Parte anterior al guion, cuando el documento trae el dígito separado.</summary>
    public static string? DocumentoAntesDeGuion(string? valor)
    {
        var indice = valor?.IndexOf('-') ?? -1;
        if (indice <= 0)
        {
            return null;
        }

        return NormalizarDocumento(valor![..indice]);
    }

    /// <summary>Pliega tildes y eñe, unifica mayúsculas y colapsa separadores.</summary>
    public static string Plegar(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
        {
            return string.Empty;
        }

        var descompuesto = valor.Normalize(NormalizationForm.FormD);
        var constructor = new StringBuilder(descompuesto.Length);

        foreach (var caracter in descompuesto)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(caracter) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            constructor.Append(char.IsLetterOrDigit(caracter)
                ? char.ToUpperInvariant(caracter)
                : ' ');
        }

        return EspaciosRegex().Replace(constructor.ToString(), " ").Trim();
    }

    /// <summary>Texto para guardar: recorta y colapsa espacios, sin cambiar tildes.</summary>
    public static string? LimpiarTexto(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
        {
            return null;
        }

        return EspaciosRegex().Replace(valor.Trim(), " ");
    }

    /// <summary>Compara dos nombres plegados.</summary>
    public static bool NombresCoinciden(string? primero, string? segundo) =>
        string.Equals(Plegar(primero), Plegar(segundo), StringComparison.Ordinal);

    /// <summary>Indica si dos nombres no comparten ninguna palabra plegada.</summary>
    public static bool NombresSinPalabrasComunes(string? primero, string? segundo)
    {
        var primeras = Palabras(primero);
        var segundas = Palabras(segundo);
        return primeras.Count > 0 && segundas.Count > 0 && !primeras.Overlaps(segundas);
    }

    public static (TipoActividad Valor, bool Desconocida) InterpretarTipoActividad(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
        {
            return (TipoActividad.Ninguna, false);
        }

        var resultado = TipoActividad.Ninguna;
        var desconocida = false;

        foreach (var token in valor.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (Plegar(token))
            {
                case "INDUSTRIAL":
                    resultado |= TipoActividad.Industrial;
                    break;
                case "COMERCIAL":
                    resultado |= TipoActividad.Comercial;
                    break;
                case "SERVICIOS":
                    resultado |= TipoActividad.Servicios;
                    break;
                default:
                    desconocida = true;
                    break;
            }
        }

        return (resultado, desconocida);
    }

    public static RegimenContribuyente? InterpretarRegimen(string? valor) =>
        Plegar(valor) switch
        {
            "NO RESPONSABLE DE IVA" => RegimenContribuyente.NoResponsableIva,
            "RESPONSABLE DE IVA" => RegimenContribuyente.ResponsableIva,
            "GRAN CONTRIBUYENTE" => RegimenContribuyente.GranContribuyente,
            "REGIMEN SIMPLE TRIBUTACION RST" => RegimenContribuyente.SimpleTributacion,
            "REGIMEN SIMPLE DE TRIBUTACION RST" => RegimenContribuyente.SimpleTributacion,
            _ => null
        };

    public static EstadoContribuyente? InterpretarEstado(string? valor) =>
        Plegar(valor) switch
        {
            "ACTIVO" => EstadoContribuyente.Activo,
            "INACTIVO" => EstadoContribuyente.Inactivo,
            "CERRADO" => EstadoContribuyente.Cerrado,
            _ => null
        };

    public static TipoPersona? InterpretarPersona(string? valor) =>
        Plegar(valor) switch
        {
            "NATURAL" => TipoPersona.Natural,
            "JURIDICA" => TipoPersona.Juridica,
            _ => null
        };

    public static bool? InterpretarSiNo(string? valor) =>
        Plegar(valor) switch
        {
            "SI" => true,
            "NO" => false,
            _ => null
        };

    /// <summary>Valida un correo con una regla simple, suficiente para detectar el error del archivo.</summary>
    public static bool CorreoValido(string valor)
    {
        var partes = valor.Split('@');
        if (partes.Length != 2)
        {
            return false;
        }

        var local = partes[0];
        var dominio = partes[1];
        return local.Length > 0
               && dominio.Length > 3
               && dominio.Contains('.')
               && !dominio.StartsWith('.')
               && !dominio.EndsWith('.')
               && !valor.Any(char.IsWhiteSpace);
    }

    /// <summary>Un teléfono válido solo admite dígitos, espacios, guiones y paréntesis.</summary>
    public static bool TelefonoValido(string valor)
    {
        var digitos = 0;
        foreach (var caracter in valor)
        {
            if (char.IsDigit(caracter))
            {
                digitos++;
                continue;
            }

            if (caracter is ' ' or '-' or '(' or ')' or '+')
            {
                continue;
            }

            return false;
        }

        return digitos >= 7;
    }

    /// <summary>Convierte el serial de Excel o un texto de fecha.</summary>
    public static ValorFechaIca InterpretarFecha(string? texto, double? serial)
    {
        if (serial is { } numero)
        {
            try
            {
                return ValorFechaIca.ConValor(DateTime.FromOADate(numero));
            }
            catch (ArgumentException)
            {
                return ValorFechaIca.Invalido();
            }
            catch (OverflowException)
            {
                return ValorFechaIca.Invalido();
            }
        }

        if (string.IsNullOrWhiteSpace(texto))
        {
            return ValorFechaIca.SinValor();
        }

        var limpio = texto.Trim();
        if (DateTime.TryParseExact(limpio, FormatosFecha, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var fecha))
        {
            return ValorFechaIca.ConValor(fecha);
        }

        if (double.TryParse(limpio, NumberStyles.Float, CultureInfo.InvariantCulture, out var serialTexto))
        {
            return InterpretarFecha(null, serialTexto);
        }

        return ValorFechaIca.Invalido();
    }

    /// <summary>Convierte el estado del archivo en un estado del modelo y una advertencia si no se reconoce.</summary>
    public static (EstadoContribuyente Estado, bool Desconocido, bool Inactivo) InterpretarEstadoConAviso(string? valor)
    {
        var estado = InterpretarEstado(valor);
        return estado switch
        {
            EstadoContribuyente.Activo => (EstadoContribuyente.Activo, false, false),
            EstadoContribuyente.Inactivo => (EstadoContribuyente.Inactivo, false, true),
            EstadoContribuyente.Cerrado => (EstadoContribuyente.Cerrado, false, false),
            _ => (EstadoContribuyente.Activo, true, false)
        };
    }

    private static HashSet<string> Palabras(string? valor) =>
        Plegar(valor).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

    private static string SoloDigitos(string? valor) =>
        valor is null ? string.Empty : new string(valor.Where(char.IsDigit).ToArray());

    [GeneratedRegex(@"\s+")]
    private static partial Regex EspaciosRegex();
}
