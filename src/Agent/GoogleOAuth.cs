using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    /// <summary>OAuth 2.0 tokens obtained from a Google "Sign in with Google" flow.</summary>
    public class GoogleOAuthTokens
    {
        public string ClientId { get; set; }
        public string ClientSecret { get; set; }
        public string ProjectId { get; set; }
        public string AccessToken { get; set; }
        public string RefreshToken { get; set; }
        /// <summary>UTC expiry of <see cref="AccessToken"/>.</summary>
        public DateTime ExpiresUtc { get; set; }
    }

    /// <summary>
    /// OAuth 2.0 authorization-code flow for Google services. The user authorizes in the
    /// browser, Google redirects to a loopback URL where this class captures the code and
    /// exchanges it for tokens at oauth2.googleapis.com. A refresh token keeps the session
    /// alive, so the plugin only asks the user to sign in once.
    /// </summary>
    public static class GoogleOAuth
    {
        private const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
        private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
        private const string Scope = "https://www.googleapis.com/auth/cloud-platform https://www.googleapis.com/auth/generative-language.retriever";

        /// <summary>Loopback redirect path used by the sign-in flow.</summary>
        public const string RedirectPath = "http://localhost";

        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        /// <summary>Builds the Google consent URL. The redirect URI must be registered in the
        /// OAuth client's authorized redirect URIs (e.g. http://localhost:PORT/).</summary>
        public static string BuildAuthUrl(string clientId, string redirectUri, string state, string codeChallenge)
        {
            return AuthEndpoint +
                "?client_id=" + Uri.EscapeDataString(clientId) +
                "&redirect_uri=" + Uri.EscapeDataString(redirectUri) +
                "&response_type=code" +
                "&scope=" + Uri.EscapeDataString(Scope) +
                "&access_type=offline" +
                "&prompt=consent" +
                "&code_challenge=" + Uri.EscapeDataString(codeChallenge) +
                "&code_challenge_method=S256" +
                "&state=" + Uri.EscapeDataString(state);
        }

        /// <summary>Creates a random URL-safe value for OAuth state or PKCE.</summary>
        public static string CreateRandomValue()
        {
            var bytes = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return Base64Url(bytes);
        }

        /// <summary>Returns the S256 PKCE challenge for a verifier.</summary>
        public static string CreateChallenge(string verifier)
        {
            using (var sha = SHA256.Create()) return Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
        }

        private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        /// <summary>
        /// Starts an <see cref="HttpListener"/> on the given loopback prefix and waits for the
        /// Google redirect containing the authorization code. Returns the code, or throws when
        /// the user cancels/denies or <paramref name="ct"/> is cancelled. The listener is
        /// stopped before returning. A plain success/failure HTML page is sent to the browser.
        /// </summary>
        public static async Task<string> ListenForCodeAsync(string prefix, string expectedState, CancellationToken ct)
        {
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            listener.Start();
            using (ct.Register(() => { try { listener.Stop(); } catch { } }))
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    HttpListenerContext ctx;
                    try { ctx = await listener.GetContextAsync().ConfigureAwait(false); }
                    catch (HttpListenerException) { break; }

                    try
                    {
                        string query = ctx.Request.Url.Query ?? "";
                        var qs = HttpUtility.ParseQueryString(query);
                        string code = qs["code"];
                        string state = qs["state"];
                        string error = qs["error"];

                        if (state != expectedState)
                        {
                            ctx.Response.StatusCode = 400;
                            continue;
                        }
                        if (!string.IsNullOrEmpty(error))
                        {
                            WriteHtml(ctx.Response, "<html><body style='font-family:Segoe UI;padding:24px;'><h2>Authorization failed</h2><p>Google returned: " +
                                HttpUtility.HtmlEncode(error) + "</p><p>You can close this window and retry in Altium.</p></body></html>");
                            throw new InvalidOperationException("Google OAuth error: " + error);
                        }

                        if (string.IsNullOrEmpty(code) || state != expectedState)
                        {
                            WriteHtml(ctx.Response, "<html><body style='font-family:Segoe UI;padding:24px;'>Waiting for the Google callback... You can close this window.</body></html>");
                            continue;
                        }

                        WriteHtml(ctx.Response, "<html><body style='font-family:Segoe UI;padding:24px;'><h2>Success</h2><p>Signed in. You can close this window and return to Altium.</p></body></html>");
                        return code;
                    }
                    finally
                    {
                        try { ctx.Response.OutputStream.Close(); } catch (Exception ex) { Catch.Log("GoogleOAuth.Close", ex); }
                    }
                }
            }
            finally
            {
                try { listener.Stop(); } catch (Exception ex) { Catch.Log("GoogleOAuth.Stop", ex); }
                try { listener.Close(); } catch (Exception ex) { Catch.Log("GoogleOAuth.CloseListener", ex); }
            }
            throw new OperationCanceledException("Google sign-in was cancelled.", ct);
        }

        /// <summary>Exchanges the authorization code for access + refresh tokens.</summary>
        public static async Task<GoogleOAuthTokens> ExchangeCodeAsync(string code, string clientId, string clientSecret, string redirectUri, string verifier, CancellationToken ct)
        {
            var tokens = await TokenRequestAsync(new Dictionary<string, string>
            {
                ["code"] = code,
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["redirect_uri"] = redirectUri,
                ["code_verifier"] = verifier,
                ["grant_type"] = "authorization_code"
            }, ct).ConfigureAwait(false);
            tokens.ClientId = clientId;
            tokens.ClientSecret = clientSecret;
            return tokens;
        }

        /// <summary>Refreshes an expired access token using the stored refresh token.</summary>
        public static async Task<GoogleOAuthTokens> RefreshAccessTokenAsync(string clientId, string clientSecret, string refreshToken, CancellationToken ct)
        {
            var tokens = await TokenRequestAsync(new Dictionary<string, string>
            {
                ["refresh_token"] = refreshToken,
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["grant_type"] = "refresh_token"
            }, ct).ConfigureAwait(false);
            tokens.ClientId = clientId;
            tokens.ClientSecret = clientSecret;
            tokens.RefreshToken = refreshToken;
            return tokens;
        }

        private static async Task<GoogleOAuthTokens> TokenRequestAsync(Dictionary<string, string> form, CancellationToken ct)
        {
            using (var content = new FormUrlEncodedContent(form))
            using (HttpResponseMessage resp = await _http.PostAsync(TokenEndpoint, content, ct).ConfigureAwait(false))
            {
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException("Google OAuth error HTTP " + (int)resp.StatusCode + ": " + body);

                JObject json;
                try { json = JObject.Parse(body); }
                catch (Exception ex) { throw new InvalidOperationException("Google OAuth: invalid token response: " + body, ex); }

                return new GoogleOAuthTokens
                {
                    AccessToken = json["access_token"]?.Value<string>(),
                    RefreshToken = json["refresh_token"]?.Value<string>(),
                    ExpiresUtc = DateTime.UtcNow.AddSeconds(json["expires_in"]?.Value<long>() ?? 3600)
                };
            }
        }

        private static void WriteHtml(HttpListenerResponse response, string html)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(html);
            response.StatusCode = 200;
            response.ContentType = "text/html; charset=utf-8";
            response.ContentLength64 = bytes.Length;
            response.OutputStream.Write(bytes, 0, bytes.Length);
        }

        /// <summary>Finds a free TCP port for the loopback redirect listener.</summary>
        public static int FindFreePort(int preferred, int maxAttempts = 20)
        {
            int port = preferred;
            for (int i = 0; i < maxAttempts; i++)
            {
                var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, port);
                try
                {
                    probe.Start();
                    probe.Stop();
                    return port;
                }
                catch { }
                port++;
            }
            return preferred;
        }
    }
}
