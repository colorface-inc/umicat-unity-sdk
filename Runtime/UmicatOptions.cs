using System.Threading.Tasks;

namespace Umicat.AI
{
    /// <summary>Options for <see cref="UmicatClient.Configure"/>. Every field is optional.</summary>
    public sealed class UmicatOptions
    {
        /// <summary>Override the API base URL. Defaults to https://api.umicat.ai.</summary>
        public string BaseUrl;

        /// <summary>Seconds before an HTTP call gives up with <c>timeout</c>. Default 30.</summary>
        public int? TimeoutSeconds;

        /// <summary>
        /// Returns a hex-encoded Steam Web API ticket for the identity "umicat"
        /// (<c>GetAuthTicketForWebApi("umicat")</c>), for the current player. The SDK stays
        /// wrapper-agnostic: you supply the ticket from Steamworks.NET, Facepunch.Steamworks,
        /// or the Steamworks SDK directly. You own the ticket handle — cancel it after you
        /// return the hex. Not needed for editor developer sessions.
        /// </summary>
        public System.Func<Task<string>> SteamTicketProvider;

        /// <summary>Developer sessions only: call the playbooks in the workspace, not the release. Default true.</summary>
        public bool? UseDrafts;

        /// <summary>Developer sessions only: made-up replies, no model call, no cost. Default false.</summary>
        public bool? FakeReplies;

        /// <summary>
        /// A umicat access token for signing in as yourself from the editor, instead of
        /// <c>UMICAT_DEV_TOKEN</c>. Read only in an editor build; an exported game ignores it.
        /// </summary>
        public string DevToken;
    }
}
