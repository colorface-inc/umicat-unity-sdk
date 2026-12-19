# CLAUDE.md — umicat-unity-sdk

The Unity client for an umicat AI service (umicat-design ADR-070; the service
itself is ADR-069). It mirrors the Godot SDK (`umicat-godot-sdk`) call for call.
The server half is game-manager's `/ext/v1/ai-services/{id}/*` (its CLAUDE.md,
"The external API").

`Runtime/UmicatClient.cs` does the work; `UmicatAI` is a process-wide instance
so `UmicatAI.Act(...)` reads like the Godot autoload. `UmicatTypes.cs` and
`UmicatOptions.cs` are the request/result shapes.

## What this SDK does and does not do

The protocol is already the HTTP API (ADR-069 §5). This SDK only wraps it, and
**no policy lives here** — budget, per-player cap, playbook choice, model
choice, ownership, the safety preamble are all server-side. A token pulled out
of a shipped game cannot widen any of them. The SDK carries no reusable secret:
the project id is public, the Steam ticket is per-player and single-use, the
token is short-lived.

## Rules it encodes (each matches the Godot SDK)

- **Steam stays pluggable.** We do NOT depend on Steamworks.NET/Facepunch/the
  Steamworks SDK. The developer supplies a `SteamTicketProvider` that returns a
  hex Web API ticket for identity `umicat`. This is the deliberate difference
  from Godot (which bundles GodotSteam): Unity has no one standard wrapper, so
  coupling to one would fork someone's Steam integration. The developer owns the
  ticket handle and cancels it; we only get the hex.
- **A ticket is exchanged once**, then it is the provider's to cancel. A second
  use is refused by the server.
- **Concurrent first calls share one sign-in** (`_signInTask`): one ticket, one
  exchange. Removing it makes two calls exchange two tickets.
- **401 → one fresh ticket, one retry.** Not more: a second 401 means the server
  will not accept this player, and looping would burn tickets.
- **Never throws.** Every path returns a result with `Ok` or `Ok == false` and
  an `Error {Code, Status, Message}`. Codes map from HTTP status in
  `CodeForStatus`. Treat `budget`/`limited` as "the character is quiet for now".
- **The developer path is editor-only, by construction.** `DevToken()` returns
  "" unless `Application.isEditor`; the token is `UMICAT_DEV_TOKEN` or
  `UmicatOptions.DevToken`, never read from the project's assets, so it is
  neither committed nor exported. It is a umicat PAT sent to `/dev/session`; a
  bad one is `unauthorized`, never a silent fall back to Steam.
- **Drafts and fake replies ride query parameters** (`?playbooks=draft`,
  `?fake=1`) added by `DevQuery` ONLY in a dev session; the server refuses both
  for a Steam token anyway. `FakeReplies` outside a dev session fails locally
  with the fix in the message.

## Dependencies

Newtonsoft Json.NET (`com.unity.nuget.newtonsoft-json`), for arbitrary JSON in
`observation`/`history`/`actions` and in the reply — `JsonUtility` cannot do
nested dictionaries. It is auto-referenced, so the asmdef needs no explicit
reference. Unity 2021.3+ (C# 9: target-typed `new`, switch expressions).

## Verifying

EditMode tests in `Tests/` cover status→code mapping and that an unconfigured
client fails fast without the network. The live end-to-end test — the Godot
SDK's `ai-infra/.../ai-service-godot-sdk-e2e.mjs` ported to drive a built Unity
player against prod (shared sign-in, 401 re-exchange, error codes, the
per-player cap, reverse-verified) — is **not written yet**. Real Steam-library
launch and the ownership check wait on umicat's own AppID (ADR-069 layer 4/5),
the same position Godot shipped from.

## Not done

Ported layer-3 e2e; a drop-in Steamworks.NET ticket helper (only a commented
example in the sample today); UPM git-URL / Asset Store listing; `.meta` files
(appear once imported into a Unity project).

## Reply flags

`UmicatActResult.Truncated` / `UmicatCompleteResult.Truncated` (0.3.0): the
reply stopped at `MaxTokens` (server ADR-074 D10). Unset `MaxTokens` = as long
as the model allows.

`UmicatActResult.Rejected` / `.Missing` (0.4.0): calls that broke a limit
declared with `UmicatArgSpec`, and actions sent with `Required = true` that got
no accepted call. `UmicatActionSpec.Args` became `Dictionary<string, object>`
for this (a type name or a `UmicatArgSpec`).

## Releasing

Public, installed by git URL. Bump `package.json` `version`, the `Version`
const in `UmicatClient.cs` (the User-Agent — it said 0.1.0 until 0.3.0), the
README status line and `CHANGELOG.md`; run the EditMode tests through the host
project (see TESTING.md); tag `vX.Y.Z`. 0.3.0, 0.4.0 and 0.5.0 (memory) on 2026-12-19.
