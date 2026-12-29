using System;
using System.Net;
using System.Net.Sockets;

namespace RevitCliBridge.Hosting
{
    /// <summary>
    /// Allocates ports for bridge instances based on Revit version.
    /// Port scheme: base_port = 5000 + (version - 2018) * 10 + 1
    ///   Revit 2019 → 5011-5020
    ///   Revit 2020 → 5021-5030
    ///   Revit 2021 → 5031-5040
    ///   Revit 2022 → 5041-5050
    ///   Revit 2023 → 5051-5060
    ///   Revit 2024 → 5061-5070
    /// Port 5000 is reserved as a legacy fallback.
    /// </summary>
    public static class PortAllocator
    {
        private const int PortRangeSize = 10;

        /// <summary>
        /// Compute the base port for a given Revit version year.
        /// </summary>
        public static int GetBasePort(int revitVersion)
        {
            return 5000 + (revitVersion - 2018) * 10 + 1;
        }

        /// <summary>
        /// Find the first available port in the version's port range.
        /// Returns the configured fallback port if no port in range is available.
        /// </summary>
        /// <param name="revitVersion">Revit version year (e.g. 2022)</param>
        /// <param name="fallbackPort">Port to use if auto-allocation fails (from config)</param>
        /// <param name="isPortAvailable">Reports whether a candidate port can be bound. Defaults to a loopback bind attempt; tests inject their own.</param>
        /// <returns>An available port number</returns>
        public static int AllocatePort(int revitVersion, int fallbackPort, Func<int, bool>? isPortAvailable = null)
        {
            isPortAvailable ??= IsPortAvailable;
            int basePort = GetBasePort(revitVersion);

            for (int offset = 0; offset < PortRangeSize; offset++)
            {
                int candidatePort = basePort + offset;
                if (isPortAvailable(candidatePort))
                {
                    CliLogger.Info($"Auto-allocated port {candidatePort} for Revit {revitVersion}");
                    return candidatePort;
                }
                CliLogger.Info($"Port {candidatePort} is in use, trying next...");
            }

            if (isPortAvailable(fallbackPort))
            {
                CliLogger.Info($"Version range exhausted, using configured port {fallbackPort}");
                return fallbackPort;
            }

            try
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                int ephemeralPort = ((IPEndPoint)listener.LocalEndpoint).Port;
                listener.Stop();
                CliLogger.Warn($"All preferred ports in use, using ephemeral port {ephemeralPort}");
                return ephemeralPort;
            }
            catch (Exception ex)
            {
                CliLogger.Error($"Failed to allocate ephemeral port: {ex.Message}");
                return fallbackPort;
            }
        }

        /// <summary>
        /// Check if a port is available for binding on localhost.
        /// </summary>
        private static bool IsPortAvailable(int port)
        {
            try
            {
                var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                listener.Stop();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
