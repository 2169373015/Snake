using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace SnakeApp
{
    // 报文分帧：ASCII 十进制长度 + '\n' + UTF-8 正文
    // 这样不用操心 TCP 粘包，一条报文一次读取即可
    class NetConn
    {
        readonly TcpClient tcp;
        readonly NetworkStream ns;
        readonly object sendLock = new object();
        readonly byte[] headBuf = new byte[16];

        public NetConn(TcpClient t)
        {
            tcp = t;
            tcp.NoDelay = true;
            ns = t.GetStream();
        }

        public void Send(string payload)
        {
            byte[] body = Encoding.UTF8.GetBytes(payload);
            byte[] head = Encoding.ASCII.GetBytes(body.Length.ToString() + "\n");
            lock (sendLock)
            {
                ns.Write(head, 0, head.Length);
                ns.Write(body, 0, body.Length);
                ns.Flush();
            }
        }

        // 阻塞读取一条报文，连接断开返回 null
        public string Receive()
        {
            int n = 0;
            while (true)
            {
                int b = ns.ReadByte();
                if (b < 0) return null;
                if (b == '\n') break;
                if (n >= headBuf.Length) return null;
                headBuf[n++] = (byte)b;
            }
            if (n == 0) return null;
            int len = 0;
            if (!int.TryParse(Encoding.ASCII.GetString(headBuf, 0, n), out len)) return null;
            if (len <= 0 || len > 4 * 1024 * 1024) return null;

            byte[] buf = new byte[len];
            int got = 0;
            while (got < len)
            {
                int r = ns.Read(buf, got, len - got);
                if (r <= 0) return null;
                got += r;
            }
            return Encoding.UTF8.GetString(buf);
        }

        public void Close()
        {
            try { tcp.Close(); } catch { }
        }
    }

    class NetPeer
    {
        public int Id;
        public NetConn Conn;
        public string Name = "";
        public bool Closed;
        public readonly Queue<string> Inbox = new Queue<string>();
        public readonly object Sync = new object();
    }

    class NetHost
    {
        readonly TcpListener listener;
        readonly List<NetPeer> peers = new List<NetPeer>();
        readonly object gate = new object();
        int nextId = 100;

        public int Port;

        public NetHost(int port)
        {
            Port = port;
            listener = new TcpListener(IPAddress.Any, port);
        }

        public void Start()
        {
            listener.Start();
            Thread t = new Thread(AcceptLoop);
            t.IsBackground = true;
            t.Start();
        }

        void AcceptLoop()
        {
            while (true)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch { return; }

                NetPeer p = new NetPeer();
                lock (gate)
                {
                    p.Id = nextId++;
                    peers.Add(p);
                }
                try { p.Conn = new NetConn(c); }
                catch { continue; }

                Thread th = new Thread(delegate() { PeerLoop(p); });
                th.IsBackground = true;
                th.Start();
            }
        }

        void PeerLoop(NetPeer p)
        {
            try
            {
                p.Conn.Send("OK|" + p.Id + "\n");
                while (true)
                {
                    string s = p.Conn.Receive();
                    if (s == null) break;
                    lock (p.Sync) p.Inbox.Enqueue(s);
                }
            }
            catch { }
            p.Closed = true;
        }

        public NetPeer[] Peers()
        {
            lock (gate) return peers.ToArray();
        }

        public void Broadcast(string payload)
        {
            NetPeer[] arr = Peers();
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i].Closed) continue;
                try { arr[i].Conn.Send(payload); }
                catch { arr[i].Closed = true; }
            }
        }

        public void Stop()
        {
            try { listener.Stop(); } catch { }
            NetPeer[] arr = Peers();
            for (int i = 0; i < arr.Length; i++)
            {
                try { arr[i].Conn.Close(); } catch { }
            }
        }
    }

    class NetClient
    {
        NetConn conn;
        readonly Queue<string> inbox = new Queue<string>();
        readonly object gate = new object();

        public int MyId;
        public bool Connected;
        public string LastError = "";

        public bool Connect(string host, int port)
        {
            try
            {
                TcpClient t = new TcpClient();
                t.NoDelay = true;
                IAsyncResult ar = t.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(3000))
                {
                    LastError = "连接超时（检查 IP、端口、防火墙）";
                    try { t.Close(); } catch { }
                    return false;
                }
                t.EndConnect(ar);
                conn = new NetConn(t);
                Connected = true;

                Thread th = new Thread(RecvLoop);
                th.IsBackground = true;
                th.Start();
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        void RecvLoop()
        {
            try
            {
                while (true)
                {
                    string s = conn.Receive();
                    if (s == null) break;
                    lock (gate) inbox.Enqueue(s);
                }
            }
            catch { }
            Connected = false;
        }

        public void Send(string s)
        {
            if (conn == null) return;
            try { conn.Send(s); }
            catch { Connected = false; }
        }

        public List<string> Drain()
        {
            lock (gate)
            {
                List<string> list = new List<string>(inbox);
                inbox.Clear();
                return list;
            }
        }

        public void Stop()
        {
            Connected = false;
            try { if (conn != null) conn.Close(); } catch { }
        }
    }
}