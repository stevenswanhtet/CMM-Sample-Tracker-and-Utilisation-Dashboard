using System.Security.Cryptography;
using System.Text;

namespace CmmTracker.Core.Settings;

/// <summary>
/// Encrypts the SQL password with Windows DPAPI so it is only readable by the same Windows user.
/// On other platforms (tests) it falls back to base64.
/// </summary>
public static class PasswordProtector
{
    private const string DpapiPrefix = "dpapi:";
    private const string PlainPrefix = "b64:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CmmSampleTracker");

    public static string Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        var bytes = Encoding.UTF8.GetBytes(plain);
        if (OperatingSystem.IsWindows())
            return DpapiPrefix + Convert.ToBase64String(ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser));
        return PlainPrefix + Convert.ToBase64String(bytes);
    }

    public static string Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        try
        {
            if (stored.StartsWith(DpapiPrefix) && OperatingSystem.IsWindows())
            {
                var data = Convert.FromBase64String(stored[DpapiPrefix.Length..]);
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser));
            }
            if (stored.StartsWith(PlainPrefix))
                return Encoding.UTF8.GetString(Convert.FromBase64String(stored[PlainPrefix.Length..]));
        }
        catch (CryptographicException)
        {
            // Settings copied from another user or PC: the password has to be typed again.
        }
        return "";
    }
}
