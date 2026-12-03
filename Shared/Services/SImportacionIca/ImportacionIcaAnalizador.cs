using System.Security.Cryptography;
using Coactivos_Predial.Shared.Models;
using Coactivos_Predial.Shared.Services.Common;

namespace Coactivos_Predial.Shared.Services.SImportacionIca;

/// <summary>
/// Analiza el reporte municipal sin escribir en la base. Clasifica cada fila en un
/// único grupo y deja el plan completo que luego aplica el servicio de importación.
/// </summary>
public sealed class ImportacionIcaAnalizador
{
    private const int MaximoArchivo = 10 * 1024 * 1024;
    private const string AgrupacionPorDefecto = "001";

    public Result<PreviewImportacionIca> Analizar(
        byte[] archivo,
        string nombreArchivo,
        IReadOnlyList<PropietarioIca> propietarios,
        IReadOnlyList<ContribuyenteIca> contribuyentes,
        int tipoCedulaExtranjeriaId,
        DateTime? hoy = null)
    {
        if (archivo.Length == 0)
        {
            return Result<PreviewImportacionIca>.Fail(
                "El archivo está vacío.", ResultErrorType.Validation);
        }

        if (archivo.Length > MaximoArchivo)
        {
            return Result<PreviewImportacionIca>.Fail(
                "El archivo supera el tamaño máximo de 10 MB.", ResultErrorType.Validation);
        }

        if (tipoCedulaExtranjeriaId <= 0)
        {
            return Result<PreviewImportacionIca>.Fail(
                "No existe el tipo de identificación CEDULA DE EXTRANJERIA.", ResultErrorType.Validation);
        }

        var lectura = LectorXlsxIca.Leer(archivo);
        if (lectura.Value is not { } contenido)
        {
            return Result<PreviewImportacionIca>.Fail(lectura.Error!, lectura.Type);
        }

        var crudas = contenido.Filas;
        if (crudas.Count == 0)
        {
            return Result<PreviewImportacionIca>.Fail(
                "El archivo no contiene filas de datos.", ResultErrorType.Validation);
        }

        var fechaBase = (hoy ?? DateTime.Today).Date;
        var indice = new IndicePropietarios(propietarios);
        var porId = propietarios.DistinctBy(propietario => propietario.Id)
            .ToDictionary(propietario => propietario.Id);
        var porClave = contribuyentes
            .Where(contribuyente => !string.IsNullOrWhiteSpace(contribuyente.CodigoAgrupacion)
                                    && !string.IsNullOrWhiteSpace(contribuyente.CodigoTercero))
            .GroupBy(contribuyente => Clave(
                contribuyente.CodigoAgrupacion!.Trim(),
                contribuyente.CodigoTercero!.Trim()))
            .ToDictionary(grupo => grupo.Key, grupo => grupo.ToList(), StringComparer.Ordinal);

        var tercerosVistos = new HashSet<string>(StringComparer.Ordinal);
        var documentosVistos = new HashSet<string>(StringComparer.Ordinal);
        var filas = new List<FilaImportacionIcaDto>(crudas.Count);

        foreach (var cruda in crudas)
        {
            filas.Add(Clasificar(
                cruda, indice, porId, porClave, tercerosVistos, documentosVistos,
                tipoCedulaExtranjeriaId, fechaBase));
        }

        var resumen = ConstruirResumen(filas);
        var hash = Convert.ToHexString(SHA256.HashData(archivo)).ToLowerInvariant();
        var nombre = LimpiarNombreArchivo(nombreArchivo);

        return Result<PreviewImportacionIca>.Ok(new PreviewImportacionIca(
            nombre,
            hash,
            resumen,
            filas,
            filas.Where(fila => fila.Grupo == GrupoFilaIca.Rechazada).ToList(),
            filas.Where(fila => fila.Grupo == GrupoFilaIca.Revision).ToList(),
            filas.Where(fila => fila.Grupo == GrupoFilaIca.Automatica && fila.DiscrepanciaNombre).ToList()));
    }

    private static FilaImportacionIcaDto Clasificar(
        FilaCrudaIca cruda,
        IndicePropietarios indice,
        IReadOnlyDictionary<int, PropietarioIca> porId,
        IReadOnlyDictionary<string, List<ContribuyenteIca>> porClave,
        HashSet<string> tercerosVistos,
        HashSet<string> documentosVistos,
        int tipoCedulaExtranjeriaId,
        DateTime hoy)
    {
        var plan = new PlanFila { NumeroFila = cruda.NumeroFila };
        var advertencias = plan.Advertencias;
        var nombre = NormalizadorIca.LimpiarTexto(cruda.Contribuyente);
        plan.Nombre = nombre;

        var agrupacion = NormalizarAgrupacion(cruda.Agrupacion);
        if (agrupacion is null)
        {
            return Rechazar(plan, "Código de agrupación inválido.", nombre, tipoDocumento: null, documento: null);
        }

        var tercero = NormalizarTercero(cruda.Tercero);
        if (tercero is null)
        {
            return Rechazar(plan, "Código de tercero inválido.", nombre, tipoDocumento: null, documento: null);
        }

        plan.CodigoAgrupacion = agrupacion;
        plan.CodigoTercero = tercero;

        var tipo = MapearTipo(cruda.TipoDocumento, tipoCedulaExtranjeriaId);
        if (tipo is null)
        {
            return Rechazar(plan, "Tipo de documento no reconocido.", nombre, cruda.TipoDocumento, null);
        }

        plan.TipoId = tipo.IdPrincipal;
        plan.TipoDocumento = tipo.Nombre;
        var documento = NormalizadorIca.NormalizarDocumento(cruda.Nit);
        if (documento is null || documento.Length < 5)
        {
            return Rechazar(plan, "Documento ausente o con menos de 5 dígitos.", nombre, tipo.Nombre, documento);
        }

        plan.Documento = documento;

        if (!tercerosVistos.Add(tercero))
        {
            return Rechazar(plan, "Código de tercero duplicado en el archivo.", nombre, tipo.Nombre, documento);
        }

        if (!documentosVistos.Add($"{tipo.IdPrincipal}:{documento}"))
        {
            return Rechazar(plan, "Documento duplicado en el archivo con distinto tercero.", nombre, tipo.Nombre, documento);
        }

        var clave = Clave(agrupacion, tercero);
        var existentes = porClave.GetValueOrDefault(clave);
        if (existentes is { Count: > 1 })
        {
            return Rechazar(plan, "El código de tercero está repetido en la base de datos.", nombre, tipo.Nombre, documento);
        }

        var existente = existentes?.FirstOrDefault();
        if (existente is not null)
        {
            var propietarioExistente = porId.GetValueOrDefault(existente.PropietarioId);
            if (propietarioExistente is null)
            {
                return Rechazar(plan, "El contribuyente existente no tiene propietario asociado.", nombre, tipo.Nombre, documento);
            }

            var documentoPropietario = NormalizadorIca.NormalizarDocumento(propietarioExistente.Documento);
            var tipoCompatible = propietarioExistente.TipoId == tipo.IdPrincipal
                                 || tipo.Compatibles.Contains(propietarioExistente.TipoId);
            var documentoCoincide = documentoPropietario == documento
                                    || VarianteDeDocumento(cruda.Nit, documento, documentoPropietario);
            var mismoNombre = nombre is not null
                              && NormalizadorIca.NombresCoinciden(nombre, propietarioExistente.Nombre);

            if (!documentoCoincide)
            {
                return Rechazar(plan, "El código de tercero ya está asociado a otro documento.", nombre, tipo.Nombre, documento);
            }

            if (!tipoCompatible && !mismoNombre)
            {
                advertencias.Add(new AdvertenciaIca(
                    CodigoAdvertenciaIca.TipoIdentificacionDistinto,
                    "El tipo de identificación del propietario difiere del reporte; se conserva el registrado."));
            }

            plan.Grupo = GrupoFilaIca.Automatica;
            plan.Motivo = "Actualiza el contribuyente ya registrado.";
            plan.EsActualizacion = true;
            plan.PropietarioId = propietarioExistente.Id;
            plan.PropietarioNombre = propietarioExistente.Nombre;
            plan.PropietarioDocumento = propietarioExistente.Documento;
            plan.DiscrepanciaNombre = nombre is not null
                                      && !NormalizadorIca.NombresCoinciden(nombre, propietarioExistente.Nombre);
            CompletarDatos(plan, cruda, existente, propietarioExistente, hoy);
            return plan.ToDto();
        }

        var compatibles = tipo.Compatibles;
        var exactos = compatibles
            .SelectMany(tipoId => indice.Exactos(tipoId, documento))
            .DistinctBy(propietario => propietario.Id)
            .ToList();

        if (exactos.Count > 1)
        {
            return Rechazar(plan, "El documento coincide con más de un propietario.", nombre, tipo.Nombre, documento);
        }

        if (exactos.Count == 1)
        {
            var propietario = exactos[0];
            plan.Grupo = GrupoFilaIca.Automatica;
            plan.Motivo = "Coincide con el propietario existente.";
            plan.PropietarioId = propietario.Id;
            plan.PropietarioNombre = propietario.Nombre;
            plan.PropietarioDocumento = propietario.Documento;

            var evaluacion = EvaluarNombre(propietario, nombre, advertencias);
            plan.DiscrepanciaNombre = evaluacion.Discrepancia;
            plan.RequiereConfirmacion = evaluacion.RequiereConfirmacion;
            if (evaluacion.Motivo is not null)
            {
                plan.Motivo = evaluacion.Motivo;
            }

            CompletarDatos(plan, cruda, null, propietario, hoy);
            return plan.ToDto();
        }

        // El tipo 0 es un catálogo heredado: solo se acepta si el nombre coincide.
        var heredados = nombre is null
            ? []
            : indice.Exactos(0, documento)
                .Where(propietario => NormalizadorIca.NombresCoinciden(nombre, propietario.Nombre))
                .DistinctBy(propietario => propietario.Id)
                .ToList();

        if (heredados.Count > 1)
        {
            return Rechazar(plan, "El documento coincide con más de un propietario heredado.", nombre, tipo.Nombre, documento);
        }

        if (heredados.Count == 1)
        {
            var propietario = heredados[0];
            plan.Grupo = GrupoFilaIca.Automatica;
            plan.Motivo = "Coincide por nombre con un propietario de tipo heredado.";
            plan.PropietarioId = propietario.Id;
            plan.PropietarioNombre = propietario.Nombre;
            plan.PropietarioDocumento = propietario.Documento;
            advertencias.Add(new AdvertenciaIca(
                CodigoAdvertenciaIca.TipoHeredado,
                "El propietario usa un tipo de identificación heredado (0)."));
            CompletarDatos(plan, cruda, null, propietario, hoy);
            return plan.ToDto();
        }

        if (nombre is not null)
        {
            var otrosTipos = indice.PorDocumento(documento)
                .Where(propietario => propietario.TipoId != 0
                                      && !compatibles.Contains(propietario.TipoId)
                                      && NormalizadorIca.NombresCoinciden(nombre, propietario.Nombre))
                .DistinctBy(propietario => propietario.Id)
                .ToList();

            if (otrosTipos.Count > 1)
            {
                plan.Grupo = GrupoFilaIca.Revision;
                plan.Motivo = "El documento existe con otro tipo de identificación y hay más de un candidato.";
                plan.RequiereConfirmacion = true;
                CompletarDatos(plan, cruda, null, null, hoy);
                return plan.ToDto();
            }

            if (otrosTipos.Count == 1)
            {
                var propietario = otrosTipos[0];
                plan.Grupo = GrupoFilaIca.Revision;
                plan.Motivo = "El documento existe con otro tipo de identificación y el nombre coincide.";
                plan.RequiereConfirmacion = true;
                plan.PropietarioId = propietario.Id;
                plan.PropietarioNombre = propietario.Nombre;
                plan.PropietarioDocumento = propietario.Documento;
                CompletarDatos(plan, cruda, null, propietario, hoy);
                return plan.ToDto();
            }
        }

        var variantes = new List<(PropietarioIca Propietario, string Motivo)>();
        const string MotivoDigitoArchivo = "El documento del archivo trae un dígito adicional; requiere revisión.";
        const string MotivoDigitoPropietario = "El propietario existente trae un dígito adicional; requiere revisión.";
        const string MotivoGuionArchivo = "El documento del archivo trae un sufijo después del guion; requiere revisión.";
        const string MotivoGuionPropietario = "El propietario existente trae un sufijo después del guion; requiere revisión.";

        var sinUltimoDigito = NormalizadorIca.DocumentoSinUltimoDigito(documento);
        var antesDeGuion = NormalizadorIca.DocumentoAntesDeGuion(cruda.Nit);

        foreach (var tipoId in compatibles)
        {
            if (sinUltimoDigito is not null && sinUltimoDigito != documento)
            {
                variantes.AddRange(indice.Exactos(tipoId, sinUltimoDigito)
                    .Select(propietario => (propietario, MotivoDigitoArchivo)));
            }

            if (antesDeGuion is not null && antesDeGuion != documento)
            {
                variantes.AddRange(indice.Exactos(tipoId, antesDeGuion)
                    .Select(propietario => (propietario, MotivoGuionArchivo)));
            }

            variantes.AddRange(indice.Variantes(tipoId, documento)
                .Select(propietario => (propietario, MotivoDigitoPropietario)));

            if (antesDeGuion is not null)
            {
                variantes.AddRange(indice.Variantes(tipoId, antesDeGuion)
                    .Select(propietario => (propietario, MotivoGuionPropietario)));
            }
        }

        var variantesUnicas = variantes
            .DistinctBy(variante => (variante.Propietario.Id, variante.Motivo))
            .ToList();

        if (variantesUnicas.Count > 0)
        {
            var propietariosDistintos = variantesUnicas
                .Select(variante => variante.Propietario.Id)
                .Distinct()
                .ToList();

            plan.Grupo = GrupoFilaIca.Revision;
            plan.RequiereConfirmacion = true;
            plan.Motivo = propietariosDistintos.Count == 1
                ? variantesUnicas[0].Motivo
                : "Hay más de un propietario compatible; requiere revisión manual.";

            if (propietariosDistintos.Count == 1)
            {
                var propietario = variantesUnicas[0].Propietario;
                plan.PropietarioId = propietario.Id;
                plan.PropietarioNombre = propietario.Nombre;
                plan.PropietarioDocumento = propietario.Documento;
            }

            CompletarDatos(plan, cruda, null, plan.PropietarioId is null ? null : variantesUnicas[0].Propietario, hoy);
            return plan.ToDto();
        }

        if (nombre is null)
        {
            return Rechazar(plan, "Sin nombre y sin propietario existente.", null, tipo.Nombre, documento);
        }

        plan.Grupo = GrupoFilaIca.Nueva;
        plan.Motivo = "No existe el propietario; se creará con el nombre del archivo.";
        plan.PropietarioNuevo = true;
        plan.PropietarioNombre = nombre;
        plan.PropietarioDocumento = documento;
        CompletarDatos(plan, cruda, null, null, hoy);
        return plan.ToDto();
    }

    private static FilaImportacionIcaDto Rechazar(
        PlanFila plan,
        string motivo,
        string? nombre,
        string? tipoDocumento,
        string? documento)
    {
        plan.Grupo = GrupoFilaIca.Rechazada;
        plan.Motivo = motivo;
        plan.Nombre = nombre;
        plan.TipoDocumento = tipoDocumento;
        plan.Documento = documento;
        return plan.ToDto();
    }

    private static (bool RequiereConfirmacion, bool Discrepancia, string? Motivo) EvaluarNombre(
        PropietarioIca propietario,
        string? nombre,
        List<AdvertenciaIca> advertencias)
    {
        if (nombre is null || NormalizadorIca.NombresCoinciden(nombre, propietario.Nombre))
        {
            return (false, false, null);
        }

        if (NormalizadorIca.NombresSinPalabrasComunes(nombre, propietario.Nombre))
        {
            advertencias.Add(new AdvertenciaIca(
                CodigoAdvertenciaIca.PosiblePersonaDistinta,
                "El nombre no comparte palabras con el propietario; requiere confirmación."));
            return (true, true, "El nombre no comparte palabras con el propietario; requiere confirmación.");
        }

        advertencias.Add(new AdvertenciaIca(
            CodigoAdvertenciaIca.NombreDistinto,
            "El nombre del archivo difiere del propietario existente; se conserva el de predial."));
        return (false, true, null);
    }

    private static void CompletarDatos(
        PlanFila plan,
        FilaCrudaIca cruda,
        ContribuyenteIca? existente,
        PropietarioIca? propietario,
        DateTime hoy)
    {
        var advertencias = plan.Advertencias;
        var nombre = NormalizadorIca.LimpiarTexto(cruda.Contribuyente);

        var correo = NormalizadorIca.LimpiarTexto(cruda.Email);
        if (correo is not null && !NormalizadorIca.CorreoValido(correo))
        {
            advertencias.Add(new AdvertenciaIca(
                CodigoAdvertenciaIca.CorreoInvalido,
                "El correo no tiene un formato válido."));
            correo = null;
        }

        var telefono = NormalizadorIca.LimpiarTexto(cruda.Telefono);
        if (telefono is not null && !NormalizadorIca.TelefonoValido(telefono))
        {
            advertencias.Add(new AdvertenciaIca(
                CodigoAdvertenciaIca.TelefonoInvalido,
                "El teléfono contiene caracteres no válidos."));
            telefono = null;
        }

        var fechaInscripcion = EvaluarFecha(cruda.FechaInscripcion, hoy, "inscripción", advertencias);
        var fechaInicio = EvaluarFecha(cruda.FechaInicio, hoy, "inicio de actividad", advertencias);

        var persona = NormalizadorIca.InterpretarPersona(cruda.Persona);
        if (persona is null && !string.IsNullOrWhiteSpace(cruda.Persona))
        {
            advertencias.Add(new AdvertenciaIca(
                CodigoAdvertenciaIca.PersonaDesconocida,
                "La naturaleza de la persona no se reconoce."));
        }

        var regimen = NormalizadorIca.InterpretarRegimen(cruda.Regimen);
        if (regimen is null && !string.IsNullOrWhiteSpace(cruda.Regimen))
        {
            advertencias.Add(new AdvertenciaIca(
                CodigoAdvertenciaIca.RegimenDesconocido,
                "El régimen tributario no se reconoce."));
        }

        var (tipoActividad, actividadDesconocida) = NormalizadorIca.InterpretarTipoActividad(cruda.TipoActividad);
        if (actividadDesconocida)
        {
            advertencias.Add(new AdvertenciaIca(
                CodigoAdvertenciaIca.TipoActividadDesconocida,
                "Una de las categorías de actividad no se reconoce."));
        }

        var (estado, estadoDesconocido, _) = NormalizadorIca.InterpretarEstadoConAviso(cruda.Estado);
        if (estadoDesconocido)
        {
            advertencias.Add(new AdvertenciaIca(
                CodigoAdvertenciaIca.EstadoDesconocido,
                "El estado del contribuyente no se reconoce."));
        }

        var consorcio = NormalizadorIca.InterpretarSiNo(cruda.ConsorcioUnion);
        var patrimonio = NormalizadorIca.InterpretarSiNo(cruda.ConsorcioPatrimonio);
        if (consorcio == true && patrimonio == true)
        {
            advertencias.Add(new AdvertenciaIca(
                CodigoAdvertenciaIca.ConsorcioDual,
                "La fila marca consorcio y patrimonio autónomo al mismo tiempo."));
        }

        var direccion = NormalizadorIca.LimpiarTexto(cruda.Direccion);
        var rit = NormalizadorIca.LimpiarTexto(cruda.Rit);
        var departamento = NormalizadorIca.LimpiarTexto(cruda.Departamento);
        var municipio = NormalizadorIca.LimpiarTexto(cruda.Municipio);
        var digito = NormalizadorIca.LimpiarTexto(cruda.Digito);

        if (rit is null)
        {
            advertencias.Add(new AdvertenciaIca(CodigoAdvertenciaIca.SinRit, "La fila no trae RIT."));
        }

        if (direccion is null)
        {
            advertencias.Add(new AdvertenciaIca(CodigoAdvertenciaIca.SinDireccion, "La fila no trae dirección."));
        }

        if (string.IsNullOrWhiteSpace(cruda.TipoActividad))
        {
            advertencias.Add(new AdvertenciaIca(CodigoAdvertenciaIca.SinActividad, "La fila no trae tipo de actividad."));
        }

        var nombreComercial = nombre ?? existente?.NombreComercial ?? propietario?.Nombre;
        var regimenFinal = regimen ?? existente?.Regimen;
        var tipoActividadFinal = tipoActividad != TipoActividad.Ninguna
            ? tipoActividad
            : existente?.TipoActividad ?? TipoActividad.Ninguna;
        var consorcioFinal = consorcio ?? existente?.EsConsorcio;
        var patrimonioFinal = patrimonio ?? existente?.EsPatrimonioAutonomo;
        var direccionFinal = direccion ?? existente?.Direccion;
        var departamentoFinal = departamento ?? existente?.Departamento;
        var municipioFinal = municipio ?? existente?.Municipio;
        var ritFinal = rit ?? existente?.Rit;
        var digitoFinal = digito ?? existente?.DigitoLegacy;
        var fechaInscripcionFinal = fechaInscripcion ?? existente?.FechaInscripcion;
        var fechaInicioFinal = fechaInicio ?? existente?.FechaInicioActividad;
        var estadoFinal = estadoDesconocido && existente is not null ? existente.Estado : estado;
        var activoFinal = estadoFinal == EstadoContribuyente.Activo;

        plan.NombreComercial = nombreComercial;
        plan.DigitoLegacy = digitoFinal;
        plan.Rit = ritFinal;
        plan.Regimen = regimenFinal;
        plan.TipoActividad = tipoActividadFinal;
        plan.EsConsorcio = consorcioFinal;
        plan.EsPatrimonioAutonomo = patrimonioFinal;
        plan.Direccion = direccionFinal;
        plan.Departamento = departamentoFinal;
        plan.Municipio = municipioFinal;
        plan.Telefono = telefono;
        plan.Correo = correo;
        plan.TipoPersona = persona;
        plan.FechaInscripcion = fechaInscripcionFinal;
        plan.FechaInicioActividad = fechaInicioFinal;
        plan.Estado = estadoFinal;
        plan.IsActive = activoFinal;

        if (existente is null)
        {
            return;
        }

        if (!string.Equals(existente.NombreComercial, nombreComercial, StringComparison.Ordinal))
        {
            plan.Cambios.Add("Nombre comercial");
        }

        if (!string.Equals(existente.DigitoLegacy, digitoFinal, StringComparison.Ordinal))
        {
            plan.Cambios.Add("Dígito");
        }

        if (!string.Equals(existente.Rit, ritFinal, StringComparison.Ordinal))
        {
            plan.Cambios.Add("RIT");
        }

        if (existente.Regimen != regimenFinal)
        {
            plan.Cambios.Add("Régimen");
        }

        if (existente.TipoActividad != tipoActividadFinal)
        {
            plan.Cambios.Add("Tipo de actividad");
        }

        if (existente.EsConsorcio != consorcioFinal)
        {
            plan.Cambios.Add("Consorcio");
        }

        if (existente.EsPatrimonioAutonomo != patrimonioFinal)
        {
            plan.Cambios.Add("Patrimonio autónomo");
        }

        if (!string.Equals(existente.Departamento, departamentoFinal, StringComparison.Ordinal))
        {
            plan.Cambios.Add("Departamento");
        }

        if (!string.Equals(existente.Municipio, municipioFinal, StringComparison.Ordinal))
        {
            plan.Cambios.Add("Municipio");
        }

        if (existente.FechaInscripcion?.Date != fechaInscripcionFinal?.Date)
        {
            plan.Cambios.Add("Fecha de inscripción");
        }

        if (existente.FechaInicioActividad?.Date != fechaInicioFinal?.Date)
        {
            plan.Cambios.Add("Fecha de inicio");
        }

        if (existente.Estado != estadoFinal || existente.IsActive != activoFinal)
        {
            plan.Cambios.Add("Estado");
        }

        plan.SinCambios = plan.Cambios.Count == 0;
    }

    private static DateTime? EvaluarFecha(
        ValorFechaIca valor,
        DateTime hoy,
        string campo,
        List<AdvertenciaIca> advertencias)
    {
        if (valor.Vacia)
        {
            advertencias.Add(new AdvertenciaIca(
                CodigoAdvertenciaIca.FechaVacia,
                $"La fila no trae fecha de {campo}."));
            return null;
        }

        if (valor.Invalida || valor.Fecha is null)
        {
            advertencias.Add(new AdvertenciaIca(
                CodigoAdvertenciaIca.FechaInvalida,
                $"La fecha de {campo} no se pudo interpretar."));
            return null;
        }

        var fecha = valor.Fecha.Value.Date;
        if (fecha < new DateTime(1900, 1, 1))
        {
            advertencias.Add(new AdvertenciaIca(
                CodigoAdvertenciaIca.FechaInvalida,
                $"La fecha de {campo} está fuera de rango."));
            return null;
        }

        if (fecha > hoy.AddYears(1))
        {
            advertencias.Add(new AdvertenciaIca(
                CodigoAdvertenciaIca.FechaFutura,
                $"La fecha de {campo} está en el futuro."));
            return null;
        }

        return fecha;
    }

    private static ResumenImportacionIca ConstruirResumen(IReadOnlyList<FilaImportacionIcaDto> filas)
    {
        var importables = filas.Where(fila => fila.Grupo != GrupoFilaIca.Rechazada).ToList();

        return new ResumenImportacionIca(
            filas.Count,
            filas.Count(fila => fila.Grupo == GrupoFilaIca.Automatica),
            filas.Count(fila => fila.Grupo == GrupoFilaIca.Revision),
            filas.Count(fila => fila.Grupo == GrupoFilaIca.Nueva),
            filas.Count(fila => fila.Grupo == GrupoFilaIca.Rechazada),
            filas.Count(fila => fila.Grupo == GrupoFilaIca.Automatica && fila.DiscrepanciaNombre),
            filas.Count(fila => fila.RequiereConfirmacion),
            importables.Where(fila => fila.PropietarioId is not null)
                .Select(fila => fila.PropietarioId!.Value)
                .Distinct()
                .Count(),
            filas.Where(fila => fila.Grupo == GrupoFilaIca.Nueva)
                .Select(fila => $"{fila.TipoDocumento}:{fila.Documento}")
                .Distinct(StringComparer.Ordinal)
                .Count(),
            importables.Count(fila => !fila.EsActualizacion),
            importables.Count(fila => fila.EsActualizacion && !fila.SinCambios),
            importables.Count(fila => fila.EsActualizacion && fila.SinCambios),
            filas.Count(fila => fila.TieneAdvertencias),
            filas.Sum(fila => fila.Advertencias.Count));
    }

    private static string? NormalizarAgrupacion(string? valor)
    {
        var limpio = NormalizadorIca.LimpiarTexto(valor) ?? AgrupacionPorDefecto;
        if (!limpio.All(char.IsDigit) || limpio.Length > 3)
        {
            return null;
        }

        return limpio.PadLeft(3, '0');
    }

    private static string? NormalizarTercero(string? valor)
    {
        var limpio = NormalizadorIca.LimpiarTexto(valor);
        if (limpio is null || !limpio.All(char.IsDigit) || limpio.Length > 6)
        {
            return null;
        }

        return limpio.PadLeft(6, '0');
    }

    private static DefinicionTipo? MapearTipo(string? valor, int tipoCedulaExtranjeriaId) =>
        NormalizadorIca.Plegar(valor) switch
        {
            "NIT" => new DefinicionTipo("NIT", 5, [5, 4]),
            "CC" or "CEDULA CIUDADANIA" or "CEDULA CIUDDANIA" => new DefinicionTipo("CC", 1, [1]),
            "CE" or "CEDULA DE EXTRANJERIA" => new DefinicionTipo(
                "CE", tipoCedulaExtranjeriaId, [tipoCedulaExtranjeriaId]),
            _ => null
        };

    private static bool VarianteDeDocumento(string crudo, string documento, string? documentoPropietario)
    {
        if (documentoPropietario is null)
        {
            return false;
        }

        var sinUltimoArchivo = NormalizadorIca.DocumentoSinUltimoDigito(crudo);
        var antesGuionArchivo = NormalizadorIca.DocumentoAntesDeGuion(crudo);
        var sinUltimoPropietario = NormalizadorIca.DocumentoSinUltimoDigito(documentoPropietario);
        var antesGuionPropietario = NormalizadorIca.DocumentoAntesDeGuion(documentoPropietario);

        return (sinUltimoArchivo is not null && sinUltimoArchivo == documentoPropietario)
               || (antesGuionArchivo is not null && antesGuionArchivo == documentoPropietario)
               || (sinUltimoPropietario is not null && sinUltimoPropietario == documento)
               || (antesGuionPropietario is not null && antesGuionPropietario == documento);
    }

    private static string Clave(string agrupacion, string tercero) =>
        $"{agrupacion.Trim()}|{tercero.Trim()}";

    private static string LimpiarNombreArchivo(string nombre)
    {
        var limpio = string.IsNullOrWhiteSpace(nombre) ? "archivo.xlsx" : Path.GetFileName(nombre.Trim());
        return limpio.Length <= 200 ? limpio : limpio[..200];
    }

    private sealed record DefinicionTipo(string Nombre, int IdPrincipal, int[] Compatibles);

    private sealed class IndicePropietarios
    {
        private readonly Dictionary<(int TipoId, string Documento), List<PropietarioIca>> _exactos = [];
        private readonly Dictionary<(int TipoId, string Documento), List<PropietarioIca>> _variantes = [];
        private readonly Dictionary<string, List<PropietarioIca>> _porDocumento = new(StringComparer.Ordinal);

        public IndicePropietarios(IEnumerable<PropietarioIca> propietarios)
        {
            foreach (var propietario in propietarios)
            {
                var documento = NormalizadorIca.NormalizarDocumento(propietario.Documento);
                if (documento is null)
                {
                    continue;
                }

                Agregar(_exactos, (propietario.TipoId, documento), propietario);
                Agregar(_porDocumento, documento, propietario);

                var variantes = new[]
                {
                    NormalizadorIca.DocumentoSinUltimoDigito(propietario.Documento),
                    NormalizadorIca.DocumentoAntesDeGuion(propietario.Documento)
                };

                foreach (var variante in variantes.Distinct())
                {
                    if (variante is not null && variante != documento)
                    {
                        Agregar(_variantes, (propietario.TipoId, variante), propietario);
                    }
                }
            }
        }

        public IReadOnlyList<PropietarioIca> Exactos(int tipoId, string documento) =>
            _exactos.GetValueOrDefault((tipoId, documento)) ?? [];

        public IReadOnlyList<PropietarioIca> Variantes(int tipoId, string documento) =>
            _variantes.GetValueOrDefault((tipoId, documento)) ?? [];

        public IReadOnlyList<PropietarioIca> PorDocumento(string documento) =>
            _porDocumento.GetValueOrDefault(documento) ?? [];

        private static void Agregar<TClave>(
            Dictionary<TClave, List<PropietarioIca>> indice,
            TClave clave,
            PropietarioIca propietario)
            where TClave : notnull
        {
            if (!indice.TryGetValue(clave, out var lista))
            {
                lista = [];
                indice[clave] = lista;
            }

            if (lista.All(existente => existente.Id != propietario.Id))
            {
                lista.Add(propietario);
            }
        }
    }

    private sealed class PlanFila
    {
        public int NumeroFila;
        public string? CodigoAgrupacion;
        public string? CodigoTercero;
        public GrupoFilaIca Grupo;
        public string Motivo = string.Empty;
        public List<AdvertenciaIca> Advertencias = [];
        public bool RequiereConfirmacion;
        public bool DiscrepanciaNombre;
        public bool EsActualizacion;
        public bool SinCambios;
        public List<string> Cambios = [];
        public int? PropietarioId;
        public string? PropietarioNombre;
        public string? PropietarioDocumento;
        public bool PropietarioNuevo;
        public string? Documento;
        public string? TipoDocumento;
        public int TipoId;
        public string? Nombre;
        public string? NombreComercial;
        public string? DigitoLegacy;
        public string? Rit;
        public RegimenContribuyente? Regimen;
        public TipoActividad TipoActividad;
        public bool? EsConsorcio;
        public bool? EsPatrimonioAutonomo;
        public string? Direccion;
        public string? Departamento;
        public string? Municipio;
        public string? Telefono;
        public string? Correo;
        public TipoPersona? TipoPersona;
        public DateTime? FechaInscripcion;
        public DateTime? FechaInicioActividad;
        public EstadoContribuyente Estado = EstadoContribuyente.Activo;
        public bool IsActive = true;

        public FilaImportacionIcaDto ToDto() => new(
            NumeroFila,
            CodigoAgrupacion,
            CodigoTercero,
            Grupo,
            Motivo,
            Advertencias,
            RequiereConfirmacion,
            DiscrepanciaNombre,
            EsActualizacion,
            SinCambios,
            Cambios,
            PropietarioId,
            PropietarioNombre,
            PropietarioDocumento,
            PropietarioNuevo,
            Documento,
            TipoDocumento,
            TipoId,
            Nombre,
            NombreComercial,
            DigitoLegacy,
            Rit,
            Regimen,
            TipoActividad,
            EsConsorcio,
            EsPatrimonioAutonomo,
            Direccion,
            Departamento,
            Municipio,
            Telefono,
            Correo,
            TipoPersona,
            FechaInscripcion,
            FechaInicioActividad,
            Estado,
            IsActive);
    }
}
