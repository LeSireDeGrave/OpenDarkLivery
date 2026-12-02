// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class SketchfabOAuthTests
{
    [Fact]
    public void ValidatesAddressAndStateBeforeReadingTheToken()
    {
        var callback = new Uri("https://example.com/callback");
        Assert.Equal("test-token", SketchfabOAuth.Parse(callback, "abc", new(callback, "#state=abc&access_token=test%2Dtoken")));
        Assert.Throws<InvalidDataException>(() => SketchfabOAuth.Parse(callback, "abc",
            new(callback, "#state=abc&state=abc&access_token=invalid")));
        Assert.Throws<InvalidDataException>(() => SketchfabOAuth.Parse(callback, "abc",
            new("https://example.com/other#state=abc&access_token=invalid")));
    }

    [Fact]
    public async Task LoopbackOnlyAcceptsTheRegisteredPathAndState()
    {
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        var callback = new Uri($"http://127.0.0.1:{port}/sketchfab");
        using var listener = SketchfabOAuth.Listen(callback);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var http = new HttpClient();
        var task = SketchfabOAuth.Receive(listener, callback, "state", deadline.Token);
        using var get = await http.GetAsync(callback, deadline.Token);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Contains("history.replaceState", await get.Content.ReadAsStringAsync(deadline.Token));
        using var invalid = await Submit("state=other&access_token=test");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var valid = await Submit("state=state&access_token=test");
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        Assert.Equal("test", await task);

        async Task<HttpResponseMessage> Submit(string input)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, callback) { Content = new StringContent(input) };
            request.Headers.Add("Origin", callback.GetLeftPart(UriPartial.Authority));
            return await http.SendAsync(request, deadline.Token);
        }
    }
}
