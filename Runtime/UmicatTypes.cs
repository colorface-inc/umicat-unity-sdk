using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Umicat.AI
{
    /// <summary>What a character said and chose to do. Never thrown: check <see cref="Ok"/>.</summary>
    public sealed class UmicatActResult
    {
        public bool Ok;
        /// <summary>The line the character speaks.</summary>
        public string Say;
        /// <summary>The actions it chose from the list your game sent. Your game decides whether to run each one.</summary>
        public List<UmicatAction> Do = new List<UmicatAction>();
        /// <summary>Token usage, as the server reports it (may be null).</summary>
        public JObject Usage;
        /// <summary>True when the reply stopped at maxTokens: the line may be cut off or missing (and was still charged). Raise maxTokens, or leave it unset.</summary>
        public bool Truncated;
        /// <summary>Set when <see cref="Ok"/> is false.</summary>
        public UmicatError Error;
    }

    /// <summary>A one-shot completion with no playbook.</summary>
    public sealed class UmicatCompleteResult
    {
        public bool Ok;
        public string Text;
        /// <summary>True when the reply stopped at maxTokens: the line may be cut off or missing (and was still charged). Raise maxTokens, or leave it unset.</summary>
        public bool Truncated;
        public UmicatError Error;
    }

    /// <summary>One action the character chose. <see cref="Args"/> matches the arg shape your game declared.</summary>
    public sealed class UmicatAction
    {
        public string Name;
        public JObject Args;
    }

    /// <summary>
    /// Why a call failed. <see cref="Code"/> is stable; <see cref="Status"/> is the HTTP status
    /// (0 for problems before a response). Treat <c>budget</c> and <c>limited</c> as
    /// "the character is quiet for now", never a crash.
    /// </summary>
    public sealed class UmicatError
    {
        public string Code;
        public int Status;
        public string Message;

        public override string ToString() => $"{Code} ({Status}): {Message}";
    }

    /// <summary>The result of signing in. Internal + returned by <see cref="UmicatClient.SignIn"/>.</summary>
    public sealed class UmicatSession
    {
        public bool Ok;
        public string SteamId;
        public UmicatError Error;
    }

    /* ---- Request shapes (optional helpers; you may also pass any object) ---- */

    /// <summary>The body of an <c>act</c> call. Only <see cref="Playbook"/> is required.</summary>
    public sealed class UmicatActRequest
    {
        /// <summary>The playbook's name, without <c>.md</c>.</summary>
        public string Playbook;
        /// <summary>Any JSON: the facts of this moment.</summary>
        public object Observation;
        /// <summary>The conversation so far.</summary>
        public List<UmicatHistory> History;
        /// <summary>The actions the character may choose from.</summary>
        public List<UmicatActionSpec> Actions;
        /// <summary>Model/maxTokens/temperature, etc. Ignored when the developer pays with their own key.</summary>
        public object Options;
    }

    /// <summary>One turn of history. <see cref="From"/> is <c>player</c>, <c>npc</c> or <c>event</c>.</summary>
    public sealed class UmicatHistory
    {
        public string From;
        public string Text;
    }

    /// <summary>An action the character may choose. Arg types are string, number, integer, boolean.</summary>
    public sealed class UmicatActionSpec
    {
        public string Name;
        public string Description;
        public Dictionary<string, string> Args;
    }

    /// <summary>The body of a <c>complete</c> call.</summary>
    public sealed class UmicatCompleteRequest
    {
        public string Prompt;
        public string System;
        public int? MaxTokens;
    }
}
