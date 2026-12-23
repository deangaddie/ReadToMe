using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

namespace Read2Me.App.Api
{
    /// <summary>
    /// The Workspace's files at <c>/workspace</c>: only the types the app plays and shows, live or as
    /// they were at a step. A Workspace holds files other people wrote, served from the app's own
    /// origin, so a type a browser would run (<c>.html</c>, <c>.svg</c>) must never leave here.
    /// </summary>
    public static class WorkspaceFiles
    {
        public const string Prefix = "/workspace";

        /// <summary>
        /// A served file opened as a page runs nothing and loads nothing. Playing or showing it from the
        /// app is governed by the app page's own policy, so this doesn't touch it.
        /// </summary>
        public const string ContentSecurityPolicy = "sandbox; default-src 'none'";

        /// <summary>The served types: every stored take and voice is a WAV, and a cover is an <see cref="ImageUpload"/>.</summary>
        public static readonly FileExtensionContentTypeProvider ContentTypes = new(
            new Dictionary<string, string>(ImageUpload.ContentTypes, StringComparer.OrdinalIgnoreCase)
            {
                [".wav"] = "audio/wav",
            });

        public static void UseWorkspaceFiles(this IApplicationBuilder app, string workspacePath)
        {
            app.Use(async (context, next) =>
            {
                if (context.Request.Path.StartsWithSegments(Prefix))
                    context.Response.Headers.ContentSecurityPolicy = ContentSecurityPolicy;
                await next(context);
            });
            // Ahead of the mount: with ?at=<stepId>, a state file is served as it was at that step.
            app.UseStateFilesAtStep(Prefix);
            // A type not listed falls through to routing, which has no such route: 404.
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(workspacePath),
                RequestPath = Prefix,
                ContentTypeProvider = ContentTypes,
                // Voice/audio files are overwritten in place (same name across
                // regenerations). Tell clients never to reuse a cached copy so a
                // regenerated voice plays the new audio without a server restart.
                OnPrepareResponse = ctx =>
                {
                    ctx.Context.Response.Headers.CacheControl = "no-cache, must-revalidate";
                }
            });
        }
    }
}
