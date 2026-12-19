using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using UnityEngine;
using UnityEngine.Networking;

[assembly: InternalsVisibleTo("Umicat.AI.Tests")]

namespace Umicat.AI
{
    /// <summary>
    /// umicat AI for a game on Steam. Call <see cref="Configure"/> once, then <see cref="Act"/>
    /// or <see cref="Complete"/>.
    ///
    /// <code>
    /// UmicatAI.Configure("&lt;your AI service project id&gt;", new UmicatOptions {
    ///     SteamTicketProvider = GetSteamWebApiTicket,   // returns a hex ticket for identity "umicat"
    /// });
    /// var r = await UmicatAI.Act(new UmicatActRequest {
    ///     Playbook = "innkeeper",
    ///     History  = new() { new UmicatHistory { From = "player", Text = "Any rooms?" } },
    /// });
    /// if (r.Ok) label.text = r.Say;
    /// else Debug.LogWarning(r.Error);
    /// </code>
    ///
    /// It signs the player in by itself: it asks you (via <see cref="UmicatOptions.SteamTicketProvider"/>)
    /// for a Web API ticket, exchanges it once for a short-lived token, and keeps the token until it
    /// is about to expire or the server refuses it — then it gets a fresh ticket and retries the call
    /// once. Every call returns a result and never throws.
    ///
    /// Error codes, and whose problem each is:
    ///   steam_unavailable  no ticket provider, or it returned nothing
    ///   not_configured     Configure() was not called
    ///   unauthorized  401  the ticket or token was refused even after a fresh one
    ///   forbidden     403  Steam access is off, or this player does not own the game
    ///   not_found     404  no such AI service, or the playbook is not in the release
    ///   conflict      409  nothing has been released yet
    ///   budget        402  the developer's monthly budget or credits are spent
    ///   limited       429  rate limit, or this player's daily limit
    ///   bad_request   400  the request itself is wrong
    ///   steam_key     502  Steam refused the developer's Web API key
    ///   timeout / network / server
    ///
    /// DEVELOPING WITHOUT STEAM. In the editor, set the environment variable UMICAT_DEV_TOKEN (or
    /// <see cref="UmicatOptions.DevToken"/>) to a umicat access token and the SDK signs in as YOU,
    /// no Steam needed. Only an editor build reads it (<c>Application.isEditor</c>); an exported game
    /// ignores it and always uses Steam. In a dev session, <see cref="UseDrafts"/> calls the workspace
    /// playbooks (no release needed) and <see cref="FakeReplies"/> returns a free made-up reply.
    /// </summary>
    public sealed class UmicatClient
    {
        public const string Identity = "umicat";
        public const string DefaultBaseUrl = "https://api.umicat.ai";
        public const string Version = "0.5.0";

        /// <summary>Renew this long before expiry, so a call never leaves with a token that dies in flight.</summary>
        private const long RenewMarginMs = 60_000;

        /// <summary>Raised when a sign-in succeeds, with the player's Steam id (or "dev:..." in a dev session).</summary>
        public event Action<string> SignedIn;

        private string _projectId = "";
        private string _baseUrl = DefaultBaseUrl;
        private Func<Task<string>> _ticketProvider;
        private string _devTokenOverride;

        /// <summary>Seconds before an HTTP call gives up with <c>timeout</c>.</summary>
        public int TimeoutSeconds { get; set; } = 30;

        /// <summary>The API base URL. Set strips a trailing slash.</summary>
        public string BaseUrl
        {
            get => _baseUrl;
            set => _baseUrl = string.IsNullOrEmpty(value) ? DefaultBaseUrl : value.TrimEnd('/');
        }

        /// <summary>Developer sessions only: call the workspace playbooks, not the release.</summary>
        public bool UseDrafts { get; set; } = true;

        /// <summary>Developer sessions only: made-up replies, no model call, no cost.</summary>
        public bool FakeReplies { get; set; } = false;

        private string _token = "";
        private long _tokenExpiresMs;
        private string _steamId = "";
        private Task<UmicatSession> _signInTask;

        private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
        };

        public void Configure(string projectId, UmicatOptions options = null)
        {
            _projectId = (projectId ?? "").Trim();
            if (options != null)
            {
                if (!string.IsNullOrEmpty(options.BaseUrl)) BaseUrl = options.BaseUrl;
                if (options.TimeoutSeconds.HasValue) TimeoutSeconds = options.TimeoutSeconds.Value;
                if (options.SteamTicketProvider != null) _ticketProvider = options.SteamTicketProvider;
                if (options.UseDrafts.HasValue) UseDrafts = options.UseDrafts.Value;
                if (options.FakeReplies.HasValue) FakeReplies = options.FakeReplies.Value;
                if (options.DevToken != null) _devTokenOverride = options.DevToken;
            }
            SignOut();
        }

        /// <summary>Ask a playbook's character what it says and does. Pass a <see cref="UmicatActRequest"/> or any object.</summary>
        public async Task<UmicatActResult> Act(object request)
        {
            var res = await CallRaw("/act", request);
            if (!res.Ok) return new UmicatActResult { Ok = false, Error = res.Error };
            return ParseAct(res.Body);
        }

        internal static UmicatActResult ParseAct(JObject b)
        {
            var r = new UmicatActResult
            {
                Ok = true,
                Say = b["say"]?.ToString() ?? "",
                Do = ParseActions(b["do"] as JArray),
                Usage = b["usage"] as JObject,
                Truncated = b["truncated"]?.ToObject<bool?>() ?? false,
            };
            if (b["rejected"] is JArray rejected)
                foreach (var item in rejected)
                    if (item is JObject o)
                        r.Rejected.Add(new UmicatRejectedAction { Name = o["name"]?.ToString() ?? "", Args = o["args"] as JObject, Reason = o["reason"]?.ToString() ?? "" });
            if (b["missing"] is JArray missing)
                foreach (var item in missing) r.Missing.Add(item.ToString());
            if (b["memory"] is JObject mem)
                r.Memory = new UmicatMemoryResult
                {
                    AttachedChars = mem["attachedChars"]?.ToObject<int?>() ?? 0,
                    Stored = mem["stored"]?.ToObject<bool?>() ?? false,
                };
            return r;
        }

        // ── memory (ADR-078, 0.5.0) ──────────────────────────────────────────

        /// <summary>This player's memories.</summary>
        public async Task<UmicatMemoryList> MemoryList()
        {
            var res = await CallRaw("/memory/list", new { });
            if (!res.Ok) return new UmicatMemoryList { Ok = false, Error = res.Error };
            return ParseMemoryList(res.Body);
        }

        /// <summary>What one memory holds, oldest first. Each entry's <c>Content</c> is the stored JSON.</summary>
        public async Task<UmicatMemoryEntries> MemoryRead(string key)
        {
            var res = await CallRaw("/memory/read", new { key });
            if (!res.Ok) return new UmicatMemoryEntries { Ok = false, Error = res.Error };
            var r = new UmicatMemoryEntries { Ok = true, Key = key };
            if (res.Body["entries"] is JArray arr)
                foreach (var item in arr)
                    if (item is JObject o)
                        r.Entries.Add(new UmicatMemoryEntry { Kind = o["kind"]?.ToString() ?? "", Content = o["content"] as JObject, At = o["at"]?.ToString() });
            return r;
        }

        /// <summary>Forget one memory of this player.</summary>
        public async Task<UmicatResult> MemoryClear(string key)
        {
            var res = await CallRaw("/memory/clear", new { key });
            return new UmicatResult { Ok = res.Ok, Error = res.Error };
        }

        /// <summary>Write a fact into a memory; the character hears it as the game speaking.
        /// <paramref name="expiresInDays"/>: null keeps the memory's expiry, 0 = never.</summary>
        public async Task<UmicatResult> MemoryWrite(string key, string fact, int? expiresInDays = null)
        {
            var res = await CallRaw("/memory/write", new { key, fact, expiresInDays });
            return new UmicatResult { Ok = res.Ok, Error = res.Error };
        }

        internal static UmicatMemoryList ParseMemoryList(JObject b)
        {
            var r = new UmicatMemoryList { Ok = true };
            if (b["memories"] is JArray arr)
                foreach (var item in arr)
                    if (item is JObject o)
                        r.Memories.Add(new UmicatMemoryKey
                        {
                            Key = o["key"]?.ToString() ?? "",
                            Chars = o["chars"]?.ToObject<long?>() ?? 0,
                            Entries = o["entries"]?.ToObject<int?>() ?? 0,
                            ExpiresAt = o["expiresAt"]?.Type == JTokenType.Null ? null : o["expiresAt"]?.ToString(),
                            UpdatedAt = o["updatedAt"]?.Type == JTokenType.Null ? null : o["updatedAt"]?.ToString(),
                        });
            return r;
        }

        internal static string SerializeForTest(object body) => JsonConvert.SerializeObject(body, JsonSettings);

        /// <summary>
        /// Run a task: a prompt you wrote in the AI service project
        /// (<c>public/tasks/&lt;name&gt;.md</c>), by name, with the values it declares.
        /// The game never sends the prompt. <paramref name="variables"/> is a
        /// dictionary or an anonymous object: <c>new { rarity = "rare", level = 12 }</c>.
        /// <para>A value that does not fit what the task declares comes back with
        /// <c>Ok = false</c> and <c>Error.Status == 400</c> naming the variable; no model
        /// is called. A task whose output is <c>one-of</c> answers with one of its
        /// choices, or <c>Ok = false</c> with no text when the model's answer was none
        /// of them.</para>
        /// <para>Named RunTask, not Task, so it does not collide with
        /// <see cref="System.Threading.Tasks.Task"/>.</para>
        /// </summary>
        public async Task<UmicatCompleteResult> RunTask(string task, object variables = null)
        {
            var res = await CallRaw("/task", new { task, variables = variables ?? new { } });
            if (!res.Ok) return new UmicatCompleteResult { Ok = false, Error = res.Error };
            // one-of with no matching choice: the server answers ok:false and no text.
            bool ok = res.Body["ok"]?.ToObject<bool?>() ?? true;
            return new UmicatCompleteResult { Ok = ok, Text = res.Body["text"]?.ToString() ?? "", Truncated = res.Body["truncated"]?.ToObject<bool?>() ?? false };
        }

        /// <summary>
        /// A completion whose PROMPT the game supplies. Pass a <see cref="UmicatCompleteRequest"/> or any object.
        /// A released game gets 403 from this unless the project's owner turned on
        /// "Accept prompts written in the game" — use <see cref="RunTask"/> instead. It
        /// always works in a developer session.
        /// </summary>
        public async Task<UmicatCompleteResult> Complete(object request)
        {
            var res = await CallRaw("/complete", request);
            if (!res.Ok) return new UmicatCompleteResult { Ok = false, Error = res.Error };
            return new UmicatCompleteResult { Ok = true, Text = res.Body["text"]?.ToString() ?? "", Truncated = res.Body["truncated"]?.ToObject<bool?>() ?? false };
        }

        public bool IsSignedIn() => !string.IsNullOrEmpty(_token) && NowMs() < _tokenExpiresMs - RenewMarginMs;

        public string SteamId() => _steamId;

        /// <summary>True when signed in as the developer (editor + dev token), not through Steam.</summary>
        public bool IsDevSession() => _steamId.StartsWith("dev:", StringComparison.Ordinal);

        public void SignOut()
        {
            _token = "";
            _tokenExpiresMs = 0;
        }

        /// <summary>
        /// Test hook: replace the stored token without re-signing, leaving the expiry
        /// untouched, so the next call sends a token the server will refuse and the SDK's
        /// 401 re-exchange can be exercised. Not for game code.
        /// </summary>
        internal void OverrideTokenForTesting(string token) => _token = token;

        /// <summary>
        /// Sign in now rather than on the first call (for example behind a loading screen).
        /// Concurrent callers share one sign-in: one ticket, one exchange.
        /// </summary>
        public Task<UmicatSession> SignIn()
        {
            if (IsSignedIn()) return Task.FromResult(new UmicatSession { Ok = true, SteamId = _steamId });
            return _signInTask ??= RunSignIn();
        }

        private async Task<UmicatSession> RunSignIn()
        {
            try
            {
                var dev = DevToken();
                return !string.IsNullOrEmpty(dev) ? await DevSession(dev) : await ExchangeFreshTicket();
            }
            finally
            {
                _signInTask = null;
            }
        }

        private async Task<PostResult> CallRaw(string path, object body)
        {
            var s = await SignIn();
            if (!s.Ok) return PostResult.Fail(s.Error);

            if (FakeReplies && !IsDevSession())
                // Said here rather than left to the server's 403, so the fix is in the message.
                return PostResult.Fail(Fail("bad_request", 0, "fake replies need a developer session: run from the editor with a developer token"));

            var res = await Post(path + DevQuery(path), body, withToken: true);
            if (!res.Ok && res.Error.Status == 401)
            {
                // The token died early (AppID changed, server redeployed with a new key...).
                // One fresh ticket, one retry.
                SignOut();
                s = await SignIn();
                if (!s.Ok) return PostResult.Fail(s.Error);
                res = await Post(path + DevQuery(path), body, withToken: true);
            }
            return res;
        }

        private async Task<UmicatSession> ExchangeFreshTicket()
        {
            if (string.IsNullOrEmpty(_projectId)) return SessionFail(Fail("not_configured", 0, "call Configure(projectId) first"));
            if (_ticketProvider == null)
                return SessionFail(Fail("steam_unavailable", 0,
                    "no Steam ticket provider set — pass options.SteamTicketProvider returning a hex Web API " +
                    "ticket for identity \"umicat\" (e.g. Steamworks.NET SteamUser.GetAuthTicketForWebApi)"));

            string ticket;
            try { ticket = await _ticketProvider(); }
            catch (Exception e) { return SessionFail(Fail("steam_unavailable", 0, "the Steam ticket provider threw: " + e.Message)); }

            if (string.IsNullOrEmpty(ticket)) return SessionFail(Fail("steam_unavailable", 0, "the Steam ticket provider returned no ticket"));

            var res = await Post("/steam/session", new { ticket }, withToken: false);
            if (!res.Ok) return SessionFail(res.Error);
            return AdoptSession(res.Body);
        }

        private async Task<UmicatSession> DevSession(string accessToken)
        {
            if (string.IsNullOrEmpty(_projectId)) return SessionFail(Fail("not_configured", 0, "call Configure(projectId) first"));
            var res = await Post("/dev/session", new { }, withToken: false, bearerOverride: accessToken);
            if (!res.Ok) return SessionFail(res.Error);
            return AdoptSession(res.Body);
        }

        private UmicatSession AdoptSession(JObject body)
        {
            _token = body["token"]?.ToString() ?? "";
            _tokenExpiresMs = body["expiresAt"]?.Value<long>() ?? 0;
            _steamId = body["steamId"]?.ToString() ?? "";
            if (string.IsNullOrEmpty(_token)) return SessionFail(Fail("server", 200, "the server answered the sign-in without a token"));
            SignedIn?.Invoke(_steamId);
            return new UmicatSession { Ok = true, SteamId = _steamId };
        }

        private string DevQuery(string path)
        {
            if (!IsDevSession()) return "";
            var q = new List<string>();
            if (UseDrafts && path == "/act") q.Add("playbooks=draft");
            if (UseDrafts && path == "/task") q.Add("tasks=draft");
            if (FakeReplies) q.Add("fake=1");
            return q.Count == 0 ? "" : "?" + string.Join("&", q);
        }

        /// <summary>The developer token, but only in an editor build. Exported games get "".</summary>
        private string DevToken()
        {
            if (!Application.isEditor) return "";
            if (!string.IsNullOrEmpty(_devTokenOverride)) return _devTokenOverride.Trim();
            return (Environment.GetEnvironmentVariable("UMICAT_DEV_TOKEN") ?? "").Trim();
        }

        private async Task<PostResult> Post(string path, object body, bool withToken, string bearerOverride = null)
        {
            var url = $"{_baseUrl}/ext/v1/ai-services/{Uri.EscapeDataString(_projectId)}{path}";
            var json = JsonConvert.SerializeObject(body ?? new { }, JsonSettings);

            using var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json)),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = TimeoutSeconds,
            };
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("User-Agent", "umicat-unity-sdk/" + Version);
            var bearer = bearerOverride ?? (withToken ? _token : null);
            if (!string.IsNullOrEmpty(bearer)) req.SetRequestHeader("Authorization", "Bearer " + bearer);

            await SendAsync(req);

            if (req.result == UnityWebRequest.Result.ConnectionError)
            {
                var err = req.error ?? "";
                if (err.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0)
                    return PostResult.Fail(Fail("timeout", 0, $"no answer within {TimeoutSeconds} s"));
                return PostResult.Fail(Fail("network", 0, "the request failed: " + err));
            }

            var status = (int)req.responseCode;
            var text = req.downloadHandler?.text ?? "";
            var parsed = TryParse(text);

            if (status >= 200 && status < 300 && parsed != null)
                return PostResult.OkBody(status, parsed);

            if (status == 0)
                return PostResult.Fail(Fail("network", 0, "the request failed: " + (req.error ?? "no response")));

            var message = parsed?["message"]?.ToString() ?? (string.IsNullOrEmpty(text) ? req.error : text);
            var error = Fail(CodeForStatus(status), status, message ?? "");
            error.Reason = parsed?["code"]?.ToString();
            return PostResult.Fail(error);
        }

        private static Task SendAsync(UnityWebRequest req)
        {
            var tcs = new TaskCompletionSource<bool>();
            var op = req.SendWebRequest();
            op.completed += _ => tcs.TrySetResult(true);
            return tcs.Task;
        }

        private static List<UmicatAction> ParseActions(JArray arr)
        {
            var list = new List<UmicatAction>();
            if (arr == null) return list;
            foreach (var item in arr)
            {
                if (item is JObject o)
                    list.Add(new UmicatAction { Name = o["name"]?.ToString() ?? "", Args = o["args"] as JObject });
            }
            return list;
        }

        private static JObject TryParse(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            try { return JObject.Parse(text); }
            catch { return null; }
        }

        /// <summary>Maps an HTTP status to a stable error code. Low-level; exposed for testing.</summary>
        public static string CodeForStatus(int status) => status switch
        {
            400 => "bad_request",
            401 => "unauthorized",
            402 => "budget",
            403 => "forbidden",
            404 => "not_found",
            409 => "conflict",
            429 => "limited",
            502 => "steam_key",
            _ => "server",
        };

        private static UmicatError Fail(string code, int status, string message) =>
            new UmicatError { Code = code, Status = status, Message = message };

        private static UmicatSession SessionFail(UmicatError error) => new UmicatSession { Ok = false, Error = error };

        private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        /// <summary>Internal carrier for a POST: either a parsed body, or an error.</summary>
        private readonly struct PostResult
        {
            public readonly bool Ok;
            public readonly JObject Body;
            public readonly UmicatError Error;

            private PostResult(bool ok, JObject body, UmicatError error) { Ok = ok; Body = body; Error = error; }
            public static PostResult OkBody(int status, JObject body) => new PostResult(true, body, null);
            public static PostResult Fail(UmicatError error) => new PostResult(false, null, error);
        }
    }

    /// <summary>
    /// A process-wide <see cref="UmicatClient"/>, so you can write <c>UmicatAI.Act(...)</c> as in the
    /// Godot SDK. Use a <see cref="UmicatClient"/> instance instead if you want more than one.
    /// </summary>
    public static class UmicatAI
    {
        public static readonly UmicatClient Instance = new UmicatClient();

        public static void Configure(string projectId, UmicatOptions options = null) => Instance.Configure(projectId, options);
        public static Task<UmicatActResult> Act(object request) => Instance.Act(request);
        public static Task<UmicatCompleteResult> RunTask(string task, object variables = null) => Instance.RunTask(task, variables);
        public static Task<UmicatCompleteResult> Complete(object request) => Instance.Complete(request);
        public static Task<UmicatSession> SignIn() => Instance.SignIn();
        public static void SignOut() => Instance.SignOut();
        public static bool IsSignedIn() => Instance.IsSignedIn();
        public static bool IsDevSession() => Instance.IsDevSession();
        public static string SteamId() => Instance.SteamId();
        public static bool UseDrafts { get => Instance.UseDrafts; set => Instance.UseDrafts = value; }
        public static bool FakeReplies { get => Instance.FakeReplies; set => Instance.FakeReplies = value; }
    }
}
