using System;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Infected.Networking
{
    /// <summary>Wire names for the state-replication channel (separate from the authority command channel).</summary>
    public static class NetStateMessages
    {
        public const string Roster = "infected.roster";
        public const string Hello = "infected.roster.hello";
        public const string MoveUp = "infected.state.move.up";
        public const string MoveDown = "infected.state.move.down";
        public const string CoreUp = "infected.state.core.up";
        public const string CoreDown = "infected.state.core.down";
        public const string Phase = "infected.state.phase";
        public const string LobbyState = "infected.lobby.state";
        public const string LobbyAction = "infected.lobby.action";
        public const string SceneLoad = "infected.scene.load";
    }

    [Serializable]
    public class RosterEntryDto
    {
        public long clientId;
        public int playerId;
        public string displayName;
        public bool isHost;
        public bool connected;
        public bool preferLocalInfected;
    }

    [Serializable]
    public class RosterMessageDto
    {
        public RosterEntryDto[] entries;
    }

    [Serializable]
    public class TransformStateDto
    {
        public long clientId;
        public int playerId;
        public float x;
        public float y;
        public float z;
        public float yaw;
        public float pitch;
        public bool crouching;
        public bool sprinting;
        public int heldIndex;
    }

    [Serializable]
    public class TransformBatchDto
    {
        public TransformStateDto[] players;
    }

    [Serializable]
    public class CoreStateDto
    {
        public long clientId;
        public int playerId;
        public int role;
        public float infectionRisk;
        public float weakness;
        public int tasksCompleted;
        public int tasksRequired;
        public string[] completedStations;
    }

    [Serializable]
    public class CoreBatchDto
    {
        public CoreStateDto[] players;
    }

    [Serializable]
    public class PhaseStateDto
    {
        public int day;
        public int phase;
        public float remaining;
        public bool cycleFinished;
    }

    [Serializable]
    public class LobbyStateDto
    {
        public bool preferLocalInfected;
        public bool countdownActive;
        public float countdownRemaining;
        public bool deploying;
        public int joinedCount;
        public int totalCount;
    }

    [Serializable]
    public class HelloDto
    {
        public string displayName;
        public bool preferLocalInfected;
    }

    [Serializable]
    public class LobbyActionDto
    {
        public string action;
        public bool value;
    }

    [Serializable]
    public class SceneLoadDto
    {
        public string scene;
    }

    /// <summary>Single-string JSON frames over NGO named messages. Fail-closed parsing, bounded buffer.</summary>
    public static class NetMessageCodec
    {
        public const int MaxMessageBytes = 16384;

        public static FastBufferWriter WriteJson(string json)
        {
            FastBufferWriter writer = new FastBufferWriter(MaxMessageBytes, Allocator.Temp);
            writer.WriteValueSafe(json ?? string.Empty);
            return writer;
        }

        public static bool TryReadJson(ref FastBufferReader reader, out string json)
        {
            json = null;
            try
            {
                reader.ReadValueSafe(out json);
                return !string.IsNullOrEmpty(json);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[NetMessageCodec] dropped malformed frame: " + e.Message);
                return false;
            }
        }

        public static void Send(NetworkManager networkManager, string message, ulong clientId, string json, NetworkDelivery delivery = NetworkDelivery.ReliableSequenced)
        {
            if (networkManager == null || networkManager.CustomMessagingManager == null || !networkManager.IsListening) return;
            using (FastBufferWriter writer = WriteJson(json))
            {
                try
                {
                    networkManager.CustomMessagingManager.SendNamedMessage(message, clientId, writer, delivery);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[NetMessageCodec] send '" + message + "' failed: " + e.Message);
                }
            }
        }

        public static void Broadcast(NetworkManager networkManager, string message, string json, NetworkDelivery delivery = NetworkDelivery.ReliableSequenced)
        {
            if (networkManager == null || networkManager.CustomMessagingManager == null || !networkManager.IsListening) return;
            System.Collections.Generic.IReadOnlyList<ulong> clients = networkManager.ConnectedClientsIds;
            for (int i = 0; i < clients.Count; i++)
            {
                ulong clientId = clients[i];
                if (clientId == NetworkManager.ServerClientId) continue;
                Send(networkManager, message, clientId, json, delivery);
            }
        }
    }
}
