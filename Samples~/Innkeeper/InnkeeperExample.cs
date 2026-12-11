using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using Umicat.AI;

// A minimal example: sign in and ask a character one line.
//
// In the editor you can run this with no Steam at all — set the environment
// variable UMICAT_DEV_TOKEN to a umicat access token and it signs you in as
// the developer. For a shipped game, give the SDK a Steam Web API ticket
// through SteamTicketProvider (see GetSteamWebApiTicket below).
public class InnkeeperExample : MonoBehaviour
{
    [SerializeField] private string projectId = "<your AI service project id>";

    private async void Start()
    {
        UmicatAI.Configure(projectId, new UmicatOptions
        {
            SteamTicketProvider = GetSteamWebApiTicket,
        });

        var result = await UmicatAI.Act(new UmicatActRequest
        {
            Playbook = "innkeeper",
            Observation = new { room = "lobby" },
            History = new List<UmicatHistory>
            {
                new UmicatHistory { From = "player", Text = "Any rooms tonight?" },
            },
            Actions = new List<UmicatActionSpec>
            {
                new UmicatActionSpec
                {
                    Name = "offer_room",
                    Description = "Offer the player a room",
                    Args = new Dictionary<string, string> { ["price"] = "integer" },
                },
            },
        });

        if (result.Ok)
        {
            Debug.Log("say: " + result.Say);
            foreach (var action in result.Do)
                Debug.Log($"do: {action.Name} {action.Args}");   // your game decides whether to run it
        }
        else
        {
            // budget / limited mean "the character is quiet for now" — never a crash.
            Debug.LogWarning(result.Error);
        }
    }

    // Replace this with your Steam integration. With Steamworks.NET:
    //
    //   using Steamworks;
    //   private TaskCompletionSource<string> _pending;
    //   private Callback<GetTicketForWebApiResponse_t> _cb;
    //
    //   private Task<string> GetSteamWebApiTicket()
    //   {
    //       _pending = new TaskCompletionSource<string>();
    //       _cb = Callback<GetTicketForWebApiResponse_t>.Create(OnTicket);
    //       SteamUser.GetAuthTicketForWebApi("umicat");   // identity must be "umicat"
    //       return _pending.Task;
    //   }
    //   private void OnTicket(GetTicketForWebApiResponse_t r)
    //   {
    //       var hex = System.BitConverter.ToString(r.m_rgubTicket, 0, (int)r.m_cubTicket).Replace("-", "");
    //       _pending.TrySetResult(r.m_eResult == EResult.k_EResultOK ? hex : null);
    //   }
    //
    // SteamManager must have run SteamAPI.Init(), and SteamAPI.RunCallbacks()
    // must tick each frame (the Steamworks.NET SteamManager does this).
    private Task<string> GetSteamWebApiTicket()
    {
        // No Steam here in the sample; in the editor, UMICAT_DEV_TOKEN is used instead.
        return Task.FromResult<string>(null);
    }
}
