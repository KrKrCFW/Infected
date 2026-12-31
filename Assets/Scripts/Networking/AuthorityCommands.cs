using System;

namespace Infected.Networking
{
    // Plain request POCOs for every IGameAuthority command. Wire-serialisable shapes only:
    // primitives, enums and primitive arrays — no UnityEngine.Object references.

    [Serializable]
    public struct SubmitCodeRequest
    {
        public int playerId;
        public string stationId;
        public string code;
    }

    [Serializable]
    public struct SubmitWireRequest
    {
        public int playerId;
        public string stationId;
        public bool matched;
    }

    /// <summary>Preferred wire shape for SubmitWire: left index per right-side slot, checked against the server-held rightOrder.</summary>
    [Serializable]
    public struct SubmitWireMappingRequest
    {
        public int playerId;
        public string stationId;
        public int[] slotToWireIndex;
    }

    [Serializable]
    public struct CompleteHoldRequest
    {
        public int playerId;
        public string stationId;
    }

    [Serializable]
    public struct PickFruitRequest
    {
        public int playerId;
        public int treeIndex;
    }

    [Serializable]
    public struct RefuelGeneratorRequest
    {
        public int playerId;
        public string stationId;
    }

    [Serializable]
    public struct CompleteFirstTaskRequest
    {
        public int playerId;
        public string stationId;
    }

    [Serializable]
    public struct ContaminateRequest
    {
        public int playerId;
        public string stationId;
    }

    /// <summary>One infection tick. riskAmount mirrors ProximityInfection's per-action / per-aura-second value.</summary>
    [Serializable]
    public struct ApplyInfectionRequest
    {
        public int actorPlayerId;
        public int targetPlayerId;
        public float riskAmount;
    }

    [Serializable]
    public struct VentEnterRequest
    {
        public int playerId;
        public string ventId;
    }

    [Serializable]
    public struct VentTravelRequest
    {
        public int playerId;
        public string fromNode;
        public string toNode;
    }

    [Serializable]
    public struct VentExitRequest
    {
        public int playerId;
    }

    [Serializable]
    public struct PickupItemRequest
    {
        public int playerId;
        public string pickupId;
    }

    [Serializable]
    public struct SetRoleRequest
    {
        public int playerId;
        public PlayerRole role;
    }

    [Serializable]
    public struct AdvancePhaseRequest
    {
    }

    [Serializable]
    public struct RequestRestartRequest
    {
        public int playerId;
    }

    /// <summary>Host-authoritative role deal (round start / reveal). No payload; the host chooses the imposter.</summary>
    [Serializable]
    public struct DealRoleRequest
    {
    }

    /// <summary>Emergency-meeting call from a living player.</summary>
    [Serializable]
    public struct CallEmergencyMeetingRequest
    {
        public int playerId;
    }

    /// <summary>Ballot request. targetId == -1 (VoteResult.AbstainTargetId) means abstain; ids are never otherwise negative.</summary>
    [Serializable]
    public struct ReportVoteRequest
    {
        public int voterId;
        /// <summary>Target player id, or -1 to abstain.</summary>
        public int targetId;
    }

    /// <summary>Host-authoritative vote tally (meeting-timer expiry). No payload.</summary>
    [Serializable]
    public struct ResolveVotesRequest
    {
    }

    /// <summary>Host-authoritative meeting end (Continue button). No payload.</summary>
    [Serializable]
    public struct ConcludeMeetingRequest
    {
    }

    /// <summary>Wire reply mirror of <see cref="AuthorityResult"/>.</summary>
    [Serializable]
    public struct AuthorityReply
    {
        public AuthorityVerdict verdict;
        public string reason;

        public bool IsOk => verdict == AuthorityVerdict.Ok;

        public static AuthorityReply From(AuthorityResult result)
        {
            return new AuthorityReply { verdict = result.Verdict, reason = result.Reason };
        }

        public AuthorityResult ToResult()
        {
            return new AuthorityResult(verdict, reason);
        }
    }
}
