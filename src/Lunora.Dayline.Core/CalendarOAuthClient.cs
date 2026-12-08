using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Lunora.Dayline.Core;

public sealed record OAuthTokenSet(string AccessToken, string? RefreshToken, DateTimeOffset ExpiresAt, string? Scope, string? TokenType);
public sealed record OAuthClientSettings(string GoogleClientId = "", string MicrosoftClientId = "", string GoogleClientSecret = "");
public sealed record OAuthConnectResult(string Provider, string? AccountLabel, DateTimeOffset ExpiresAt, string[] Scopes);

public static class CalendarOAuthClient
{
    private static readonly HttpClient Http = new();

    public static async Task<OAuthConnectResult> ConnectAsync(string provider, string clientId, string? clientSecret = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(clientId)) throw new ArgumentException("Сначала укажи Client ID приложения.");
        var google = provider.Equals("Google", StringComparison.OrdinalIgnoreCase);
        if (!google && !provider.Equals("Outlook", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Этот источник пока не поддерживает OAuth-подключение.");
        var scopes = google
            ? new[] { "https://www.googleapis.com/auth/calendar.events", "email", "profile" }
            : new[] { "offline_access", "User.Read", "Calendars.Read" };
        var authorizeEndpoint = google
            ? "https://accounts.google.com/o/oauth2/v2/auth"
            : "https://login.microsoftonline.com/common/oauth2/v2.0/authorize";
        var tokenEndpoint = google
            ? "https://oauth2.googleapis.com/token"
            : "https://login.microsoftonline.com/common/oauth2/v2.0/token";
        var listener = new HttpListener();
        var port = GetFreePort();
        var redirectUri = $"http://127.0.0.1:{port}/";
        listener.Prefixes.Add(redirectUri);
        listener.Start();
        try
        {
            var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
            var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            var state = Base64Url(RandomNumberGenerator.GetBytes(24));
            var query = new Dictionary<string, string>
            {
                ["client_id"] = clientId.Trim(),
                ["redirect_uri"] = redirectUri,
                ["response_type"] = "code",
                ["response_mode"] = "query",
                ["scope"] = string.Join(' ', scopes),
                ["state"] = state,
                ["code_challenge"] = challenge,
                ["code_challenge_method"] = "S256",
                ["access_type"] = "offline",
                ["prompt"] = "consent"
            };
            if (!google) query["prompt"] = "select_account";
            var authUrl = authorizeEndpoint + "?" + string.Join("&", query.Select(x =>
                Uri.EscapeDataString(x.Key) + "=" + Uri.EscapeDataString(x.Value)));
            Process.Start(new ProcessStartInfo(authUrl) { UseShellExecute = true });
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(4));
            var context = await listener.GetContextAsync().WaitAsync(timeout.Token);
            var code = context.Request.QueryString["code"];
            var returnedState = context.Request.QueryString["state"];
            var error = context.Request.QueryString["error"];
            var html = string.IsNullOrWhiteSpace(error)
                ? "<html><meta charset='utf-8'><body style='font:16px Segoe UI;background:#101b26;color:#eaf0f4;padding:40px'><h2>Ответ провайдера получен</h2><p>Atlas проверяет подключение. Дождись результата в приложении.</p></body></html>"
                : "<html><meta charset='utf-8'><body style='font:16px Segoe UI;background:#101b26;color:#eaf0f4;padding:40px'><h2>Подключение не завершено</h2><p>Вернись в Atlas и проверь настройки.</p></body></html>";
            var bytes = Encoding.UTF8.GetBytes(html);
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes, cancellationToken);
            context.Response.Close();
            if (!string.IsNullOrWhiteSpace(error)) throw new InvalidOperationException("Провайдер отклонил авторизацию: " + error);
            if (string.IsNullOrWhiteSpace(code) || !CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(state), Encoding.UTF8.GetBytes(returnedState ?? "")))
                throw new InvalidOperationException("Не удалось подтвердить ответ OAuth. Повтори подключение.");

            var tokenRequest = new Dictionary<string, string>
            {
                ["client_id"] = clientId.Trim(),
                ["code"] = code,
                ["code_verifier"] = verifier,
                ["redirect_uri"] = redirectUri,
                ["grant_type"] = "authorization_code"
            };
            if (google && !string.IsNullOrWhiteSpace(clientSecret))
                tokenRequest["client_secret"] = clientSecret.Trim();
            using var response = await Http.PostAsync(tokenEndpoint, new FormUrlEncodedContent(tokenRequest), cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var detail = "HTTP " + (int)response.StatusCode;
                try
                {
                    using var errorDoc = JsonDocument.Parse(json);
                    if (errorDoc.RootElement.TryGetProperty("error", out var errorCode)) detail += " (" + errorCode.GetString() + ")";
                    if (errorDoc.RootElement.TryGetProperty("error_description", out var errorDescription)) detail += ": " + errorDescription.GetString();
                }
                catch { }
                throw new InvalidOperationException("Google не выдал токен: " + detail);
            }
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var access = root.GetProperty("access_token").GetString()!;
            var refresh = root.TryGetProperty("refresh_token", out var refreshElement) ? refreshElement.GetString() : null;
            var expires = root.TryGetProperty("expires_in", out var expiresElement) ? expiresElement.GetInt32() : 3600;
            var grantedScope = root.TryGetProperty("scope", out var scopeElement) ? scopeElement.GetString() : string.Join(' ', scopes);
            var tokenType = root.TryGetProperty("token_type", out var typeElement) ? typeElement.GetString() : "Bearer";
            var tokenSet = new OAuthTokenSet(access, refresh, DateTimeOffset.UtcNow.AddSeconds(expires), grantedScope, tokenType);
            WindowsTokenVault.Save(provider, tokenSet);
            var account = google ? await GetGoogleAccountAsync(access, cancellationToken) : await GetMicrosoftAccountAsync(access, cancellationToken);
            return new OAuthConnectResult(provider, account, tokenSet.ExpiresAt, scopes);
        }
        finally { listener.Stop(); listener.Close(); }
    }

    public static async Task<string> GetValidAccessTokenAsync(string provider, string clientId, string? clientSecret = null, CancellationToken ct = default)
    {
        var tokens = WindowsTokenVault.Load(provider) ?? throw new InvalidOperationException("Сначала подключи календарь через OAuth.");
        if (tokens.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2)) return tokens.AccessToken;
        if (string.IsNullOrWhiteSpace(tokens.RefreshToken)) throw new InvalidOperationException("Срок действия токена истёк, а Google не выдал refresh token. Переподключи календарь.");
        var endpoint = provider.Equals("Google", StringComparison.OrdinalIgnoreCase)
            ? "https://oauth2.googleapis.com/token"
            : "https://login.microsoftonline.com/common/oauth2/v2.0/token";
        var form = new Dictionary<string, string>
        {
            ["client_id"] = clientId.Trim(),
            ["refresh_token"] = tokens.RefreshToken,
            ["grant_type"] = "refresh_token"
        };
        if (provider.Equals("Google", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(clientSecret))
            form["client_secret"] = clientSecret.Trim();
        using var response = await Http.PostAsync(endpoint, new FormUrlEncodedContent(form), ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Не удалось обновить токен календаря: HTTP " + (int)response.StatusCode);
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var refreshed = new OAuthTokenSet(
            root.GetProperty("access_token").GetString()!,
            root.TryGetProperty("refresh_token", out var refresh) ? refresh.GetString() : tokens.RefreshToken,
            DateTimeOffset.UtcNow.AddSeconds(root.TryGetProperty("expires_in", out var exp) ? exp.GetInt32() : 3600),
            root.TryGetProperty("scope", out var scope) ? scope.GetString() : tokens.Scope,
            root.TryGetProperty("token_type", out var type) ? type.GetString() : tokens.TokenType);
        WindowsTokenVault.Save(provider, refreshed);
        return refreshed.AccessToken;
    }
    private static async Task<string?> GetGoogleAccountAsync(string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/oauth2/v2/userinfo");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        using var response = await Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return doc.RootElement.TryGetProperty("email", out var email) ? email.GetString() : null;
    }

    private static async Task<string?> GetMicrosoftAccountAsync(string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://graph.microsoft.com/v1.0/me?$select=displayName,mail,userPrincipalName");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        using var response = await Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        foreach (var key in new[] { "mail", "userPrincipalName", "displayName" })
            if (root.TryGetProperty(key, out var value) && !string.IsNullOrWhiteSpace(value.GetString())) return value.GetString();
        return null;
    }

    private static int GetFreePort()
    {
        using var socket = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        socket.Start();
        return ((System.Net.IPEndPoint)socket.LocalEndpoint).Port;
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public static class WindowsTokenVault
{
    private static readonly string DirectoryPath = Path.Combine(Environment.GetEnvironmentVariable("LUNORA_DAYLINE_DATA_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline"), "Credentials");

    public static void Save(string provider, OAuthTokenSet tokens)
    {
        Directory.CreateDirectory(DirectoryPath);
        var json = JsonSerializer.SerializeToUtf8Bytes(tokens);
        var protectedBytes = Protect(json);
        var path = Path.Combine(DirectoryPath, provider.ToLowerInvariant() + ".bin");
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, protectedBytes);
        File.Move(temp, path, true);
        CryptographicOperations.ZeroMemory(json);
    }

    public static OAuthTokenSet? Load(string provider)
    {
        var path = Path.Combine(DirectoryPath, provider.ToLowerInvariant() + ".bin");
        if (!File.Exists(path)) return null;
        var protectedBytes = File.ReadAllBytes(path);
        var json = Unprotect(protectedBytes);
        try { return JsonSerializer.Deserialize<OAuthTokenSet>(json); }
        finally { CryptographicOperations.ZeroMemory(json); }
    }

    public static void SaveGoogleClientSecret(string secret)
    {
        Directory.CreateDirectory(DirectoryPath);
        var bytes = Encoding.UTF8.GetBytes(secret ?? string.Empty);
        var protectedBytes = Protect(bytes);
        var path = Path.Combine(DirectoryPath, "google-client-secret.bin");
        var temp = path + ".tmp";
        try
        {
            File.WriteAllBytes(temp, protectedBytes);
            File.Move(temp, path, true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            CryptographicOperations.ZeroMemory(protectedBytes);
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public static string LoadGoogleClientSecret()
    {
        var path = Path.Combine(DirectoryPath, "google-client-secret.bin");
        if (!File.Exists(path))
        {
            var encoded = GoogleOAuthBuildConfig.ClientSecretBase64;
            return string.IsNullOrWhiteSpace(encoded) ? string.Empty : Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
        }
        var protectedBytes = File.ReadAllBytes(path);
        var bytes = Unprotect(protectedBytes);
        try { return Encoding.UTF8.GetString(bytes); }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            CryptographicOperations.ZeroMemory(protectedBytes);
        }
    }

    public static void DeleteGoogleClientSecret()
    {
        var path = Path.Combine(DirectoryPath, "google-client-secret.bin");
        if (File.Exists(path)) File.Delete(path);
    }

    public static void Delete(string provider)
    {
        var path = Path.Combine(DirectoryPath, provider.ToLowerInvariant() + ".bin");
        if (File.Exists(path)) File.Delete(path);
    }

    private static byte[] Protect(byte[] input) => Transform(input, true);
    private static byte[] Unprotect(byte[] input) => Transform(input, false);

    private static byte[] Transform(byte[] input, bool protect)
    {
        var inputPtr = System.Runtime.InteropServices.Marshal.AllocHGlobal(input.Length);
        try
        {
            System.Runtime.InteropServices.Marshal.Copy(input, 0, inputPtr, input.Length);
            var inputBlob = new DataBlob { Length = input.Length, Data = inputPtr };
            DataBlob outputBlob;
            var ok = protect
                ? CryptProtectData(ref inputBlob, "Lunora Atlas OAuth", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out outputBlob)
                : CryptUnprotectData(ref inputBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out outputBlob);
            if (!ok) throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[outputBlob.Length];
                System.Runtime.InteropServices.Marshal.Copy(outputBlob.Data, result, 0, outputBlob.Length);
                return result;
            }
            finally { LocalFree(outputBlob.Data); }
        }
        finally
        {
            var zeros = new byte[input.Length];
            System.Runtime.InteropServices.Marshal.Copy(zeros, 0, inputPtr, input.Length);
            System.Runtime.InteropServices.Marshal.FreeHGlobal(inputPtr);
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct DataBlob { public int Length; public IntPtr Data; }

    [System.Runtime.InteropServices.DllImport("Crypt32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob input, string description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);

    [System.Runtime.InteropServices.DllImport("Crypt32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);

    [System.Runtime.InteropServices.DllImport("Kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
