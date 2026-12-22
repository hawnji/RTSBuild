using System;
using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
#if RTS_ONLINE
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Relay;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
#endif

namespace RTS.Client
{
    /// <summary>
    /// Connects PCs over the internet through Unity's Relay service, so nobody has to open ports on a router. The game sends
    /// only orders, so it talks to Unity Transport directly instead of using an object-syncing netcode package. Needs the
    /// packages com.unity.services.multiplayer and com.unity.services.authentication (they turn on RTS_ONLINE) and a project
    /// that is linked to Unity Cloud.
    /// </summary>
    public class OnlineLink : INetLink
    {
        public const int MaxGuests = 3;

        readonly Queue<NetEvent> _events = new Queue<NetEvent>();
        public bool IsHost { get; }
        public string JoinCode { get; private set; }
        public string Error { get; private set; }

        OnlineLink(bool host) { IsHost = host; }

        public bool TryRead(out NetEvent e)
        {
            if (_events.Count > 0) { e = _events.Dequeue(); return true; }
            e = default(NetEvent);
            return false;
        }

#if !RTS_ONLINE
        public static OnlineLink Host() => new OnlineLink(true) { Error = Missing };
        public static OnlineLink Join(string code) => new OnlineLink(false) { Error = Missing };
        const string Missing = "This build was made without the online service.";
        public void Update() { }
        public void Send(int peer, byte[] data) { }
        public void Disconnect(int peer) { }
        public void Close() { }
#else
        const int ChunkSize = 1000;         // fits one network packet, with room for the headers

        class Peer
        {
            public int Id;
            public NetworkConnection Connection;
            public readonly Queue<byte[]> Out = new Queue<byte[]>(); public int OutSent;
            public readonly List<byte> In = new List<byte>();
            public bool Closing;
            public float CloseBy;
        }

        readonly List<Peer> _peers = new List<Peer>();
        NetworkDriver _driver;
        NetworkPipeline _pipe;
        bool _open, _closed;
        int _nextId = 1;

        public static OnlineLink Host() { var l = new OnlineLink(true); l.Open(null); return l; }
        public static OnlineLink Join(string code) { var l = new OnlineLink(false); l.Open(code); return l; }

        async void Open(string code)
        {
            try
            {
                if (string.IsNullOrEmpty(Application.cloudProjectId)) { Error = "Online play is not set up in this build: the project has to be linked to Unity Cloud first. \"Same network\" works without it."; return; }
                await SignIn();
                if (_closed) return;
                if (IsHost)
                {
                    var a = await RelayService.Instance.CreateAllocationAsync(MaxGuests);
                    if (_closed) return;
                    Start(a.ToRelayServerData("dtls"));
                    JoinCode = await RelayService.Instance.GetJoinCodeAsync(a.AllocationId);
                }
                else
                {
                    var a = await RelayService.Instance.JoinAllocationAsync(code);
                    if (_closed) return;
                    Start(a.ToRelayServerData("dtls"));
                }
            }
            catch (RelayServiceException ex) when (ex.Reason == RelayExceptionReason.JoinCodeNotFound || ex.Reason == RelayExceptionReason.InvalidRequest || ex.Reason == RelayExceptionReason.InvalidArgument)
            {
                Error = "No game with that code. Check it with the host.";
            }
            catch (Exception ex)
            {
                Debug.LogWarning("Online service: " + ex);
                Error = "The online service could not be reached: " + ex.Message;
            }
        }

        static async Task SignIn()
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                var options = new InitializationOptions();
                // Two copies of the game on one PC need two players: start one with -onlineProfile and a name.
                var args = Environment.GetCommandLineArgs(); int i = Array.IndexOf(args, "-onlineProfile");
                if (i >= 0 && i + 1 < args.Length) options.SetProfile(args[i + 1]);
                await UnityServices.InitializeAsync(options);
            }
            if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }

        void Start(RelayServerData relay)
        {
            var settings = new NetworkSettings();
            settings.WithNetworkConfigParameters(disconnectTimeoutMS: 30000);
            settings.WithRelayParameters(ref relay);
            _driver = NetworkDriver.Create(settings);
            _pipe = _driver.CreatePipeline(typeof(ReliableSequencedPipelineStage));
            _open = true;
            if (_driver.Bind(NetworkEndpoint.AnyIpv4) != 0) { Error = "Could not open a network connection."; return; }
            if (IsHost) { if (_driver.Listen() != 0) Error = "Could not open the game to others."; }
            else _peers.Add(new Peer { Id = 0, Connection = _driver.Connect(relay.Endpoint) });
        }

        public void Update()
        {
            if (!_open) return;
            _driver.ScheduleUpdate().Complete();
            if (IsHost)
            {
                NetworkConnection c;
                while ((c = _driver.Accept()) != default(NetworkConnection))
                {
                    var p = new Peer { Id = _nextId++, Connection = c };
                    _peers.Add(p);
                    _events.Enqueue(new NetEvent { Type = NetEventType.Connected, Peer = p.Id });
                }
                if (_driver.GetRelayConnectionStatus() == RelayConnectionStatus.AllocationInvalid) Error = "The connection to the online service was lost.";
            }
            for (int i = _peers.Count - 1; i >= 0; i--)
            {
                var p = _peers[i];
                NetworkEvent.Type t;
                bool gone = false;
                while (!gone && (t = _driver.PopEventForConnection(p.Connection, out var reader)) != NetworkEvent.Type.Empty)
                    switch (t)
                    {
                        case NetworkEvent.Type.Connect: _events.Enqueue(new NetEvent { Type = NetEventType.Connected, Peer = p.Id }); break;
                        case NetworkEvent.Type.Data: Receive(p, reader); break;
                        case NetworkEvent.Type.Disconnect: gone = true; break;
                    }
                if (!gone) Flush(p);
                if (!gone && p.Closing && (p.Out.Count == 0 || Time.unscaledTime > p.CloseBy) && Time.unscaledTime > p.CloseBy - 1.5f) { _driver.Disconnect(p.Connection); gone = true; }
                if (!gone) continue;
                _peers.RemoveAt(i);
                _events.Enqueue(new NetEvent { Type = NetEventType.Disconnected, Peer = p.Id, Reason = "closed" });
            }
            _driver.ScheduleFlushSend(default).Complete();
        }

        // A message travels as chunks of one packet each. The first byte of a chunk says whether more follow.
        void Receive(Peer p, DataStreamReader r)
        {
            if (p.Closing || r.Length < 1) return;
            bool more = r.ReadByte() != 0;
            var data = new NativeArray<byte>(r.Length - 1, Allocator.Temp);
            r.ReadBytes(data);
            p.In.AddRange(data.ToArray());
            data.Dispose();
            if (p.In.Count > 1 << 20) { p.Closing = true; p.CloseBy = 0; return; }
            if (more) return;
            _events.Enqueue(new NetEvent { Type = NetEventType.Data, Peer = p.Id, Data = p.In.ToArray() });
            p.In.Clear();
        }

        void Flush(Peer p)
        {
            if (_driver.GetConnectionState(p.Connection) != NetworkConnection.State.Connected) return;
            while (p.Out.Count > 0)
            {
                var d = p.Out.Peek();
                int n = Math.Min(ChunkSize, d.Length - p.OutSent);
                if (_driver.BeginSend(_pipe, p.Connection, out var w) != 0) return;
                w.WriteByte((byte)(p.OutSent + n < d.Length ? 1 : 0));
                var part = new NativeArray<byte>(n, Allocator.Temp);
                NativeArray<byte>.Copy(d, p.OutSent, part, 0, n);
                w.WriteBytes(part);
                part.Dispose();
                if (_driver.EndSend(w) < 0) return;     // too much on the way already: try again next frame
                p.OutSent += n;
                if (p.OutSent < d.Length) continue;
                p.Out.Dequeue(); p.OutSent = 0;
            }
        }

        public void Send(int peer, byte[] data)
        {
            var p = _peers.Find(x => x.Id == peer);
            if (p != null && !p.Closing) p.Out.Enqueue(data);
        }

        public void Disconnect(int peer)
        {
            var p = _peers.Find(x => x.Id == peer);
            if (p != null && !p.Closing) { p.Closing = true; p.CloseBy = Time.unscaledTime + 2f; }
        }

        public void Close()
        {
            _closed = true;
            if (!_open) return;
            _open = false;
            foreach (var p in _peers) { Flush(p); _driver.Disconnect(p.Connection); }
            _driver.ScheduleUpdate().Complete();        // sends the goodbye
            _driver.Dispose();
        }
#endif
    }
}
