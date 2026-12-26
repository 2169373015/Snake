// 贪吃蛇 · Snake — 大世界版
// 500 × 60 格巨幅地图 · 相机跟随 · 小地图 · 循环背景音乐 · AI 玩家（每 2 分钟加入，最多 15 名）
// 独立窗口版（1280 x 720 客户区），无额外依赖，单文件 exe。
// 编译：csc /nologo /target:winexe /optimize+ /codepage:65001 /win32icon:"..\snake.ico" /out:"..\Tanchi.exe" SnakeGame.cs

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Media;
using System.Text;
using System.Windows.Forms;

namespace SnakeApp
{
    enum GameState { Ready, Running, Paused, Dead }

    class Ripple
    {
        public PointF C;
        public int T0;
        public Color Col;
        public Ripple(PointF c, int t0, Color col) { C = c; T0 = t0; Col = col; }
    }

    class AiSnake
    {
        public int Id;
        public List<Point> Body = new List<Point>();
        public Point PrevHead;
        public Point Dir;
        public double Acc;
        public double StepMs;
        public Color Col;
        public string Name;

        // ---- 联机扩展 ----
        public bool IsHuman;      // true = 真人玩家（不是 AI）
        public Point PendDir;     // 网络送来的待执行方向
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs te) { LogCrash(te.Exception); };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs ue)
            { LogCrash((Exception)ue.ExceptionObject); };

            // 音乐自检：Tanchi.exe -wav 输出.wav
            if (args.Length >= 2 && args[0] == "-wav")
            {
                SnakeForm.BuildMusicWav(args[1]);
                return;
            }

            // 自测开关：Tanchi.exe -sim 日志.txt 秒数
            if (args.Length >= 2 && args[0] == "-sim")
            {
                SnakeForm sf = new SnakeForm();
                int secs = 300;
                if (args.Length >= 3) { try { secs = int.Parse(args[2]); } catch { } }
                sf.Simulate(secs, args[1]);
                return;
            }

            // 调试开关：Tanchi.exe -shot 输出.png 模式(0就绪/1游戏中/2结束)
            if (args.Length >= 2 && args[0] == "-shot")
            {
                SnakeForm f = new SnakeForm();
                int mode = 0;
                if (args.Length >= 3) { try { mode = int.Parse(args[2]); } catch { } }
                f.PrepareSnapshot(mode);
                int bw = f.ClientSize.Width;
                int bh = f.ClientSize.Height;
                try
                {
                    using (Bitmap bmp = new Bitmap(bw, bh))
                    {
                        using (Graphics g = Graphics.FromImage(bmp)) f.RenderTo(g);
                        bmp.Save(args[1], System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                catch (Exception ex) { LogCrash(ex); }
                return;
            }

            // 联机启动：TanchiOnline.exe -host [端口] / -join IP:端口
            if (args.Length >= 1 && args[0] == "-host")
            {
                int hp = 7777;
                if (args.Length >= 2) { int tmp = 0; if (int.TryParse(args[1], out tmp)) hp = tmp; }
                SnakeForm hs = new SnakeForm();
                hs.NetStartHost(hp);
                Application.Run(hs);
                return;
            }
            if (args.Length >= 2 && args[0] == "-join")
            {
                string aip = args[1]; int aport = 7777;
                int ci = aip.IndexOf(':');
                if (ci > 0) { int tmp2 = 0; if (int.TryParse(aip.Substring(ci + 1), out tmp2)) aport = tmp2; aip = aip.Substring(0, ci); }
                SnakeForm cs = new SnakeForm();
                cs.NetStartClient(aip, aport);
                Application.Run(cs);
                return;
            }

            Application.Run(new SnakeForm());
        }

        static void LogCrash(Exception ex)
        {
            try
            {
                string dir = Path.Combine(Application.StartupPath, "data");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "error.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + ex.ToString() + Environment.NewLine);
            }
            catch { }
        }
    }

    partial class SnakeForm : Form
    {
        // ---------- 世界尺寸 ----------
        const int Cell = 20;          // 每格像素
        const int Cols = 500;         // 长 500 格
        const int Rows = 60;          // 宽 60 格
        const int Hud = 80;
        const int W = 1280;
        const int H = 720;
        const int ViewH = H - Hud;    // 640
        const int FoodCount = 20;
        const int MaxAi = 15;
        const double AiIntervalMs = 120000.0;   // 每 2 分钟加入一名 AI

        const int WorldW = Cols * Cell;   // 10000
        const int WorldH = Rows * Cell;   // 1200

        System.Windows.Forms.Timer timer;
        System.Diagnostics.Stopwatch clock;
        long lastTicks;
        double acc;
        double stepMs = 150;

        List<Point> snake = new List<Point>();
        Point prevHead;
        Point dir;
        Queue<Point> dirQueue = new Queue<Point>();
        List<Point> foods = new List<Point>();
        List<AiSnake> ais = new List<AiSnake>();
        Random rnd = new Random();
        GameState state = GameState.Ready;
        int score;
        int best;
        int level;
        List<Ripple> ripples = new List<Ripple>();
        double shake;
        int flashUntil;
        string bestFile;
        bool newRecord;

        // 占据图：0 空 / 1 玩家 / >=2 AI
        int[] occ = new int[Cols * Rows];
        int[] visitArr = new int[Cols * Rows];
        int[] bfsQ = new int[Cols * Rows];
        int visitGen;
        int aiIdNext = 2;
        double aiTimer;
        int aiDeaths;
        int dbgPlayerSteps;
        int dbgAiSteps;

        double camX, camY;

        bool musicOn = true;
        bool showMini = true;
        SoundPlayer snd;

        Font fLabel, fNum, fMid, fTitle, fSub, fHint, fTiny;
        SolidBrush bGray, bWhite, bAccent, bDim;

        public SnakeForm()
        {
            this.Text = "贪吃蛇 · Snake";
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.AutoScaleMode = AutoScaleMode.None;
            this.ClientSize = new Size(W, H);
            this.BackColor = Color.FromArgb(8, 11, 18);
            this.KeyPreview = true;
            this.SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            this.DoubleBuffered = true;

            fLabel = new Font("Microsoft YaHei UI", 13f, FontStyle.Regular, GraphicsUnit.Pixel);
            fNum = new Font("Microsoft YaHei UI", 30f, FontStyle.Bold, GraphicsUnit.Pixel);
            fMid = new Font("Microsoft YaHei UI", 16f, FontStyle.Regular, GraphicsUnit.Pixel);
            fTitle = new Font("Microsoft YaHei UI", 56f, FontStyle.Bold, GraphicsUnit.Pixel);
            fSub = new Font("Microsoft YaHei UI", 18f, FontStyle.Regular, GraphicsUnit.Pixel);
            fHint = new Font("Microsoft YaHei UI", 15f, FontStyle.Regular, GraphicsUnit.Pixel);
            fTiny = new Font("Microsoft YaHei UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);

            bGray = new SolidBrush(Color.FromArgb(125, 142, 170));
            bWhite = new SolidBrush(Color.FromArgb(236, 243, 255));
            bAccent = new SolidBrush(Color.FromArgb(130, 245, 175));
            bDim = new SolidBrush(Color.FromArgb(90, 105, 130));

            string dataDir = Path.Combine(Application.StartupPath, "data");
            try { if (!Directory.Exists(dataDir)) Directory.CreateDirectory(dataDir); } catch { }
            bestFile = Path.Combine(dataDir, "best.txt");
            LoadBest();

            clock = new System.Diagnostics.Stopwatch();
            clock.Start();
            lastTicks = clock.ElapsedMilliseconds;

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 15;
            timer.Tick += new EventHandler(OnTick);
            timer.Start();

            ResetGame(false);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            InitMusic();
        }

        // ---------------- 音乐 ----------------

        void InitMusic()
        {
            try
            {
                string dir = Path.Combine(Application.StartupPath, "data");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string wav = Path.Combine(dir, "music.wav");
                bool need = true;
                try { need = !File.Exists(wav) || new FileInfo(wav).Length < 20000; } catch { }
                if (need) BuildMusicWav(wav);
                snd = new SoundPlayer(wav);
                snd.Load();
                snd.PlayLooping();
                musicOn = true;
            }
            catch { snd = null; musicOn = false; }
        }

        void ToggleMusic()
        {
            if (snd == null) return;
            musicOn = !musicOn;
            try
            {
                if (musicOn) snd.PlayLooping();
                else snd.Stop();
            }
            catch { }
        }

        // 用正弦叠加合成一段 16 秒、首尾可循环的 8-bit 小曲，存成 WAV
        internal static void BuildMusicWav(string path)
        {
            const int rate = 22050;
            const int slots = 32;          // 32 个 0.5 秒音符 = 16 秒
            const double slotSec = 0.5;
            int total = (int)(rate * slots * slotSec);
            short[] data = new short[total];

            int[] mel = { 3, 5, 7, 5, 3, 1, 0, -1, 2, 4, 6, 4, 2, 0, -1, -1,
                          3, 5, 7, 9, 7, 5, 3, 1, 2, 4, 6, -1, 4, 2, 0, -1 };
            double[] scale = { 0, 3, 5, 7, 10, 12, 15, 17, 19, 22 };
            double[] bass = { 110.0, 82.4, 98.0, 82.4, 110.0, 82.4, 98.0, 73.4 };

            for (int s = 0; s < total; s++)
            {
                double t = (double)s / rate;
                int si = (int)(t / slotSec);
                int slot = si % slots;
                double lt = t - si * slotSec;
                double v = 0.0;

                int ni = mel[slot];
                if (ni >= 0)
                {
                    double f = 220.0 * Math.Pow(2.0, scale[ni] / 12.0);
                    double env = lt < 0.012 ? lt / 0.012 : Math.Pow(1.0 - (lt / slotSec) * 0.86, 1.6);
                    double ph = 2.0 * Math.PI * f * lt;
                    v += 0.30 * env * (Math.Sin(ph) + Math.Sin(3.0 * ph) / 3.0);
                }

                int bar = (int)(t / 2.0) % 8;
                double lt2 = t - (int)(t / 2.0) * 2.0;
                double envb = Math.Pow(1.0 - lt2 / 2.0, 0.7);
                v += 0.16 * envb * Math.Sin(2.0 * Math.PI * bass[bar] * lt2);

                double val = v * 30000.0;
                if (val > 32000.0) val = 32000.0;
                if (val < -32000.0) val = -32000.0;
                data[s] = (short)val;
            }

            // 轻度平滑，削减方波刺耳感
            for (int i = 1; i < total; i++)
                data[i] = (short)((data[i] * 3 + data[i - 1]) / 4);

            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + data.Length * 2);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1);
                bw.Write((short)1);
                bw.Write(rate);
                bw.Write(rate * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(data.Length * 2);
                for (int i = 0; i < data.Length; i++) bw.Write(data[i]);
            }
        }

        // ---------------- 逻辑 ----------------

        int IdxP(Point p) { return p.Y * Cols + p.X; }
        bool InWorld(int x, int y) { return x >= 0 && y >= 0 && x < Cols && y < Rows; }

        void RebuildOcc()
        {
            Array.Clear(occ, 0, occ.Length);
            for (int i = 0; i < snake.Count; i++) occ[IdxP(snake[i])] = 1;
            for (int k = 0; k < ais.Count; k++)
                for (int i = 0; i < ais[k].Body.Count; i++) occ[IdxP(ais[k].Body[i])] = ais[k].Id;
        }

        void ResetGame(bool startNow)
        {
            snake.Clear();
            int cx = Cols / 2;
            int cy = Rows / 2;
            snake.Add(new Point(cx, cy));
            snake.Add(new Point(cx - 1, cy));
            snake.Add(new Point(cx - 2, cy));
            snake.Add(new Point(cx - 3, cy));
            prevHead = snake[0];
            dir = new Point(1, 0);
            dirQueue.Clear();
            score = 0;
            level = 1;
            stepMs = 150;
            acc = 0;
            ripples.Clear();
            shake = 0;
            flashUntil = 0;
            newRecord = false;

            ais.Clear();
            aiIdNext = 2;
            aiTimer = 0;
            aiDeaths = 0;
            dbgPlayerSteps = 0;
            dbgAiSteps = 0;
            foods.Clear();
            RebuildOcc();
            FillFoods();
            SnapCamera();

            state = startNow ? GameState.Running : GameState.Ready;
        }

        void FillFoods()
        {
            while (foods.Count < FoodCount) AddFood();
        }

        void AddFood()
        {
            for (int t = 0; t < 4000; t++)
            {
                Point p = new Point(rnd.Next(Cols), rnd.Next(Rows));
                if (occ[IdxP(p)] != 0) continue;
                bool dup = false;
                for (int i = 0; i < foods.Count; i++) if (foods[i] == p) { dup = true; break; }
                if (!dup) { foods.Add(p); return; }
            }
        }

        bool FoodAt(Point p)
        {
            for (int i = 0; i < foods.Count; i++) if (foods[i] == p) return true;
            return false;
        }

        void RemoveFood(Point p)
        {
            for (int i = 0; i < foods.Count; i++)
            {
                if (foods[i] == p) { foods.RemoveAt(i); break; }
            }
            if (foods.Count < FoodCount) AddFood();
        }

        void Step()
        {
            dbgPlayerSteps++;
            if (dirQueue.Count > 0) dir = dirQueue.Dequeue();
            prevHead = snake[0];
            Point nh = new Point(snake[0].X + dir.X, snake[0].Y + dir.Y);
            if (!InWorld(nh.X, nh.Y)) { Die(); return; }

            bool grow = FoodAt(nh);
            int o = occ[IdxP(nh)];
            if (o != 0)
            {
                bool ownTail = false;
                if (o == 1 && !grow && snake.Count > 1)
                {
                    Point tail = snake[snake.Count - 1];
                    if (nh == tail) ownTail = true;
                }
                if (!ownTail) { Die(); return; }
            }

            if (!grow)
            {
                Point tail = snake[snake.Count - 1];
                occ[IdxP(tail)] = 0;
                if (snake.Count > 1) snake.RemoveAt(snake.Count - 1);
            }
            snake.Insert(0, nh);
            occ[IdxP(nh)] = 1;

            if (grow)
            {
                RemoveFood(nh);
                score += 10;
                level = 1 + score / 100;
                stepMs = Math.Max(70, 150 - (level - 1) * 8);
                ripples.Add(new Ripple(CenterOf(nh), Environment.TickCount, Color.FromArgb(130, 250, 180)));
                if (score > best) { best = score; newRecord = true; SaveBest(); }
            }
        }

        void Die()
        {
            state = GameState.Dead;
            shake = 1.0;
            flashUntil = Environment.TickCount + 520;
            acc = stepMs;
        }

        void LoadBest()
        {
            try { if (File.Exists(bestFile)) best = int.Parse(File.ReadAllText(bestFile).Trim()); }
            catch { best = 0; }
        }

        void SaveBest()
        {
            try { File.WriteAllText(bestFile, best.ToString()); } catch { }
        }

        // ---------------- AI ----------------

        Color AiColor(int id)
        {
            double h = (id * 47.0) % 360.0;
            if (h > 75.0 && h < 195.0) h += 110.0;   // 避开和玩家一样的绿色
            h = h % 360.0;
            return HsvToColor(h, 0.60, 0.94);
        }

        static Color HsvToColor(double h, double s, double v)
        {
            double c = v * s;
            double x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
            double m = v - c;
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; }
            else if (h < 120) { r = x; g = c; }
            else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; }
            else if (h < 300) { r = x; b = c; }
            else { r = c; b = x; }
            return Color.FromArgb(255,
                (int)((r + m) * 255), (int)((g + m) * 255), (int)((b + m) * 255));
        }

        int NearestFoodDist(Point p)
        {
            int bestD = 999999;
            for (int i = 0; i < foods.Count; i++)
            {
                int d = Math.Abs(foods[i].X - p.X) + Math.Abs(foods[i].Y - p.Y);
                if (d < bestD) bestD = d;
            }
            return bestD == 999999 ? 2000 : bestD;
        }

        // 从 start 出发能走到的空地格数（最多 cap 格）
        int FreeSpace(Point start, int cap)
        {
            visitGen++;
            int gen = visitGen;
            int qh = 0, qt = 0, cnt = 0;
            visitArr[start.Y * Cols + start.X] = gen;
            bfsQ[qt++] = start.Y * Cols + start.X;
            while (qh < qt && cnt < cap)
            {
                int cur = bfsQ[qh++];
                cnt++;
                int cx = cur % Cols;
                int cy = cur / Cols;
                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + (d == 0 ? 1 : (d == 1 ? -1 : 0));
                    int ny = cy + (d == 2 ? 1 : (d == 3 ? -1 : 0));
                    if (nx < 0 || ny < 0 || nx >= Cols || ny >= Rows) continue;
                    int ni = ny * Cols + nx;
                    if (visitArr[ni] == gen) continue;
                    if (occ[ni] != 0) continue;
                    visitArr[ni] = gen;
                    bfsQ[qt++] = ni;
                }
            }
            return cnt;
        }

        bool CandidateOk(AiSnake a, Point nd, out bool grow)
        {
            grow = false;
            Point h = new Point(a.Body[0].X + nd.X, a.Body[0].Y + nd.Y);
            if (!InWorld(h.X, h.Y)) return false;
            grow = FoodAt(h);
            int o = occ[IdxP(h)];
            if (o == 0) return true;
            if (o == a.Id && a.Body.Count > 1)
            {
                Point tail = a.Body[a.Body.Count - 1];
                if (h == tail && !grow) return true;
            }
            return false;
        }

        bool MoveAi(AiSnake a)
        {
            Point[] cand = new Point[3];
            cand[0] = a.Dir;
            cand[1] = new Point(a.Dir.Y, -a.Dir.X);
            cand[2] = new Point(-a.Dir.Y, a.Dir.X);

            bool[] ok = new bool[3];
            bool[] growF = new bool[3];
            int[] space = new int[3];
            int[] fd = new int[3];

            for (int i = 0; i < 3; i++)
            {
                bool g;
                ok[i] = CandidateOk(a, cand[i], out g);
                growF[i] = g;
                if (ok[i])
                {
                    Point h = new Point(a.Body[0].X + cand[i].X, a.Body[0].Y + cand[i].Y);
                    space[i] = FreeSpace(h, 220);
                    fd[i] = NearestFoodDist(h);
                }
            }

            int pick = -1;
            double bestSc = double.MinValue;
            int safe = 10 + a.Body.Count;
            for (int i = 0; i < 3; i++)
            {
                if (!ok[i]) continue;
                Point h = new Point(a.Body[0].X + cand[i].X, a.Body[0].Y + cand[i].Y);
                double sc;
                if (space[i] >= safe) sc = 260.0 - fd[i] * 10.0 + (i == 0 ? 1.0 : 0.0);
                else sc = space[i] * 8.0 - 260.0;

                // 尽量躲开别的 AI 的头，减少迎头撞死
                for (int k = 0; k < ais.Count; k++)
                {
                    if (ais[k] == a) continue;
                    Point oh = ais[k].Body[0];
                    int ddx = Math.Abs(oh.X - h.X);
                    int ddy = Math.Abs(oh.Y - h.Y);
                    if (ddx <= 2 && ddy <= 2) sc -= 35.0;
                }

                if (sc > bestSc) { bestSc = sc; pick = i; }
            }

            if (pick < 0)
            {
                DieAi(a);
                return false;
            }

            // 一点随机游走，避免 AI 全都同一条思路
            if (rnd.Next(100) < 6)
            {
                int[] opts = new int[3];
                int n = 0;
                for (int i = 0; i < 3; i++) if (ok[i]) opts[n++] = i;
                if (n > 0) pick = opts[rnd.Next(n)];
            }

            Point nh = new Point(a.Body[0].X + cand[pick].X, a.Body[0].Y + cand[pick].Y);
            bool grow = growF[pick];

            a.PrevHead = a.Body[0];
            if (!grow && a.Body.Count > 1)
            {
                Point tail = a.Body[a.Body.Count - 1];
                occ[IdxP(tail)] = 0;
                a.Body.RemoveAt(a.Body.Count - 1);
            }
            a.Body.Insert(0, nh);
            occ[IdxP(nh)] = a.Id;
            a.Dir = cand[pick];
            dbgAiSteps++;

            if (grow)
            {
                RemoveFood(nh);
                ripples.Add(new Ripple(CenterOf(nh), Environment.TickCount, a.Col));
            }
            return true;
        }

        void DieAi(AiSnake a)
        {
            for (int i = 0; i < a.Body.Count; i++)
            {
                int o = occ[IdxP(a.Body[i])];
                if (o == a.Id) occ[IdxP(a.Body[i])] = 0;
            }
            ripples.Add(new Ripple(CenterOf(a.Body[0]), Environment.TickCount, Color.FromArgb(255, 90, 90)));
            ais.Remove(a);
            aiDeaths++;
        }

        void UpdateAis(double dt)
        {
            for (int i = ais.Count - 1; i >= 0; i--)
            {
                if (i >= ais.Count) continue;
                AiSnake a = ais[i];
                a.Acc += dt;
                int guard = 0;
                while (a.Acc >= a.StepMs && guard < 3 && state == GameState.Running)
                {
                    a.Acc -= a.StepMs;
                    guard++;
                    bool alive = a.IsHuman ? StepHuman(a) : MoveAi(a);
                    if (!alive) break;
                    if (i >= ais.Count || ais[i] != a) break;
                }
            }
        }

        void SpawnAi()
        {
            Point[] ds = { new Point(1, 0), new Point(-1, 0), new Point(0, 1), new Point(0, -1) };

            for (int attempt = 0; attempt < 120; attempt++)
            {
                int x = 5 + rnd.Next(Cols - 10);
                int y = 3 + rnd.Next(Rows - 6);
                Point head = new Point(x, y);

                int ddx = head.X - snake[0].X;
                int ddy = head.Y - snake[0].Y;
                if (ddx * ddx + ddy * ddy < 26 * 26) continue;

                Point d = ds[rnd.Next(4)];
                int len = 4;
                bool ok = true;
                for (int i = 0; i < len; i++)
                {
                    int px = head.X - d.X * i;
                    int py = head.Y - d.Y * i;
                    if (!InWorld(px, py)) { ok = false; break; }
                    if (occ[py * Cols + px] != 0) { ok = false; break; }
                }
                if (!ok) continue;

                AiSnake a = new AiSnake();
                a.Id = aiIdNext++;
                a.Dir = d;
                a.StepMs = 150 + rnd.Next(70);
                a.Acc = 0;
                a.Col = AiColor(a.Id);
                a.Name = "AI-" + (ais.Count + 1).ToString("00");

                for (int i = 0; i < len; i++)
                {
                    Point p = new Point(head.X - d.X * i, head.Y - d.Y * i);
                    a.Body.Add(p);
                    occ[IdxP(p)] = a.Id;
                }
                a.PrevHead = a.Body[0];
                ais.Add(a);
                ripples.Add(new Ripple(CenterOf(head), Environment.TickCount, a.Col));
                return;
            }
            aiTimer = 2000.0;   // 暂时没地方放，2 秒后重试
        }

        // ---------------- 相机 ----------------

        void CameraTarget(out double tx, out double ty)
        {
            Point p = snake.Count > 0 ? snake[0] : new Point(Cols / 2, Rows / 2);
            PointF hp = CenterOf(p);
            tx = hp.X - W / 2.0;
            ty = hp.Y - ViewH / 2.0;

            if (tx < 0) tx = 0;
            if (tx > WorldW - W) tx = WorldW - W;

            if (ty < 0) ty = 0;
            if (ty > WorldH - ViewH) ty = WorldH - ViewH;
        }

        void SnapCamera()
        {
            double tx, ty;
            CameraTarget(out tx, out ty);
            camX = tx;
            camY = ty;
        }

        // ---------------- 主循环 ----------------

        void OnTick(object s, EventArgs e)
        {
            long now = clock.ElapsedMilliseconds;
            double dt = now - lastTicks;
            lastTicks = now;
            if (dt < 0) dt = 0;
            if (dt > 60) dt = 60;

            if (netRole == NetRole.Client) { NetClientFrame(dt); return; }

            if (state == GameState.Running)
            {
                acc += dt;
                int guard = 0;
                while (acc >= stepMs && state == GameState.Running && guard < 4)
                {
                    acc -= stepMs;
                    Step();
                    guard++;
                }
                if (acc > stepMs) acc = stepMs;

                UpdateAis(dt);

                if (state == GameState.Running && ais.Count < MaxAi)
                {
                    aiTimer += dt;
                    if (aiTimer >= AiIntervalMs)
                    {
                        aiTimer -= AiIntervalMs;
                        SpawnAi();
                    }
                }
            }

            double tx, ty;
            CameraTarget(out tx, out ty);
            camX += (tx - camX) * 0.16;
            camY += (ty - camY) * 0.16;
            if (Math.Abs(tx - camX) > W / 2.0) camX = tx;
            if (Math.Abs(ty - camY) > ViewH / 2.0) camY = ty;

            if (shake > 0.005) shake *= 0.88; else shake = 0;

            NetHostFrame(dt);
            this.Invalidate();
        }

        // ---------------- 绘制 --------------

        PointF CenterOf(Point c)
        {
            return new PointF(c.X * Cell + Cell / 2f, c.Y * Cell + Cell / 2f);
        }

        PointF[] Chain(List<Point> body, Point prev, float t)
        {
            int n = body.Count;
            PointF[] pts = new PointF[n];
            if (n == 0) return pts;
            PointF hp = CenterOf(prev);
            PointF hn = CenterOf(body[0]);
            pts[0] = new PointF(hp.X + (hn.X - hp.X) * t, hp.Y + (hn.Y - hp.Y) * t);
            for (int i = 1; i < n; i++)
            {
                PointF p = CenterOf(body[i]);
                PointF q = CenterOf(body[i - 1]);
                pts[i] = new PointF(p.X + (q.X - p.X) * (1f - t), p.Y + (q.Y - p.Y) * (1f - t));
            }
            return pts;
        }

        LinearGradientBrush Grad3(PointF s, PointF e, Color c0, Color c1, Color c2)
        {
            if (Math.Abs(e.X - s.X) < 0.5f && Math.Abs(e.Y - s.Y) < 0.5f)
                e = new PointF(s.X + 1f, s.Y + 1f);
            LinearGradientBrush lb = new LinearGradientBrush(s, e, c0, c2);
            ColorBlend cb = new ColorBlend();
            cb.Colors = new Color[] { c0, c1, c2 };
            cb.Positions = new float[] { 0f, 0.55f, 1f };
            lb.InterpolationColors = cb;
            lb.WrapMode = WrapMode.TileFlipXY;
            return lb;
        }

        GraphicsPath BuildPath(PointF[] pts)
        {
            GraphicsPath path = new GraphicsPath();
            if (pts.Length >= 2) path.AddLines(pts);
            return path;
        }

        bool AnyVisible(PointF[] pts)
        {
            for (int i = 0; i < pts.Length; i++)
            {
                if (pts[i].X > camX - Cell && pts[i].X < camX + W + Cell &&
                    pts[i].Y > camY - Cell && pts[i].Y < camY + ViewH + Cell) return true;
            }
            return false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            RenderTo(e.Graphics);
        }

        public void RenderTo(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;

            int now = Environment.TickCount;
            double tsec = now / 1000.0;

            g.Clear(Color.FromArgb(8, 11, 18));

            // 视口底色
            using (LinearGradientBrush bg = new LinearGradientBrush(
                new Rectangle(0, Hud, W, ViewH), Color.FromArgb(16, 23, 40), Color.FromArgb(6, 9, 17), 90f))
                g.FillRectangle(bg, 0, Hud, W, ViewH);

            GraphicsState gs = g.Save();
            g.SetClip(new Rectangle(0, Hud, W, ViewH));

            float shift = 0f;
            if (shake > 0.01) shift = (float)(shake * 9.0);
            if (shift > 0.1f)
                g.TranslateTransform((float)((rnd.NextDouble() - 0.5) * 2.0 * shift), (float)((rnd.NextDouble() - 0.5) * 2.0 * shift));
            g.TranslateTransform(-(float)camX, (float)(Hud - camY));

            DrawField(g);

            if (state != GameState.Ready)
            {
                DrawRipples(g, now);
                DrawFoods(g, tsec);
                DrawAis(g, now);
                DrawSnake(g, now);
            }

            g.Restore(gs);

            if (showMini) DrawMinimap(g);
            DrawOverlay(g);
            DrawHud(g);
        }

        void DrawField(Graphics g)
        {
            int c0 = (int)Math.Floor(camX / Cell); if (c0 < 0) c0 = 0;
            int c1 = (int)Math.Ceiling((camX + W) / Cell); if (c1 > Cols) c1 = Cols;
            int r0 = (int)Math.Floor(camY / Cell); if (r0 < 0) r0 = 0;
            int r1 = (int)Math.Ceiling((camY + ViewH) / Cell); if (r1 > Rows) r1 = Rows;

            float fx = (float)camX;
            float fy = (float)camY;
            float fw = (float)W;
            float fh = (float)ViewH;

            using (Pen gp = new Pen(Color.FromArgb(19, 38, 64), 1f))
            {
                for (int x = c0; x <= c1; x++)
                {
                    float px = x * Cell + 0.5f;
                    g.DrawLine(gp, px, fy, px, fy + fh);
                }
                for (int y = r0; y <= r1; y++)
                {
                    float py = y * Cell + 0.5f;
                    g.DrawLine(gp, fx, py, fx + fw, py);
                }
            }

            using (Pen gp2 = new Pen(Color.FromArgb(34, 66, 104), 1f))
            {
                for (int x = c0 - (c0 % 10); x <= c1; x += 10)
                {
                    float px = x * Cell + 0.5f;
                    g.DrawLine(gp2, px, fy, px, fy + fh);
                }
                for (int y = r0 - (r0 % 10); y <= r1; y += 10)
                {
                    float py = y * Cell + 0.5f;
                    g.DrawLine(gp2, fx, py, fx + fw, py);
                }
            }

            using (Pen bp = new Pen(Color.FromArgb(70, 70, 190, 255), 1f))
                g.DrawRectangle(bp, 0.5f, 0.5f, WorldW - 1f, WorldH - 1f);
        }

        void DrawRipples(Graphics g, int now)
        {
            for (int i = ripples.Count - 1; i >= 0; i--)
            {
                int age = now - ripples[i].T0;
                if (age > 650 || age < 0) { ripples.RemoveAt(i); continue; }
                float k = age / 650f;
                float rad = 8f + k * 30f;
                int a = (int)(150 * (1f - k));
                PointF c = ripples[i].C;
                Color cc = ripples[i].Col;
                using (Pen p = new Pen(Color.FromArgb(a, cc.R, cc.G, cc.B), 2.2f))
                    g.DrawEllipse(p, c.X - rad, c.Y - rad, rad * 2f, rad * 2f);
            }
        }

        void DrawFoods(Graphics g, double tsec)
        {
            for (int i = 0; i < foods.Count; i++)
            {
                Point p = foods[i];
                float cxp = p.X * Cell + Cell / 2f;
                float cyp = p.Y * Cell + Cell / 2f;
                if (cxp < camX - 40 || cxp > camX + W + 40 || cyp < camY - 40 || cyp > camY + ViewH + 40) continue;

                float pulse = (float)(0.5 + 0.5 * Math.Sin(tsec * 4.2 + i * 0.7));
                float r = Cell * 0.26f + 2.4f * pulse;

                using (SolidBrush gl = new SolidBrush(Color.FromArgb(24, 255, 145, 80)))
                    g.FillEllipse(gl, cxp - r * 2.2f, cyp - r * 2.2f, r * 4.4f, r * 4.4f);
                using (SolidBrush gl2 = new SolidBrush(Color.FromArgb(42, 255, 165, 95)))
                    g.FillEllipse(gl2, cxp - r * 1.5f, cyp - r * 1.5f, r * 3f, r * 3f);
                using (LinearGradientBrush fb = new LinearGradientBrush(
                    new PointF(cxp, cyp - r), new PointF(cxp, cyp + r),
                    Color.FromArgb(255, 205, 130), Color.FromArgb(228, 84, 58)))
                    g.FillEllipse(fb, cxp - r, cyp - r, r * 2f, r * 2f);
                using (SolidBrush hl = new SolidBrush(Color.FromArgb(150, 255, 250, 225)))
                    g.FillEllipse(hl, cxp - r * 0.6f, cyp - r * 0.66f, r * 0.55f, r * 0.55f);
            }
        }

        void DrawAis(Graphics g, int now)
        {
            for (int k = 0; k < ais.Count; k++)
            {
                AiSnake a = ais[k];
                if (a.Body.Count == 0) continue;

                float t = 1f;
                if (state == GameState.Running)
                {
                    t = (float)(a.Acc / a.StepMs);
                    if (t > 1f) t = 1f;
                    if (t < 0f) t = 0f;
                }
                PointF[] pts = Chain(a.Body, a.PrevHead, t);
                if (!AnyVisible(pts)) continue;

                using (GraphicsPath path = BuildPath(pts))
                {
                    if (path.PointCount > 0)
                    {
                        using (Pen glow = new Pen(Color.FromArgb(38, a.Col), Cell + 2))
                        {
                            glow.LineJoin = LineJoin.Round;
                            glow.StartCap = LineCap.Round;
                            glow.EndCap = LineCap.Round;
                            g.DrawPath(glow, path);
                        }
                        using (Pen bp = new Pen(a.Col, Cell - 8))
                        {
                            bp.LineJoin = LineJoin.Round;
                            bp.StartCap = LineCap.Round;
                            bp.EndCap = LineCap.Round;
                            g.DrawPath(bp, path);
                        }
                    }
                }

                float hr = Cell / 2f - 3.5f;
                PointF hp = pts[0];
                using (SolidBrush hb = new SolidBrush(a.Col))
                    g.FillEllipse(hb, hp.X - hr, hp.Y - hr, hr * 2f, hr * 2f);

                float ax = a.Dir.X, ay = a.Dir.Y;
                if (ax == 0 && ay == 0) ax = 1;
                using (SolidBrush eb = new SolidBrush(Color.FromArgb(230, 20, 26, 38)))
                {
                    g.FillEllipse(eb, hp.X + ax * 2 - 2f, hp.Y + ay * 2 - 2f, 4f, 4f);
                }
            }
        }

        void DrawSnake(Graphics g, int now)
        {
            if (snake.Count == 0) return;

            float t = 1f;
            if (state == GameState.Running)
            {
                t = (float)(acc / stepMs);
                if (t > 1f) t = 1f;
                if (t < 0f) t = 0f;
            }

            PointF[] pts = Chain(snake, prevHead, t);
            bool flashRed = now < flashUntil && now > 0;

            Color headC = flashRed ? Color.FromArgb(255, 120, 120) : Color.FromArgb(125, 248, 158);
            Color bodyC = flashRed ? Color.FromArgb(205, 45, 62) : Color.FromArgb(52, 208, 124);
            Color tailC = flashRed ? Color.FromArgb(135, 18, 38) : Color.FromArgb(22, 118, 92);

            using (GraphicsPath path = BuildPath(pts))
            {
                if (path.PointCount > 0)
                {
                    using (Pen gp = new Pen(Color.FromArgb(46, headC), Cell + 2))
                    {
                        gp.LineJoin = LineJoin.Round;
                        gp.StartCap = LineCap.Round;
                        gp.EndCap = LineCap.Round;
                        g.DrawPath(gp, path);
                    }
                    using (LinearGradientBrush lgb = Grad3(pts[pts.Length - 1], pts[0], tailC, bodyC, headC))
                    using (Pen bp = new Pen(lgb, Cell - 6))
                    {
                        bp.LineJoin = LineJoin.Round;
                        bp.StartCap = LineCap.Round;
                        bp.EndCap = LineCap.Round;
                        g.DrawPath(bp, path);
                    }
                    using (LinearGradientBrush lg2 = Grad3(pts[pts.Length - 1], pts[0],
                        Color.FromArgb(0, 255, 255, 255), Color.FromArgb(26, 255, 255, 255), Color.FromArgb(70, 255, 255, 255)))
                    using (Pen hp2 = new Pen(lg2, Cell * 0.36f))
                    {
                        hp2.LineJoin = LineJoin.Round;
                        hp2.StartCap = LineCap.Round;
                        hp2.EndCap = LineCap.Round;
                        g.DrawPath(hp2, path);
                    }
                }
            }

            float hr = Cell / 2f - 3f;
            PointF hp = pts[0];
            using (SolidBrush hb = new SolidBrush(headC))
                g.FillEllipse(hb, hp.X - hr, hp.Y - hr, hr * 2f, hr * 2f);
            using (SolidBrush hb2 = new SolidBrush(Color.FromArgb(70, 255, 255, 240)))
                g.FillEllipse(hb2, hp.X - hr * 0.6f, hp.Y - hr * 0.75f, hr * 0.9f, hr * 0.9f);

            float dx = dir.X, dy = dir.Y;
            if (dx == 0 && dy == 0) dx = 1;
            float ex = -dy, ey = dx;
            PointF e1 = new PointF(hp.X + dx * (Cell * 0.12f) + ex * (Cell * 0.17f), hp.Y + dy * (Cell * 0.12f) + ey * (Cell * 0.17f));
            PointF e2 = new PointF(hp.X + dx * (Cell * 0.12f) - ex * (Cell * 0.17f), hp.Y + dy * (Cell * 0.12f) - ey * (Cell * 0.17f));
            using (SolidBrush wb = new SolidBrush(Color.FromArgb(245, 251, 255)))
            {
                g.FillEllipse(wb, e1.X - 3f, e1.Y - 3f, 6f, 6f);
                g.FillEllipse(wb, e2.X - 3f, e2.Y - 3f, 6f, 6f);
            }
            using (SolidBrush pb = new SolidBrush(Color.FromArgb(16, 26, 40)))
            {
                g.FillEllipse(pb, e1.X + dx * 1.4f - 1.5f, e1.Y + dy * 1.4f - 1.5f, 3f, 3f);
                g.FillEllipse(pb, e2.X + dx * 1.4f - 1.5f, e2.Y + dy * 1.4f - 1.5f, 3f, 3f);
            }
        }

        // 右下角小地图：1 格 = 1 像素，显示整张 500 × 60 地图
        void DrawMinimap(Graphics g)
        {
            if (!showMini) return;

            int mmW = Cols;
            int mmH = Rows;
            int x0 = W - mmW - 14;
            int y0 = H - mmH - 20;

            int px = x0 - 6;
            int py = y0 - 16;
            int pw = mmW + 12;
            int ph = mmH + 24;

            using (SolidBrush bg = new SolidBrush(Color.FromArgb(206, 6, 10, 18)))
                g.FillRectangle(bg, px, py, pw, ph);
            using (SolidBrush mb = new SolidBrush(Color.FromArgb(226, 4, 7, 14)))
                g.FillRectangle(mb, x0 - 1, y0 - 1, mmW + 2, mmH + 2);
            using (Pen bp = new Pen(Color.FromArgb(80, 90, 200, 255), 1f))
                g.DrawRectangle(bp, px, py, pw - 1, ph - 1);

            g.DrawString("小地图  " + Cols + " × " + Rows, fTiny, bGray, px + 5, py + 2);
            g.DrawString("AI " + AiCount() + "/" + MaxAi, fTiny, bAccent,
                new RectangleF(px, py + 2, pw - 5, 16), RightSf());

            // 食物
            using (SolidBrush fb = new SolidBrush(Color.FromArgb(230, 255, 150, 80)))
            {
                for (int i = 0; i < foods.Count; i++)
                    g.FillRectangle(fb, x0 + foods[i].X - 1, y0 + foods[i].Y - 1, 2, 2);
            }

            // AI 身体
            for (int k = 0; k < ais.Count; k++)
            {
                Color cc = ais[k].Col;
                using (SolidBrush ab = new SolidBrush(Color.FromArgb(220, cc.R, cc.G, cc.B)))
                {
                    for (int i = 0; i < ais[k].Body.Count; i++)
                        g.FillRectangle(ab, x0 + ais[k].Body[i].X, y0 + ais[k].Body[i].Y, 1, 1);
                }
            }

            // 玩家
            using (SolidBrush pb2 = new SolidBrush(Color.FromArgb(255, 130, 255, 175)))
            {
                for (int i = 0; i < snake.Count; i++)
                    g.FillRectangle(pb2, x0 + snake[i].X - 1, y0 + snake[i].Y - 1, 2, 2);
            }

            // 当前视野框
            float vx = x0 + (float)(camX / Cell);
            float vy = y0 + (float)(camY / Cell);
            float vw = (float)W / Cell;
            float vh = (float)ViewH / Cell;
            using (Pen vp = new Pen(Color.FromArgb(130, 255, 255, 255), 1f))
                g.DrawRectangle(vp, vx, vy, vw, vh);
        }

        StringFormat RightSf()
        {
            StringFormat sf = new StringFormat();
            sf.Alignment = StringAlignment.Far;
            return sf;
        }

        void DrawHud(Graphics g)
        {
            Rectangle hr = new Rectangle(0, 0, W, Hud - 2);
            using (LinearGradientBrush bg = new LinearGradientBrush(hr, Color.FromArgb(21, 30, 50), Color.FromArgb(9, 12, 20), 90f))
                g.FillRectangle(bg, hr);

            using (LinearGradientBrush sl = Grad3(new PointF(0, 0), new PointF(W, 0),
                Color.FromArgb(0, 90, 225, 175), Color.FromArgb(190, 90, 225, 175), Color.FromArgb(0, 90, 225, 175)))
                g.FillRectangle(sl, new RectangleF(0, Hud - 2, W, 2f));

            StringFormat sfL = new StringFormat();
            sfL.Alignment = StringAlignment.Near;
            StringFormat sfR = new StringFormat();
            sfR.Alignment = StringAlignment.Far;
            StringFormat sfC = new StringFormat();
            sfC.Alignment = StringAlignment.Center;

            g.DrawString("得 分  SCORE", fLabel, bGray, new RectangleF(30, 10, 300, 20), sfL);
            g.DrawString(score.ToString(), fNum, bWhite, new RectangleF(26, 28, 320, 44), sfL);

            g.DrawString("最 高  BEST", fLabel, bGray, new RectangleF(W - 330, 10, 300, 20), sfR);
            g.DrawString(best.ToString(), fNum, bAccent, new RectangleF(W - 330, 28, 300, 44), sfR);

            string info = "速度 Lv." + level + "    长度 " + snake.Count + "    AI " + AiCount() + "/" + MaxAi + NetPlayersText() +
                "    下一位 AI " + NextAiText();
            g.DrawString(info, fMid, bGray, new RectangleF(0, 10, W, 24), sfC);

            string hint = "方向键 / WASD 移动  ·  空格 暂停  ·  M 音乐" + (musicOn ? "开" : "关") +
                "  ·  Tab 小地图" + (showMini ? "开" : "关") + "  ·  R 重开  ·  Esc 退出";
            g.DrawString(hint, fTiny, bDim, new RectangleF(0, 42, W, 22), sfC);

            sfL.Dispose(); sfR.Dispose(); sfC.Dispose();
        }

        string NextAiText()
        {
            if (AiCount() >= MaxAi) return "已满";
            double left = AiIntervalMs - aiTimer;
            if (left < 0) left = 0;
            int sec = (int)Math.Ceiling(left / 1000.0);
            return (sec / 60).ToString() + ":" + (sec % 60).ToString("00");
        }

        void DrawOverlay(Graphics g)
        {
            if (state == GameState.Running) return;

            Rectangle fr = new Rectangle(0, Hud, W, ViewH);
            using (SolidBrush ov = new SolidBrush(Color.FromArgb(170, 4, 7, 13)))
                g.FillRectangle(ov, fr);

            if (state == GameState.Ready)
            {
                Center(g, "贪 吃 蛇", fTitle, Color.FromArgb(235, 125, 248, 165), 138);
                Center(g, "S N A K E   ·   大 世 界 版", fSub, Color.FromArgb(140, 150, 180), 214);
                Center(g, "500 × 60 格巨幅地图，镜头一路跟着你", fHint, Color.FromArgb(215, 225, 245), 286);
                Center(g, "每 2 分钟有 1 名 AI 玩家加入，最多 15 名", fHint, Color.FromArgb(215, 225, 245), 318);
                Center(g, "方向键 / WASD 控制    ·    空格 开始    ·    Esc 退出", fHint, Color.FromArgb(215, 225, 245), 352);
                Center(g, "右下角小地图可看全图、AI 位置和你的视野范围", fTiny, Color.FromArgb(115, 130, 155), 394);
                Center(g, NetOverlayText(), fHint, Color.FromArgb(190, 210, 235), 430);
            }
            else if (state == GameState.Paused)
            {
                Center(g, "已 暂 停", fTitle, Color.FromArgb(235, 130, 200, 255), 245);
                Center(g, "按 空格 继续    ·    按 R 重新开始", fHint, Color.FromArgb(210, 220, 240), 330);
            }
            else if (state == GameState.Dead)
            {
                Center(g, "游 戏 结 束", fTitle, Color.FromArgb(235, 255, 120, 130), 152);
                Center(g, "得分 " + score.ToString() + "        最高分 " + best.ToString(),
                    fSub, Color.FromArgb(225, 232, 248), 242);
                Center(g, "本局 AI 玩家 " + AiCount() + " 名    蛇长 " + snake.Count + " 格",
                    fHint, Color.FromArgb(190, 205, 230), 278);
                if (newRecord)
                    Center(g, "★ 新 纪 录 ★", fHint, Color.FromArgb(240, 255, 205, 110), 312);
                Center(g, "按 空格 / Enter 再来一局        Esc 退出", fHint, Color.FromArgb(200, 212, 235), 352);
            }
        }

        void Center(Graphics g, string text, Font f, Color c, float y)
        {
            using (SolidBrush b = new SolidBrush(c))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Near;
                g.DrawString(text, f, b, new RectangleF(0, y, W, 100), sf);
            }
        }

        // ---------------- 输入 ----------------

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            Keys k = e.KeyCode;

            if (NetHandleKeyDown(e)) return;

            if (k == Keys.Escape) { Close(); return; }

            if (k == Keys.M)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                ToggleMusic();
                return;
            }

            if (k == Keys.Tab)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                showMini = !showMini;
                return;
            }

            if (k == Keys.Space || k == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (state == GameState.Ready) state = GameState.Running;
                else if (state == GameState.Running) state = GameState.Paused;
                else if (state == GameState.Paused) state = GameState.Running;
                else ResetGame(true);
                return;
            }

            if (k == Keys.R)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                ResetGame(state != GameState.Ready);
                return;
            }

            Point nd;
            if (k == Keys.Left || k == Keys.A) nd = new Point(-1, 0);
            else if (k == Keys.Right || k == Keys.D) nd = new Point(1, 0);
            else if (k == Keys.Up || k == Keys.W) nd = new Point(0, -1);
            else if (k == Keys.Down || k == Keys.S) nd = new Point(0, 1);
            else return;

            e.Handled = true;
            e.SuppressKeyPress = true;

            if (state == GameState.Ready) state = GameState.Running;
            if (state != GameState.Running) return;
            if (dirQueue.Count >= 2) return;

            Point last = dir;
            if (dirQueue.Count > 0)
            {
                Point[] arr = dirQueue.ToArray();
                last = arr[arr.Length - 1];
            }
            if (last.X == -nd.X && last.Y == -nd.Y) return;
            if (last.X == nd.X && last.Y == nd.Y) return;
            dirQueue.Enqueue(nd);
        }

        // ---------------- 调试快照（供 -shot 使用） ----------------

        // ---------------- 自测 ----------------

        void AutoPlay()
        {
            if (state != GameState.Running) return;
            Point[] cand = new Point[3];
            cand[0] = dir;
            cand[1] = new Point(dir.Y, -dir.X);
            cand[2] = new Point(-dir.Y, dir.X);
            int best = -1;
            double bestSc = double.MinValue;
            for (int i = 0; i < 3; i++)
            {
                Point h = new Point(snake[0].X + cand[i].X, snake[0].Y + cand[i].Y);
                if (!InWorld(h.X, h.Y)) continue;
                int o = occ[IdxP(h)];
                if (o != 0)
                {
                    Point tail = snake[snake.Count - 1];
                    if (!(o == 1 && h == tail)) continue;
                }
                int sp = FreeSpace(h, 200);
                int fd = NearestFoodDist(h);
                double sc;
                if (sp >= 10 + snake.Count) sc = 260.0 - fd * 10.0 + (i == 0 ? 1.0 : 0.0);
                else sc = sp * 8.0 - 260.0;
                if (sc > bestSc) { bestSc = sc; best = i; }
            }
            if (best > 0)
            {
                dirQueue.Clear();
                dir = cand[best];
            }
        }

        int AiTotalLen()
        {
            int n = 0;
            for (int i = 0; i < ais.Count; i++) n += ais[i].Body.Count;
            return n;
        }

        public void Simulate(int seconds, string logPath)
        {
            StringBuilder sb = new StringBuilder();
            System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
            sw.Start();
            try
            {
                double frame = 1000.0 / 60.0;
                int f;

                // 阶段一：自动玩家跑 90 秒，检验移动、吃食物、与 AI 相撞
                ResetGame(true);
                for (f = 0; f < 90 * 60 && state == GameState.Running; f++)
                {
                    AutoPlay();
                    acc += frame;
                    int guard = 0;
                    while (acc >= stepMs && state == GameState.Running && guard < 4)
                    {
                        acc -= stepMs;
                        Step();
                        guard++;
                    }
                    if (acc > stepMs) acc = stepMs;
                    UpdateAis(frame);
                    if (state == GameState.Running && ais.Count < MaxAi)
                    {
                        aiTimer += frame;
                        if (aiTimer >= AiIntervalMs) { aiTimer -= AiIntervalMs; SpawnAi(); }
                    }
                }
                sb.AppendLine("阶段一 自动玩家 " + (f / 60.0).ToString("0.0") + " 秒，状态 " + state +
                    "，得分 " + score + "，长度 " + snake.Count + "，AI " + ais.Count);
                sb.AppendLine("  玩家头 " + snake[0].X + "," + snake[0].Y + "  最近食物距离 " + NearestFoodDist(snake[0]) +
                    "  玩家步数 " + dbgPlayerSteps);

                // 阶段二：直接塞满 15 名 AI，再跑 AI 逻辑
                ResetGame(true);
                for (int i = 0; i < MaxAi; i++) SpawnAi();
                sb.AppendLine("阶段二 起始 AI = " + ais.Count);
                for (f = 0; f < seconds * 60 && state == GameState.Running; f++)
                {
                    UpdateAis(frame);
                    aiTimer += frame;
                    if (aiTimer >= AiIntervalMs && ais.Count < MaxAi) { aiTimer -= AiIntervalMs; SpawnAi(); }
                    if (f % 3600 == 0)
                    {
                        string sample = "";
                        if (ais.Count > 0)
                            sample = "  AI0头=" + ais[0].Body[0].X + "," + ais[0].Body[0].Y +
                                " 距食物" + NearestFoodDist(ais[0].Body[0]);
                        sb.AppendLine("  t=" + (f / 60) + "s  AI=" + ais.Count + "  食物=" + foods.Count +
                            "  AI总长=" + AiTotalLen() + "  死亡=" + aiDeaths + "  AI步数=" + dbgAiSteps + sample);
                    }
                }
                sb.AppendLine("阶段二 结束 AI=" + ais.Count + "  死亡=" + aiDeaths + "  用时 " + sw.ElapsedMilliseconds + "ms");
                sb.AppendLine("运行状态 " + state);
            }
            catch (Exception ex)
            {
                sb.AppendLine("EXCEPTION " + ex.ToString());
            }
            try { File.WriteAllText(logPath, sb.ToString(), Encoding.UTF8); } catch { }
        }

        void AddDebugAi(int hx, int hy, Point d, int len)
        {
            AiSnake a = new AiSnake();
            a.Id = aiIdNext++;
            a.Dir = d;
            a.StepMs = 170;
            a.Acc = 0;
            a.Col = AiColor(a.Id);
            a.Name = "AI-" + ais.Count.ToString("00");
            for (int i = 0; i < len; i++)
            {
                Point p = new Point(hx - d.X * i, hy - d.Y * i);
                a.Body.Add(p);
                occ[IdxP(p)] = a.Id;
            }
            a.PrevHead = a.Body[0];
            ais.Add(a);
        }

        public void PrepareSnapshot(int mode)
        {
            if (mode == 0) { ResetGame(false); SnapCamera(); return; }

            int i;
            if (mode == 1)
            {
                ResetGame(true);
                snake.Clear();
                ais.Clear();
                aiIdNext = 2;
                int bx = 250;
                int by = 30;
                for (i = 0; i < 9; i++) snake.Add(new Point(bx + i, by));
                prevHead = new Point(bx + 1, by);
                dir = new Point(-1, 0);
                score = 120;
                level = 2;
                stepMs = 134;
                acc = stepMs * 0.45;
                best = 340;
                dirQueue.Clear();

                RebuildOcc();
                foods.Clear();
                foods.Add(new Point(bx - 9, by - 3));
                foods.Add(new Point(bx - 5, by + 5));
                foods.Add(new Point(bx + 3, by + 7));
                foods.Add(new Point(bx - 12, by + 2));

                AddDebugAi(268, 22, new Point(-1, 0), 9);
                AddDebugAi(236, 34, new Point(1, 0), 7);
                AddDebugAi(258, 42, new Point(0, -1), 6);
                AddDebugAi(238, 18, new Point(1, 0), 5);

                ripples.Add(new Ripple(CenterOf(new Point(bx - 9, by - 3)), Environment.TickCount - 260, Color.FromArgb(130, 250, 180)));
                state = GameState.Running;
                SnapCamera();
                return;
            }

            ResetGame(true);
            snake.Clear();
            ais.Clear();
            aiIdNext = 2;
            for (i = 0; i < 6; i++) snake.Add(new Point(250 + i, 30));
            prevHead = snake[0];
            dir = new Point(-1, 0);
            score = 250;
            best = 340;
            newRecord = true;
            state = GameState.Dead;
            acc = stepMs;
            RebuildOcc();
            AddDebugAi(262, 26, new Point(-1, 0), 8);
            AddDebugAi(240, 36, new Point(1, 0), 6);
            SnapCamera();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            SaveBest();
            try { if (snd != null) snd.Stop(); } catch { }
            base.OnFormClosing(e);
        }
    }
}
