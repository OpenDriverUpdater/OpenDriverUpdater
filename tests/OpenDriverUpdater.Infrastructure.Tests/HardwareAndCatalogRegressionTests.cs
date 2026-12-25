using System.Net;
using OpenDriverUpdater.Core.Models;
using OpenDriverUpdater.Infrastructure.Hardware;
using OpenDriverUpdater.Infrastructure.Sources;
using Xunit;

namespace OpenDriverUpdater.Infrastructure.Tests;

public class HardwareAndCatalogRegressionTests
{
    [Fact]
    public void ResolveIdsForDevice_MergesPnpHardwareIdsAndDeviceSpecificCompatibleIds()
    {
        const string instanceId = @"PCI\VEN_10DE&DEV_2C05&SUBSYS_53111462&REV_A1\4&1234ABCD&0&0008";
        var pnpMap = new Dictionary<string, (IReadOnlyList<string> HardwareIds, IReadOnlyList<string> CompatibleIds)>(
            StringComparer.OrdinalIgnoreCase)
        {
            [instanceId] = (
                HardwareIds: [@"PCI\VEN_10DE&DEV_2C05&SUBSYS_53111462&REV_A1", @"PCI\VEN_10DE&DEV_2C05&SUBSYS_53111462"],
                CompatibleIds: [@"PCI\VEN_10DE&DEV_2C05", @"PCI\VEN_10DE&DEV_2C05&CC_030000", @"PCI\CC_0300"]
            )
        };

        var (hwIds, compatIds) = WmiHardwareScanner.ResolveIdsForDevice(instanceId, pnpMap);

        Assert.Contains(@"PCI\VEN_10DE&DEV_2C05&SUBSYS_53111462&REV_A1", hwIds);
        Assert.Contains(@"PCI\VEN_10DE&DEV_2C05", hwIds);
        Assert.DoesNotContain(@"PCI\VEN_10DE&DEV_2C05&CC_030000", hwIds);
        Assert.DoesNotContain(@"PCI\CC_0300", hwIds);
        Assert.Equal(3, compatIds.Count);
    }

    [Fact]
    public void ExtractFallbackHardwareIds_StripsInstanceAndSubTokensForPciAndUsb()
    {
        var pciIds = WmiHardwareScanner.ExtractFallbackHardwareIds(
            @"PCI\VEN_10EC&DEV_8126&SUBSYS_7E511462&REV_01\01000000684CE00000");

        Assert.Contains(@"PCI\VEN_10EC&DEV_8126&SUBSYS_7E511462&REV_01", pciIds);
        Assert.Contains(@"PCI\VEN_10EC&DEV_8126&SUBSYS_7E511462", pciIds);
        Assert.Contains(@"PCI\VEN_10EC&DEV_8126", pciIds);
        Assert.DoesNotContain(pciIds, id => id.Contains("01000000684CE00000", StringComparison.OrdinalIgnoreCase));

        var usbIds = WmiHardwareScanner.ExtractFallbackHardwareIds(
            @"USB\VID_0BDA&PID_4C68&REV_0001&MI_00\9&9C4D365&0&0000");

        Assert.Contains(@"USB\VID_0BDA&PID_4C68&REV_0001&MI_00", usbIds);
        Assert.Contains(@"USB\VID_0BDA&PID_4C68&REV_0001", usbIds);
        Assert.DoesNotContain(usbIds, id => id.Contains("9&9C4D365", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BuildSearchQueries_CleansUsbMiAndSkipsGenericIds()
    {
        var queries = MicrosoftCatalogSource.BuildSearchQueries([
            @"USB\VID_0BDA&PID_4C68&REV_0001&MI_00\9&9C4D365&0&0000",
            @"USB\VID_0BDA&PID_4C68&CC_0100",
            @"USB\COMPOSITE",
            @"USB\ROOT_HUB30"
        ]);

        Assert.Contains(@"USB\VID_0BDA&PID_4C68&REV_0001&MI_00", queries);
        Assert.Contains(@"USB\VID_0BDA&PID_4C68&REV_0001", queries);
        Assert.Contains(@"USB\VID_0BDA&PID_4C68", queries);
        Assert.DoesNotContain(queries, q => q.Contains("&CC_", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(queries, q => q.Equals(@"USB\COMPOSITE", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(queries, q => q.StartsWith(@"USB\ROOT_HUB", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BuildSearchQueries_LimitsQueriesPerDevice()
    {
        var queries = MicrosoftCatalogSource.BuildSearchQueries([
            @"PCI\VEN_10DE&DEV_2C05&SUBSYS_89F61043&REV_A1",
            @"PCI\VEN_10DE&DEV_2C05&SUBSYS_89F61043",
            @"PCI\VEN_10DE&DEV_2C05",
            @"PCI\VEN_10DE&DEV_2C05&REV_A1"
        ]);

        Assert.Equal(MicrosoftCatalogSource.MaxQueriesPerDevice, queries.Count);
        Assert.Equal(@"PCI\VEN_10DE&DEV_2C05&SUBSYS_89F61043&REV_A1", queries[0]);
        Assert.Equal(@"PCI\VEN_10DE&DEV_2C05&SUBSYS_89F61043", queries[1]);
        Assert.Equal(@"PCI\VEN_10DE&DEV_2C05", queries[2]);
    }

    private sealed class SequenceHttpHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses;
        public int Calls { get; private set; }

        public SequenceHttpHandler(params HttpResponseMessage[] responses) =>
            _responses = new Queue<HttpResponseMessage>(responses);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(_responses.Dequeue());
        }
    }

    [Fact]
    public async Task SearchAsync_RetriesOn429And503WithBackoff_ReturnsCandidates()
    {
        const string validCatalogHtml = """
            <html><body>
            <table id="ctl00_catalogBody_updateMatches">
              <tr id="headerRow"><td>Select</td><td>Title</td><td>Products</td><td>Classification</td><td>Last Updated</td><td>Version</td><td>Size</td></tr>
              <tr id="row1">
                <td></td>
                <td><a id="11111111-1111-1111-1111-111111111111_link">NVIDIA - Display - 32.0.16.2124</a></td>
                <td>NVIDIA</td>
                <td>Drivers (Display)</td>
                <td>11/12/2026</td>
                <td>32.0.16.2124</td>
                <td><span>100 MB</span><span>104857600</span></td>
              </tr>
            </table>
            </body></html>
            """;

        var handler = new SequenceHttpHandler(
            new HttpResponseMessage(HttpStatusCode.TooManyRequests),
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(validCatalogHtml) }
        );
        using var http = new HttpClient(handler);
        var sut = new MicrosoftCatalogSource(http, new TestLogger(), TimeSpan.Zero, TimeSpan.FromMilliseconds(1));

        var device = new DeviceInfo
        {
            Name = "NVIDIA GeForce RTX 5070 Ti",
            HardwareIds = [@"PCI\VEN_10DE&DEV_2C05"]
        };

        var results = await sut.SearchAsync(device);

        Assert.Equal(3, handler.Calls);
        var candidate = Assert.Single(results);
        Assert.Equal("32.0.16.2124", candidate.Version);
    }
}
