using Coactivos_Predial.Shared.Components.Ui;
using Coactivos_Predial.Shared.Models;
using Coactivos_Predial.Shared.Services.Document;
using Coactivos_Predial.Shared.Services.Document.Enums;
using Coactivos_Predial.Shared.Services.SPDios.Responses;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;
using Coactivos_Predial.Shared.Services.SPredios.Requests;

namespace Coactivos_Predial.Pages.PConsulta;

public partial class Consultacontribuyente
{
    private int TipoSeleccionadoId =>
        int.TryParse(tipoDocumentoSeleccionado, out var tipoId) ? tipoId : 0;

    private string nit = string.Empty;
    private List<ContribuyenteDto> Contribuyentes { get; set; } = [];
    private ContribuyenteDto? Seleccionado { get; set; }
    private List<DocumentoDto> DocumentosDto { get; set; } = [];
    private Documentos Documentos { get; set; } = new();
    private List<TipoDocumentoDto> TiposDocumento { get; set; } = [];
    private string filtroDocumentos = string.Empty;
    private int? carpetaSeleccionada;
    private PdfViewerModal? pdfViewerModal;
    private string tipoDocumentoSeleccionado = string.Empty;
    private string archivoSeleccionado = string.Empty;
    private readonly List<IBrowserFile> loadedFiles = new();
    private const long MaxFileSize = 4 * 1024 * 1024;
    private readonly List<string> errors = [];
    
    private bool isLoading;
    private bool busquedaRealizada;
    private bool mostrarModalBusqueda;
    private string? errorBusqueda;

    // Selección múltiple, avisos y acciones masivas.
    private UiDocumentExplorer? explorador;
    private IReadOnlyCollection<int> documentosSeleccionados = [];
    private bool mostrarModalCambiarTipoLote;
    private string tipoSeleccionadoParaLote = string.Empty;
    private bool procesandoLote;
    private string? aviso;
    private string? avisoError;
    private bool mostrarModalSubir;
    private bool subiendo;

    private IEnumerable<DocumentoDto> DocumentosFiltrados
    {
        get
        {
            var documentos = DocumentosDto.AsEnumerable();
            if (carpetaSeleccionada is { } tipoId)
            {
                documentos = documentos.Where(doc => doc.TipoDocumentoId == tipoId);
            }

            if (!string.IsNullOrWhiteSpace(filtroDocumentos))
            {
                documentos = documentos.Where(doc =>
                    (doc.Nombre ?? string.Empty).Contains(filtroDocumentos, StringComparison.OrdinalIgnoreCase)
                    || (doc.NombreArchivo ?? string.Empty).Contains(filtroDocumentos, StringComparison.OrdinalIgnoreCase)
                    || (doc.Ruta ?? string.Empty).Contains(filtroDocumentos, StringComparison.OrdinalIgnoreCase));
            }

            return documentos;
        }
    }
    private Task AbrirModalSubir(int? tipoId)
    {
        LimpiarCarga(tipoId ?? carpetaSeleccionada);
        mostrarModalSubir = true;
        return Task.CompletedTask;
    }

    private void CerrarModalSubir() => mostrarModalSubir = false;

    private void LimpiarCarga(int? tipoId = null)
    {
        var tipoInicial = tipoId is int id && TiposDocumento.Any(tipo => tipo.Id == id)
            ? id
            : TiposDocumento.FirstOrDefault()?.Id ?? 0;

        Documentos = new Documentos
        {
            TipoDocumentoId = tipoInicial,
            Nombre = tipoId is null ? string.Empty : NombreCarpeta(tipoInicial)
        };
        tipoDocumentoSeleccionado = tipoInicial.ToString();
        archivoSeleccionado = string.Empty;
        loadedFiles.Clear();
        errors.Clear();
    }

    private void ArchivoSeleccionado(InputFileChangeEventArgs e)
    {
        if (subiendo) return;

        LoadFiles(e);
    }


    private string NegociosResumen => Contribuyentes.Count == 0
        ? "Sin negocios"
        : $"{Contribuyentes.Count} negocio{(Contribuyentes.Count == 1 ? "" : "s")}";

    private string DocumentosResumen
    {
        get
        {
            if (carpetaSeleccionada is { } tipoId)
            {
                var cantidad = DocumentosDto.Count(doc => doc.TipoDocumentoId == tipoId);
                return $"{cantidad} documento{(cantidad == 1 ? "" : "s")} en {NombreCarpeta(tipoId)}";
            }

            return DocumentosDto.Count == 0
                ? "Sin documentos"
                : $"{DocumentosDto.Count} documento{(DocumentosDto.Count == 1 ? "" : "s")}";
        }
    }

    // ---------------------------------------------------------------- Búsqueda

    private Task Consultar() => EjecutarConsultaAsync(nit);

    private async Task SeleccionarContribuyenteDesdeModal(ContribuyenteDto contribuyente)
    {
        mostrarModalBusqueda = false;
        await EjecutarConsultaAsync(contribuyente.PropietarioDocumento, contribuyente.Id);
    }

    private void ShowBusqueda() => mostrarModalBusqueda = true;

    private void CerrarModalBusqueda() => mostrarModalBusqueda = false;

    private async Task EjecutarConsultaAsync(string? nitIngresado, int? contribuyenteId = null)
    {
        var termino = nitIngresado?.Trim();
        if (string.IsNullOrWhiteSpace(termino))
        {
            errorBusqueda = "Ingrese o seleccione un NIT para consultar.";
            busquedaRealizada = false;
            return;
        }

        nit = termino;
        isLoading = true;
        errorBusqueda = null;
        Contribuyentes = [];
        Seleccionado = null;
        DocumentosDto = [];

        try
        {
            var resultado = await contribuyentesService.GetByNit(termino);

            if (resultado.IsFailure)
            {
                errorBusqueda = resultado.Error ?? "No fue posible consultar los contribuyentes.";
            }
            else
            {
                Contribuyentes = resultado.Value ?? [];
                if (Contribuyentes.Count > 0)
                {
                    var elegido = contribuyenteId is int id
                        ? Contribuyentes.FirstOrDefault(contribuyente => contribuyente.Id == id) ?? Contribuyentes[0]
                        : Contribuyentes[0];

                    await Seleccionar(elegido);
                }
            }
        }
        finally
        {
            busquedaRealizada = true;
            isLoading = false;
        }
    }

    private async Task Seleccionar(ContribuyenteDto contribuyente)
    {
        Seleccionado = contribuyente;
        filtroDocumentos = string.Empty;
        carpetaSeleccionada = null;
        errorBusqueda = null;
        await CargarDocumentosAsync(contribuyente.Id);
    }

    private async Task CargarDocumentosAsync(int contribuyenteId)
    {
        var resultado = await contribuyentesService.GetDocumentos(contribuyenteId);

        if (resultado.IsSuccess)
        {
            DocumentosDto = resultado.Value ?? [];
        }
        else
        {
            DocumentosDto = [];
            errorBusqueda = resultado.Error ?? "No fue posible consultar los documentos del contribuyente.";
        }
    }

    private async Task SubirDocumento()
    {
        var contribuyente = Seleccionado;

        // Evita que dos clics rápidos creen dos registros durante la primera petición.
        if (contribuyente is null || subiendo || !ValidarDocumentoSeleccionado())
        {
            return;
        }

        Documentos.PredioId = null;
        Documentos.ContribuyenteId = contribuyente.Id;
        var tipoSubido = TipoSeleccionadoId;
        subiendo = true;
        var documentosAntes = DocumentosDto.Count;
        await InvokeAsync(StateHasChanged);
        await Task.Yield();

        try
        {
            await GuardarDocumentoAsync(contribuyente.Id);
        }
        finally
        {
            subiendo = false;
        }

        if (DocumentosDto.Count > documentosAntes)
        {
            carpetaSeleccionada = tipoSubido;
            LimpiarCarga(tipoSubido);
            mostrarModalSubir = false;
            aviso = "Documento cargado correctamente.";
        }
    }

    private async Task GuardarDocumentoAsync(int contribuyenteId)
    {
        if (loadedFiles.Count != 1)
        {
            errors.Add("Seleccione un solo archivo con extensión .pdf.");
            return;
        }

        await using var contenido = loadedFiles[0].OpenReadStream(MaxFileSize);
        var request = new AgregarDocumentoRequest
        {
            PredioId = 0,
            ContribuyenteId = contribuyenteId,
            Modulo = Modulo.IndustriaComercio,
            TipoDocumentoId = TipoSeleccionadoId,
            Nombre = Documentos.Nombre,
            NombreArchivo = loadedFiles[0].Name,
            Contenido = contenido,
            Fecha = Documentos.Fecha ?? DateTime.Today
        };

        var resultado = await PrediosService.AgregarDocumento(request);
        if (resultado.IsFailure)
        {
            errorBusqueda = resultado.Error ?? "No fue posible guardar el documento.";
            Console.WriteLine($"Error en agregar el pdf: {resultado.Error}");
            return;
        }

        await CargarDocumentosAsync(contribuyenteId);
    }

    private async Task LoadFiles(InputFileChangeEventArgs e)
    {
        try
        {
            errors.Clear();
            loadedFiles.Clear();
            archivoSeleccionado = string.Empty;

            if (e.FileCount != 1)
            {
                errors.Add("Seleccione un solo archivo PDF.");
                return;
            }

            var file = e.File;
            if (!string.Equals(Path.GetExtension(file.Name), ".pdf", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("El archivo debe tener extensión .pdf.");
                return;
            }

            if (file.Size <= 0 || file.Size > MaxFileSize)
            {
                errors.Add("El PDF debe pesar más de 0 y hasta 4 MB.");
                return;
            }

            archivoSeleccionado = Path.GetFileName(file.Name);
            loadedFiles.Add(file);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Unexpected error in LoadFiles: {ex.Message}");
            throw;
        }
    }

    private bool ValidarDocumentoSeleccionado()
    {
        errors.Clear();

        if (TipoSeleccionadoId <= 0
            || !TiposDocumento.Any(tipo => tipo.Id == TipoSeleccionadoId))
        {
            errors.Add("Seleccione un tipo de documento.");
        }

        if (string.IsNullOrWhiteSpace(Documentos.Nombre))
        {
            errors.Add("Ingrese el detalle del documento.");
        }

        if (loadedFiles.Count != 1 || string.IsNullOrWhiteSpace(archivoSeleccionado))
        {
            errors.Add("Seleccione un solo archivo con extensión .pdf.");
        }
        else if (loadedFiles[0].Size <= 0 || loadedFiles[0].Size > MaxFileSize)
        {
            errors.Add("El PDF debe pesar más de 0 y hasta 4 MB.");
        }

        return errors.Count == 0;
    }

    private Task ActualizarDocumentos() =>
        Seleccionado is { } contribuyente
            ? CargarDocumentosAsync(contribuyente.Id)
            : Task.CompletedTask;

    private async Task DescargarCarpeta(int carpetaId)
    {
        if (Seleccionado is not { } contribuyente)
        {
            return;
        }

        var url = $"/api/documentos/carpeta/{carpetaId}/zip?contribuyenteId={contribuyente.Id}&modulo={(int)Modulo.IndustriaComercio}";
        await JSRuntime.InvokeVoidAsync("open", url, "_blank");
    }

    private async Task ExportarDocumentos()
    {
        if (Seleccionado is not { } contribuyente)
        {
            return;
        }

        var url = $"/api/exportar/documentos?contribuyenteId={contribuyente.Id}&modulo={(int)Modulo.IndustriaComercio}";
        await JSRuntime.InvokeVoidAsync("open", url, "_blank");
    }

    private void ActualizarSeleccion(IReadOnlyCollection<int> ids) => documentosSeleccionados = ids;

    private void MostrarError(string mensaje)
    {
        avisoError = mensaje;
        StateHasChanged();
    }

    private void CerrarAviso() => aviso = null;

    private void CerrarAvisoError() => avisoError = null;

    private void AbrirCarpeta(int tipoId)
    {
        carpetaSeleccionada = tipoId;
        filtroDocumentos = string.Empty;
        StateHasChanged();
    }

    private void CerrarCarpeta()
    {
        carpetaSeleccionada = null;
        filtroDocumentos = string.Empty;
        StateHasChanged();
    }

    private string NombreCarpeta(int tipoId) =>
        TiposDocumento.FirstOrDefault(tipo => tipo.Id == tipoId)?.Nombre ?? "Sin clasificar";

    protected override async Task OnInitializedAsync()
    {
        await Tenant.InitializeAsync();
        TiposDocumento = await tiposDocumentoService.GetActivosAsync(Modulo.IndustriaComercio);
    }

    // ---------------------------------------------------------------- Visor PDF

    private async Task AbrirPdf(int documentId)
    {
        var links = await DocumentoLinkService.GetLinksAsync(documentId);
        if (links is null)
        {
            MostrarError("No fue posible validar el acceso al documento.");
            return;
        }

        if (pdfViewerModal is not null) await pdfViewerModal.OpenAsync(links.ViewUrl, links.DownloadUrl);
    }

    private async Task DescargarPdf(int documentId)
    {
        var url = $"/api/documentos/{documentId}/descargar";
        await JSRuntime.InvokeVoidAsync("open", url, "_blank");
    }

    private bool mostrarModalCambiarTipo;
    private DocumentoDto? documentoParaCambiar;
    private string tipoSeleccionadoParaCambiar = string.Empty;

    private void AbrirCambiarTipo(DocumentoDto doc)
    {
        documentoParaCambiar = doc;
        tipoSeleccionadoParaCambiar = doc.TipoDocumentoId.ToString();
        mostrarModalCambiarTipo = true;
    }

    private async Task ConfirmarCambiarTipo()
    {
        if (documentoParaCambiar is null) return;
        if (!int.TryParse(tipoSeleccionadoParaCambiar, out var tipoId) || tipoId <= 0)
        {
            MostrarError("Seleccione un tipo de documento válido.");
            return;
        }

        var resultado = await sDocumentosService.CambiarTipoAsync(documentoParaCambiar.Id, tipoId);
        if (resultado.IsSuccess)
        {
            aviso = "Tipo documental actualizado correctamente.";
            if (Seleccionado is { } contribuyente)
            {
                var docs = await contribuyentesService.GetDocumentos(contribuyente.Id);
                DocumentosDto = docs.Value ?? new List<DocumentoDto>();
            }
        }
        else
        {
            MostrarError(resultado.Error ?? "No fue posible cambiar el tipo documental.");
        }

        mostrarModalCambiarTipo = false;
        documentoParaCambiar = null;
    }

    private void CancelarCambiarTipo()
    {
        mostrarModalCambiarTipo = false;
        documentoParaCambiar = null;
    }

    private Task CambiarTipoIndividual(DocumentoDto doc)
    {
        AbrirCambiarTipo(doc);
        return Task.CompletedTask;
    }

    private Task CambiarTipoLote()
    {
        if (documentosSeleccionados.Count == 0)
        {
            MostrarError("Seleccione al menos un documento para reclasificar.");
            return Task.CompletedTask;
        }

        tipoSeleccionadoParaLote = TiposDocumento.FirstOrDefault()?.Id.ToString() ?? string.Empty;
        mostrarModalCambiarTipoLote = true;
        return Task.CompletedTask;
    }

    private void CancelarCambiarTipoLote()
    {
        mostrarModalCambiarTipoLote = false;
        tipoSeleccionadoParaLote = string.Empty;
    }

    private async Task ConfirmarCambiarTipoLote()
    {
        if (!int.TryParse(tipoSeleccionadoParaLote, out var tipoId) || tipoId <= 0)
        {
            MostrarError("Seleccione un tipo de documento válido.");
            return;
        }

        var ids = documentosSeleccionados.ToArray();
        if (ids.Length == 0)
        {
            MostrarError("Seleccione al menos un documento para reclasificar.");
            return;
        }

        procesandoLote = true;
        try
        {
            var resultado = await sDocumentosService.CambiarTipoMasivoAsync(ids, tipoId);
            if (resultado.IsSuccess)
            {
                aviso = $"Se reclasificaron {ids.Length} documento(s) correctamente.";
                mostrarModalCambiarTipoLote = false;
                explorador?.LimpiarSeleccion();
                if (Seleccionado is { } contribuyente)
                {
                    await CargarDocumentosAsync(contribuyente.Id);
                }
            }
            else
            {
                MostrarError(resultado.Error ?? "No fue posible reclasificar los documentos.");
            }
        }
        finally
        {
            procesandoLote = false;
        }
    }

    /// <summary>Reclasifica un documento desde el submenú del explorador.</summary>
    private async Task CambiarTipoDirecto((DocumentoDto Documento, int TipoId) cambio)
    {
        var resultado = await sDocumentosService.CambiarTipoAsync(cambio.Documento.Id, cambio.TipoId);
        if (resultado.IsSuccess)
        {
            aviso = "Tipo documental actualizado correctamente.";
            if (Seleccionado is { } contribuyente)
            {
                await CargarDocumentosAsync(contribuyente.Id);
            }
        }
        else
        {
            MostrarError(resultado.Error ?? "No fue posible cambiar el tipo documental.");
        }
    }

    // ---------------------------------------------------------------- Formato

    private static string FechaTexto(DateTime? fecha) =>
        fecha is null || fecha == default || fecha.Value.Year <= 1
            ? "—"
            : fecha.Value.ToString("dd/MM/yyyy");

    private static string EstadoTexto(EstadoContribuyente estado) => estado switch
    {
        EstadoContribuyente.Activo => "Activo",
        EstadoContribuyente.Cerrado => "Cerrado",
        EstadoContribuyente.Inactivo => "Inactivo",
        _ => "—"
    };

    private static string EstadoVariant(EstadoContribuyente estado) => estado switch
    {
        EstadoContribuyente.Activo => "ok",
        _ => "neutral"
    };

    private static string EstadoClass(EstadoContribuyente estado) => estado switch
    {
        EstadoContribuyente.Cerrado => "estado-cerrado",
        EstadoContribuyente.Inactivo => "estado-inactivo",
        _ => string.Empty
    };

    private static string RegimenTexto(RegimenContribuyente? regimen) => regimen switch
    {
        RegimenContribuyente.NoResponsableIva => "No responsable de IVA",
        RegimenContribuyente.ResponsableIva => "Responsable de IVA",
        RegimenContribuyente.GranContribuyente => "Gran contribuyente",
        RegimenContribuyente.SimpleTributacion => "Régimen simple de tributación",
        _ => "—"
    };

    private static string TipoActividadTexto(TipoActividad actividad)
    {
        if (actividad == TipoActividad.Ninguna)
        {
            return "Sin actividad declarada";
        }

        var nombres = new List<string>();
        if (actividad.HasFlag(TipoActividad.Industrial))
        {
            nombres.Add("Industrial");
        }

        if (actividad.HasFlag(TipoActividad.Comercial))
        {
            nombres.Add("Comercial");
        }

        if (actividad.HasFlag(TipoActividad.Servicios))
        {
            nombres.Add("Servicios");
        }

        return nombres.Count == 0 ? "Sin actividad declarada" : string.Join(", ", nombres);
    }

    private static string DomicilioTexto(ContribuyenteDto contribuyente)
    {
        var direccion = contribuyente.Direccion?.Trim();
        var ubicacion = string.Join(", ", new[] { contribuyente.Municipio?.Trim(), contribuyente.Departamento?.Trim() }
            .Where(valor => !string.IsNullOrWhiteSpace(valor)));

        if (!string.IsNullOrWhiteSpace(direccion) && ubicacion.Length > 0)
        {
            return $"{direccion} · {ubicacion}";
        }

        if (!string.IsNullOrWhiteSpace(direccion))
        {
            return direccion;
        }

        return ubicacion.Length > 0 ? ubicacion : "—";
    }

    private static string TipoPersonaTexto(TipoPersona? tipoPersona) => tipoPersona switch
    {
        TipoPersona.Natural => "Natural",
        TipoPersona.Juridica => "Jurídica",
        _ => string.Empty
    };

    private static string DocumentoPropietarioTexto(ContribuyenteDto contribuyente)
    {
        var numero = contribuyente.PropietarioDocumento?.Trim();
        if (string.IsNullOrWhiteSpace(numero))
        {
            return string.Empty;
        }

        var tipo = contribuyente.PropietarioTipoDocumento?.Trim();
        return string.IsNullOrWhiteSpace(tipo) ? numero : $"{tipo} {numero}";
    }

    private static bool EsCorreoValido(string? correo) =>
        !string.IsNullOrWhiteSpace(correo)
        && System.Net.Mail.MailAddress.TryCreate(correo.Trim(), out _);

    private static bool TieneDatosPropietario(ContribuyenteDto contribuyente) =>
        !string.IsNullOrWhiteSpace(contribuyente.PropietarioNombre)
        || !string.IsNullOrWhiteSpace(contribuyente.PropietarioDocumento)
        || !string.IsNullOrWhiteSpace(contribuyente.PropietarioTipoDocumento)
        || contribuyente.PropietarioTipoPersona is not null
        || !string.IsNullOrWhiteSpace(contribuyente.PropietarioTelefono)
        || !string.IsNullOrWhiteSpace(contribuyente.PropietarioCorreo);
}
