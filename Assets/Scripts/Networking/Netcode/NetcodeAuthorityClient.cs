using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Infected.Networking
{
    /// <summary>
    /// Client-side IGameAuthority proxy for Netcode for GameObjects. Serialises each command's request POCO
    /// (AuthorityCommands.cs) and sends it to the server over the named message channel. The authoritative
    /// reply arrives asynchronously; <see cref="ReplyReceived"/> surfaces it and <see cref="LastReplies"/>
    /// keeps a bounded history for logging/QA.
    ///
    /// Because IGameAuthority is synchronous, a submitted command returns Accept (the transport accepted
    /// the request and queued it). Use <see cref="ReplyReceived"/> / <see cref="LastReplies"/> for the
    /// authoritative verdict; the server remains the single source of truth.
    /// </summary>
    public sealed class NetcodeAuthorityClient : IGameAuthority, IDisposable
    {
        public const int MaxLoggedReplies = 256;

        public readonly struct ReplyRecord
        {
            public readonly int RequestId;
            public readonly string Command;
            public readonly AuthorityResult Result;

            public ReplyRecord(int requestId, string command, AuthorityResult result)
            {
                RequestId = requestId;
                Command = command;
                Result = result;
            }

            public override string ToString()
            {
                return $"#{RequestId} {Command} -> {Result}";
            }
        }

        private readonly NetworkManager networkManager;
        private readonly Dictionary<int, string> pendingCommands = new Dictionary<int, string>();
        private readonly List<ReplyRecord> replies = new List<ReplyRecord>(MaxLoggedReplies);
        private int nextRequestId;
        private bool registered;

        /// <summary>Raised when the server's AuthorityReply for a submitted command arrives.</summary>
        public event Action<ReplyRecord> ReplyReceived;

        public IReadOnlyList<ReplyRecord> LastReplies => replies;
        public int SentCommands { get; private set; }
        public int ReceivedReplies { get; private set; }

        public NetcodeAuthorityClient(NetworkManager networkManager)
        {
            this.networkManager = networkManager ?? throw new ArgumentNullException(nameof(networkManager));
        }

        /// <summary>Registers the reply handler. Call after StartClient so CustomMessagingManager exists.</summary>
        public bool Register()
        {
            if (registered) return true;
            if (networkManager.CustomMessagingManager == null)
            {
                Debug.LogError("[NetcodeAuthorityClient] CustomMessagingManager unavailable; reply handler not registered.");
                return false;
            }
            networkManager.CustomMessagingManager.RegisterNamedMessageHandler(NetcodeAuthorityServer.ReplyMessage, HandleReply);
            registered = true;
            return true;
        }

        private AuthorityResult Submit(string command, string payload)
        {
            if (!networkManager.IsConnectedClient || networkManager.CustomMessagingManager == null)
            {
                return AuthorityResult.Fail(AuthorityVerdict.Rejected, "not connected to a server");
            }

            int requestId = ++nextRequestId;
            pendingCommands[requestId] = command;
            if (pendingCommands.Count > MaxLoggedReplies * 2) pendingCommands.Clear();

            using (FastBufferWriter writer = AuthorityCodec.WriteCommand(requestId, command, payload))
            {
                try
                {
                    networkManager.CustomMessagingManager.SendNamedMessage(NetcodeAuthorityServer.CommandMessage, NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
                }
                catch (Exception e)
                {
                    pendingCommands.Remove(requestId);
                    Debug.LogWarning("[NetcodeAuthorityClient] send failed for " + command + ": " + e.Message);
                    return AuthorityResult.Fail(AuthorityVerdict.Rejected, "transport send failed: " + e.Message);
                }
            }

            SentCommands++;
            // Accepted for server evaluation; the authoritative verdict is delivered to ReplyReceived.
            return AuthorityResult.Success;
        }

        private void HandleReply(ulong senderClientId, FastBufferReader reader)
        {
            if (!AuthorityCodec.TryReadReply(ref reader, out int requestId, out AuthorityResult result)) return;
            ReceivedReplies++;

            string command;
            pendingCommands.TryGetValue(requestId, out command);
            pendingCommands.Remove(requestId);
            if (string.IsNullOrEmpty(command)) command = "?";

            ReplyRecord record = new ReplyRecord(requestId, command, result);
            if (replies.Count >= MaxLoggedReplies) replies.RemoveAt(0);
            replies.Add(record);

            Debug.Log("[NetcodeAuthorityClient] " + record);
            Action<ReplyRecord> handler = ReplyReceived;
            if (handler != null) handler(record);
        }

        public void Dispose()
        {
            if (!registered) return;
            registered = false;
            try
            {
                if (networkManager != null && networkManager.CustomMessagingManager != null)
                {
                    networkManager.CustomMessagingManager.UnregisterNamedMessageHandler(NetcodeAuthorityServer.ReplyMessage);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[NetcodeAuthorityClient] unregister failed: " + e.Message);
            }
        }

        // ------------------------------------------------------------------ IGameAuthority

        public AuthorityResult SubmitCode(int playerId, string stationId, string code)
        {
            return Submit(AuthorityCommandNames.SubmitCode, AuthorityCodec.Serialize(new SubmitCodeRequest { playerId = playerId, stationId = stationId, code = code }));
        }

        public AuthorityResult SubmitWire(int playerId, string stationId, bool matched)
        {
            return Submit(AuthorityCommandNames.SubmitWire, AuthorityCodec.Serialize(new SubmitWireRequest { playerId = playerId, stationId = stationId, matched = matched }));
        }

        public AuthorityResult SubmitWire(int playerId, string stationId, int[] slotToWireIndex)
        {
            return Submit(AuthorityCommandNames.SubmitWireMapping, AuthorityCodec.Serialize(new SubmitWireMappingRequest { playerId = playerId, stationId = stationId, slotToWireIndex = slotToWireIndex }));
        }

        public AuthorityResult CompleteHold(int playerId, string stationId)
        {
            return Submit(AuthorityCommandNames.CompleteHold, AuthorityCodec.Serialize(new CompleteHoldRequest { playerId = playerId, stationId = stationId }));
        }

        public AuthorityResult PickFruit(int playerId, int treeIndex)
        {
            return Submit(AuthorityCommandNames.PickFruit, AuthorityCodec.Serialize(new PickFruitRequest { playerId = playerId, treeIndex = treeIndex }));
        }

        public AuthorityResult RefuelGenerator(int playerId, string stationId)
        {
            return Submit(AuthorityCommandNames.RefuelGenerator, AuthorityCodec.Serialize(new RefuelGeneratorRequest { playerId = playerId, stationId = stationId }));
        }

        public AuthorityResult CompleteFirstTask(int playerId, string stationId)
        {
            return Submit(AuthorityCommandNames.CompleteFirstTask, AuthorityCodec.Serialize(new CompleteFirstTaskRequest { playerId = playerId, stationId = stationId }));
        }

        public AuthorityResult Contaminate(int playerId, string stationId)
        {
            return Submit(AuthorityCommandNames.Contaminate, AuthorityCodec.Serialize(new ContaminateRequest { playerId = playerId, stationId = stationId }));
        }

        public AuthorityResult ApplyInfection(int actorPlayerId, int targetPlayerId, float riskAmount)
        {
            return Submit(AuthorityCommandNames.ApplyInfection, AuthorityCodec.Serialize(new ApplyInfectionRequest { actorPlayerId = actorPlayerId, targetPlayerId = targetPlayerId, riskAmount = riskAmount }));
        }

        public AuthorityResult VentEnter(int playerId, string ventId)
        {
            return Submit(AuthorityCommandNames.VentEnter, AuthorityCodec.Serialize(new VentEnterRequest { playerId = playerId, ventId = ventId }));
        }

        public AuthorityResult VentTravelRequest(int playerId, string fromNode, string toNode)
        {
            return Submit(AuthorityCommandNames.VentTravelRequest, AuthorityCodec.Serialize(new VentTravelRequest { playerId = playerId, fromNode = fromNode, toNode = toNode }));
        }

        public AuthorityResult VentExit(int playerId)
        {
            return Submit(AuthorityCommandNames.VentExit, AuthorityCodec.Serialize(new VentExitRequest { playerId = playerId }));
        }

        public AuthorityResult PickupItem(int playerId, string pickupId)
        {
            return Submit(AuthorityCommandNames.PickupItem, AuthorityCodec.Serialize(new PickupItemRequest { playerId = playerId, pickupId = pickupId }));
        }

        public AuthorityResult SetRole(int playerId, PlayerRole role)
        {
            return Submit(AuthorityCommandNames.SetRole, AuthorityCodec.Serialize(new SetRoleRequest { playerId = playerId, role = role }));
        }

        public AuthorityResult AdvancePhase()
        {
            return Submit(AuthorityCommandNames.AdvancePhase, AuthorityCodec.Serialize(new AdvancePhaseRequest()));
        }

        public AuthorityResult RequestRestart(int playerId)
        {
            return Submit(AuthorityCommandNames.RequestRestart, AuthorityCodec.Serialize(new RequestRestartRequest { playerId = playerId }));
        }

        public AuthorityResult DealRole()
        {
            return Submit(AuthorityCommandNames.DealRole, AuthorityCodec.Serialize(new DealRoleRequest()));
        }

        public AuthorityResult CallEmergencyMeeting(int playerId)
        {
            return Submit(AuthorityCommandNames.CallEmergencyMeeting, AuthorityCodec.Serialize(new CallEmergencyMeetingRequest { playerId = playerId }));
        }

        public AuthorityResult ReportVote(int voterId, int targetId)
        {
            return Submit(AuthorityCommandNames.ReportVote, AuthorityCodec.Serialize(new ReportVoteRequest { voterId = voterId, targetId = targetId }));
        }

        public AuthorityResult ResolveVotes()
        {
            return Submit(AuthorityCommandNames.ResolveVotes, AuthorityCodec.Serialize(new ResolveVotesRequest()));
        }

        public AuthorityResult ConcludeMeeting()
        {
            return Submit(AuthorityCommandNames.ConcludeMeeting, AuthorityCodec.Serialize(new ConcludeMeetingRequest()));
        }
    }
}
