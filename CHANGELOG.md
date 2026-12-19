# Changelog

## 0.5.0 — 2026-12-19

- Conversation memory (ADR-078): `UmicatActRequest.Memory` (`UmicatMemoryOption`:
  `Key`, `Read.MaxChars`, `Write`, `ExpiresInDays`), `UmicatActResult.Memory`
  (`AttachedChars`, `Stored`), and `MemoryList` / `MemoryRead` / `MemoryClear` /
  `MemoryWrite`.
- `UmicatError.Reason`: the service's own reason when it gives one
  (`feature_not_enabled`, `memory_needs_player`, `memory_not_configured`).

## 0.4.0 — 2026-12-19

- Arg limits and required actions on `act`. `UmicatActionSpec.Args` is now
  `Dictionary<string, object>`: a type name as before, or a `UmicatArgSpec`
  (`Type`, `Enum`, `Min`, `Max`). `UmicatActionSpec.Required` asks for the action
  on every turn. `UmicatActResult.Rejected` holds calls that broke a limit (not in
  `Do`), `UmicatActResult.Missing` the required actions with no accepted call.

## 0.3.0 — 2026-12-19

- `Truncated` on `UmicatActResult` and `UmicatCompleteResult`: true when the
  reply stopped at `MaxTokens` — the line may be cut off or missing, and was
  still charged. Raise `MaxTokens`, or leave it unset: with no cap the reply may
  be as long as the model allows (server change, same day).
- The `User-Agent` now carries the real version (it said 0.1.0).

## 0.2.0 — 2026-12-16

- `RunTask(name, variables)`: run a task of the AI service by name (umicat-design
  ADR-075). The prompt is a file in the project; the game sends the name and the
  values it declares. `UseDrafts` covers tasks as it covers playbooks.
  (`RunTask`, not `Task`, so it does not collide with `System.Threading.Tasks.Task`.)
- `Complete` is now documented as what it is on the server: refused (403) for a
  released game unless the project's owner turned on "Accept prompts written in
  the game". It always works in a developer session.

## 0.1.0 — unreleased

First skeleton of the Unity SDK for an umicat AI service (umicat-design
ADR-070).

- `UmicatClient` / `UmicatAI`: `Configure`, `Act`, `Complete`, `SignIn`,
  `IsDevSession`, `UseDrafts`, `FakeReplies`, mirroring the Godot SDK's surface.
- Steam sign-in through a pluggable `SteamTicketProvider` (hex Web API ticket
  for identity `umicat`) — no dependency on any one Steam wrapper.
- Short-lived token with renew margin; on a 401, one fresh ticket and one retry.
- Editor-only developer path (`UMICAT_DEV_TOKEN` or `UmicatOptions.DevToken`),
  with `?playbooks=draft` and `?fake=1` in dev sessions.
- Error codes mapped from HTTP status; never throws.
- Innkeeper sample; EditMode tests for status mapping and the not-configured path.

Validated 2026-12-11 (Unity 6000.0.85f2): unit tests 11/11, and the full
layer-3 e2e incl. both Steam phases ALL CHECKS PASSED. See TESTING.md.
Not done: UPM git-URL / Asset Store listing.
