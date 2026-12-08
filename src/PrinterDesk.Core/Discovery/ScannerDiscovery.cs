namespace PrinterDesk.Core.Discovery;

public sealed record DiscoveredScanner(string Name, Uri BaseUri)
{
    public override string ToString() => $"{Name} ({BaseUri.Host})";

    /// <summary>Builds the eSCL root from what the user typed: an IP, a host name or a full URL.</summary>
    public static DiscoveredScanner FromAddress(string address)
    {
        address = address.Trim();
        var uri = address.Contains("://", StringComparison.Ordinal)
            ? new Uri(address)
            : new Uri($"http://{address}/eSCL/");
        return new DiscoveredScanner(uri.Host, uri);
    }
}

/// <summary>Finds eSCL scanners on the local network via mDNS (<c>_uscan._tcp</c>), using the Windows DNS client.</summary>
public static class ScannerDiscovery
{
    private const string Service = "_uscan._tcp.local";
    private static readonly TimeSpan ResolveTimeout = TimeSpan.FromSeconds(2);

    public static async Task<IReadOnlyList<DiscoveredScanner>> FindAsync(TimeSpan scanTime, CancellationToken ct = default)
    {
        var names = await DnsSdNative.BrowseAsync(Service, scanTime, ct).ConfigureAwait(false);
        var instances = await Task.WhenAll(names.Select(n => DnsSdNative.ResolveAsync(n, ResolveTimeout, ct))).ConfigureAwait(false);

        var result = new List<DiscoveredScanner>();
        foreach (var instance in instances)
        {
            if (instance is { Port: > 0 } && ToScanner(instance) is { } scanner && !result.Contains(scanner))
                result.Add(scanner);
        }

        return result;
    }

    /// <summary>
    /// The eSCL root from a resolved instance: TXT <c>rs</c> is the path (default <c>eSCL</c>), <c>ty</c> the
    /// model name (default: the instance name without the service suffix).
    /// </summary>
    internal static DiscoveredScanner? ToScanner(DnsSdNative.Instance instance)
    {
        var host = instance.Address?.ToString() ?? instance.HostName?.TrimEnd('.');
        if (string.IsNullOrEmpty(host))
            return null;

        var p = instance.Properties;
        var root = p.TryGetValue("rs", out var rs) && !string.IsNullOrWhiteSpace(rs) ? rs.Trim('/') : "eSCL";
        var name = p.TryGetValue("ty", out var ty) && !string.IsNullOrWhiteSpace(ty) ? ty : DisplayName(instance.Name);
        return new DiscoveredScanner(name, new Uri($"http://{host}:{instance.Port}/{root}/"));
    }

    private static string DisplayName(string instanceName)
    {
        var i = instanceName.IndexOf("._uscan.", StringComparison.OrdinalIgnoreCase);
        return i > 0 ? instanceName[..i] : instanceName;
    }
}
