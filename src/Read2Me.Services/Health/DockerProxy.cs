namespace Read2Me.Services.Health;

/// <summary>
/// The <c>read2me-proxy</c> container (<c>Infra/docker-compose.yml</c>): every AI service sits on an
/// internal network, and only the proxy publishes their ports. Compose starts it through
/// <c>depends_on</c>; a plain <c>docker start</c> doesn't, so the app starts it before any service.
/// It holds no VRAM and serves every service, so stopping one service leaves it running.
/// </summary>
public static class DockerProxy
{
    /// <summary>The compose service name.</summary>
    public const string Name = "proxy";

    /// <summary>The Docker container name.</summary>
    public const string ContainerName = "read2me-proxy";
}

/// <summary>
/// What making sure the proxy runs did: whether it runs now, whether this call started it, and why not.
/// </summary>
public sealed record ProxyStartResult(bool Succeeded, bool Started, string? Error);
