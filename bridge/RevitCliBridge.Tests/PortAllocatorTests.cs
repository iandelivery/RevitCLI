using System.Collections.Generic;
using Xunit;
using RevitCliBridge.Hosting;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Tests for PortAllocator — the deterministic version→port mapping
    /// (GetBasePort) and the runtime port allocation workflow (AllocatePort).
    /// GetBasePort is a public contract shared with the Go client; AllocatePort
    /// is the production startup's port-discovery routine. Every AllocatePort
    /// test injects the port probe, so no test here binds a chosen port.
    /// </summary>
    public class PortAllocatorTests
    {
        [Theory]
        [InlineData(2019, 5011)]
        [InlineData(2020, 5021)]
        [InlineData(2021, 5031)]
        [InlineData(2022, 5041)]
        [InlineData(2023, 5051)]
        [InlineData(2024, 5061)]
        public void GetBasePort_ReturnsVersionSpecificBase(int version, int expectedPort)
        {
            Assert.Equal(expectedPort, PortAllocator.GetBasePort(version));
        }

        [Fact]
        public void GetBasePort_ProducesContiguousRanges()
        {
            int port2019 = PortAllocator.GetBasePort(2019);
            int port2020 = PortAllocator.GetBasePort(2020);
            int port2021 = PortAllocator.GetBasePort(2021);
            int port2022 = PortAllocator.GetBasePort(2022);
            int port2023 = PortAllocator.GetBasePort(2023);
            int port2024 = PortAllocator.GetBasePort(2024);

            Assert.Equal(10, port2020 - port2019);
            Assert.Equal(10, port2021 - port2020);
            Assert.Equal(10, port2022 - port2021);
            Assert.Equal(10, port2023 - port2022);
            Assert.Equal(10, port2024 - port2023);
        }

        [Theory]
        [InlineData(2018)]
        [InlineData(2017)]
        public void GetBasePort_ProducesDecreasingPortsForOlderVersions(int version)
        {
            Assert.True(PortAllocator.GetBasePort(version) < PortAllocator.GetBasePort(2019));
        }

        [Fact]
        public void AllocatePort_FirstCandidateFree_ReturnsBasePort()
        {
            var probed = new List<int>();

            int allocated = PortAllocator.AllocatePort(2022, 65500, port =>
            {
                probed.Add(port);
                return true;
            });

            Assert.Equal(5041, allocated);
            Assert.Equal(new[] { 5041 }, probed);
        }

        [Fact]
        public void AllocatePort_FirstCandidateTaken_ReturnsNextFreeCandidate()
        {
            var probed = new List<int>();

            int allocated = PortAllocator.AllocatePort(2022, 65500, port =>
            {
                probed.Add(port);
                return port != 5041;
            });

            Assert.Equal(5042, allocated);
            Assert.Equal(new[] { 5041, 5042 }, probed);
        }

        [Fact]
        public void AllocatePort_AllBasePortsHeld_FallsBackToConfiguredPort()
        {
            var probed = new List<int>();

            int allocated = PortAllocator.AllocatePort(2022, 65501, port =>
            {
                probed.Add(port);
                return port == 65501;
            });

            Assert.Equal(65501, allocated);
            Assert.Equal(new[] { 5041, 5042, 5043, 5044, 5045, 5046, 5047, 5048, 5049, 5050, 65501 }, probed);
        }

        [Fact]
        public void AllocatePort_FallbackPortHeld_ReturnsEphemeralPort()
        {
            int allocated = PortAllocator.AllocatePort(2022, 65502, _ => false);

            Assert.InRange(allocated, 1, 65535);
            Assert.True(allocated < 5041 || allocated > 5050,
                $"Ephemeral port {allocated} unexpectedly fell in the base range");
        }
    }
}
