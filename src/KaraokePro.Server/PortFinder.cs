using System.Net;
using System.Net.Sockets;

namespace KaraokePro.Server;

internal static class PortFinder
{
    /// <summary>
    /// Escolhe a porta preferida ou a primeira alternativa livre. A 80 costuma estar livre no
    /// Windows doméstico, mas o IIS e alguns programas a ocupam.
    /// </summary>
    public static int Choose(int preferred, params ReadOnlySpan<int> alternatives)
    {
        if (preferred != 0)
        {
            if (TryBind(preferred) is not null)
            {
                return preferred;
            }

            foreach (var port in alternatives)
            {
                if (TryBind(port) is not null)
                {
                    return port;
                }
            }
        }

        return TryBind(0) ?? throw new IOException("Nenhuma porta de rede disponível neste computador.");
    }

    /// <summary>Tenta ocupar a porta por um instante e devolve o número dela, ou nulo se já tem dono.</summary>
    private static int? TryBind(int port)
    {
        // Há computadores com IPv6 desligado; o Kestrel faz a mesma escolha ao abrir a porta.
        var ipv6 = Socket.OSSupportsIPv6;
        try
        {
            using var socket = new Socket(ipv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            if (ipv6)
            {
                socket.DualMode = true;
            }

            if (OperatingSystem.IsWindows())
            {
                socket.ExclusiveAddressUse = true;
            }

            socket.Bind(new IPEndPoint(ipv6 ? IPAddress.IPv6Any : IPAddress.Any, port));
            socket.Listen(1);
            return ((IPEndPoint)socket.LocalEndPoint!).Port;
        }
        catch (SocketException)
        {
            return null;
        }
    }
}
