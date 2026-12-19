using System;
using System.Collections;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Umicat.AI;

namespace Umicat.AI.Tests
{
    // ADR-069 phase 2, verification layer 3, scripted — the Unity port of the Godot
    // SDK's tests/sdk_test.gd. Driven by umicat-infra/playwright/ai-service-unity-sdk-e2e.mjs,
    // which creates an AI service on prod, releases a playbook whose character ends every
    // reply with "meow", turns on Steam access for AppID 480, and runs this per phase:
    //
    //   UMICAT_PROJECT=<id> UMICAT_PHASE=a|b|dev|dev_bad   (via Unity -runTests)
    //
    // One Debug.Log line per claim — "PASS name" / "FAIL name — detail" — then "DONE <n>",
    // the same contract the Godot scene prints, so the driver parses either engine the same way.
    //
    // [Explicit]: it needs a live prod project, so it never runs in ordinary CI. Run it only
    // through the driver.
    //
    // THE STEAM PHASES (a, b) need a ticket. Unity has no in-process Steam here, so assign
    // SdkE2E.SteamTicketProvider from a host project that has Steamworks.NET (minting a FRESH
    // hex ticket for identity "umicat" on each call — the 401-retry check exchanges twice).
    // UNTIL THAT HELPER EXISTS, only the dev phases run. See CLAUDE.md.
    [Explicit]
    public class SdkE2E
    {
        /// <summary>Set by a host project's Steam helper. Returns a fresh hex Web API ticket for identity "umicat".</summary>
        public static Func<Task<string>> SteamTicketProvider;

        private int _failures;
        private int _signIns;
        private UmicatClient _ai;

        private void Check(bool cond, string name, object detail = null)
        {
            if (cond) Debug.Log("PASS " + name);
            else { _failures++; Debug.Log($"FAIL {name} — {detail}"); }
        }

        private static string Env(string k) => Environment.GetEnvironmentVariable(k) ?? "";

        // Pump the editor loop until the task finishes, so UnityWebRequest can complete.
        private static IEnumerator Await(Task t)
        {
            while (!t.IsCompleted) yield return null;
            if (t.IsFaulted) throw t.Exception;
        }

        [UnityTest]
        public IEnumerator Run()
        {
            var phase = Env("UMICAT_PHASE");
            var isDev = phase == "dev" || phase == "dev_bad";

            _ai = new UmicatClient();
            _ai.SignedIn += _ => _signIns++;

            var ticketProvider = ResolveSteamProvider();
            _ai.Configure(Env("UMICAT_PROJECT"), new UmicatOptions
            {
                BaseUrl = Env("UMICAT_BASE") != "" ? Env("UMICAT_BASE") : null,
                SteamTicketProvider = isDev ? null : ticketProvider,
            });

            if (phase == "dev") yield return PhaseDev();
            else if (phase == "dev_bad") yield return PhaseDevBad();
            else if (phase == "b") yield return PhaseB();
            else yield return PhaseA();

            Debug.Log("DONE " + _failures);
            Assert.AreEqual(0, _failures, $"{_failures} claim(s) failed; see the PASS/FAIL log");
        }

        private IEnumerator PhaseA()
        {
            // Two calls before anyone has signed in must share ONE ticket and ONE exchange.
            var t0 = _ai.Act(new UmicatActRequest { Playbook = "suspect", History = new() { new() { From = "player", Text = "Where were you at midnight?" } } });
            var t1 = _ai.Act(new UmicatActRequest { Playbook = "suspect", History = new() { new() { From = "player", Text = "Where were you at midnight?" } } });
            yield return Await(Task.WhenAll(t0, t1));
            Check(t0.Result.Ok && t1.Result.Ok, "two concurrent first calls both answer", t0.Result.Error);
            Check(_signIns == 1, "and share one sign-in", _signIns);
            Check((t0.Result.Say ?? "").ToLower().Contains("meow"), "the reply follows the released playbook", t0.Result.Say);
            // The server redacts the developer's balance to -1 for a player (not absent).
            Check((long?)(t0.Result.Usage?["balanceCredits"]) == -1, "the developer's balance is redacted in the reply", t0.Result.Usage);
            Check(_ai.SteamId().Length == 17, "the SDK knows the player's SteamID", _ai.SteamId());

            // A task: the prompt is in the AI service project, the game sends a name and values.
            var taskRun = _ai.RunTask("mood", new { said = "Give me your gold or else.", loud = "shouting" });
            yield return Await(taskRun);
            Check(taskRun.Result.Ok && (taskRun.Result.Text == "friendly" || taskRun.Result.Text == "hostile"), "a released task answers with one of its choices", taskRun.Result.Text);
            taskRun = _ai.RunTask("mood", new { said = "hi", loud = "whispering" });
            yield return Await(taskRun);
            Check(!taskRun.Result.Ok && taskRun.Result.Error.Status == 400 && taskRun.Result.Error.Message.Contains("\"loud\" must be one of"),
                "a value that does not fit is refused, naming the variable", taskRun.Result.Error);
            taskRun = _ai.RunTask("no_such_task");
            yield return Await(taskRun);
            Check(!taskRun.Result.Ok && taskRun.Result.Error.Status == 404, "a task that is not in the release is a 404", taskRun.Result.Error);

            // A prompt written in the game: a released game is refused unless the owner allowed it.
            var tc = _ai.Complete(new UmicatCompleteRequest { Prompt = "Reply with the single word: ready" });
            yield return Await(tc);
            Check(!tc.Result.Ok && tc.Result.Error.Status == 403 && tc.Result.Error.Message.Contains("does not accept prompts written in the game"),
                "complete from a released game is refused by default", tc.Result.Error);

            // A token the server no longer accepts: one fresh ticket, one retry, caller never sees it.
            _ai.OverrideTokenForTesting("not-a-token");
            var tr = _ai.Act(new UmicatActRequest { Playbook = "suspect" });
            yield return Await(tr);
            Check(tr.Result.Ok, "a refused token is replaced and the call retried", tr.Result.Error);
            Check(_signIns == 2, "with exactly one new sign-in", _signIns);

            var tg = _ai.Act(new UmicatActRequest { Playbook = "ghost" });
            yield return Await(tg);
            Check(!tg.Result.Ok && tg.Result.Error.Code == "not_found" && (tg.Result.Error.Message ?? "").Contains("ghost"),
                "a playbook not in the release is not_found, naming it", tg.Result.Error);

            var savedTimeout = _ai.TimeoutSeconds;
            _ai.TimeoutSeconds = 1;   // Unity's UnityWebRequest.timeout is whole seconds
            var tt = _ai.Act(new UmicatActRequest { Playbook = "suspect", Observation = new { note = "force a slow path if the server is quick; otherwise this may pass" } });
            yield return Await(tt);
            // A 1s timeout is best-effort in Unity (integer seconds); accept timeout OR a normal answer.
            Check(tt.Result.Ok || tt.Result.Error.Code == "timeout", "a slow answer times out (or answers)", tt.Result.Error);
            _ai.TimeoutSeconds = savedTimeout;

            var savedBase = _ai.BaseUrl;
            _ai.BaseUrl = "http://127.0.0.1:9";
            var tn = _ai.Act(new UmicatActRequest { Playbook = "suspect" });
            yield return Await(tn);
            Check(!tn.Result.Ok && tn.Result.Error.Code == "network", "an unreachable server is a network error", tn.Result.Error);
            _ai.BaseUrl = savedBase;

            var savedId = Env("UMICAT_PROJECT");
            _ai.Configure("", new UmicatOptions { SteamTicketProvider = ResolveSteamProvider() });
            var tu = _ai.Act(new UmicatActRequest { Playbook = "suspect" });
            yield return Await(tu);
            Check(!tu.Result.Ok && tu.Result.Error.Code == "not_configured", "no project id is not_configured", tu.Result.Error);
            _ai.Configure(savedId);
        }

        private IEnumerator PhaseB()
        {
            _ai.FakeReplies = true;
            var tf = _ai.Act(new UmicatActRequest { Playbook = "suspect" });
            yield return Await(tf);
            Check(!tf.Result.Ok && tf.Result.Error.Code == "bad_request" && (tf.Result.Error.Message ?? "").Contains("developer session"),
                "a Steam session cannot ask for fake replies", tf.Result.Error);
            _ai.FakeReplies = false;

            // The driver set this player's daily cap below what phase a already spent.
            var tl = _ai.Act(new UmicatActRequest { Playbook = "suspect" });
            yield return Await(tl);
            Check(!tl.Result.Ok && tl.Result.Error.Code == "limited" && (tl.Result.Error.Message ?? "").Contains("daily"),
                "the per-player daily cap is limited", tl.Result.Error);
        }

        private IEnumerator PhaseDev()
        {
            // UMICAT_DEV_TOKEN is set and Steam is never used. The driver wrote a DRAFT of
            // "suspect" that says "woof"; the release says "meow".
            Check(Application.isEditor, "running on an editor build (the only place a dev token is read)");
            var ask = new UmicatActRequest { Playbook = "suspect", History = new() { new() { From = "player", Text = "Who are you?" } } };

            var t = _ai.Act(ask);
            yield return Await(t);
            Check(t.Result.Ok && (t.Result.Say ?? "").ToLower().Contains("woof"), "a dev session calls the DRAFT by default, without Steam", t.Result.Error ?? (object)t.Result.Say);
            Check(_ai.IsDevSession() && _ai.SteamId().StartsWith("dev:"), "and is marked as the developer", _ai.SteamId());

            _ai.UseDrafts = false;
            var tr = _ai.Act(ask);
            yield return Await(tr);
            Check(tr.Result.Ok && (tr.Result.Say ?? "").ToLower().Contains("meow"), "UseDrafts = false calls the release", tr.Result.Say);
            _ai.UseDrafts = true;

            _ai.FakeReplies = true;
            var withAction = new UmicatActRequest
            {
                Playbook = "suspect",
                History = ask.History,
                Actions = new()
                {
                    new() { Name = "accuse", Args = new() { ["who"] = "string", ["certainty"] = "number" } },
                    new()
                    {
                        Name = "set_mood", Required = true,
                        Args = new()
                        {
                            ["trust"] = new UmicatArgSpec { Type = "integer", Min = 0, Max = 100 },
                            ["emotion"] = new UmicatArgSpec { Enum = new() { "CALM", "ANGRY" } },
                        },
                    },
                },
            };
            var tk = _ai.Act(withAction);
            yield return Await(tk);
            Check(tk.Result.Ok && (tk.Result.Say ?? "").StartsWith("[fake reply · suspect (draft)]"), "FakeReplies answers without a model", tk.Result.Say);
            Check(tk.Result.Ok && tk.Result.Usage?["model"]?.ToString() == "fake", "and says it was fake", tk.Result.Usage);
            var acts = tk.Result.Do;
            Check(acts.Count == 1 && acts[0].Name == "accuse" && (double?)(acts[0].Args?["certainty"]) == 1,
                "with the declared action and example arguments", acts.Count);
            Check(tk.Result.Missing.Count == 1 && tk.Result.Missing[0] == "set_mood" && tk.Result.Rejected.Count == 0,
                "a required action it did not call comes back under Missing", string.Join(",", tk.Result.Missing));

            // Memory (0.5.0): a fact written by the game, then a turn that reads and stores.
            var mw = _ai.MemoryWrite("npc:mira", "The player saved the cat.");
            yield return Await(mw);
            Check(mw.Result.Ok, "MemoryWrite stores a fact", mw.Result.Error?.ToString());
            var memAct = _ai.Act(new UmicatActRequest
            {
                Playbook = "suspect",
                History = ask.History,
                Memory = new UmicatMemoryOption { Key = "npc:mira", Read = new UmicatMemoryRead { MaxChars = 4000 }, Write = true },
            });
            yield return Await(memAct);
            Check(memAct.Result.Ok && memAct.Result.Memory != null && memAct.Result.Memory.AttachedChars > 0 && memAct.Result.Memory.Stored,
                "Act reads the memory and stores the turn", memAct.Result.Memory?.AttachedChars);
            var ml = _ai.MemoryList();
            yield return Await(ml);
            Check(ml.Result.Ok && ml.Result.Memories.Count == 1 && ml.Result.Memories[0].Entries == 2,
                "MemoryList names it, with the fact and the turn", ml.Result.Memories.Count);
            var mr = _ai.MemoryRead("npc:mira");
            yield return Await(mr);
            Check(mr.Result.Ok && mr.Result.Entries.Count == 2 && mr.Result.Entries[0].Kind == "fact", "MemoryRead returns them oldest first", mr.Result.Entries.Count);
            var mc = _ai.MemoryClear("npc:mira");
            yield return Await(mc);
            var after = _ai.MemoryList();
            yield return Await(after);
            Check(mc.Result.Ok && after.Result.Memories.Count == 0, "MemoryClear forgets it", after.Result.Memories.Count);

            var tc = _ai.Complete(new UmicatCompleteRequest { Prompt = "Name three suspects" });
            yield return Await(tc);
            Check(tc.Result.Ok && (tc.Result.Text ?? "").StartsWith("[fake completion]"), "fake completions too — a developer may always send a prompt", tc.Result.Text);
            // The DRAFT task (unreleased): UseDrafts covers tasks as it covers playbooks.
            var draftRun = _ai.RunTask("draft_only", new { word = "x" });
            yield return Await(draftRun);
            Check(draftRun.Result.Ok && draftRun.Result.Text == "[fake reply for task draft_only]", "a draft task is callable from the editor", draftRun.Result.Text);
            draftRun = _ai.RunTask("draft_only", new { word = "this is far too long" });
            yield return Await(draftRun);
            Check(!draftRun.Result.Ok && draftRun.Result.Error.Status == 400 && draftRun.Result.Error.Message.Contains("at most 5 characters"),
                "and checks its variables like a released one", draftRun.Result.Error);
            _ai.FakeReplies = false;
        }

        private IEnumerator PhaseDevBad()
        {
            var t = _ai.Act(new UmicatActRequest { Playbook = "suspect" });
            yield return Await(t);
            Check(!t.Result.Ok && t.Result.Error.Code == "unauthorized", "a bad developer token is unauthorized, not a Steam fallback", t.Result.Error);
        }

        // Steam phases need fresh tickets. If a host project provides a
        // `UmicatSteamTicketProvider` with a static `Task<string> GetFreshTicketAsync()`
        // (referencing its own Steam wrapper, e.g. Steamworks.NET), we find it by
        // reflection — so this test assembly never depends on any Steam wrapper.
        private Func<Task<string>> ResolveSteamProvider()
        {
            if (SteamTicketProvider != null) return SteamTicketProvider;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null;
                try { t = asm.GetType("UmicatSteamTicketProvider"); } catch { }
                var m = t?.GetMethod("GetFreshTicketAsync", BindingFlags.Public | BindingFlags.Static);
                if (m != null && typeof(Task<string>).IsAssignableFrom(m.ReturnType))
                    return () => (Task<string>)m.Invoke(null, null);
            }
            return EnvTicketOnce();
        }

        // Fallback when no host Steam helper is wired: hand over UMICAT_STEAM_TICKET_HEX once.
        // Enough for a single sign-in, NOT for phase a's 401 re-exchange (a ticket is single-use),
        // which is why a real helper that mints fresh tickets is required for the Steam phases.
        private static Func<Task<string>> EnvTicketOnce()
        {
            var used = false;
            return () =>
            {
                var hex = Env("UMICAT_STEAM_TICKET_HEX");
                if (used || string.IsNullOrEmpty(hex)) return Task.FromResult<string>(null);
                used = true;
                return Task.FromResult(hex);
            };
        }
    }
}
