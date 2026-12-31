using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Infected.Networking
{
    /// <summary>One logged authority command: the request payload as it would go on the wire, plus the reply.</summary>
    public readonly struct AuthorityCall
    {
        public int Sequence { get; }
        public string Command { get; }
        public string Payload { get; }
        public AuthorityVerdict Verdict { get; }
        public string Reason { get; }
        public float Time { get; }

        public bool IsOk => Verdict == AuthorityVerdict.Ok;

        public AuthorityCall(int sequence, string command, string payload, AuthorityResult result, float time)
        {
            Sequence = sequence;
            Command = command;
            Payload = payload;
            Verdict = result.Verdict;
            Reason = result.Reason;
            Time = time;
        }

        public override string ToString()
        {
            string reply = string.IsNullOrEmpty(Reason) ? Verdict.ToString() : Verdict + ": " + Reason;
            return $"[{Sequence:0000}] {Time:0.000}s {Command}({Payload}) -> {reply}";
        }
    }

    /// <summary>
    /// Lightweight loopback transport decorator for the authority seam. Sits in front of an inner
    /// IGameAuthority (LocalGameAuthority by default) and records every command in order with the plain
    /// request struct from AuthorityCommands.cs and the AuthorityResult reply — the same shape a real
    /// Netcode/Mirror/Photon transport will carry. Drop-in for QA: install once, run a full local round,
    /// then read <see cref="Calls"/> or <see cref="GetTranscript"/> to confirm every client->server
    /// command flowed through the seam.
    ///
    /// No external packages, no scene objects. The log is bounded (kMaxLoggedCalls) so a long unattended
    /// session cannot grow memory.
    /// </summary>
    public sealed class NetworkTransportStub : IGameAuthority
    {
        public const int kMaxLoggedCalls = 512;

        private readonly IGameAuthority inner;
        private readonly List<AuthorityCall> calls = new List<AuthorityCall>(kMaxLoggedCalls);
        private int nextSequence;

        /// <summary>Optional sink receiving every call as it is logged (e.g. an in-game overlay).</summary>
        public event Action<AuthorityCall> CallLogged;

        /// <summary>When true (default), each call is also written with Debug.Log. Turn off for verbose rounds.</summary>
        public bool EchoToConsole { get; set; } = true;

        /// <summary>Inner authority that actually executes the command (LocalGameAuthority in single-player).</summary>
        public IGameAuthority Inner => inner;

        /// <summary>Logged calls in invocation order (oldest first; bounded to kMaxLoggedCalls).</summary>
        public IReadOnlyList<AuthorityCall> Calls => calls;

        public int TotalLogged { get; private set; }

        public NetworkTransportStub(IGameAuthority inner = null)
        {
            this.inner = inner ?? new LocalGameAuthority();
        }

        /// <summary>
        /// Creates a stub wrapping a fresh LocalGameAuthority, registers it as GameAuthority.Current and
        /// returns it. Call GameAuthority.ResetToLocal() (or GameAuthority.Current = null) to uninstall.
        /// </summary>
        public static NetworkTransportStub Install()
        {
            NetworkTransportStub stub = new NetworkTransportStub(new LocalGameAuthority());
            GameAuthority.Current = stub;
            return stub;
        }

        public void ClearLog()
        {
            calls.Clear();
            nextSequence = 0;
            TotalLogged = 0;
        }

        /// <summary>Multi-line transcript of every logged call, one call per line, in order.</summary>
        public string GetTranscript()
        {
            StringBuilder sb = new StringBuilder(calls.Count * 96);
            for (int i = 0; i < calls.Count; i++)
            {
                sb.AppendLine(calls[i].ToString());
            }
            return sb.ToString();
        }

        /// <summary>Logs the stored transcript as a single Debug.Log (useful at round end).</summary>
        public void DumpTranscript()
        {
            Debug.Log("[AuthorityLoopback] " + calls.Count + " command(s):\n" + GetTranscript());
        }

        private AuthorityResult Track(string command, string payload, AuthorityResult result)
        {
            AuthorityCall entry = new AuthorityCall(nextSequence++, command, payload, result, Time.unscaledTime);
            if (calls.Count >= kMaxLoggedCalls) calls.RemoveAt(0);
            calls.Add(entry);
            TotalLogged++;

            if (EchoToConsole)
            {
                Debug.Log("[AuthorityLoopback] " + entry);
            }

            Action<AuthorityCall> handler = CallLogged;
            if (handler != null) handler(entry);
            return result;
        }

        // ------------------------------------------------------------------ Tasks

        public AuthorityResult SubmitCode(int playerId, string stationId, string code)
        {
            SubmitCodeRequest request = new SubmitCodeRequest { playerId = playerId, stationId = stationId, code = code };
            return Track("SubmitCode", $"player={request.playerId} station={request.stationId} code={request.code}", inner.SubmitCode(request.playerId, request.stationId, request.code));
        }

        public AuthorityResult SubmitWire(int playerId, string stationId, bool matched)
        {
            SubmitWireRequest request = new SubmitWireRequest { playerId = playerId, stationId = stationId, matched = matched };
            return Track("SubmitWire", $"player={request.playerId} station={request.stationId} matched={request.matched}", inner.SubmitWire(request.playerId, request.stationId, request.matched));
        }

        public AuthorityResult SubmitWire(int playerId, string stationId, int[] slotToWireIndex)
        {
            SubmitWireMappingRequest request = new SubmitWireMappingRequest { playerId = playerId, stationId = stationId, slotToWireIndex = slotToWireIndex };
            string mapping = request.slotToWireIndex == null ? "null" : string.Join(",", request.slotToWireIndex);
            return Track("SubmitWire", $"player={request.playerId} station={request.stationId} mapping=[{mapping}]", inner.SubmitWire(request.playerId, request.stationId, request.slotToWireIndex));
        }

        public AuthorityResult CompleteHold(int playerId, string stationId)
        {
            CompleteHoldRequest request = new CompleteHoldRequest { playerId = playerId, stationId = stationId };
            return Track("CompleteHold", $"player={request.playerId} station={request.stationId}", inner.CompleteHold(request.playerId, request.stationId));
        }

        public AuthorityResult PickFruit(int playerId, int treeIndex)
        {
            PickFruitRequest request = new PickFruitRequest { playerId = playerId, treeIndex = treeIndex };
            return Track("PickFruit", $"player={request.playerId} tree={request.treeIndex}", inner.PickFruit(request.playerId, request.treeIndex));
        }

        public AuthorityResult RefuelGenerator(int playerId, string stationId)
        {
            RefuelGeneratorRequest request = new RefuelGeneratorRequest { playerId = playerId, stationId = stationId };
            return Track("RefuelGenerator", $"player={request.playerId} station={request.stationId}", inner.RefuelGenerator(request.playerId, request.stationId));
        }

        public AuthorityResult CompleteFirstTask(int playerId, string stationId)
        {
            CompleteFirstTaskRequest request = new CompleteFirstTaskRequest { playerId = playerId, stationId = stationId };
            return Track("CompleteFirstTask", $"player={request.playerId} station={request.stationId}", inner.CompleteFirstTask(request.playerId, request.stationId));
        }

        // ------------------------------------------------------------------ Sabotage & infection

        public AuthorityResult Contaminate(int playerId, string stationId)
        {
            ContaminateRequest request = new ContaminateRequest { playerId = playerId, stationId = stationId };
            return Track("Contaminate", $"player={request.playerId} station={request.stationId}", inner.Contaminate(request.playerId, request.stationId));
        }

        public AuthorityResult ApplyInfection(int actorPlayerId, int targetPlayerId, float riskAmount)
        {
            ApplyInfectionRequest request = new ApplyInfectionRequest { actorPlayerId = actorPlayerId, targetPlayerId = targetPlayerId, riskAmount = riskAmount };
            return Track("ApplyInfection", $"actor={request.actorPlayerId} target={request.targetPlayerId} risk={request.riskAmount:0.###}", inner.ApplyInfection(request.actorPlayerId, request.targetPlayerId, request.riskAmount));
        }

        // ------------------------------------------------------------------ Vents

        public AuthorityResult VentEnter(int playerId, string ventId)
        {
            VentEnterRequest request = new VentEnterRequest { playerId = playerId, ventId = ventId };
            return Track("VentEnter", $"player={request.playerId} vent={request.ventId}", inner.VentEnter(request.playerId, request.ventId));
        }

        public AuthorityResult VentTravelRequest(int playerId, string fromNode, string toNode)
        {
            VentTravelRequest request = new VentTravelRequest { playerId = playerId, fromNode = fromNode, toNode = toNode };
            return Track("VentTravelRequest", $"player={request.playerId} from={request.fromNode} to={request.toNode}", inner.VentTravelRequest(request.playerId, request.fromNode, request.toNode));
        }

        public AuthorityResult VentExit(int playerId)
        {
            VentExitRequest request = new VentExitRequest { playerId = playerId };
            return Track("VentExit", $"player={request.playerId}", inner.VentExit(request.playerId));
        }

        // ------------------------------------------------------------------ Items

        public AuthorityResult PickupItem(int playerId, string pickupId)
        {
            PickupItemRequest request = new PickupItemRequest { playerId = playerId, pickupId = pickupId };
            return Track("PickupItem", $"player={request.playerId} pickup={request.pickupId}", inner.PickupItem(request.playerId, request.pickupId));
        }

        // ------------------------------------------------------------------ Roles & round

        public AuthorityResult SetRole(int playerId, PlayerRole role)
        {
            SetRoleRequest request = new SetRoleRequest { playerId = playerId, role = role };
            return Track("SetRole", $"player={request.playerId} role={request.role}", inner.SetRole(request.playerId, request.role));
        }

        public AuthorityResult AdvancePhase()
        {
            // Wire shape: empty AdvancePhaseRequest struct.
            return Track("AdvancePhase", string.Empty, inner.AdvancePhase());
        }

        public AuthorityResult RequestRestart(int playerId)
        {
            RequestRestartRequest request = new RequestRestartRequest { playerId = playerId };
            return Track("RequestRestart", $"player={request.playerId}", inner.RequestRestart(request.playerId));
        }

        public AuthorityResult DealRole()
        {
            // Wire shape: empty DealRoleRequest struct.
            return Track("DealRole", string.Empty, inner.DealRole());
        }

        // ------------------------------------------------------------------ Meetings / voting

        public AuthorityResult CallEmergencyMeeting(int playerId)
        {
            CallEmergencyMeetingRequest request = new CallEmergencyMeetingRequest { playerId = playerId };
            return Track("CallEmergencyMeeting", $"player={request.playerId}", inner.CallEmergencyMeeting(request.playerId));
        }

        public AuthorityResult ReportVote(int voterId, int targetId)
        {
            ReportVoteRequest request = new ReportVoteRequest { voterId = voterId, targetId = targetId };
            return Track("ReportVote", $"voter={request.voterId} target={request.targetId}", inner.ReportVote(request.voterId, request.targetId));
        }

        public AuthorityResult ResolveVotes()
        {
            // Wire shape: empty ResolveVotesRequest struct.
            return Track("ResolveVotes", string.Empty, inner.ResolveVotes());
        }

        public AuthorityResult ConcludeMeeting()
        {
            // Wire shape: empty ConcludeMeetingRequest struct.
            return Track("ConcludeMeeting", string.Empty, inner.ConcludeMeeting());
        }
    }
}
