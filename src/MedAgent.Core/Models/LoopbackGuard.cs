using System.Net;

namespace MedAgent.Core.Models;

/// <summary>
/// L'unico punto da cui nasce una connessione al modello: accetta solo indirizzi di loopback e
/// non usa proxy (FR-001, FR-081).
/// </summary>
public static class LoopbackGuard
{
    public static bool IsLoopback(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address);
    }

    /// <summary>Controlla l'indirizzo configurato prima ancora di comporne l'URL.</summary>
    public static void EnsureLoopback(Configuration.ModelOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!IsLoopback(options.Host))
        {
            throw new InvalidOperationException(
                $"MedAgent parla solo con un modello su questo PC: \"{options.Host}\" non è un indirizzo locale.");
        }

        EnsureLoopback(options.Endpoint);
    }

    public static void EnsureLoopback(Uri endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (endpoint.Scheme != Uri.UriSchemeHttp || !IsLoopback(endpoint.Host))
        {
            throw new InvalidOperationException(
                $"MedAgent parla solo con un modello su questo PC: \"{endpoint}\" non è un indirizzo locale.");
        }
    }

    /// <summary>Un client HTTP per il motore locale: senza proxy, senza reindirizzamenti, senza tempo massimo
    /// complessivo (la risposta arriva in streaming e il modello è lento).</summary>
    public static HttpClient CreateHttpClient(Uri endpoint)
    {
        EnsureLoopback(endpoint);
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(30),
        };
        return new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = endpoint,
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }
}
