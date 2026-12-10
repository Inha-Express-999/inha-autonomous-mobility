using System.Net;
using InhaExpress.Client.MapClient;
using NUnit.Framework;

namespace InhaExpress.Client.Tests.EditMode
{
    public sealed class LanServerDiscoveryTests
    {
        [Test]
        public void CandidatesCoverTheWholeSlash24NearestFirst()
        {
            var hosts = LanServerDiscovery.CandidateHosts(new[] { IPAddress.Parse("192.168.0.23") }, false);
            Assert.That(hosts.Count, Is.EqualTo(254));
            Assert.That(hosts[0], Is.EqualTo("192.168.0.23"));
            Assert.That(hosts.GetRange(1, 2), Is.EquivalentTo(new[] { "192.168.0.22", "192.168.0.24" }));
            Assert.That(hosts, Does.Contain("192.168.0.1").And.Contain("192.168.0.254"));
            Assert.That(hosts, Does.Not.Contain("192.168.0.0").And.Not.Contain("192.168.0.255"));
        }

        [Test]
        public void PublicAndDuplicateAddressesAreSkippedAndLoopbackOnlyWhenAsked()
        {
            var hosts = LanServerDiscovery.CandidateHosts(new[]
            {
                IPAddress.Parse("8.8.8.8"), IPAddress.Parse("172.20.10.2"), IPAddress.Parse("172.20.10.5"),
            }, true);
            Assert.That(hosts[0], Is.EqualTo("127.0.0.1"));
            Assert.That(hosts.Count, Is.EqualTo(1 + 254));
            Assert.That(hosts.Exists(h => h.StartsWith("8.8.8.")), Is.False);
        }

        [TestCase("{\"service_id\":\"inha-mobil-local-demo\",\"run_id\":\"x\"}", true)]
        [TestCase("{\"service_id\":\"something-else\"}", false)]
        [TestCase("<html>router login</html>", false)]
        [TestCase("", false)]
        public void OnlyTheInhaMobilServerIsAccepted(string body, bool expected) =>
            Assert.That(LanServerDiscovery.Identifies(body), Is.EqualTo(expected));
    }
}
