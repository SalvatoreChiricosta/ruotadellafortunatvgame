using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Ruota.Web;

/// <summary>Indirizzo del PC nella rete locale: quello che gli altri dispositivi devono aprire.</summary>
public static class LanAddress
{
    /// <summary>
    /// Il primo IPv4 di una scheda attiva con un gateway: esclude le schede virtuali (WSL, Hyper-V)
    /// e quelle scollegate. Null se il PC non è in rete.
    /// </summary>
    public static IPAddress? Find() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .Select(n => n.GetIPProperties())
            .Where(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork
                && !g.Address.Equals(IPAddress.Any)))
            .SelectMany(p => p.UnicastAddresses)
            .Select(a => a.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);

    public static bool IsLoopbackHost(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));

    /// <summary>
    /// La porta HTTP su cui il server accetta connessioni da tutta la rete; null se ascolta solo in locale.
    /// In un container l'indirizzo trovato sarebbe quello interno, inutile per gli altri dispositivi.
    /// </summary>
    public static int? OpenPort(IEnumerable<string> urls)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true") return null;

        return urls.Select(BindingAddress.Parse)
            .Where(b => b.Scheme == "http" && b.Host is ("0.0.0.0" or "[::]" or "*" or "+"))
            .Select(b => (int?)b.Port)
            .FirstOrDefault();
    }
}
