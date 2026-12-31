using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Infected.Networking
{
    /// <summary>
    /// Server/host-side listener for authority commands sent over Netcode for GameObjects named messages.
    /// Client proxies send <see cref="CommandMessage"/>; this class executes each command against the
    /// server authority (LocalGameAuthority, optionally wrapped in NetworkTransportStub for logging) and
    /// sends the <see cref="AuthorityReply"/> back to the originating client via <see cref="ReplyMessage"/>.
    ///
    /// Named messages are used instead of a spawned NetworkObject/ServerRpc so the transport works with
    /// runtime-composed NetworkManager setups and needs no prefab or scene reference. Dropping a malformed
    /// frame fails closed; it never throws into NGO's message pump.
    /// </summary>
    public sealed class NetcodeAuthorityServer : IDisposable
    {
        public const string CommandMessage = "infected.authority.cmd";
        public const string ReplyMessage = "infected.authority.reply";

        private readonly NetworkManager networkManager;
        private readonly IGameAuthority authority;
        private bool registered;

        public int HandledCommands { get; private set; }
        public int RejectedFrames { get; private set; }
        public IGameAuthority Authority => authority;

        public NetcodeAuthorityServer(NetworkManager networkManager, IGameAuthority authority)
        {
            this.networkManager = networkManager;
            this.authority = authority ?? throw new ArgumentNullException(nameof(authority));
        }

        /// <summary>Registers the command handler. Call after StartHost/StartServer so CustomMessagingManager exists.</summary>
        public bool Register()
        {
            if (registered) return true;
            if (networkManager == null || networkManager.CustomMessagingManager == null)
            {
                Debug.LogError("[NetcodeAuthorityServer] NetworkManager/CustomMessagingManager unavailable; command handler not registered.");
                return false;
            }
            networkManager.CustomMessagingManager.RegisterNamedMessageHandler(CommandMessage, HandleCommand);
            registered = true;
            Debug.Log("[NetcodeAuthorityServer] Listening for authority commands on '" + CommandMessage + "'.");
            return true;
        }

        private void HandleCommand(ulong senderClientId, FastBufferReader reader)
        {
            if (!AuthorityCodec.TryReadCommand(ref reader, out int requestId, out string command, out string payload))
            {
                RejectedFrames++;
                return;
            }

            AuthorityResult result = AuthorityCodec.Execute(authority, command, payload);
            HandledCommands++;
            Debug.Log($"[NetcodeAuthorityServer] client {senderClientId} #{requestId} {command} -> {result}");

            if (networkManager == null || networkManager.CustomMessagingManager == null || !networkManager.IsListening) return;

            using (FastBufferWriter reply = AuthorityCodec.WriteReply(requestId, result))
            {
                try
                {
                    networkManager.CustomMessagingManager.SendNamedMessage(ReplyMessage, senderClientId, reply, NetworkDelivery.ReliableSequenced);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[NetcodeAuthorityServer] failed to send reply to client " + senderClientId + ": " + e.Message);
                }
            }
        }

        public void Dispose()
        {
            if (!registered) return;
            registered = false;
            try
            {
                if (networkManager != null && networkManager.CustomMessagingManager != null)
                {
                    networkManager.CustomMessagingManager.UnregisterNamedMessageHandler(CommandMessage);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[NetcodeAuthorityServer] unregister failed: " + e.Message);
            }
        }
    }
}
