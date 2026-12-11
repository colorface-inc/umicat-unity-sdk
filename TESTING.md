# Testing

## Unit tests (offline)

`Tests/UmicatClientTests.cs` — status→code mapping and the not-configured
fast-fail. No network. Run them through any host project's Test Runner, or in
batchmode:

```
Unity -batchmode -nographics -runTests -projectPath <host> \
  -testPlatform EditMode -testFilter "Umicat.AI.Tests.UmicatClientTests" \
  -testResults results.xml -logFile -
```

## Layer-3 e2e (against prod)

`Tests/SdkE2E.cs` is a `[UnityTest]`, `[Explicit]` port of the Godot SDK's
`sdk_test.gd`, driven by
`umicat-infra/playwright/ai-service-unity-sdk-e2e.mjs`. The driver creates an AI
service on prod, releases a marker playbook, turns on Steam access for AppID
480, runs the test per phase (parsing its `PASS/FAIL/DONE` log), then deletes the
project. The test account pays a fraction of a cent.

- **`DEV_ONLY=1`** runs only the no-Steam phases (dev, dev_bad).
- The full run adds phases a and b, which need **real Steam**.

**Validated 2026-12-11** on Unity 6000.0.85f2: unit 11/11, and the full e2e
(both Steam phases) `ALL CHECKS PASSED`.

### Host project

`SdkE2E` is a package test, so it needs a host project that embeds this package.
A throwaway host (not committed) with `Packages/manifest.json`:

```json
{
  "dependencies": {
    "com.unity.nuget.newtonsoft-json": "3.2.1",
    "com.unity.test-framework": "1.4.5",
    "ai.umicat.sdk": "file:/abs/path/to/umicat-unity-sdk",
    "com.rlabrecque.steamworks.net": "https://github.com/rlabrecque/Steamworks.NET.git?path=/com.rlabrecque.steamworks.net"
  },
  "testables": ["ai.umicat.sdk"]
}
```

Run:

```
UNITY=/path/to/Unity UNITY_PROJECT=/abs/path/to/host \
  node ai-service-unity-sdk-e2e.mjs          # add DEV_ONLY=1 for no-Steam only
```

### The Steam ticket helper (Steam phases)

`SdkE2E` finds a Steam ticket source by **reflection** — a type
`UmicatSteamTicketProvider` with a static `Task<string> GetFreshTicketAsync()`
in any loaded assembly — so the SDK never depends on a Steam wrapper. Drop this
in the host project's `Assets/E2ESteam/` with an Editor asmdef referencing
`com.rlabrecque.steamworks.net`, put `steam_appid.txt` = `480` in the project
root (the driver also sets `SteamAppId=480`), and have the Steam client running
and signed in.

```csharp
#if UNITY_EDITOR
using System;
using System.Text;
using System.Threading.Tasks;
using Steamworks;
using UnityEditor;

public static class UmicatSteamTicketProvider
{
    static bool _inited;
    static Callback<GetTicketForWebApiResponse_t> _cb;
    static TaskCompletionSource<string> _pending;

    static void EnsureInit()
    {
        if (_inited) return;
        if (!SteamAPI.Init())
            throw new Exception("SteamAPI.Init failed — Steam running and signed in, AppID 480?");
        EditorApplication.update += () => SteamAPI.RunCallbacks();   // ticks between the test's yields
        _cb = Callback<GetTicketForWebApiResponse_t>.Create(OnTicket);
        _inited = true;
    }

    // A FRESH ticket each call — the server refuses a reused one, and phase a signs in twice.
    public static Task<string> GetFreshTicketAsync()
    {
        EnsureInit();
        _pending = new TaskCompletionSource<string>();
        SteamUser.GetAuthTicketForWebApi("umicat");   // identity must be "umicat"
        return _pending.Task;
    }

    static void OnTicket(GetTicketForWebApiResponse_t r)
    {
        var p = _pending; _pending = null;
        if (p == null) return;
        if (r.m_eResult != EResult.k_EResultOK) { p.TrySetResult(null); return; }
        var sb = new StringBuilder(r.m_cubTicket * 2);
        for (int i = 0; i < r.m_cubTicket; i++) sb.AppendFormat("{0:x2}", r.m_rgubTicket[i]);
        p.TrySetResult(sb.ToString());
    }
}
#endif
```

This same helper is what a real game would adapt: hand the hex to
`UmicatOptions.SteamTicketProvider` instead of the reflection seam.
