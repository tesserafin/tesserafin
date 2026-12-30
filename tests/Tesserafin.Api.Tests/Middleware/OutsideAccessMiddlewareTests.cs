using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Api.Middleware;
using Tesserafin.Common.Net;
using Tesserafin.Model.Net;
using Xunit;

namespace Tesserafin.Api.Tests.Middleware;

public static class OutsideAccessMiddlewareTests
{
    private const string Home = "192.168.1.30";
    private const string Outside = "203.0.113.5";

    [Theory]
    [InlineData(Home, "http", false)]
    [InlineData("::ffff:" + Home, "http", false)]
    [InlineData(Home, "http", true)]
    [InlineData(Outside, "https", true)]
    public static async Task Invoke_AllowedVisitor_Continues(string visitor, string scheme, bool isRemoteAccessOn)
    {
        var context = await InvokeAsync(visitor, scheme, isRemoteAccessOn, address: "https://media.example.org");

        Assert.Equal(StatusCodes.Status204NoContent, context.Response.StatusCode);
    }

    [Theory]
    [InlineData("http", false, "home network only")]
    [InlineData("https", false, "home network only")]
    [InlineData("http", true, "over HTTPS only")]
    public static async Task Invoke_RefusedVisitor_IsToldWhy(string scheme, bool isRemoteAccessOn, string reason)
    {
        var context = await InvokeAsync(Outside, scheme, isRemoteAccessOn, address: null);

        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        Assert.Equal("text/plain", context.Response.ContentType);
        Assert.Contains(reason, ReadBody(context), System.StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Outside, false)]
    [InlineData(Outside, true)]
    [InlineData(Outside + ":50123, " + Home, true)]
    [InlineData("[2001:db8::5]:50123", true)]
    public static async Task Invoke_OutsideVisitorOfAnUnknownProxy_IsRefused(string forwardedFor, bool isRemoteAccessOn)
    {
        foreach (var proxy in new[] { Home, "192.168.1.20" })
        {
            var context = await InvokeAsync(proxy, "https", isRemoteAccessOn, address: null, forwardedFor);

            Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
            Assert.Contains("does not know", ReadBody(context), System.StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(Home)]
    [InlineData("unknown")]
    [InlineData("")]
    public static async Task Invoke_HomeVisitorOfAnUnknownProxy_Continues(string forwardedFor)
    {
        var context = await InvokeAsync("192.168.1.20", "http", isRemoteAccessOn: false, address: null, forwardedFor);

        Assert.Equal(StatusCodes.Status204NoContent, context.Response.StatusCode);
    }

    [Fact]
    public static async Task Invoke_WithoutHttpsFromOutside_GoesToTheAddressThatHasACertificate()
    {
        var context = await InvokeAsync(Outside, "http", isRemoteAccessOn: true, address: "https://media.example.org/base");

        Assert.Equal(StatusCodes.Status307TemporaryRedirect, context.Response.StatusCode);
        Assert.Equal("https://media.example.org/base/web/index.html?a=%C3%A9", context.Response.Headers.Location);
    }

    private static string ReadBody(HttpContext context)
        => Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());

    private static async Task<HttpContext> InvokeAsync(string visitor, string scheme, bool isRemoteAccessOn, string? address, string? forwardedFor = null)
    {
        var network = new Mock<INetworkManager>();
        network.Setup(x => x.IsInLocalNetwork(It.IsAny<IPAddress>())).Returns((IPAddress x) => x.Equals(IPAddress.Parse(Home)));
        network.Setup(x => x.IsAccessAllowed(It.IsAny<IPAddress>())).Returns(isRemoteAccessOn);
        var context = new DefaultHttpContext();
        context.Connection.LocalIpAddress = IPAddress.Parse("192.168.1.20");
        context.Connection.RemoteIpAddress = IPAddress.Parse(visitor);
        context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString("somewhere.example.net", 8096);
        context.Request.PathBase = "/base";
        context.Request.Path = "/web/index.html";
        context.Request.QueryString = new QueryString("?a=%C3%A9");
        context.Response.Body = new MemoryStream();

        await new OutsideAccessMiddleware(
                x =>
                {
                    x.Response.StatusCode = StatusCodes.Status204NoContent;
                    return Task.CompletedTask;
                },
                NullLogger<OutsideAccessMiddleware>.Instance)
            .Invoke(context, network.Object, Mock.Of<IRemoteAccess>(x => x.GetInfo() == new RemoteAccessInfo { Address = address }));
        return context;
    }
}
