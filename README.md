# umicat AI — Unity SDK

Give the characters in your Unity game on Steam something to say and do, by
calling an [umicat AI service](https://docs.umicat.ai/en/docs/ai-service/overview)
over HTTPS. The SDK does the Steam sign-in, holds a short-lived per-player
token, and never ships a model key inside your build.

> Status: **0.1.0.** Unit-tested, and the layer-3 e2e (incl. real Steam) passes
> against prod (2026-12-11, Unity 6000.0.85f2 — see `TESTING.md`). A store
> listing is still to come.

This mirrors the [Godot SDK](https://github.com/colorface-inc/umicat-godot-sdk)
call for call. For any other engine, the raw
[HTTP API](https://docs.umicat.ai/en/docs/ai-service/api) is the whole
interface.

## Install

Unity 2021.3+. Package Manager → **Add package from git URL**:

```
https://github.com/colorface-inc/umicat-unity-sdk.git
```

It depends on Newtonsoft Json.NET (`com.unity.nuget.newtonsoft-json`), which the
Package Manager pulls in automatically.

## Use

```csharp
using Umicat.AI;

UmicatAI.Configure("<your AI service project id>", new UmicatOptions {
    SteamTicketProvider = GetSteamWebApiTicket,   // see below
});

var r = await UmicatAI.Act(new UmicatActRequest {
    Playbook = "innkeeper",
    History  = new() { new UmicatHistory { From = "player", Text = "Any rooms?" } },
    Actions  = new() {
        new UmicatActionSpec {
            Name = "offer_room", Description = "Offer a room",
            Args = new() { ["price"] = "integer" },
        },
    },
});

if (r.Ok) {
    label.text = r.Say;                 // what the character says
    foreach (var a in r.Do) TryDo(a);   // actions it chose — YOUR game decides
} else if (r.Error.Code is "budget" or "limited") {
    // the character is quiet for now; never crash on these
}
```

`UmicatAI` is a shared instance. Want more than one? `new UmicatClient()`.

## The Steam ticket

The one thing the SDK can't do for you is talk to Steam — Unity has no single
standard wrapper, so you supply the ticket. `SteamTicketProvider` returns a
**hex-encoded Web API ticket for the identity `umicat`**.

With [Steamworks.NET](https://steamworks.github.io/):

```csharp
using Steamworks;

TaskCompletionSource<string> _pending;
Callback<GetTicketForWebApiResponse_t> _cb;

Task<string> GetSteamWebApiTicket() {
    _pending = new TaskCompletionSource<string>();
    _cb = Callback<GetTicketForWebApiResponse_t>.Create(OnTicket);
    SteamUser.GetAuthTicketForWebApi("umicat");     // identity MUST be "umicat"
    return _pending.Task;
}

void OnTicket(GetTicketForWebApiResponse_t r) {
    var hex = BitConverter.ToString(r.m_rgubTicket, 0, (int)r.m_cubTicket).Replace("-", "");
    _pending.TrySetResult(r.m_eResult == EResult.k_EResultOK ? hex : null);
}
```

`SteamManager` must have called `SteamAPI.Init()`, and `SteamAPI.RunCallbacks()`
must tick each frame (Steamworks.NET's `SteamManager` already does this).
Facepunch.Steamworks works too — it has `SteamUser.GetAuthTicketForWebApi`.

## Developing without Steam

In the editor, set `UMICAT_DEV_TOKEN` to a umicat access token
(**umicat.ai → Settings → Access tokens**) — or pass `UmicatOptions.DevToken` —
and the SDK signs you in as yourself, no Steam client needed. Only an editor
build reads it (`Application.isEditor`); an exported game ignores it and always
uses Steam, so a token on your machine never ships.

In a developer session:

- `UmicatAI.UseDrafts` (default `true`) calls the playbooks in your workspace as
  they are now — no release needed. `false` calls the release.
- `UmicatAI.FakeReplies` (default `false`) returns a made-up reply with no model
  call: free, never stopped by the budget, and the first declared action comes
  back with example arguments so your action code still runs.

## Errors

Nothing throws. A failed call has `Ok == false` and
`Error = { Code, Status, Message }`.

| `Error.Code` | Meaning |
| --- | --- |
| `steam_unavailable` | no ticket provider, or it returned nothing |
| `not_configured` | `Configure()` wasn't called |
| `unauthorized` | refused even with a fresh ticket |
| `forbidden` | Steam access is off, or this player doesn't own the game |
| `not_found` | no such service, or that playbook isn't in the release |
| `conflict` | nothing has been released yet |
| `budget` | the developer's monthly budget or credits are spent |
| `limited` | rate limit, or this player's daily limit |
| `steam_key` | Steam refused the developer's Web API key |
| `bad_request`, `timeout`, `network`, `server` | |

Treat `budget` and `limited` as "the character is quiet for now".

## License

MIT © Colorface Inc. See `LICENSE`.
