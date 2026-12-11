using NUnit.Framework;
using Umicat.AI;

namespace Umicat.AI.Tests
{
    public class UmicatClientTests
    {
        [TestCase(400, "bad_request")]
        [TestCase(401, "unauthorized")]
        [TestCase(402, "budget")]
        [TestCase(403, "forbidden")]
        [TestCase(404, "not_found")]
        [TestCase(409, "conflict")]
        [TestCase(429, "limited")]
        [TestCase(502, "steam_key")]
        [TestCase(200, "server")]   // not an error status; anything unmapped falls through to "server"
        [TestCase(500, "server")]
        public void CodeForStatus_MapsKnownStatuses(int status, string expected)
        {
            Assert.AreEqual(expected, UmicatClient.CodeForStatus(status));
        }

        [Test]
        public void NotConfigured_FailsSignInWithoutNetwork()
        {
            var client = new UmicatClient();
            // No Configure() → no project id. SignIn must fail fast with not_configured,
            // never touch the network. (Also exercises the dev-token path off-editor safely.)
            var session = client.SignIn().GetAwaiter().GetResult();
            Assert.IsFalse(session.Ok);
            Assert.AreEqual("not_configured", session.Error.Code);
        }
    }
}
