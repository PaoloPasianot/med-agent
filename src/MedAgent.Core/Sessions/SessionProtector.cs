using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace MedAgent.Core.Sessions;

/// <summary>Protegge il contenuto di una sessione sul disco (FR-053).</summary>
public interface ISessionProtector
{
    byte[] Protect(byte[] data);

    byte[] Unprotect(byte[] data);
}

/// <summary>
/// Su Windows cifra con DPAPI per l'utente corrente: la chiave è legata al suo accesso a Windows,
/// non c'è niente da custodire. Altrove i dati restano in chiaro, protetti dai permessi della
/// cartella. Il primo byte dice quale delle due forme è stata usata.
/// </summary>
public sealed class SessionProtector : ISessionProtector
{
    private const byte Plain = 0;
    private const byte Dpapi = 1;
    private static readonly byte[] Entropy = "MedAgent.Sessioni.v1"u8.ToArray();

    public byte[] Protect(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return OperatingSystem.IsWindows() ? Prefix(Dpapi, ProtectWindows(data)) : Prefix(Plain, data);
    }

    public byte[] Unprotect(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length == 0)
        {
            return data;
        }

        var body = data[1..];
        return data[0] switch
        {
            Plain => body,
            Dpapi when OperatingSystem.IsWindows() => UnprotectWindows(body),
            Dpapi => throw new CryptographicException("Questa sessione è stata cifrata su Windows e si legge solo lì, dallo stesso utente."),
            _ => throw new CryptographicException("Formato della sessione non riconosciuto."),
        };
    }

    private static byte[] Prefix(byte marker, byte[] body)
    {
        var result = new byte[body.Length + 1];
        result[0] = marker;
        body.CopyTo(result, 1);
        return result;
    }

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectWindows(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] UnprotectWindows(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
}
