using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace SnakeApp
{
    enum NetRole { Offline, Host, Client }

    // 联机模块：房主跑完整模拟并广播快照，客户端只上报方向、只负责渲染
    partial class SnakeForm
    {
        const int NetPort = 7777;
        const int NetSnapMs = 50;      // 房主 20Hz 广播
        const int HumanStepMs = 150;   // 真人蛇每格耗时

        NetRole netRole = NetRole.Offline;
        NetHost host;
        NetClient client;
        int mySnakeId = 1;
        double netAcc;
        string netInfo = "";
        readonly Dictionary<int, double> respawnAt = new Dictionary<int, double>();
        readonly Dictionary<int, string> peerNames = new Dictionary<int, string>();

        // ---------------- 日志 ----------------

        void NetLog(string s)
        {
            try
            {
                string dir = Path.Combine(Application.StartupPath, "data");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "net.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff ") + s + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }

        string LocalIpText()
        {
            try
            {
                System.Net.IPHostEntry he = System.Net.Dns.GetHostEntry(System.Net.Dns.GetHostName());
                for (int i = 0; i < he.AddressList.Length; i++)
                {
                    if (he.AddressList[i].AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                        return he.AddressList[i].ToString();
                }
            }
            catch { }
            return "127.0.0.1";
        }

        // ---------------- 开房 / 加入 ----------------

        public bool NetStartHost(int port)
        {
            if (netRole != NetRole.Offline) return false;
            try
            {
                host = new NetHost(port);
                host.Start();
                netRole = NetRole.Host;
                mySnakeId = 1;
                netInfo = "房间已开启 · 端口 " + port + " · 局域网 IP " + LocalIpText();
                NetLog("HOST start port=" + port + " ip=" + LocalIpText());
                return true;
            }
            catch (Exception ex)
            {
                NetLog("HOST fail " + ex.Message);
                netInfo = "开房失败：" + ex.Message;
                host = null;
                netRole = NetRole.Offline;
                return false;
            }
        }

        public bool NetStartClient(string ip, int port)
        {
            if (netRole != NetRole.Offline) return false;
            client = new NetClient();
            if (!client.Connect(ip, port))
            {
                netInfo = "连接失败：" + client.LastError;
                NetLog("CLIENT fail " + client.LastError);
                client = null;
                return false;
            }
            netRole = NetRole.Client;
            netInfo = "已连接房主 " + ip + ":" + port;
            NetLog("CLIENT connect " + ip + ":" + port);
            ResetGame(false);
            client.Send("HI|" + Environment.MachineName + "\n");
            return true;
        }

        void NetJoinDialog()
        {
            using (Form dlg = new Form())
            {
                dlg.Text = "加入房间";
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.ClientSize = new Size(360, 128);
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = Color.FromArgb(18, 24, 34);
                dlg.ForeColor = Color.White;

                Label l = new Label();
                l.Text = "房主 IP:端口（默认本机 127.0.0.1:7777）";
                l.SetBounds(16, 14, 330, 20);

                TextBox tb = new TextBox();
                tb.Text = "127.0.0.1:7777";
                tb.SetBounds(16, 40, 328, 26);

                Button ok = new Button();
                ok.Text = "连接";
                ok.SetBounds(176, 82, 78, 28);
                ok.DialogResult = DialogResult.OK;

                Button no = new Button();
                no.Text = "取消";
                no.SetBounds(264, 82, 78, 28);
                no.DialogResult = DialogResult.Cancel;

                dlg.Controls.Add(l);
                dlg.Controls.Add(tb);
                dlg.Controls.Add(ok);
                dlg.Controls.Add(no);
                dlg.AcceptButton = ok;
                dlg.CancelButton = no;

                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string s = tb.Text.Trim();
                string ip = s;
                int port = NetPort;
                int ci = s.LastIndexOf(':');
                if (ci > 0)
                {
                    ip = s.Substring(0, ci);
                    int tmp = 0;
                    if (int.TryParse(s.Substring(ci + 1), out tmp)) port = tmp;
                }
                if (ip.Length == 0) ip = "127.0.0.1";
                NetStartClient(ip, port);
            }
        }

        // ---------------- 输入 ----------------

        bool NetHandleKeyDown(KeyEventArgs e)
        {
            Keys k = e.KeyCode;

            // 未联机时，准备界面按 H 开房 / J 加入
            if (netRole == NetRole.Offline && state == GameState.Ready)
            {
                if (k == Keys.H)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    NetStartHost(NetPort);
                    return true;
                }
                if (k == Keys.J)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    NetJoinDialog();
                    return true;
                }
            }

            // 客户端：方向键只上报，不在本地跑逻辑
            if (netRole == NetRole.Client)
            {
                Point nd;
                if (k == Keys.Left || k == Keys.A) nd = new Point(-1, 0);
                else if (k == Keys.Right || k == Keys.D) nd = new Point(1, 0);
                else if (k == Keys.Up || k == Keys.W) nd = new Point(0, -1);
                else if (k == Keys.Down || k == Keys.S) nd = new Point(0, 1);
                else return false;

                e.Handled = true;
                e.SuppressKeyPress = true;
                if (client != null) client.Send("D|" + nd.X + "|" + nd.Y + "\n");
                return true;
            }

            return false;
        }

        // 只数 AI，不含真人
        int AiCount()
        {
            int n = 0;
            for (int i = 0; i < ais.Count; i++) if (!ais[i].IsHuman) n++;
            return n;
        }

        // 联机人数（含自己）
        int HumanCount()
        {
            int n = 1;
            for (int i = 0; i < ais.Count; i++) if (ais[i].IsHuman) n++;
            return n;
        }

        string NetPlayersText()
        {
            if (netRole == NetRole.Offline) return "";
            return "    联机 " + HumanCount() + " 人";
        }

        string NetOverlayText()
        {
            if (netRole == NetRole.Offline) return "按 H 创建房间（端口 " + NetPort + "）   ·   按 J 加入房间";
            if (netRole == NetRole.Host) return "房主模式 · " + netInfo + " · 空格开始，其他玩家可随时加入";
            return "客户端 · " + netInfo + " · 方向键控制，等房主开始";
        }

        // ---------------- 房主每帧 ----------------

        void NetHostFrame(double dt)
        {
            if (host == null) return;

            NetPeer[] peers = host.Peers();
            for (int i = 0; i < peers.Length; i++)
            {
                NetPeer p = peers[i];
                if (p.Closed) continue;

                string[] inbox;
                lock (p.Sync)
                {
                    inbox = p.Inbox.ToArray();
                    p.Inbox.Clear();
                }
                for (int k = 0; k < inbox.Length; k++) HandlePeerMessage(p, inbox[k]);
            }

            // 死亡 2 秒后自动重生
            if (respawnAt.Count > 0)
            {
                List<int> done = null;
                foreach (KeyValuePair<int, double> kv in respawnAt)
                {
                    if (clock.ElapsedMilliseconds >= kv.Value)
                    {
                        if (done == null) done = new List<int>();
                        done.Add(kv.Key);
                    }
                }
                if (done != null)
                {
                    for (int i = 0; i < done.Count; i++)
                    {
                        int id = done[i];
                        respawnAt.Remove(id);
                        string nm = "";
                        peerNames.TryGetValue(id, out nm);
                        RespawnHuman(id, nm);
                    }
                }
            }

            // 房主重开、玩家死亡重生：只要在线玩家没有蛇就补一条
            for (int i = 0; i < peers.Length; i++)
            {
                NetPeer p = peers[i];
                if (p.Closed) continue;
                if (FindSnake(p.Id) == null && !respawnAt.ContainsKey(p.Id))
                    RespawnHuman(p.Id, p.Name);
            }

            netAcc += dt;
            if (netAcc >= NetSnapMs)
            {
                netAcc = 0;
                host.Broadcast(BuildSnapshot());
            }
        }

        void HandlePeerMessage(NetPeer p, string msg)
        {
            string[] f = msg.Split('|');
            if (f.Length == 0) return;

            if (f[0] == "HI")
            {
                p.Name = f.Length > 1 ? f[1] : ("玩家" + p.Id);
                peerNames[p.Id] = p.Name;
                NetLog("JOIN " + p.Id + " " + p.Name);
                RespawnHuman(p.Id, p.Name);
            }
            else if (f[0] == "D" && f.Length >= 3)
            {
                int dx = 0, dy = 0;
                int.TryParse(f[1], out dx);
                int.TryParse(f[2], out dy);
                AiSnake a = FindSnake(p.Id);
                if (a != null) a.PendDir = new Point(dx, dy);
            }
            else if (f[0] == "R")
            {
                if (FindSnake(p.Id) == null)
                {
                    respawnAt.Remove(p.Id);
                    RespawnHuman(p.Id, p.Name);
                }
            }
        }

        AiSnake FindSnake(int id)
        {
            for (int i = 0; i < ais.Count; i++)
                if (ais[i].Id == id) return ais[i];
            return null;
        }

        // 在空位生成一条真人蛇
        void RespawnHuman(int id, string name)
        {
            if (FindSnake(id) != null) return;

            Point[] ds = { new Point(1, 0), new Point(-1, 0), new Point(0, 1), new Point(0, -1) };
            for (int attempt = 0; attempt < 300; attempt++)
            {
                int x = 5 + rnd.Next(Cols - 10);
                int y = 3 + rnd.Next(Rows - 6);
                Point head = new Point(x, y);
                Point d = ds[rnd.Next(4)];

                if (snake.Count > 0)
                {
                    int ddx = head.X - snake[0].X;
                    int ddy = head.Y - snake[0].Y;
                    if (ddx * ddx + ddy * ddy < 12 * 12) continue;
                }

                bool ok = true;
                for (int i = 0; i < 4; i++)
                {
                    int px = head.X - d.X * i;
                    int py = head.Y - d.Y * i;
                    if (!InWorld(px, py) || occ[py * Cols + px] != 0) { ok = false; break; }
                }
                if (!ok) continue;

                AiSnake a = new AiSnake();
                a.Id = id;
                a.IsHuman = true;
                a.Dir = d;
                a.PendDir = d;
                a.StepMs = HumanStepMs;
                a.Acc = 0;
                a.Col = AiColor(id);
                a.Name = string.IsNullOrEmpty(name) ? ("玩家" + id) : name;

                for (int i = 0; i < 4; i++)
                {
                    Point pt = new Point(head.X - d.X * i, head.Y - d.Y * i);
                    a.Body.Add(pt);
                    occ[IdxP(pt)] = a.Id;
                }
                a.PrevHead = a.Body[0];
                ais.Add(a);
                ripples.Add(new Ripple(CenterOf(head), Environment.TickCount, a.Col));
                NetLog("SPAWN " + id + " at " + head.X + "," + head.Y);
                return;
            }
            NetLog("SPAWN fail " + id);
        }

        // 真人蛇走一格（房主侧权威判定）
        bool StepHuman(AiSnake a)
        {
            if (a.Body.Count == 0) return false;

            Point nd = a.PendDir;
            if (nd.X == 0 && nd.Y == 0) nd = a.Dir;
            if (nd.X == -a.Dir.X && nd.Y == -a.Dir.Y) nd = a.Dir;   // 不许直接掉头

            Point nh = new Point(a.Body[0].X + nd.X, a.Body[0].Y + nd.Y);
            if (!InWorld(nh.X, nh.Y))
            {
                KillHuman(a);
                return true;
            }

            bool grow = FoodAt(nh);
            int o = occ[IdxP(nh)];
            if (o != 0)
            {
                bool pass = false;
                if (o == a.Id && a.Body.Count > 1 && !grow)
                {
                    Point tail = a.Body[a.Body.Count - 1];
                    if (nh == tail) pass = true;   // 尾巴会让位
                }
                if (!pass)
                {
                    KillHuman(a);
                    return true;
                }
            }

            a.PrevHead = a.Body[0];
            if (!grow && a.Body.Count > 1)
            {
                Point tail = a.Body[a.Body.Count - 1];
                occ[IdxP(tail)] = 0;
                a.Body.RemoveAt(a.Body.Count - 1);
            }
            a.Body.Insert(0, nh);
            occ[IdxP(nh)] = a.Id;
            a.Dir = nd;
            a.PendDir = new Point(0, 0);

            if (grow)
            {
                RemoveFood(nh);
                ripples.Add(new Ripple(CenterOf(nh), Environment.TickCount, a.Col));
            }
            return true;
        }

        void KillHuman(AiSnake a)
        {
            for (int i = 0; i < a.Body.Count; i++)
            {
                int o = occ[IdxP(a.Body[i])];
                if (o == a.Id) occ[IdxP(a.Body[i])] = 0;
            }
            ripples.Add(new Ripple(CenterOf(a.Body[0]), Environment.TickCount, Color.FromArgb(255, 90, 90)));
            int id = a.Id;
            ais.Remove(a);
            respawnAt[id] = clock.ElapsedMilliseconds + 2000;
            NetLog("DEATH " + id);
        }

        // ---------------- 快照 ----------------

        string BuildSnapshot()
        {
            StringBuilder sb = new StringBuilder(4096);
            sb.Append("SNAP|").Append((int)state).Append('|').Append(score).Append('|')
              .Append(level).Append('|').Append((int)stepMs).Append('\n');

            AppendSnakeLine(sb, 1, true, Color.FromArgb(125, 248, 158), snake, dir);

            for (int i = 0; i < ais.Count; i++)
            {
                AiSnake a = ais[i];
                if (a.Body.Count == 0) continue;
                AppendSnakeLine(sb, a.Id, a.IsHuman, a.Col, a.Body, a.Dir);
            }

            sb.Append('F').Append('|').Append(foods.Count);
            for (int i = 0; i < foods.Count; i++)
                sb.Append('|').Append(foods[i].X).Append('|').Append(foods[i].Y);
            sb.Append('\n');
            sb.Append("END\n");
            return sb.ToString();
        }

        void AppendSnakeLine(StringBuilder sb, int id, bool human, Color c, List<Point> body, Point d)
        {
            sb.Append('P').Append('|').Append(id).Append('|').Append(human ? 1 : 0).Append('|')
              .Append(c.ToArgb()).Append('|').Append(d.X).Append('|').Append(d.Y).Append('|').Append(body.Count);
            for (int i = 0; i < body.Count; i++)
                sb.Append('|').Append(body[i].X).Append('|').Append(body[i].Y);
            sb.Append('\n');
        }

        // ---------------- 客户端每帧 ----------------

        void NetClientFrame(double dt)
        {
            if (client == null) return;

            List<string> frames = client.Drain();
            for (int i = 0; i < frames.Count; i++) ApplyFrame(frames[i]);

            if (!client.Connected && netRole == NetRole.Client)
                netInfo = "与房主断开连接（Esc 退出）";

            // 快照到位后靠本地时间把插值补齐
            acc += dt;
            if (acc > stepMs) acc = stepMs;
            for (int i = 0; i < ais.Count; i++)
            {
                ais[i].Acc += dt;
                if (ais[i].Acc > ais[i].StepMs) ais[i].Acc = ais[i].StepMs;
            }

            double tx, ty;
            CameraTarget(out tx, out ty);
            camX += (tx - camX) * 0.16;
            camY += (ty - camY) * 0.16;
            if (Math.Abs(tx - camX) > W / 2.0) camX = tx;
            if (Math.Abs(ty - camY) > W / 2.0) camY = ty;

            if (shake > 0.005) shake *= 0.88; else shake = 0;
            Invalidate();
        }

        void ApplyFrame(string payload)
        {
            string[] lines = payload.Split('\n');
            List<AiSnake> newAis = new List<AiSnake>();
            List<Point> myBody = null;
            Point myDir = dir;

            for (int li = 0; li < lines.Length; li++)
            {
                string ln = lines[li];
                if (ln.Length == 0) continue;
                string[] f = ln.Split('|');
                if (f.Length == 0) continue;

                if (f[0] == "OK" && f.Length >= 2)
                {
                    int mid = 1;
                    if (int.TryParse(f[1], out mid))
                    {
                        mySnakeId = mid;
                        netInfo = "已进入房间 · 我的编号 " + mid;
                        NetLog("CLIENT myId=" + mid);
                    }
                }
                else if (f[0] == "SNAP" && f.Length >= 5)
                {
                    int st = 0;
                    int.TryParse(f[1], out st);
                    state = (GameState)st;
                    // 得分/等级/速度按自己蛇长本地换算，不吃房主的
                    stepMs = HumanStepMs;
                }
                else if (f[0] == "P" && f.Length >= 7)
                {
                    int id = 0, col = -1, cnt = 0;
                    int.TryParse(f[1], out id);
                    bool human = f[2] == "1";
                    int.TryParse(f[3], out col);
                    int dx = 0, dy = 0;
                    int.TryParse(f[4], out dx);
                    int.TryParse(f[5], out dy);
                    int.TryParse(f[6], out cnt);
                    if (cnt < 0 || f.Length < 7 + cnt * 2) continue;

                    List<Point> body = new List<Point>(cnt);
                    int k = 7;
                    for (int i = 0; i < cnt; i++)
                    {
                        int px = 0, py = 0;
                        int.TryParse(f[k], out px);
                        int.TryParse(f[k + 1], out py);
                        body.Add(new Point(px, py));
                        k += 2;
                    }

                    if (id == mySnakeId)
                    {
                        myBody = body;
                        myDir = new Point(dx, dy);
                    }
                    else
                    {
                        AiSnake a = new AiSnake();
                        a.Id = id;
                        a.IsHuman = human;
                        a.Col = Color.FromArgb(col);
                        a.Dir = new Point(dx, dy);
                        a.Body = body;
                        a.StepMs = 150;
                        a.Acc = 0;
                        a.Name = "P" + id;

                        Point prev = body.Count > 0 ? body[0] : new Point(0, 0);
                        for (int m = 0; m < ais.Count; m++)
                        {
                            if (ais[m].Id == id && ais[m].Body.Count > 0)
                            {
                                prev = ais[m].Body[0];
                                a.Acc = ais[m].Acc;
                                a.StepMs = ais[m].StepMs;
                                break;
                            }
                        }
                        a.PrevHead = prev;
                        newAis.Add(a);
                    }
                }
                else if (f[0] == "F" && f.Length >= 2)
                {
                    int cnt = 0;
                    int.TryParse(f[1], out cnt);
                    if (f.Length < 2 + cnt * 2) continue;
                    foods.Clear();
                    int k = 2;
                    for (int i = 0; i < cnt; i++)
                    {
                        int px = 0, py = 0;
                        int.TryParse(f[k], out px);
                        int.TryParse(f[k + 1], out py);
                        foods.Add(new Point(px, py));
                        k += 2;
                    }
                }
            }

            if (myBody != null && myBody.Count > 0)
            {
                prevHead = snake.Count > 0 ? snake[0] : myBody[0];
                snake.Clear();
                snake.AddRange(myBody);
                dir = myDir;
                dirQueue.Clear();
                acc = 0;

                // 每吃一格食物 +10 分，初始长度 4
                score = (myBody.Count - 4) * 10;
                if (score < 0) score = 0;
                level = 1 + score / 100;
            }

            ais = newAis;
        }
    }
}