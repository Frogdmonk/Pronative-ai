using System.ClientModel;
using Api.Services;
using Azure;
using Azure.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Api;

// Upload your own policy documents into the Azure AI Search index (used by the /upload page).
//   GET    /documents        -> the uploaded documents
//   POST   /documents        -> multipart form: file (.txt/.md), optional title
//   DELETE /documents/{id}   -> remove one uploaded document
//
// Off unless ENABLE_DOCUMENT_UPLOAD=true. The API has no sign-in, and uploaded text is shown
// to the model, so anyone who can upload can try to steer the agent (prompt injection).
public static class DocumentEndpoints
{
    // A custom header the page always sends. A form on another website can POST to this API
    // (browsers allow that without asking), but it cannot add a custom header without CORS
    // permission, which this API never grants. So only our own page can upload.
    public const string RequiredHeader = "X-Upload-Client";

    public static void MapDocumentEndpoints(this WebApplication app, bool enabled)
    {
        app.MapGet("/documents", async ([FromServices] PolicyIndexer? indexer, ILogger<PolicyIndexer> log, CancellationToken ct) =>
        {
            if (Unavailable(enabled, indexer) is { } unavailable) return unavailable;

            try
            {
                return Results.Ok(await indexer!.ListDocumentsAsync(ct));
            }
            catch (Exception ex) when (IsAzureFailure(ex))
            {
                log.LogError(ex, "Could not list uploaded documents");
                return Results.Problem("Azure AI Search is unavailable right now.", statusCode: 503);
            }
        });

        app.MapPost("/documents", async (HttpRequest request, [FromServices] PolicyIndexer? indexer, ILogger<PolicyIndexer> log, CancellationToken ct) =>
        {
            if (Unavailable(enabled, indexer) is { } unavailable) return unavailable;

            if (!request.Headers.ContainsKey(RequiredHeader))
                return Results.BadRequest(new { error = $"Missing the {RequiredHeader} header." });

            // Check the size before reading anything into memory.
            if (request.ContentLength is null or > DocumentUpload.MaxRequestBytes)
                return Results.Problem($"The upload is too large (max {DocumentUpload.MaxFileBytes / 1000} KB).", statusCode: 413);

            if (!request.HasFormContentType)
                return Results.BadRequest(new { error = "Send the file as multipart/form-data in a field named 'file'." });

            var form = await request.ReadFormAsync(ct);
            var file = form.Files.GetFile("file");
            if (file is null)
                return Results.BadRequest(new { error = "Choose a file to upload." });

            if (DocumentUpload.ValidateFile(file.FileName, file.Length) is { } fileError)
                return Results.BadRequest(new { error = fileError });

            string text;
            await using (var stream = file.OpenReadStream())
            {
                text = await DocumentUpload.ReadTextAsync(stream, ct);
            }

            if (!DocumentUpload.TryPrepare(file.FileName, form["title"].ToString(), text, out var document, out var error))
                return Results.BadRequest(new { error });

            try
            {
                await indexer!.UploadDocumentAsync(document!, ct);
                // The slug is only a-z, 0-9 and '-', so it is safe to write to the log.
                log.LogInformation("Indexed uploaded document {Slug} ({Chunks} chunks)", document!.Slug, document.Chunks.Count);
                return Results.Ok(new UploadedDocumentInfo(document.Slug, document.Title, document.Chunks.Count));
            }
            catch (Exception ex) when (IsAzureFailure(ex))
            {
                log.LogError(ex, "Could not index uploaded document {Slug}", document!.Slug);
                return Results.Problem("Could not index the document: Azure is unavailable right now.", statusCode: 503);
            }
        });

        app.MapDelete("/documents/{id}", async (string id, [FromServices] PolicyIndexer? indexer, ILogger<PolicyIndexer> log, CancellationToken ct) =>
        {
            if (Unavailable(enabled, indexer) is { } unavailable) return unavailable;

            if (!DocumentUpload.IsValidSlug(id))
                return Results.BadRequest(new { error = "Not a valid document id." });

            try
            {
                await indexer!.DeleteDocumentAsync(id, ct);
                log.LogInformation("Removed uploaded document {Slug}", id);
                return Results.NoContent();
            }
            catch (Exception ex) when (IsAzureFailure(ex))
            {
                log.LogError(ex, "Could not remove uploaded document {Slug}", id);
                return Results.Problem("Azure AI Search is unavailable right now.", statusCode: 503);
            }
        });
    }

    // 403 when the feature is switched off, 503 when Azure AI Search is not configured.
    private static IResult? Unavailable(bool enabled, PolicyIndexer? indexer)
    {
        if (!enabled)
            return Results.Problem("Document upload is turned off. Set ENABLE_DOCUMENT_UPLOAD=true to use it.", statusCode: 403);
        if (indexer is null)
            return Results.Problem("Azure AI Search is not configured (set AZURE_SEARCH_ENDPOINT and AZURE_OPENAI_ENDPOINT).", statusCode: 503);
        return null;
    }

    private static bool IsAzureFailure(Exception ex) =>
        ex is RequestFailedException or ClientResultException or AuthenticationFailedException;
}
