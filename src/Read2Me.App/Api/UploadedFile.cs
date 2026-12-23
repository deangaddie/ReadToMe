using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Read2Me.App.Api
{
    /// <summary>
    /// The one set of rules for an uploaded image: a project's cover and a series' poster (#206
    /// item 11) take the same types and size, and are served with these content types.
    /// </summary>
    public static class ImageUpload
    {
        public static readonly IReadOnlyDictionary<string, string> ContentTypes =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [".jpg"] = "image/jpeg",
                [".jpeg"] = "image/jpeg",
                [".png"] = "image/png",
                [".webp"] = "image/webp",
            };

        public static readonly IReadOnlySet<string> Extensions =
            new HashSet<string>(ContentTypes.Keys, StringComparer.OrdinalIgnoreCase);

        public const long MaxBytes = 10L * 1024 * 1024;

        public static string ContentTypeOf(string path) =>
            ContentTypes.GetValueOrDefault(Path.GetExtension(path), "application/octet-stream");
    }

    /// <summary>
    /// The one way a multipart upload is read off a request (book file, cover image, voice audio):
    /// the <c>file</c> field, its client base name (a path in it would be both a traversal and a broken
    /// link), a lower-cased extension checked against the endpoint's whitelist, and a size cap, which
    /// the server's own limits are raised to. A refusal is the client's error and answers 400 with the
    /// reason. Once a file is accepted, the form's other fields are on <c>request.Form</c>.
    /// </summary>
    public static class UploadedFile
    {
        /// <summary>Room for the multipart boundaries, part headers and text fields around the file.</summary>
        private const long FormOverheadBytes = 1024 * 1024;

        public sealed record Accepted(IFormFile File, string FileName, string Extension);

        public static async Task<(Accepted? File, ProblemHttpResult? Refusal)> ReadAsync(
            HttpRequest request, IReadOnlySet<string> extensions, long maxBytes, string sizeMessage,
            CancellationToken ct = default)
        {
            if (!request.HasFormContentType)
                return (null, Refuse("Expected multipart form data."));

            // Kestrel stops a body at 30 MB and a form part stops at 128 MB: both would cut off an upload
            // the endpoint allows. Never lowered, so a file just over a small cap still gets its reason.
            var bodyLimit = maxBytes + FormOverheadBytes;
            if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size
                && size.MaxRequestBodySize < bodyLimit)
                size.MaxRequestBodySize = bodyLimit;

            IFormFile? file;
            try
            {
                file = (await request.ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = bodyLimit }, ct)).Files.GetFile("file");
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                return (null, Refuse(sizeMessage));
            }
            catch (InvalidDataException ex)
            {
                // A malformed multipart body (no boundary parts, truncated) is the client's error.
                return (null, Refuse(ex.Message));
            }
            if (file is null)
                return (null, Refuse("Field 'file' is required."));

            var fileName = Path.GetFileName(file.FileName);
            if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return (null, Refuse("The file name has characters a file name can't have."));
            var extension = Path.GetExtension(fileName).ToLowerInvariant();
            if (!extensions.Contains(extension))
                return (null, Refuse($"Unsupported format. Use {string.Join(", ", extensions.Order())}."));
            if (file.Length > maxBytes)
                return (null, Refuse(sizeMessage));

            return (new Accepted(file, fileName, extension), null);
        }

        private static ProblemHttpResult Refuse(string message) =>
            TypedResults.Problem(message, statusCode: StatusCodes.Status400BadRequest);
    }
}
