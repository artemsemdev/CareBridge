using CareBridge.Bff.Configuration;
using CareBridge.Bff.Sessions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace CareBridge.Bff.Spa;

/// <summary>
/// Serves the built SPA (<c>src/Frontend/dist</c>) from the BFF's origin (ADR-018 §1, "Same origin"): static files,
/// and <c>index.html</c> for every other navigation so that client routes work after a reload. Vite's content-hashed
/// files under <c>/assets</c> are cached for a year; everything else, <c>index.html</c> first, is revalidated on every
/// load. The shell is anonymous: with a <c>SameSite=Strict</c> session cookie, the navigation that comes back from the
/// identity provider carries no cookie, so the shell must load without one and the SPA asks <c>/bff/user</c>. It is also
/// sessionless (<see cref="SessionlessEndpoints"/>): serving it reads no session, the files before authentication and
/// the fallback by its endpoint metadata.
/// </summary>
internal static partial class SpaHosting
{
    /// <summary>The folder Vite writes content-hashed files to.</summary>
    public const string HashedAssetsPath = "/assets";

    /// <summary>The cache policy of content-hashed files.</summary>
    public const string ImmutableCacheControl = "public, max-age=31536000, immutable";

    /// <summary>The cache policy of everything else.</summary>
    public const string RevalidateCacheControl = "no-cache";

    private const string IndexFile = "index.html";

    /// <summary>
    /// Adds the static files middleware for the SPA build, when it exists and no dev server is configured.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="options">The BFF options.</param>
    /// <returns>The SPA's file provider, or <see langword="null"/> when the BFF serves no build.</returns>
    public static PhysicalFileProvider? UseSpaStaticFiles(this WebApplication app, BffOptions options)
    {
        if (options.Spa.DevServerAddress is not null)
        {
            return null;
        }

        var root = Path.GetFullPath(options.Spa.RootPath, app.Environment.ContentRootPath);
        if (!File.Exists(Path.Combine(root, IndexFile)))
        {
            LogNoSpaBuild(app.Logger, root);
            return null;
        }

        var files = new PhysicalFileProvider(root);
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,
            ContentTypeProvider = new FileExtensionContentTypeProvider(),
            OnPrepareResponse = context => context.Context.Response.Headers.CacheControl =
                context.Context.Request.Path.StartsWithSegments(HashedAssetsPath, StringComparison.Ordinal)
                    ? ImmutableCacheControl
                    : RevalidateCacheControl,
        });

        return files;
    }

    /// <summary>
    /// Maps the fallback that answers client-route navigations with <c>index.html</c>. The API and BFF prefixes have
    /// their own 404 endpoints and never reach it; paths that look like files (<c>{**path:file}</c>) get a 404.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="files">The SPA's file provider.</param>
    public static void MapSpaFallback(this WebApplication app, PhysicalFileProvider files)
    {
        var index = files.GetFileInfo(IndexFile);
        app.MapFallback(async context =>
        {
            if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
            {
                context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                return;
            }

            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.Headers.CacheControl = RevalidateCacheControl;
            context.Response.ContentLength = index.Length;
            if (HttpMethods.IsGet(context.Request.Method))
            {
                await context.Response.SendFileAsync(index, context.RequestAborted).ConfigureAwait(false);
            }
        }).AllowAnonymous().WithoutSession();

        // A file the build does not contain (an old hashed asset, a mistyped URL) is a plain 404, not index.html and
        // not a redirect to the sign-in.
        app.MapFallback("{**path:file}", context =>
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }).AllowAnonymous().WithoutSession();
    }

    [LoggerMessage(EventId = 50, Level = LogLevel.Warning, Message = "No SPA build at {Root}: the BFF serves only the API. Build src/Frontend or set Bff:Spa:DevServerAddress.")]
    private static partial void LogNoSpaBuild(ILogger logger, string root);
}
