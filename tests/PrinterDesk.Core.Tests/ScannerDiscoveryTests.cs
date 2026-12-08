using System.Net;
using PrinterDesk.Core.Discovery;

namespace PrinterDesk.Core.Tests;

public class ScannerDiscoveryTests
{
    private static DnsSdNative.Instance Instance(IPAddress? address, string? host, int port, params (string Key, string Value)[] txt) =>
        new("HP ENVY 6400 series [A1B2C3]._uscan._tcp.local", host, address, port,
            txt.ToDictionary(t => t.Key, t => t.Value, StringComparer.OrdinalIgnoreCase));

    [Fact]
    public void UsesTxtRootAndModelName()
    {
        var scanner = ScannerDiscovery.ToScanner(Instance(IPAddress.Parse("192.168.1.130"), "envy.local", 8080, ("rs", "/eSCL/"), ("ty", "HP ENVY 6400 series")));

        Assert.Equal(new DiscoveredScanner("HP ENVY 6400 series", new Uri("http://192.168.1.130:8080/eSCL/")), scanner);
    }

    [Fact]
    public void DefaultsToEsclRootAndInstanceName()
    {
        var scanner = ScannerDiscovery.ToScanner(Instance(IPAddress.Parse("10.0.0.5"), null, 80, ("rs", " ")));

        Assert.Equal(new DiscoveredScanner("HP ENVY 6400 series [A1B2C3]", new Uri("http://10.0.0.5:80/eSCL/")), scanner);
    }

    [Fact]
    public void FallsBackToHostNameWithoutAnIPv4Address()
    {
        var scanner = ScannerDiscovery.ToScanner(Instance(null, "envy.local.", 443, ("rs", "scan")));

        Assert.Equal(new Uri("http://envy.local:443/scan/"), scanner?.BaseUri);
    }

    [Fact]
    public void SkipsAnInstanceWithoutAnAddressOrHost()
    {
        Assert.Null(ScannerDiscovery.ToScanner(Instance(null, null, 80)));
    }
}
