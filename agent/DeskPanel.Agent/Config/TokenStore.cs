using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskPanel.Agent.Config;

/// <summary>
/// The shared secret between the agent and the phone.
///
/// 256 bits of cryptographic randomness, generated on first run and kept in
/// <c>%APPDATA%\DeskPanel\config.json</c>, encrypted with DPAPI under the current user so the
/// file is useless to another account. The user never types it: the agent passes it to the app
/// as an intent extra when it launches it over adb.
///
/// The token is never logged, printed or included in an exception message. <see cref="ToString"/>
/// is overridden so an accidental interpolation cannot leak it.
/// </summary>
public sealed class TokenStore
{
    private static readonly byte[] Entropy = "DeskPanel.Agent.Token.v1"u8.ToArray();

    private readonly string _path;

    public TokenStore(string? path = null)
    {
        _path = path ?? System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DeskPanel",
            "config.json");
    }

    public string Path => _path;

    /// <summary>Reads the stored token, creating one on first run.</summary>
    public string LoadOrCreate()
    {
        string? existing = TryLoad();
        if (existing is not null)
        {
            return existing;
        }

        string token = Generate();
        Save(token);
        return token;
    }

    /// <summary>Replaces the token, invalidating every phone that holds the old one.</summary>
    public string Reset()
    {
        string token = Generate();
        Save(token);
        return token;
    }

    /// <summary>256 bits, base64url so it survives an adb command line without quoting.</summary>
    public static string Generate() =>
        Base64Url.Encode(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// Constant-time comparison. A length-dependent or early-exit compare would let a caller
    /// recover the token a byte at a time by timing the rejection.
    /// </summary>
    public static bool Matches(string expected, string? presented)
    {
        if (presented is null)
        {
            return false;
        }

        byte[] a = Encoding.UTF8.GetBytes(expected);
        byte[] b = Encoding.UTF8.GetBytes(presented);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    private string? TryLoad()
    {
        if (!File.Exists(_path))
        {
            return null;
        }

        try
        {
            StoredConfig? config = JsonSerializer.Deserialize(
                File.ReadAllText(_path), StoreJson.Default.StoredConfig);
            if (string.IsNullOrEmpty(config?.ProtectedToken))
            {
                return null;
            }

            byte[] plain = ProtectedData.Unprotect(
                Convert.FromBase64String(config.ProtectedToken),
                Entropy,
                DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or CryptographicException or IOException)
        {
            // A config written by another user, or a corrupt one, is replaced rather than
            // fatal: the agent can always mint a new token and relaunch the app with it.
            return null;
        }
    }

    private void Save(string token)
    {
        string? directory = System.IO.Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        byte[] sealedToken = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(token), Entropy, DataProtectionScope.CurrentUser);

        var config = new StoredConfig { ProtectedToken = Convert.ToBase64String(sealedToken) };
        File.WriteAllText(_path, JsonSerializer.Serialize(config, StoreJson.Default.StoredConfig));
    }

    public override string ToString() => $"TokenStore({_path})";
}

internal sealed class StoredConfig
{
    [JsonPropertyName("protectedToken")]
    public string? ProtectedToken { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(StoredConfig))]
internal sealed partial class StoreJson : JsonSerializerContext;

/// <summary>base64url without padding: safe in a URL, a header and an adb command line.</summary>
public static class Base64Url
{
    public static string Encode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
