using GitHubAccelerator.Core.Dns;

namespace GitHubAccelerator.Core.Tests;

public class DohJsonParserTests
{
    [Fact]
    public void ParsesARecordsAndIgnoresCnameEntries()
    {
        const string json = """
        {"Status":0,"Answer":[
          {"name":"github.com.","type":5,"data":"github.map.fastly.net."},
          {"name":"github.com.","type":1,"data":"140.82.112.3"},
          {"name":"github.com.","type":1,"data":"20.205.243.166"}
        ]}
        """;

        var result = DohJsonParser.Parse(json, "github.com");

        Assert.Equal(new[] { "140.82.112.3", "20.205.243.166" }, result.Select(ip => ip.ToString()));
    }

    [Fact]
    public void ParsesAaaaRecords()
    {
        const string json = """
        {"Status":0,"Answer":[
          {"name":"raw.githubusercontent.com.","type":28,"data":"2606:50c0:8000::154"},
          {"name":"raw.githubusercontent.com.","type":28,"data":"2606:50c0:8001::154"}
        ]}
        """;

        var result = DohJsonParser.Parse(json, "raw.githubusercontent.com");

        Assert.Equal(2, result.Count);
        Assert.All(result, ip => Assert.Equal(System.Net.Sockets.AddressFamily.InterNetworkV6, ip.AddressFamily));
    }

    [Theory]
    [InlineData("""{"Status":3,"Answer":[]}""")]
    [InlineData("""{"Status":0}""")]
    [InlineData("not json at all")]
    [InlineData("")]
    public void ReturnsEmptyForErrorOrMalformedResponse(string json)
    {
        Assert.Empty(DohJsonParser.Parse(json, "github.com"));
    }

    [Fact]
    public void IgnoresAnswersThatAreNotIpAddresses()
    {
        const string json = """
        {"Status":0,"Answer":[
          {"name":"github.com.","type":1,"data":"not-an-ip"},
          {"name":"github.com.","type":1,"data":"140.82.112.3"}
        ]}
        """;

        var result = DohJsonParser.Parse(json, "github.com");

        Assert.Single(result);
        Assert.Equal("140.82.112.3", result[0].ToString());
    }
}
