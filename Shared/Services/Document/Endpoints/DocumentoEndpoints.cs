using Coactivos_Predial.Shared.AppDbContext;
using Coactivos_Predial.Shared.Services.Document.Enums;
using Coactivos_Predial.Shared.Services.Document.Interfaces;
using Coactivos_Predial.Shared.Services.SAuditoria;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using System.IO.Compression;

namespace Coactivos_Predial.Shared.Services.Document.Endpoints;

public static class DocumentoEndpoints
{
    public static IEndpointRouteBuilder MapDocumentoEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/documentos/{id:int}/ver",
            async (int id, IDocumentoFileService files, IAuditoriaService auditoria, HttpContext context,
                CancellationToken cancellationToken) =>
                await ServeAsync(id, files, auditoria, context, cancellationToken, download: false)).RequireAuthorization();
        endpoints.MapGet("/api/documentos/{id:int}/descargar",
            async (int id, IDocumentoFileService files, IAuditoriaService auditoria, HttpContext context,
                CancellationToken cancellationToken) =>
                await ServeAsync(id, files, auditoria, context, cancellationToken, download: true)).RequireAuthorization();

        endpoints.MapGet("/api/documentos/carpeta/{tipoId:int}/zip",
            async (int tipoId, int? predioId, int? contribuyenteId, int? modulo, TenantDbContext tenantDb,
                IDocumentoStorageService storage, IAuditoriaService auditoria, CancellationToken cancellationToken) =>
                await ServeZipAsync(tipoId, predioId, contribuyenteId, modulo, tenantDb, storage, auditoria,
                    cancellationToken)).RequireAuthorization();

        return endpoints;
    }

    private static async Task<IResult> ServeAsync(int id, IDocumentoFileService files, IAuditoriaService auditoria,
        HttpContext context, CancellationToken cancellationToken, bool download)
    {
        var document = await files.GetByIdAsync(id, cancellationToken);
        if (document is null || !File.Exists(document.Path)) return Results.NotFound();

        await auditoria.RegistrarAsync(
            download ? "Descargar" : "Ver",
            "Documento",
            id,
            document.NombreDescarga,
            cancellationToken);

        var info = new FileInfo(document.Path);
        var modified = info.LastWriteTimeUtc;
        var entityTag = new EntityTagHeaderValue($"\"{info.Length:x}-{modified.Ticks:x}\"");
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
        context.Response.Headers["Content-Security-Policy"] = "frame-ancestors 'self'";
        context.Response.Headers["Cache-Control"] = "private, max-age=0, must-revalidate";
        context.Response.Headers["Accept-Ranges"] = "bytes";
        context.Response.Headers["Content-Disposition"] =
            new ContentDispositionHeaderValue(download ? "attachment" : "inline")
            {
                FileNameStar = document.NombreDescarga
            }.ToString();

        var stream = new FileStream(document.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Results.Stream(stream, document.MimeType, lastModified: modified, entityTag: entityTag,
            enableRangeProcessing: true);
    }

    private static async Task<IResult> ServeZipAsync(int tipoId, int? predioId, int? contribuyenteId, int? modulo,
        TenantDbContext tenantDb, IDocumentoStorageService storage, IAuditoriaService auditoria,
        CancellationToken cancellationToken)
    {
        var query = tenantDb.Documentos
            .AsNoTracking()
            .Where(d => d.TipoDocumentoId == tipoId && d.IsActive && d.EliminadoEn == null);

        if (modulo is > 0)
            query = query.Where(d => d.Modulo == (Modulo)modulo.Value);

        if (predioId is > 0)
            query = query.Where(d => d.PredioId == predioId);

        if (contribuyenteId is > 0)
            query = query.Where(d => d.ContribuyenteId == contribuyenteId);

        var documentos = await query.OrderBy(d => d.Id).ToListAsync(cancellationToken);
        if (documentos.Count == 0) return Results.NotFound();

        using var memoria = new MemoryStream();
        using (var zip = new ZipArchive(memoria, ZipArchiveMode.Create, leaveOpen: true))
        {
            var nombresUsados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var documento in documentos)
            {
                if (!storage.TryResolver(documento, out var ruta) || !File.Exists(ruta))
                    continue;

                var nombre = DocumentoStoragePaths.SanitizeFileName(
                    !string.IsNullOrWhiteSpace(documento.NombreArchivo)
                        ? documento.NombreArchivo
                        : Path.GetFileName(ruta));

                if (string.IsNullOrWhiteSpace(nombre)) nombre = $"documento-{documento.Id}.pdf";

                var candidato = nombre;
                var contador = 2;
                while (!nombresUsados.Add(candidato))
                {
                    var baseNombre = Path.GetFileNameWithoutExtension(nombre);
                    candidato = $"{baseNombre}-{contador++}{Path.GetExtension(nombre)}";
                }

                var entrada = zip.CreateEntry(candidato, CompressionLevel.Fastest);
                await using var destino = entrada.Open();
                await using var origen = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.Read,
                    64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                await origen.CopyToAsync(destino, cancellationToken);
            }
        }

        if (memoria.Length == 0)
            return Results.NotFound();

        await auditoria.RegistrarAsync("Descargar", "Documento", tipoId,
            $"Carpeta ZIP con {documentos.Count} documento(s)", cancellationToken);

        return Results.File(memoria.ToArray(), "application/zip",
            $"documentos-{DateTime.Now:yyyyMMdd-HHmm}.zip");
    }

    public static StaticFileOptions PdfJsStaticFileOptions()
    {
        var provider = new FileExtensionContentTypeProvider();
        provider.Mappings[".mjs"] = "text/javascript";
        provider.Mappings[".wasm"] = "application/wasm";
        provider.Mappings[".properties"] = "text/plain";
        provider.Mappings[".ftl"] = "text/plain";
        return new StaticFileOptions { ContentTypeProvider = provider };
    }
}