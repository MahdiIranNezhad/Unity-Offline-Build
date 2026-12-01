using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace OfflineBuildSupport
{
    /// <summary>Decides whether the machine can reach the internet hosts a build needs.</summary>
    public static class NetworkProbe
    {
        public const int ConnectTimeoutMilliseconds = 3000;

        /// <summary>
        /// Online when the mode is Online, offline when it is Offline; in Auto mode, online when any
        /// probe host (or the configured HTTPS proxy) accepts a TCP connection on port 443.
        /// </summary>
        public static bool IsOnline(NetworkMode mode, IEnumerable<string> probeHosts)
        {
            if (mode == NetworkMode.Online)
                return true;
            if (mode == NetworkMode.Offline)
                return false;

            if (TryGetProxy(out string proxyHost, out int proxyPort))
                return CanConnect(proxyHost, proxyPort);

            foreach (string host in probeHosts ?? Array.Empty<string>())
            {
                if (!string.IsNullOrWhiteSpace(host) && CanConnect(host.Trim(), 443))
                    return true;
            }

            return false;
        }

        /// <summary>Whether one host is reachable, honouring the mode and the HTTPS proxy.</summary>
        public static bool IsHostReachable(NetworkMode mode, string host)
        {
            return IsOnline(mode, new[] { host });
        }

        public static bool CanConnect(string host, int port)
        {
            try
            {
                using (var client = new TcpClient())
                {
                    Task connect = client.ConnectAsync(host, port);
                    return connect.Wait(ConnectTimeoutMilliseconds) && client.Connected;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryGetProxy(out string host, out int port)
        {
            host = null;
            port = 0;
            string proxy = Environment.GetEnvironmentVariable("HTTPS_PROXY") ?? Environment.GetEnvironmentVariable("https_proxy");
            if (string.IsNullOrWhiteSpace(proxy))
                return false;
            if (!proxy.Contains("://"))
                proxy = "http://" + proxy;
            if (!Uri.TryCreate(proxy, UriKind.Absolute, out Uri uri))
                return false;

            host = uri.Host;
            port = uri.Port > 0 ? uri.Port : 443;
            return true;
        }
    }
}
