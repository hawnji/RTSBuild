using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace RTS.Sim
{
    public enum NetEventType { Connected, Data, Disconnected }

    public struct NetEvent
    {
        public NetEventType Type;
        public int Peer;
        public byte[] Data;
        public string Reason;
    }

    /// <summary>
    /// Carries whole messages, in order and without loss, between the host and everyone who joined. The host numbers the
    /// others from 1. Everyone else only knows the host, as peer 0. All calls come from the game's main thread.
    /// </summary>
    public interface INetLink
    {
        bool IsHost { get; }
        /// <summary>What a friend types to join (a code, or an address). Null until it is known.</summary>
        string JoinCode { get; }
        /// <summary>Set once the link could not be opened or has broken down for good.</summary>
        string Error { get; }
        void Update();
        bool TryRead(out NetEvent e);
        void Send(int peer, byte[] data);
        /// <summary>Lets everything already sent to this peer go out, then closes the connection.</summary>
        void Disconnect(int peer);
        void Close();
    }

    /// <summary>Direct connection between PCs on one network, without any outside service.</summary>
    public class TcpNetLink : INetLink
    {
        public const int DefaultPort = 47615;
        const int MaxMessage = 1 << 20, MaxPeers = 8;

        class Peer
        {
            public int Id;
            public Socket Socket;
            public byte[] In = new byte[4096]; public int InCount;
            public readonly Queue<byte[]> Out = new Queue<byte[]>(); public int OutSent;
            public bool Closing;
            public DateTime CloseBy;
        }

        readonly Queue<NetEvent> _events = new Queue<NetEvent>();
        readonly List<Peer> _peers = new List<Peer>();
        TcpListener _listener;
        Socket _connecting; IAsyncResult _connect; DateTime _connectBy;
        int _nextId = 1;

        public bool IsHost { get; }
        public string JoinCode { get; private set; }
        public string Error { get; private set; }

        TcpNetLink(bool host) { IsHost = host; }

        public static TcpNetLink Host(int port = DefaultPort)
        {
            var l = new TcpNetLink(true);
            try
            {
                l._listener = new TcpListener(IPAddress.Any, port);
                l._listener.Start();
                int actual = ((IPEndPoint)l._listener.LocalEndpoint).Port;
                l.JoinCode = LocalAddress() + (actual == DefaultPort ? "" : ":" + actual);
            }
            catch (SocketException ex) { l.Error = "Could not open a game on this network: " + ex.Message; }
            return l;
        }

        public static TcpNetLink Join(string address)
        {
            var l = new TcpNetLink(false);
            try
            {
                string host = (address ?? "").Trim(); int port = DefaultPort;
                int colon = host.LastIndexOf(':');
                if (colon > 0 && int.TryParse(host.Substring(colon + 1), out int p)) { port = p; host = host.Substring(0, colon); }
                if (port < 1 || port > 65535 || !IPAddress.TryParse(host, out var ip)) { l.Error = "Type the address shown on the host's screen, such as 192.168.1.20."; return l; }
                l._connecting = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                l._connect = l._connecting.BeginConnect(new IPEndPoint(ip, port), null, null);
                l._connectBy = DateTime.UtcNow.AddSeconds(10);
            }
            catch (SocketException ex) { l.Error = "Could not reach that address: " + ex.Message; }
            return l;
        }

        static string LocalAddress()
        {
            try
            {
                // Choosing a route sends nothing: it only tells which of this PC's addresses the network uses.
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Connect("192.168.255.255", 9);
                    return ((IPEndPoint)s.LocalEndPoint).Address.ToString();
                }
            }
            catch (SocketException) { return "127.0.0.1"; }
        }

        Peer Add(Socket s, int id)
        {
            s.Blocking = false; s.NoDelay = true;
            var p = new Peer { Id = id, Socket = s };
            _peers.Add(p);
            _events.Enqueue(new NetEvent { Type = NetEventType.Connected, Peer = id });
            return p;
        }

        public void Update()
        {
            if (_connecting != null)
            {
                if (_connect.IsCompleted)
                {
                    var s = _connecting; _connecting = null;
                    try { s.EndConnect(_connect); Add(s, 0); }
                    catch (SocketException ex) { s.Close(); Error = "Could not reach the host: " + ex.Message; }
                }
                else if (DateTime.UtcNow > _connectBy) { _connecting.Close(); _connecting = null; Error = "The host did not answer."; }
            }
            while (_listener != null && _listener.Pending())
            {
                var s = _listener.AcceptSocket();
                if (_peers.Count >= MaxPeers) s.Close(); else Add(s, _nextId++);
            }
            for (int i = _peers.Count - 1; i >= 0; i--)
            {
                var p = _peers[i];
                string gone = null;
                try { gone = Receive(p); if (gone == null) Flush(p); }
                catch (SocketException ex) { gone = ex.Message; }
                catch (ObjectDisposedException) { gone = "closed"; }
                if (gone == null && p.Closing && (p.Out.Count == 0 || DateTime.UtcNow > p.CloseBy)) gone = "closed";
                if (gone != null) Remove(p, gone);
            }
        }

        void Remove(Peer p, string reason)
        {
            _peers.Remove(p);
            p.Socket.Close();
            _events.Enqueue(new NetEvent { Type = NetEventType.Disconnected, Peer = p.Id, Reason = reason });
        }

        string Receive(Peer p)
        {
            while (true)
            {
                if (p.InCount == p.In.Length) Array.Resize(ref p.In, p.In.Length * 2);
                int n = p.Socket.Receive(p.In, p.InCount, p.In.Length - p.InCount, SocketFlags.None, out var err);
                if (err == SocketError.WouldBlock) return null;
                if (err != SocketError.Success) return err.ToString();
                if (n == 0) return "connection closed";
                p.InCount += n;
                int at = 0;
                while (p.InCount - at >= 4)
                {
                    int len = BitConverter.ToInt32(p.In, at);
                    if (len < 0 || len > MaxMessage) return "bad data";
                    if (p.InCount - at - 4 < len) break;
                    var data = new byte[len];
                    Buffer.BlockCopy(p.In, at + 4, data, 0, len);
                    at += 4 + len;
                    if (!p.Closing) _events.Enqueue(new NetEvent { Type = NetEventType.Data, Peer = p.Id, Data = data });
                }
                if (at > 0) { Buffer.BlockCopy(p.In, at, p.In, 0, p.InCount - at); p.InCount -= at; }
            }
        }

        static void Flush(Peer p)
        {
            while (p.Out.Count > 0)
            {
                var d = p.Out.Peek();
                int n = p.Socket.Send(d, p.OutSent, d.Length - p.OutSent, SocketFlags.None, out var err);
                if (err == SocketError.WouldBlock) return;
                if (err != SocketError.Success) throw new SocketException((int)err);
                p.OutSent += n;
                if (p.OutSent < d.Length) return;
                p.Out.Dequeue(); p.OutSent = 0;
            }
        }

        public bool TryRead(out NetEvent e)
        {
            if (_events.Count > 0) { e = _events.Dequeue(); return true; }
            e = default(NetEvent);
            return false;
        }

        public void Send(int peer, byte[] data)
        {
            var p = _peers.Find(x => x.Id == peer);
            if (p == null || p.Closing) return;
            var frame = new byte[data.Length + 4];
            Buffer.BlockCopy(BitConverter.GetBytes(data.Length), 0, frame, 0, 4);
            Buffer.BlockCopy(data, 0, frame, 4, data.Length);
            p.Out.Enqueue(frame);
        }

        public void Disconnect(int peer)
        {
            var p = _peers.Find(x => x.Id == peer);
            if (p != null && !p.Closing) { p.Closing = true; p.CloseBy = DateTime.UtcNow.AddSeconds(2); }
        }

        public void Close()
        {
            foreach (var p in _peers)
            {
                try { Flush(p); } catch (SocketException) { }       // the goodbye, if there is still a line to say it on
                p.Socket.Close();
            }
            _peers.Clear();
            _listener?.Stop(); _listener = null;
            _connecting?.Close(); _connecting = null;
        }
    }
}
