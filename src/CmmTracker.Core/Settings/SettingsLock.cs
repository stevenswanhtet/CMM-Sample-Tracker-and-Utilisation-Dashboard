using System.Security.Cryptography;
using System.Text;

namespace CmmTracker.Core.Settings;

/// <summary>
/// The password that guards the Settings window. Only a PBKDF2 hash is kept (in code as the default and in the
/// settings file once changed), never the password itself. It stops casual changes; it is not strong security,
/// since anyone who can edit the settings file can reset it.
/// </summary>
public static class SettingsLock
{
    private static readonly byte[] Salt = Encoding.UTF8.GetBytes("CmmTracker.SettingsLock.v1");
    private const int Iterations = 100_000;

    /// <summary>Hash of the password set by Swan on 16/12/2026.</summary>
    public const string DefaultHash = "+Q3LeD01GDecoc+nCoUNWH4Y2EKSDG7pM6TNb4J00vs=";

    public static string Hash(string password) =>
        Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password ?? ""), Salt, Iterations, HashAlgorithmName.SHA256, 32));

    public static bool Verify(string password, string? hash)
    {
        var expected = Convert.FromBase64String(string.IsNullOrWhiteSpace(hash) ? DefaultHash : hash);
        var actual = Convert.FromBase64String(Hash(password));
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}
