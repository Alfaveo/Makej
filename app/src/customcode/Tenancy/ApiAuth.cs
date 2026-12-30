namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Jetveo.Runtime.Api.Services;

public static class ApiAuth
{
    public const string Header = "jv-api-key";
    public const string TokenPrefix = "jvt_";
    private const string Alphabet = "abcdefghijklmnopqrstuvwxyz0123456789";

    public static string Hash(string token)
    {
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(token ?? ""))).ToLowerInvariant();
    }

    public static bool LooksLikeToken(string token) =>
        !string.IsNullOrEmpty(token) && token.StartsWith(TokenPrefix, StringComparison.Ordinal) && token.Length == TokenPrefix.Length + 8 + 1 + 32;

    public static ApiToken TokenOf(AppDatabase db, string token, ApiTokenType type)
    {
        if (!LooksLikeToken(token)) return null;
        var hash = Hash(token);
        var typeId = (type ?? ApiTokenType.PARTNER).Id;
        var row = db.ApiTokenSet.FirstOrDefault(t => t.Hash == hash && t.Active && t.RevokedAt == null);
        if (row == null || row.Type == null || row.Type.Id != typeId) return null;
        return row;
    }

    public static BusinessUser AuthenticateRequest(IHttpRequest request, AppDatabase db)
    {
        var key = HeaderOf(request, Header);
        if (string.IsNullOrWhiteSpace(key)) return null;
        key = key.Trim();

        if (key.StartsWith(TokenPrefix, StringComparison.Ordinal))
        {
            var row = TokenOf(db, key, ApiTokenType.PARTNER);
            if (row == null || row.Tenant == null || !row.Tenant.Active)
            {
                App.Log.Warning($"[ApiAuth] refused token {SafePrefix(key)} on {request?.Path}.");
                return null;
            }
            TouchLater(row.Id);
            return App.Security.TechnicalUsers.Api.WithPayload(new TenantPayload { TenantId = row.Tenant.Id, TokenId = row.Id, Source = "token" });
        }

        App.Log.Warning($"[ApiAuth] refused an unrecognized key on {request?.Path}.");
        return null;
    }

    public static string Issue(AppDatabase db, Tenant tenant, ApiTokenType type, string name)
    {
        if (tenant == null) throw new BusinessException("Choose the tenant of the token.");
        var prefix = Random(8);
        var token = TokenPrefix + prefix + "_" + Random(32);
        db.ApiTokenSet.Add(new ApiToken
        {
            Tenant = tenant,
            Type = type ?? ApiTokenType.PARTNER,
            Name = string.IsNullOrWhiteSpace(name) ? $"{tenant.Code} partner token" : name.Trim(),
            Hash = Hash(token),
            Prefix = prefix,
            Active = true,
        });
        App.Log.Info($"[ApiAuth] token {prefix} issued for {tenant.Code} ({(type ?? ApiTokenType.PARTNER).Code}).");
        return token;
    }

    public static void Revoke(ApiToken token)
    {
        if (token == null) return;
        token.Active = false;
        token.RevokedAt = DateTime.Now;
        App.Log.Info($"[ApiAuth] token {token.Prefix} of {token.Tenant?.Code} revoked.");
    }

    public static string HeaderOf(IHttpRequest request, string name)
    {
        if (request?.Headers == null) return null;
        foreach (var key in request.Headers.Names)
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                return request.Headers[key];
        return null;
    }

    private static string SafePrefix(string token) => token.Length > 12 ? token.Substring(0, 12) + "..." : "(short)";

    private static string Random(int length)
    {
        var bytes = RandomNumberGenerator.GetBytes(length);
        var chars = new char[length];
        for (var i = 0; i < length; i++) chars[i] = Alphabet[bytes[i] % Alphabet.Length];
        return new string(chars);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, DateTime> pendingUse = new System.Collections.Concurrent.ConcurrentDictionary<Guid, DateTime>();
    private static void TouchLater(Guid tokenId) => pendingUse[tokenId] = DateTime.Now;

    public static void FlushUse(AppDatabase db)
    {
        foreach (var id in pendingUse.Keys.ToList())
        {
            if (!pendingUse.TryRemove(id, out var at)) continue;
            var row = db.ApiTokenSet.FirstOrDefault(t => t.Id == id);
            if (row != null) row.LastUsedAt = at;
        }
    }
}
