using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;

namespace Read2Me.App.Api
{
    /// <summary>
    /// Whether a request names this host in its <c>Host</c> header. A malicious site can point its own
    /// domain at 127.0.0.1 (DNS rebinding); its page then reads the host as same-origin, which
    /// <see cref="RequestIsolation"/> can't tell from the app's own page. The header still holds the
    /// attacker's domain, so it is what gives the request away.
    /// </summary>
    public static class HostCheck
    {
        /// <summary>
        /// Refuses a request for any other host name with 403, on every route and file mount. Not
        /// ASP.NET's <c>AllowedHosts</c>: that runs ahead of the security headers, and a settings file
        /// can turn it off.
        /// </summary>
        public static IApplicationBuilder UseHostCheck(this IApplicationBuilder app, IReadOnlyCollection<string> additionalOrigins)
        {
            // Bound addresses are known only once the server has started, so read them at the first request.
            var allowed = new Lazy<IReadOnlySet<string>>(() => AllowedHosts(
                app.ServerFeatures.Get<IServerAddressesFeature>()?.Addresses ?? [], additionalOrigins));

            return app.Use(async (context, next) =>
            {
                var host = context.Request.Host.Host;
                if (allowed.Value.Contains(host))
                {
                    await next(context);
                    return;
                }

                await Results.Problem(
                    $"Refused: a request for the host '{host}', which isn't this one. " +
                    $"For a demo on another device, start the host with {RequestIsolation.AdditionalOriginsKey} set to its origin (README, \"Open the app from another device\").",
                    statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(context);
            });
        }

        /// <summary>
        /// The host names a request may carry, without ports: the loopback names, each address the host
        /// is explicitly bound to, and the <see cref="RequestIsolation.AdditionalOriginsKey"/> hosts. An
        /// any-address binding adds only the loopback names.
        /// </summary>
        public static IReadOnlySet<string> AllowedHosts(IEnumerable<string> addresses, IEnumerable<string> additionalOrigins) =>
            RequestIsolation.OwnOrigins(addresses, development: false)
                .Concat(additionalOrigins)
                .Select(origin => new Uri(origin).Host)
                .Concat(RequestIsolation.LoopbackNames)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
