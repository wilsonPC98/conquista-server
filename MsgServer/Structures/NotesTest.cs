// FoxConquer5517 - /autotest all: lee el block de notas C:\Juegos\COMANDOS-MAXPRO.txt, ejecuta CADA comando
// de las secciones 1-9e (clases, sets, disfraces, CPs, auras, efectos, personaje...) y lo muestra en la
// pantalla del juego ~5 s (abre Inventario con I / Estado con S mediante teclas simuladas en Windows).
// Verifica el resultado de cada prueba, cuenta los errores del servidor y al final investiga los fallos.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MsgServer.Network.GameServer.Handlers;
using MsgServer.Structures.Entities;
using ServerCore.Common;
using ServerCore.Common.Enums;
using ServerCore.Networking.Packets;

namespace MsgServer.Structures
{
    /// <summary>
    /// Control de la ventana del cliente (solo Windows): teclas, clic y LECTURA DE PANTALLA para saber si un panel
    /// esta abierto de verdad. Nada se hace "a ciegas": no se hace clic si la ventana Estado no esta abierta
    /// (un clic en el suelo haria caminar al personaje).
    /// Posiciones tomadas de ini\GUI.ini del cliente: Estado [0-131] x=0 y=65 262x500 (entra deslizandose, FlyDir=1),
    /// boton de equipo [131-1506] x=0 y=170 37x37, Inventario [0-153] pegado arriba a la derecha 270x502.
    /// </summary>
    internal static class WinInput
    {
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] private static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
        [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
        [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, [Out] int[] bits, ref BITMAPINFO bmi, uint usage);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public int biSize, biWidth, biHeight; public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPels, biYPels, biClrUsed, biClrImportant; public int c0;
        }

        private static IntPtr _hwnd = IntPtr.Zero;
        public static bool IsWindows { get { return RuntimeInformation.IsOSPlatform(OSPlatform.Windows); } }
        /// <summary>False si la pantalla no se puede leer (todo negro): entonces se trabaja con tiempos fijos.</summary>
        public static bool CanSee = true;

        public static bool Find()
        {
            _hwnd = IntPtr.Zero;
            if (!IsWindows) return false;
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        string n = p.ProcessName;
                        if (n.StartsWith("Conquer", StringComparison.OrdinalIgnoreCase) &&
                            n.IndexOf("Launcher", StringComparison.OrdinalIgnoreCase) < 0 &&
                            p.MainWindowHandle != IntPtr.Zero)
                        { _hwnd = p.MainWindowHandle; return true; }
                    }
                    catch { }
                }
            }
            catch { }
            return false;
        }

        private static bool Ready()
        {
            if (!IsWindows) return false;
            if (_hwnd == IntPtr.Zero || !IsWindow(_hwnd)) return Find();
            return true;
        }

        public static void Focus()
        {
            if (!Ready()) return;
            try
            {
                if (GetForegroundWindow() == _hwnd) return;      // ya tiene el foco: no tocar nada
                if (IsIconic(_hwnd)) ShowWindow(_hwnd, 9);
                keybd_event(0x12, 0, 0, UIntPtr.Zero);          // Alt: permite cambiar el foco desde otro proceso
                SetForegroundWindow(_hwnd);
                keybd_event(0x12, 0, 2, UIntPtr.Zero);
                System.Threading.Thread.Sleep(120);
            }
            catch { }
        }

        public static void Tap(char c)
        {
            if (!Ready()) return;
            byte vk, scan;
            switch (char.ToUpperInvariant(c))
            {
                case 'I': vk = 0x49; scan = 0x17; break;
                case 'S': vk = 0x53; scan = 0x1F; break;
                default: return;
            }
            try
            {
                Focus();
                keybd_event(vk, scan, 0, UIntPtr.Zero);
                System.Threading.Thread.Sleep(60);
                keybd_event(vk, scan, 2, UIntPtr.Zero);
            }
            catch { }
        }

        /// <summary>Clic en un punto de la ventana (pixeles del area del juego). Devuelve el raton a donde estaba.</summary>
        public static bool Click(int x, int y)
        {
            if (!Ready()) return false;
            try
            {
                Focus();
                var pt = new POINT { X = x, Y = y };
                ClientToScreen(_hwnd, ref pt);
                GetCursorPos(out POINT old);
                SetCursorPos(pt.X, pt.Y);
                System.Threading.Thread.Sleep(40);
                mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
                System.Threading.Thread.Sleep(50);
                mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
                System.Threading.Thread.Sleep(30);
                SetCursorPos(old.X, old.Y);
                return true;
            }
            catch { return false; }
        }

        public static int ClientWidth()
        {
            if (!Ready()) return 1920;
            RECT r; return GetClientRect(_hwnd, out r) && r.R > 0 ? r.R - r.L : 1920;
        }

        /// <summary>Copia de un rectangulo del area del juego (BGRA). null si no se pudo.</summary>
        public static int[] Grab(int x, int y, int w, int h)
        {
            if (!Ready()) return null;
            IntPtr scr = IntPtr.Zero, mem = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                var pt = new POINT { X = x, Y = y };
                ClientToScreen(_hwnd, ref pt);
                scr = GetDC(IntPtr.Zero);
                mem = CreateCompatibleDC(scr);
                bmp = CreateCompatibleBitmap(scr, w, h);
                old = SelectObject(mem, bmp);
                if (!BitBlt(mem, 0, 0, w, h, scr, pt.X, pt.Y, 0x00CC0020 | 0x40000000)) return null;
                SelectObject(mem, old); old = IntPtr.Zero;
                var bmi = new BITMAPINFO { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
                var px = new int[w * h];
                if (GetDIBits(mem, bmp, 0, (uint)h, px, ref bmi, 0) == 0) return null;
                return px;
            }
            catch { return null; }
            finally
            {
                try { if (old != IntPtr.Zero) SelectObject(mem, old); if (bmp != IntPtr.Zero) DeleteObject(bmp); if (mem != IntPtr.Zero) DeleteDC(mem); if (scr != IntPtr.Zero) ReleaseDC(IntPtr.Zero, scr); } catch { }
            }
        }

        // ---- firma de la ventana Estado (marco, titulo "Battle Power", Help/Close): x, y, R, G, B en pixeles del juego
        private static readonly int[][] StatusFrame =
        {
            new[]{73,94,11,41,57}, new[]{117,94,46,55,71}, new[]{135,94,16,53,79}, new[]{149,94,16,65,90}, new[]{109,505,24,52,63},
            new[]{69,511,24,48,63}, new[]{219,517,38,65,82}, new[]{231,529,38,63,85}, new[]{251,154,35,61,77}, new[]{249,232,35,61,77},
            new[]{251,308,38,66,85}, new[]{251,422,35,63,77}, new[]{160,97,99,89,57}, new[]{216,97,107,93,57}, new[]{182,103,35,64,79},
            new[]{228,109,33,51,71}, new[]{40,122,33,24,16}, new[]{48,166,33,59,77}, new[]{48,224,44,72,93}, new[]{44,402,25,41,55}
        };
        // ---- letras de la pagina de datos (Name:, Level:, Class: ...): si no estan, se ve la pagina de equipo
        private static readonly int[][] StatusText =
        {
            new[]{53,130,255,223,165}, new[]{63,136,198,178,140}, new[]{61,156,214,190,148}, new[]{53,177,214,195,156}, new[]{80,183,206,186,148},
            new[]{84,202,198,182,148}, new[]{80,205,239,207,165}, new[]{64,225,181,169,140}, new[]{85,228,247,219,165}, new[]{53,247,206,186,148},
            new[]{53,252,231,207,156}, new[]{71,271,206,182,140}, new[]{94,274,247,219,165}, new[]{55,292,247,215,165}
        };
        public const int EquipBtnX = 18, EquipBtnY = 65 + 170 + 18;

        private static double Match(int[] px, int w, int[][] sig, int tol)
        {
            int m = 0;
            foreach (var s in sig)
            {
                int v = px[s[1] * w + s[0]];
                int b = v & 0xFF, g = (v >> 8) & 0xFF, r = (v >> 16) & 0xFF;
                if (Math.Abs(r - s[2]) <= tol && Math.Abs(g - s[3]) <= tol && Math.Abs(b - s[4]) <= tol) m++;
            }
            return (double)m / sig.Length;
        }

        /// <summary>-1 = no se puede ver, 0 = Estado cerrado, 1 = abierto en Datos, 2 = abierto en Equipo.</summary>
        public static int StatusState()
        {
            int[] px = Grab(0, 0, 262, 565);
            if (px == null) { CanSee = false; return -1; }
            long sum = 0; for (int i = 0; i < px.Length; i += 97) sum += px[i] & 0xFFFFFF;
            if (sum == 0) { CanSee = false; return -1; }
            CanSee = true;
            if (Match(px, 262, StatusFrame, 26) < 0.6) return 0;
            return Match(px, 262, StatusText, 40) >= 0.45 ? 1 : 2;
        }

        // ---- firma del marco del Inventario (ventana [0-153] de GUI.ini, pegada arriba a la derecha, 270x502): x relativo al borde derecho
        private static readonly int[][] InventoryFrame =
        {
            new[]{162,472,55,78,99}, new[]{36,472,44,60,77}, new[]{202,472,55,75,93}, new[]{180,8,88,151,188}, new[]{188,8,78,143,179},
            new[]{170,10,84,146,186}, new[]{178,472,44,62,80}, new[]{182,8,92,154,186}, new[]{86,472,55,75,93}, new[]{180,6,93,155,186},
            new[]{178,8,92,154,188}, new[]{234,472,44,62,80}, new[]{76,472,44,62,80}, new[]{188,6,71,138,178}, new[]{190,10,75,144,182},
            new[]{230,472,44,62,80}, new[]{130,472,49,75,91}, new[]{228,472,44,62,80}, new[]{182,6,88,150,187}, new[]{212,472,44,62,80}
        };

        /// <summary>-1 = no se puede ver, 0 = Inventario cerrado, 1 = abierto (ya en su sitio).</summary>
        public static int InventoryState()
        {
            int w = ClientWidth();
            int[] px = Grab(Math.Max(0, w - 270), 0, 270, 502);
            if (px == null) return -1;
            return Match(px, 270, InventoryFrame, 34) >= 0.6 ? 1 : 0;
        }
    }

    public static partial class AutoTest
    {
        private const string NotesPath = @"C:\Juegos\COMANDOS-MAXPRO.txt";
        private static int ShowMs = 5000;
        private static bool _fast;   // /autotest all x1   // segundos por prueba (1s..5s), se cambia con /autotest all 3s

        private static readonly ConcurrentDictionary<uint, List<string>> Captures = new ConcurrentDictionary<uint, List<string>>();

        /// <summary>Llamado por Character.Send / Client.SendMessage: guarda lo que el servidor le contesta al personaje en prueba.</summary>
        public static void OnReply(Character me, string text)
        {
            if (me == null || text == null) return;
            if (Captures.TryGetValue(me.Identity, out List<string> l)) lock (l) l.Add(text);
        }

        private sealed class Snap
        {
            public uint Map; public uint Emoney, Silver; public ushort Prof; public byte Level; public int Bag, Equip;
        }

        private sealed class Step
        {
            public string Title, Cmd, After, Before, Show = "";
            public int Dwell = ShowMs;
            public bool Twice;
            public Func<Character, Snap, List<string>, string> Check;
        }

        private sealed class Result { public string Title; public bool Ok; public List<string> Causes = new List<string>(); }

        private static Snap TakeSnap(Character me)
        {
            return new Snap
            {
                Map = me.MapIdentity, Emoney = me.Emoney, Silver = me.Silver, Prof = me.Profession, Level = me.Level,
                Bag = me.Inventory.Items.Count, Equip = me.Equipment.Items.Count
            };
        }

        private static int ClassOf(int prof)
        {
            int c = prof / 10;
            return c == 10 ? 13 : c;   // 100/101 taoista = agua
        }

        private static string ClassName(int code)
        {
            switch (code)
            {
                case 1: return "trojan"; case 2: return "warrior"; case 4: return "archer"; case 5: return "ninja";
                case 6: return "monk"; case 13: return "water"; case 14: return "fire"; default: return null;
            }
        }

        private static int ClassCode(string name)
        {
            switch ((name ?? "").ToLowerInvariant())
            {
                case "trojan": return 1; case "warrior": return 2; case "archer": return 4; case "ninja": return 5;
                case "monk": return 6; case "water": case "taoist": return 13; case "fire": return 14; default: return -1;
            }
        }

        // ------------------------------------------------------------------ lectura del block de notas
        private static List<Step> BuildCommandSteps(string[] lines, string filter, out List<int> auras, out List<string> effects)
        {
            auras = new List<int>(); effects = new List<string>();
            var steps = new List<Step>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool inAuras = false, inEffects = false;
            var split = new Regex(@"\s{2,}");
            foreach (string raw in lines)
            {
                string line = raw.TrimEnd();
                if (Regex.IsMatch(line, @"^\s*10\)")) break;                       // solo secciones 1 a 9e
                string t = line.Trim();
                if (t.StartsWith("B) EFECTOS")) inAuras = false;
                if (t.Contains("Numeros (")) { inAuras = true; continue; }
                if (t.Contains("de esta lista")) { inEffects = true; continue; }
                if (t.StartsWith("NO escribas")) { inEffects = false; continue; }
                if (inAuras)
                {
                    foreach (Match m in Regex.Matches(t, @"\b(\d+)(?:-(\d+))?\b(?=\s+[A-Za-z]|\s*$)"))
                    {
                        int a = int.Parse(m.Groups[1].Value), b = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : a;
                        for (int n = a; n <= b && n < 200; n++) if (!auras.Contains(n)) auras.Add(n);
                    }
                    continue;
                }
                if (inEffects)
                {
                    var tk = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < tk.Length; i++)
                    {
                        if (i + 2 < tk.Length && tk[i + 1] == "...")
                        {
                            var m1 = Regex.Match(tk[i], @"^(.*?)(\d+)$"); var m2 = Regex.Match(tk[i + 2], @"^(.*?)(\d+)$");
                            if (m1.Success && m2.Success)
                                for (int n = int.Parse(m1.Groups[2].Value); n <= int.Parse(m2.Groups[2].Value); n++)
                                    effects.Add(m1.Groups[1].Value + n);
                            i += 2; continue;
                        }
                        if (tk[i] != "..." && !effects.Contains(tk[i])) effects.Add(tk[i]);
                    }
                    continue;
                }
                if (!t.StartsWith("/")) continue;
                foreach (string seg0 in split.Split(t))
                {
                    string seg = seg0.Trim();
                    if (!seg.StartsWith("/") || seg.Contains("<") || seg.Contains("Nombre") || seg.Contains("(") || seg.Length > 40) continue;
                    string name = seg.Split(' ')[0].ToLowerInvariant();
                    if (name == "/autotest" || name == "/attachstatus" || name == "/detachstatus" || name == "/addeffect") continue;
                    if (seg.Equals("/infinito off", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.Add(seg)) continue;
                    steps.Add(MakeStep(seg));
                }
            }
            effects.Insert(0, "angelwing");
            effects = effects.Distinct().ToList();
            if (!string.IsNullOrEmpty(filter)) steps = steps.Where(s => s.Cmd.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            return steps;
        }

        private static Step MakeStep(string cmd)
        {
            var p = cmd.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string name = p[0].ToLowerInvariant(); string a1 = p.Length > 1 ? p[1] : "";
            var st = new Step { Title = cmd, Cmd = cmd };
            if (cmd.StartsWith("/garments ") && a1 != "1") st.Before = "/cleargarments";
            switch (name)
            {
                case "/maxpro":
                    st.Show = "SE"; st.Dwell = _fast ? 800 : ShowMs * 2;
                    st.Check = (me, s, r) => ClassOf(me.Profession) != ClassCode(a1) ? "profesion=" + me.Profession + " (esperaba clase " + a1 + ")"
                        : me.Level != 140 ? "nivel=" + me.Level + " (esperaba 140)"
                        : me.Equipment.Items.Count < 5 ? "solo " + me.Equipment.Items.Count + " piezas equipadas" : null;
                    break;
                case "/maxall":
                    st.Show = "SE"; st.Dwell = _fast ? 800 : ShowMs * 2;
                    st.Check = (me, s, r) => (a1 != "" && ClassOf(me.Profession) != ClassCode(a1)) ? "profesion=" + me.Profession + " (esperaba clase " + a1 + ")"
                        : me.Level != 140 ? "nivel=" + me.Level + " (esperaba 140)"
                        : (me.Owner != null && me.Owner.VipLevel != 6) ? "VIP=" + me.Owner.VipLevel + " (esperaba 6)"
                        : me.Equipment.Items.Count < 5 ? "solo " + me.Equipment.Items.Count + " piezas equipadas" : null;
                    break;
                case "/pro":
                    st.Show = "S";
                    st.Check = (me, s, r) => me.Profession.ToString() != a1 ? "profesion=" + me.Profession + " (esperaba " + a1 + ")" : null;
                    break;
                case "/level":
                    st.Show = "S";
                    st.Check = (me, s, r) => me.Level.ToString() != a1 ? "nivel=" + me.Level + " (esperaba " + a1 + ")" : null;
                    break;
                case "/uplev": case "/awardexp": case "/awardexpball": case "/awardstudy": case "/superman":
                case "/userstatus": case "/life": case "/mana": case "/sp": case "/xp": case "/bless":
                    st.Show = "S";
                    if (name == "/life") st.Check = (me, s, r) => me.Life != me.MaxLife ? "vida " + me.Life + "/" + me.MaxLife : null;
                    if (name == "/mana") st.Check = (me, s, r) => me.Mana != me.MaxMana ? "mana " + me.Mana + "/" + me.MaxMana : null;
                    break;
                case "/setpro": case "/garments": case "/awarditem": case "/item":
                    st.Show = "I"; st.Check = (me, s, r) => me.Inventory.Items.Count <= s.Bag ? "la bolsa no recibio items (" + s.Bag + " -> " + me.Inventory.Items.Count + ")" : null;
                    break;
                case "/clearset": case "/cleargarments": case "/clearbag": case "/clearequip":
                    st.Show = "I"; st.Check = (me, s, r) => me.Inventory.Items.Count > s.Bag ? "la bolsa crecio (" + s.Bag + " -> " + me.Inventory.Items.Count + ")" : null;
                    break;
                case "/bag": st.Show = "I"; break;
                case "/cps":
                    st.Show = "I";
                    st.Check = (me, s, r) => me.Emoney.ToString() != a1 ? "CPs=" + me.Emoney + " (esperaba " + a1 + ")" : null;
                    break;
                case "/emoney":
                    st.Show = "I"; st.Check = (me, s, r) => me.Emoney < s.Emoney ? "los CPs bajaron" : null; break;
                case "/money":
                    st.Show = "I"; st.Check = (me, s, r) => me.Silver < s.Silver ? "el oro bajo" : null; break;
                case "/chgmap":   // se prueba "en el mismo sitio": mismo mapa y casilla actuales, el personaje no se desplaza (ver RunStep)
                    st.Check = (me, s, r) => me.MapIdentity != s.Map ? "mapa=" + me.MapIdentity + " (esperaba " + s.Map + ")" : null; break;
                case "/infinito":
                    st.After = "/infinito off"; st.Check = (me, s, r) => !me.Infinite ? "modo infinito no quedo activo" : null; break;
                case "/state":
                    if (a1 == "invisible") st.After = "/state visible"; break;
            }
            return st;
        }

        // ------------------------------------------------------------------ utilidades
        private static async Task Wait(Character me, int ms)
        {
            for (int t = 0; t < ms && Active(me); t += 250) await Task.Delay(Math.Min(250, ms - t));
        }

        // ------------------------------------------------------------------ paneles del cliente (con verificacion en pantalla)
        private static readonly List<string> PanelNotes = new List<string>();

        private static async Task<bool> Until(Func<bool> cond, int ms)
        {
            for (int t = 0; t <= ms; t += 60) { if (cond()) return true; await Task.Delay(60); }
            return cond();
        }

        /// <summary>Deja la ventana Estado abierta (open=true) o cerrada. Comprueba en pantalla; reintenta una vez.</summary>
        private static async Task<bool> SetStatus(bool open)
        {
            if (!WinInput.CanSee) { WinInput.Tap('S'); await Task.Delay(open ? 900 : 300); return true; }   // sin vista: tiempos fijos
            for (int intento = 0; intento < 2; intento++)
            {
                int st = WinInput.StatusState();
                if (st < 0) { WinInput.Tap('S'); await Task.Delay(open ? 900 : 300); return true; }
                if ((st > 0) == open) return true;
                WinInput.Tap('S');
                // entra deslizandose desde la izquierda: se espera a que este completa antes de seguir
                if (await Until(() => (WinInput.StatusState() > 0) == open, 1500)) return true;
            }
            return false;
        }

        private static async Task<bool> ShowEquipTab()
        {
            if (!WinInput.CanSee) { WinInput.Click(WinInput.EquipBtnX, WinInput.EquipBtnY); await Task.Delay(150); return true; }
            for (int intento = 0; intento < 4; intento++)
            {
                int st = WinInput.StatusState();
                if (st == 2) return true;
                if (st != 1) { await Task.Delay(150); continue; }   // NUNCA clic si Estado no esta abierto: el clic caeria en el suelo y el PJ caminaria
                WinInput.Click(WinInput.EquipBtnX, WinInput.EquipBtnY);
                if (await Until(() => WinInput.StatusState() == 2, 700)) return true;
            }
            return false;
        }

        private static async Task<bool> SetInventory(bool open)
        {
            if (!WinInput.CanSee) { WinInput.Tap('I'); await Task.Delay(open ? 700 : 300); return true; }
            for (int intento = 0; intento < 2; intento++)
            {
                int st = WinInput.InventoryState();
                if (st < 0) { WinInput.Tap('I'); await Task.Delay(open ? 700 : 300); return true; }
                if ((st == 1) == open) return true;
                WinInput.Tap('I');
                if (await Until(() => (WinInput.InventoryState() == 1) == open, 1500)) return true;
            }
            return false;
        }

        /// <summary>Comprueba al inicio que la lectura de pantalla de la ventana Estado funciona; si no, modo de tiempos fijos.</summary>
        private static async Task Calibrate()
        {
            WinInput.CanSee = true;
            int st = WinInput.StatusState();
            if (st < 0) return;                                           // no se puede leer: tiempos fijos
            if (st > 0) { await SetStatus(false); return; }               // estaba abierta y se reconoce: se cierra
            WinInput.Tap('S');
            if (await Until(() => WinInput.StatusState() > 0, 1800)) { await SetStatus(false); return; }
            WinInput.CanSee = false;                                      // la firma no coincide en este equipo
            WinInput.Tap('S'); await Task.Delay(400);                     // cerrar la que se abrio
        }

        private static async Task ShowPanels(Character me, string keys, int ms)
        {
            if (string.IsNullOrEmpty(keys) || !Active(me)) { await Wait(me, ms); return; }
            if (keys == "SE")   // Estado -> (0.3 s) -> pestana Equipo -> (0.5 s) -> cerrar
            {
                if (!await SetStatus(true)) PanelNotes.Add("no se pudo abrir Estado (S)");
                await Wait(me, _fast ? 300 : ms / 2);
                if (Active(me) && !await ShowEquipTab()) PanelNotes.Add("no se pudo mostrar la pestana de equipo");
                await Wait(me, _fast ? 500 : ms / 2);
                if (!await SetStatus(false)) PanelNotes.Add("no se pudo cerrar Estado (S)");
                return;
            }
            if (keys == "S")
            {
                if (!await SetStatus(true)) PanelNotes.Add("no se pudo abrir Estado (S)");
                await Wait(me, ms);
                if (!await SetStatus(false)) PanelNotes.Add("no se pudo cerrar Estado (S)");
                return;
            }
            if (keys == "I")
            {
                if (!await SetInventory(true)) PanelNotes.Add("no se pudo abrir Inventario (I)");
                await Wait(me, ms);
                if (!await SetInventory(false)) PanelNotes.Add("no se pudo cerrar Inventario (I)");
                return;
            }
            await Wait(me, ms);
        }

        private static readonly string[] BadWords = { "failed", "fallo", "error", "exception", "invalid", "no se pudo", "no existe", "unknown" };

        private static bool IsBad(string s)
        {
            if (string.IsNullOrEmpty(s) || s.StartsWith("[TEST") || s.StartsWith("[AUTOTEST]")) return false;
            return BadWords.Any(w => s.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static List<string> ErrorsSince(long before)
        {
            long n = LogWriter.ErrorCount - before;
            if (n <= 0) return new List<string>();
            return LogWriter.RecentErrors.Reverse().Take((int)Math.Min(n, 20))
                .Where(e => e.IndexOf("Warehouse.IsFull", StringComparison.OrdinalIgnoreCase) < 0)   // error conocido de login, no es de la prueba
                .Select(e => e.Split('\n')[0].Trim()).ToList();
        }

        private static void Run(Character me, string cmd)
        {
            Handlers.PerformCommand(me.Owner, new MsgTalk(cmd, ChatTone.TALK));
        }

        // ------------------------------------------------------------------ ejecucion
        private static async Task<Result> RunStep(Character me, Step st, int idx, int total, Func<Task> custom = null)
        {
            var res = new Result { Title = st.Title };
            var cap = new List<string>();
            Say(me, string.Format("[TEST {0}/{1}] {2}", idx, total, st.Title));
            Captures[me.Identity] = cap;
            long e0 = LogWriter.ErrorCount;
            Snap snap = null; string err = null;
            uint posMap = me.MapIdentity; ushort posX = me.MapX, posY = me.MapY;
            if (st.Before != null) { try { Run(me, st.Before); } catch { } await Task.Delay(300); }
            try { snap = TakeSnap(me); } catch { }
            try
            {
                if (custom != null) await custom();
                else if (st.Cmd.StartsWith("/chgmap")) Run(me, "/chgmap " + me.MapIdentity + " " + me.MapX + " " + me.MapY);
                else Run(me, st.Cmd);
            }
            catch (Exception ex) { err = "excepcion: " + ex.GetType().Name + ": " + ex.Message; }
            // el cliente necesita tiempo para recibir el equipo nuevo ANTES de abrir Estado (si no, enseña el de la clase anterior)
            await Task.Delay(st.Show == "SE" ? (_fast ? 400 : 800) : (_fast ? 150 : 600));   // que el cliente reciba el equipo/datos nuevos
            // ningun comando debe mover al personaje (salvo las subpruebas de viaje): si lo movio, se devuelve y queda anotado
            if (custom == null && me.Owner != null && (me.MapIdentity != posMap || me.MapX != posX || me.MapY != posY))
            {
                res.Causes.Add("el comando movio al personaje a mapa " + me.MapIdentity + " (" + me.MapX + "," + me.MapY + "); se devolvio a (" + posX + "," + posY + ")");
                await Teleport(me, posX, posY, posMap);
                await Task.Delay(300);
            }
            if (err != null) res.Causes.Add(err);
            try
            {
                string c = st.Check != null && snap != null ? st.Check(me, snap, cap) : null;
                if (c != null) res.Causes.Add("verificacion: " + c);
            }
            catch (Exception ex) { res.Causes.Add("verificacion fallo: " + ex.Message); }
            string[] replies; lock (cap) replies = cap.ToArray();
            foreach (string r in replies) if (IsBad(r)) res.Causes.Add("respuesta del servidor: " + r);
            if (custom != null)
                foreach (string r in replies)
                {
                    var m = Regex.Match(r, @"FALLO=(\d+)");
                    if (m.Success && m.Groups[1].Value != "0") res.Causes.Add("subprueba: " + r);
                }

            if (custom == null)
            {
                PanelNotes.Clear();
                await ShowPanels(me, st.Show, st.Dwell);
                foreach (string pn in PanelNotes) res.Causes.Add("pantalla: " + pn);
                if (st.Twice && Active(me)) { Run(me, st.Cmd); await Wait(me, st.Dwell); }
                if (st.After != null) { try { Run(me, st.After); } catch { } }
            }
            foreach (string e in ErrorsSince(e0)) res.Causes.Add("error en el log del servidor: " + e);
            Captures.TryRemove(me.Identity, out List<string> _);
            res.Ok = res.Causes.Count == 0;
            Say(me, "[TEST " + idx + "/" + total + "] " + (res.Ok ? "OK" : "FALLO") + ": " + st.Title);
            return res;
        }

        private static async Task RunAllAsync(Character me, string filter)
        {
            if (!File.Exists(NotesPath)) { Say(me, "[AUTOTEST] No encuentro " + NotesPath + " (debe estar siempre ahi)."); return; }
            string[] lines = File.ReadAllLines(NotesPath, Encoding.UTF8);
            ShowMs = 5000; _fast = false; StepDelayMs = 450; BoothShowTicks = 10;
            var words = new List<string>(); bool noMove = false;
            foreach (string w in (filter ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var ms = Regex.Match(w, @"^([1-5])s$", RegexOptions.IgnoreCase);
                if (ms.Success) ShowMs = int.Parse(ms.Groups[1].Value) * 1000;
                else if (w.Equals("x1", StringComparison.OrdinalIgnoreCase)) _fast = true;
                else if (w.Equals("sinmover", StringComparison.OrdinalIgnoreCase)) noMove = true;
                else words.Add(w);
            }
            if (_fast) { ShowMs = 500; StepDelayMs = 150; BoothShowTicks = 1; }   // x1: todo 0.5 s, mapas 0.3 s
            string f = string.Join(" ", words);
            string fl = f.ToLowerInvariant();
            bool onlyAuras = fl == "auras" || fl == "aura", onlyEffects = fl == "efectos" || fl == "efecto", onlySubs = fl == "pruebas";
            bool all = f == "" ;
            var cmdSteps = BuildCommandSteps(lines, (all || onlyAuras || onlyEffects || onlySubs) ? "" : f, out List<int> auras, out List<string> effects);
            var steps = new List<Step>();
            if (all || (!onlyAuras && !onlyEffects && !onlySubs)) steps.AddRange(cmdSteps);
            if (all || onlyAuras)
                foreach (int n in auras)
                    steps.Add(new Step
                    {
                        Title = "Halo/aura " + n + " (/attachstatus " + n + ")", Cmd = "/attachstatus " + n + " 12", After = "/detachstatus " + n,
                        Check = (m, s, r) => r.Any(x => x.IndexOf("OK", StringComparison.Ordinal) >= 0 && x.IndexOf("attachstatus", StringComparison.OrdinalIgnoreCase) >= 0) ? null : "el servidor no confirmo OK al poner el estado"
                    });
            if (all || onlyEffects)
                foreach (string n in effects)
                    steps.Add(new Step { Title = "Efecto /addeffect " + n, Cmd = "/addeffect " + n, Twice = !_fast, Dwell = _fast ? 500 : ShowMs / 2 });

            var subs = new List<KeyValuePair<string, Func<Task>>>();
            if (all || onlySubs)
            {
                if (!noMove) subs.Add(new KeyValuePair<string, Func<Task>>("/autotest (portales)", () => RunAsync(me, DefaultMaps.ToList())));
                if (!noMove) subs.Add(new KeyValuePair<string, Func<Task>>("/autotest shop", () => RunShopAsync(me)));
                subs.Add(new KeyValuePair<string, Func<Task>>("/autotest mall", () => RunMallAsync(me)));
                if (!noMove) subs.Add(new KeyValuePair<string, Func<Task>>("/autotest booth", () => RunBoothAsync(me)));
            }
            int total = steps.Count + subs.Count;
            if (total == 0) { Say(me, "[AUTOTEST] Nada que probar con ese filtro: " + f); return; }

            bool win = WinInput.Find();
            uint homeMap = me.MapIdentity; ushort homeX = me.MapX, homeY = me.MapY;
            uint eBefore = me.Emoney, sBefore = me.Silver; byte lvBefore = me.Level; int clsBefore = ClassOf(me.Profession);
            Say(me, string.Format("[AUTOTEST] TODO: {0} pruebas del block de notas ({1}). Cada una ~" + (ShowMs / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " s en pantalla. {2}",
                total, NotesPath, win ? "Ventana del juego encontrada: abro Inventario (I) y Estado (S) solo." : "No encontre la ventana del juego: se ejecuta igual, pero abre I / S a mano para verlas."));
            Say(me, "[AUTOTEST] OJO: esto cambia tu equipo, bolsa, nivel y CPs; al final te deja otra vez tu clase (" + (ClassName(clsBefore) ?? "actual") + ") y tus CPs/oro. /autotest stop lo corta.");
            await Wait(me, 3000);
            if (win)
            {
                // punto de partida conocido: Estado e Inventario cerrados
                await Calibrate();
                if (WinInput.CanSee) await SetInventory(false);
                Say(me, WinInput.CanSee ? "[AUTOTEST] Leo la pantalla del juego: cada panel se comprueba antes de seguir."
                                        : "[AUTOTEST] No puedo leer la pantalla del juego (pantalla completa exclusiva?): uso tiempos fijos.");
            }

            var results = new List<Result>(); int idx = 0;
            var started = DateTime.Now;
            foreach (var st in steps)
            {
                if (!Active(me)) break;
                results.Add(await RunStep(me, st, ++idx, total));
            }
            foreach (var sub in subs)
            {
                if (!Active(me)) break;
                try { Run(me, "/clearbag"); } catch { }
                results.Add(await RunStep(me, new Step { Title = sub.Key }, ++idx, total, sub.Value));
            }

            // ---- restaurar
            bool stopped = !Active(me);
            bool offline = me.Owner == null || me.Map == null;
            if (offline)
            {
                // el jugador salio del juego: no se toca nada mas del personaje (ya se guardo al salir)
                try { ServerKernel.Log.SaveLog("[AUTOTEST] El jugador salio del juego en la prueba " + idx + ": se detiene sin restaurar.", true, "autotest", LogType.MESSAGE); } catch { }
            }
            try
            {
                if (!offline)
                {
                    if (win) { try { await SetStatus(false); await SetInventory(false); } catch { } }
                    Run(me, "/infinito off"); Run(me, "/state visible");
                    if (ClassName(clsBefore) != null) { Run(me, "/maxpro " + ClassName(clsBefore)); }
                    if (me.Level != lvBefore) Run(me, "/level " + lvBefore);
                    me.Emoney = eBefore; me.Silver = sBefore;
                    if (me.MapIdentity != homeMap || me.MapX != homeX || me.MapY != homeY) await Teleport(me, homeX, homeY, homeMap);
                }
            }
            catch (Exception ex) { Say(me, "[AUTOTEST] No pude restaurar todo: " + ex.Message); }

            // ---- informe + investigacion de fallos
            int ok = results.Count(r => r.Ok), fail = results.Count - ok;
            var sb = new StringBuilder();
            sb.AppendLine("INFORME /autotest all  " + started.ToString("yyyy-MM-dd HH:mm:ss") + "  (duracion " + (DateTime.Now - started).ToString(@"hh\:mm\:ss") + ")");
            sb.AppendLine("Personaje: " + me.Name + "   Notas: " + NotesPath + (stopped ? "   (DETENIDA antes de terminar)" : ""));
            sb.AppendLine("Pruebas ejecutadas: " + results.Count + " de " + total + "   OK=" + ok + "   FALLO=" + fail);
            sb.AppendLine(new string('=', 70));
            foreach (var r in results)
            {
                sb.AppendLine((r.Ok ? "OK     " : "FALLO  ") + r.Title);
                foreach (string c in r.Causes) sb.AppendLine("         -> " + c);
            }
            string path = null;
            try
            {
                string dir = Directory.Exists(@"C:\Juegos") ? @"C:\Juegos" : AppContext.BaseDirectory;
                path = Path.Combine(dir, "autotest-reporte-" + started.ToString("yyyyMMdd-HHmmss") + ".txt");
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch { }
            try { ServerKernel.Log.SaveLog(sb.ToString(), false, "autotest", LogType.MESSAGE); } catch { }

            Say(me, string.Format("[AUTOTEST] TODO FIN: OK={0} FALLO={1} de {2}.{3}", ok, fail, results.Count, stopped ? " (detenida)" : ""));
            int shown = 0;
            foreach (var r in results.Where(x => !x.Ok))
            {
                if (++shown > 12) { Say(me, "[AUTOTEST] ... y " + (fail - 12) + " fallos mas en el informe."); break; }
                Say(me, "[AUTOTEST] FALLO: " + r.Title + " => " + r.Causes.First());
            }
            if (path != null) Say(me, "[AUTOTEST] Informe completo con causas: " + path);
            _fast = false; ShowMs = 5000; StepDelayMs = 450; BoothShowTicks = 10;
        }
    }
}
