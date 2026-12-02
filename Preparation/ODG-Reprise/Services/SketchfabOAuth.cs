// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

internal static class SketchfabOAuth
{
    internal static bool IsLoopback(Uri? uri) => uri is { Scheme: "http", IsLoopback: true }
        && uri.Host == "127.0.0.1" && !uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0;

    internal static bool IsCallback(Uri? uri) => IsLoopback(uri)
        || uri is { Scheme: "https", UserInfo.Length: 0, Fragment.Length: 0 };

    internal static string Parse(Uri callback, string state, Uri returned)
    {
        if (returned.GetLeftPart(UriPartial.Query) != callback.GetLeftPart(UriPartial.Query))
            throw new InvalidDataException("La redirection OAuth ne correspond pas à cette connexion.");
        return Token(returned.Fragment.TrimStart('#'), state);
    }

    internal static HttpListener Listen(Uri callback)
    {
        if (!IsLoopback(callback)) throw new InvalidDataException("Adresse de réception locale invalide.");
        var listener = new HttpListener();
        try
        {
            listener.Prefixes.Add(callback.GetLeftPart(UriPartial.Authority) + "/");
            listener.Start();
            return listener;
        }
        catch { listener.Close(); throw; }
    }

    internal static async Task<string> Receive(HttpListener listener, Uri callback, string state, CancellationToken token)
    {
        var origin = callback.GetLeftPart(UriPartial.Authority);
        while (true)
        {
            var context = await listener.GetContextAsync().WaitAsync(token);
            var request = context.Request;
            using var response = context.Response;
            response.Headers["Cache-Control"] = "no-store";
            response.Headers["Referrer-Policy"] = "no-referrer";
            response.Headers["X-Content-Type-Options"] = "nosniff";
            if (request.Url?.GetLeftPart(UriPartial.Query) != callback.AbsoluteUri
                || !IPAddress.IsLoopback(request.RemoteEndPoint.Address))
            {
                response.StatusCode = 404;
                continue;
            }
            if (request.HttpMethod == "GET")
            {
                var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(18));
                response.Headers["Content-Security-Policy"] = $"default-src 'none'; script-src 'nonce-{nonce}'; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'";
                response.ContentType = "text/html; charset=utf-8";
                var html = $$"""
                    <!doctype html><meta charset="utf-8"><title>OpenDarkLivery</title>
                    <p id="status">Vérification de la connexion Sketchfab…</p>
                    <script nonce="{{nonce}}">
                    const payload = window.location.hash.slice(1);
                    history.replaceState(null, "", window.location.pathname);
                    fetch(window.location.pathname, {method:"POST",body:payload,credentials:"omit",cache:"no-store"})
                        .then(r => document.querySelector("#status").textContent = r.ok
                            ? "Retour reçu. Vous pouvez revenir dans OpenDarkLivery."
                            : "Retour invalide. Relancez la connexion depuis OpenDarkLivery.");
                    </script>
                    """;
                await Write(response, html, token);
                continue;
            }
            if (request.HttpMethod != "POST" || request.Headers["Origin"] != origin
                || request.ContentLength64 is < 1 or > 8192)
            {
                response.StatusCode = 403;
                continue;
            }
            var bytes = new byte[request.ContentLength64];
            await request.InputStream.ReadExactlyAsync(bytes, token);
            try
            {
                var access = Token(Encoding.UTF8.GetString(bytes), state);
                await Write(response, "Retour OAuth reçu.", token);
                return access;
            }
            catch (InvalidDataException) { response.StatusCode = 400; }
            catch (UnauthorizedAccessException) { response.StatusCode = 400; throw; }
        }
    }

    private static string Token(string fragment, string expectedState)
    {
        var fields = fragment.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(item => item.Split('=', 2)).Where(item => item.Length == 2)
            .ToLookup(item => Uri.UnescapeDataString(item[0]), item => Uri.UnescapeDataString(item[1]), StringComparer.Ordinal);
        if (fields["state"].Count() != 1 || fields["state"].First() != expectedState)
            throw new InvalidDataException("État OAuth invalide.");
        if (fields.Contains("error")) throw new UnauthorizedAccessException("La connexion a été refusée sur Sketchfab.");
        if (fields["access_token"].Count() != 1 || string.IsNullOrWhiteSpace(fields["access_token"].First()))
            throw new InvalidDataException("Sketchfab n’a pas envoyé de jeton OAuth valide.");
        return fields["access_token"].First();
    }

    private static async Task Write(HttpListenerResponse response, string body, CancellationToken token)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes, token);
    }
}
