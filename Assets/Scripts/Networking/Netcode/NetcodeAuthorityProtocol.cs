using System;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Infected.Networking
{
    /// <summary>Wire command names for the authority seam. One name per IGameAuthority method.</summary>
    public static class AuthorityCommandNames
    {
        public const string SubmitCode = "SubmitCode";
        public const string SubmitWire = "SubmitWire";
        public const string SubmitWireMapping = "SubmitWireMapping";
        public const string CompleteHold = "CompleteHold";
        public const string PickFruit = "PickFruit";
        public const string RefuelGenerator = "RefuelGenerator";
        public const string CompleteFirstTask = "CompleteFirstTask";
        public const string Contaminate = "Contaminate";
        public const string ApplyInfection = "ApplyInfection";
        public const string VentEnter = "VentEnter";
        public const string VentTravelRequest = "VentTravelRequest";
        public const string VentExit = "VentExit";
        public const string PickupItem = "PickupItem";
        public const string SetRole = "SetRole";
        public const string AdvancePhase = "AdvancePhase";
        public const string RequestRestart = "RequestRestart";
        public const string DealRole = "DealRole";
        public const string CallEmergencyMeeting = "CallEmergencyMeeting";
        public const string ReportVote = "ReportVote";
        public const string ResolveVotes = "ResolveVotes";
        public const string ConcludeMeeting = "ConcludeMeeting";
    }

    /// <summary>
    /// Dispatch/dispatch-side codec for the authority command contract. Uses the exact request POCOs
    /// from AuthorityCommands.cs serialised with JsonUtility, so the wire shape stays 1:1 with the seam.
    /// Anything malformed fails closed with AuthorityVerdict.Rejected (never throws into the network callback).
    /// </summary>
    public static class AuthorityCodec
    {
        public const int MaxPayloadBytes = 4096;

        public static string Serialize<T>(T request) where T : struct
        {
            return JsonUtility.ToJson(request);
        }

        /// <summary>Executes a command name + JSON payload against the given authority. Returns the reply.</summary>
        public static AuthorityResult Execute(IGameAuthority authority, string command, string json)
        {
            if (authority == null) return AuthorityResult.Fail(AuthorityVerdict.Rejected, "no authority bound");
            if (string.IsNullOrEmpty(command)) return AuthorityResult.Fail(AuthorityVerdict.Rejected, "empty command");
            string payload = string.IsNullOrEmpty(json) ? "{}" : json;

            try
            {
                switch (command)
                {
                    case AuthorityCommandNames.SubmitCode:
                    {
                        SubmitCodeRequest r = JsonUtility.FromJson<SubmitCodeRequest>(payload);
                        return authority.SubmitCode(r.playerId, r.stationId, r.code);
                    }
                    case AuthorityCommandNames.SubmitWire:
                    {
                        SubmitWireRequest r = JsonUtility.FromJson<SubmitWireRequest>(payload);
                        return authority.SubmitWire(r.playerId, r.stationId, r.matched);
                    }
                    case AuthorityCommandNames.SubmitWireMapping:
                    {
                        SubmitWireMappingRequest r = JsonUtility.FromJson<SubmitWireMappingRequest>(payload);
                        return authority.SubmitWire(r.playerId, r.stationId, r.slotToWireIndex);
                    }
                    case AuthorityCommandNames.CompleteHold:
                    {
                        CompleteHoldRequest r = JsonUtility.FromJson<CompleteHoldRequest>(payload);
                        return authority.CompleteHold(r.playerId, r.stationId);
                    }
                    case AuthorityCommandNames.PickFruit:
                    {
                        PickFruitRequest r = JsonUtility.FromJson<PickFruitRequest>(payload);
                        return authority.PickFruit(r.playerId, r.treeIndex);
                    }
                    case AuthorityCommandNames.RefuelGenerator:
                    {
                        RefuelGeneratorRequest r = JsonUtility.FromJson<RefuelGeneratorRequest>(payload);
                        return authority.RefuelGenerator(r.playerId, r.stationId);
                    }
                    case AuthorityCommandNames.CompleteFirstTask:
                    {
                        CompleteFirstTaskRequest r = JsonUtility.FromJson<CompleteFirstTaskRequest>(payload);
                        return authority.CompleteFirstTask(r.playerId, r.stationId);
                    }
                    case AuthorityCommandNames.Contaminate:
                    {
                        ContaminateRequest r = JsonUtility.FromJson<ContaminateRequest>(payload);
                        return authority.Contaminate(r.playerId, r.stationId);
                    }
                    case AuthorityCommandNames.ApplyInfection:
                    {
                        ApplyInfectionRequest r = JsonUtility.FromJson<ApplyInfectionRequest>(payload);
                        return authority.ApplyInfection(r.actorPlayerId, r.targetPlayerId, r.riskAmount);
                    }
                    case AuthorityCommandNames.VentEnter:
                    {
                        VentEnterRequest r = JsonUtility.FromJson<VentEnterRequest>(payload);
                        return authority.VentEnter(r.playerId, r.ventId);
                    }
                    case AuthorityCommandNames.VentTravelRequest:
                    {
                        VentTravelRequest r = JsonUtility.FromJson<VentTravelRequest>(payload);
                        return authority.VentTravelRequest(r.playerId, r.fromNode, r.toNode);
                    }
                    case AuthorityCommandNames.VentExit:
                    {
                        VentExitRequest r = JsonUtility.FromJson<VentExitRequest>(payload);
                        return authority.VentExit(r.playerId);
                    }
                    case AuthorityCommandNames.PickupItem:
                    {
                        PickupItemRequest r = JsonUtility.FromJson<PickupItemRequest>(payload);
                        return authority.PickupItem(r.playerId, r.pickupId);
                    }
                    case AuthorityCommandNames.SetRole:
                    {
                        SetRoleRequest r = JsonUtility.FromJson<SetRoleRequest>(payload);
                        return authority.SetRole(r.playerId, r.role);
                    }
                    case AuthorityCommandNames.AdvancePhase:
                        return authority.AdvancePhase();
                    case AuthorityCommandNames.RequestRestart:
                    {
                        RequestRestartRequest r = JsonUtility.FromJson<RequestRestartRequest>(payload);
                        return authority.RequestRestart(r.playerId);
                    }
                    case AuthorityCommandNames.DealRole:
                        return authority.DealRole();
                    case AuthorityCommandNames.CallEmergencyMeeting:
                    {
                        CallEmergencyMeetingRequest r = JsonUtility.FromJson<CallEmergencyMeetingRequest>(payload);
                        return authority.CallEmergencyMeeting(r.playerId);
                    }
                    case AuthorityCommandNames.ReportVote:
                    {
                        ReportVoteRequest r = JsonUtility.FromJson<ReportVoteRequest>(payload);
                        return authority.ReportVote(r.voterId, r.targetId);
                    }
                    case AuthorityCommandNames.ResolveVotes:
                        return authority.ResolveVotes();
                    case AuthorityCommandNames.ConcludeMeeting:
                        return authority.ConcludeMeeting();
                    default:
                        return AuthorityResult.Fail(AuthorityVerdict.Rejected, "unknown command '" + command + "'");
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[AuthorityCodec] Failed to execute " + command + ": " + e.Message);
                return AuthorityResult.Fail(AuthorityVerdict.Rejected, "malformed payload: " + e.Message);
            }
        }

        // ---------------------------------------------------------------- Named-message framing

        public static FastBufferWriter WriteCommand(int requestId, string command, string payload)
        {
            FastBufferWriter writer = new FastBufferWriter(MaxPayloadBytes, Allocator.Temp);
            writer.WriteValueSafe(requestId);
            writer.WriteValueSafe(command ?? string.Empty);
            writer.WriteValueSafe(payload ?? string.Empty);
            return writer;
        }

        public static bool TryReadCommand(ref FastBufferReader reader, out int requestId, out string command, out string payload)
        {
            requestId = 0;
            command = null;
            payload = null;
            try
            {
                reader.ReadValueSafe(out requestId);
                reader.ReadValueSafe(out command);
                reader.ReadValueSafe(out payload);
                return !string.IsNullOrEmpty(command);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AuthorityCodec] Dropped malformed command frame: " + e.Message);
                return false;
            }
        }

        public static FastBufferWriter WriteReply(int requestId, AuthorityResult result)
        {
            FastBufferWriter writer = new FastBufferWriter(MaxPayloadBytes, Allocator.Temp);
            writer.WriteValueSafe(requestId);
            writer.WriteValueSafe((int)result.Verdict);
            writer.WriteValueSafe(result.Reason ?? string.Empty);
            return writer;
        }

        public static bool TryReadReply(ref FastBufferReader reader, out int requestId, out AuthorityResult result)
        {
            requestId = 0;
            result = AuthorityResult.Fail(AuthorityVerdict.Rejected, "malformed reply");
            try
            {
                reader.ReadValueSafe(out requestId);
                reader.ReadValueSafe(out int verdict);
                reader.ReadValueSafe(out string reason);
                result = new AuthorityResult((AuthorityVerdict)verdict, reason);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AuthorityCodec] Dropped malformed reply frame: " + e.Message);
                return false;
            }
        }
    }
}
