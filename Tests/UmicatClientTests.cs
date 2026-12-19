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
    
        [Test]
        public void ParseAct_ReadsRejectedAndMissing()
        {
            var r = UmicatClient.ParseAct(Newtonsoft.Json.Linq.JObject.Parse(
                "{\"ok\":true,\"say\":\"Hi\",\"do\":[{\"name\":\"wave\",\"args\":{}}]," +
                "\"rejected\":[{\"name\":\"set_mood\",\"args\":{\"trust\":140},\"reason\":\"trust must be at most 100\"}]," +
                "\"missing\":[\"set_mood\"]}"));
            Assert.AreEqual("wave", r.Do[0].Name);
            Assert.AreEqual("set_mood", r.Rejected[0].Name);
            Assert.AreEqual(140, (int)r.Rejected[0].Args["trust"]);
            Assert.AreEqual("trust must be at most 100", r.Rejected[0].Reason);
            CollectionAssert.AreEqual(new[] { "set_mood" }, r.Missing);

            var plain = UmicatClient.ParseAct(Newtonsoft.Json.Linq.JObject.Parse("{\"ok\":true,\"say\":\"Hi\"}"));
            Assert.IsEmpty(plain.Rejected);
            Assert.IsEmpty(plain.Missing);
        }

        [Test]
        public void ActionSpec_SerializesLimitsAndRequired()
        {
            var spec = new UmicatActionSpec
            {
                Name = "set_mood",
                Required = true,
                Args = new System.Collections.Generic.Dictionary<string, object>
                {
                    ["trust"] = new UmicatArgSpec { Type = "integer", Min = 0, Max = 100 },
                    ["emotion"] = new UmicatArgSpec { Enum = new System.Collections.Generic.List<object> { "CALM", "ANGRY" } },
                    ["note"] = "string",
                },
            };
            var j = Newtonsoft.Json.Linq.JObject.Parse(UmicatClient.SerializeForTest(spec));
            Assert.AreEqual(true, (bool)j["required"]);
            Assert.AreEqual("integer", (string)j["args"]["trust"]["type"]);
            Assert.AreEqual(100, (double)j["args"]["trust"]["max"]);
            Assert.IsNull(j["args"]["emotion"]["min"]);
            Assert.AreEqual("ANGRY", (string)j["args"]["emotion"]["enum"][1]);
            Assert.AreEqual("string", (string)j["args"]["note"]);
            Assert.IsNull(j["description"]);
        }

        [Test]
        public void MemoryOption_SerializesTheWayTheServiceReadsIt()
        {
            var req = new UmicatActRequest
            {
                Playbook = "mira",
                Memory = new UmicatMemoryOption { Key = "npc:mira", Read = new UmicatMemoryRead { MaxChars = 4000 }, Write = true },
            };
            var j = Newtonsoft.Json.Linq.JObject.Parse(UmicatClient.SerializeForTest(req));
            Assert.AreEqual("npc:mira", (string)j["memory"]["key"]);
            Assert.AreEqual(4000, (int)j["memory"]["read"]["maxChars"]);
            Assert.AreEqual(true, (bool)j["memory"]["write"]);
            Assert.IsNull(j["memory"]["expiresInDays"]);

            var none = Newtonsoft.Json.Linq.JObject.Parse(UmicatClient.SerializeForTest(new UmicatActRequest { Playbook = "mira" }));
            Assert.IsNull(none["memory"]);
        }

        [Test]
        public void ParseAct_ReadsMemoryAndAListOfMemories()
        {
            var r = UmicatClient.ParseAct(Newtonsoft.Json.Linq.JObject.Parse(
                "{\"ok\":true,\"say\":\"Hi\",\"memory\":{\"attachedChars\":120,\"stored\":true}}"));
            Assert.AreEqual(120, r.Memory.AttachedChars);
            Assert.IsTrue(r.Memory.Stored);
            Assert.IsNull(UmicatClient.ParseAct(Newtonsoft.Json.Linq.JObject.Parse("{\"ok\":true}")).Memory);

            var list = UmicatClient.ParseMemoryList(Newtonsoft.Json.Linq.JObject.Parse(
                "{\"memories\":[{\"key\":\"npc:mira\",\"chars\":153,\"entries\":2,\"expiresAt\":null,\"updatedAt\":\"2026-12-18T20:05:00Z\"}]}"));
            Assert.AreEqual("npc:mira", list.Memories[0].Key);
            Assert.AreEqual(2, list.Memories[0].Entries);
            Assert.IsNull(list.Memories[0].ExpiresAt);
        }
    }
}
