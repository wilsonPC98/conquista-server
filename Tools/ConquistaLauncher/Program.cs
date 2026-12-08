using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ConquistaLauncher
{
    internal static class Program
    {
        private const uint CREATE_SUSPENDED = 0x00000004;
        private const uint PAGE_EXECUTE_READWRITE = 0x40;
        private const uint MEM_COMMIT_RESERVE = 0x1000 | 0x2000;
        private const uint MEM_RELEASE = 0x8000;
        private const uint PAGE_READWRITE = 0x04;
        private const uint CONTEXT_FULL_X86 = 0x10007;
        private const uint INFINITE = 0xFFFFFFFF;

        [StructLayout(LayoutKind.Sequential)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX;
            public int dwY;
            public int dwXSize;
            public int dwYSize;
            public int dwXCountChars;
            public int dwYCountChars;
            public int dwFillAttribute;
            public int dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct FLOATING_SAVE_AREA
        {
            public uint ControlWord;
            public uint StatusWord;
            public uint TagWord;
            public uint ErrorOffset;
            public uint ErrorSelector;
            public uint DataOffset;
            public uint DataSelector;
            public fixed byte RegisterArea[80];
            public uint Cr0NpxState;
        }

        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct CONTEXT
        {
            public uint ContextFlags;
            public uint Dr0;
            public uint Dr1;
            public uint Dr2;
            public uint Dr3;
            public uint Dr6;
            public uint Dr7;
            public FLOATING_SAVE_AREA FloatSave;
            public uint SegGs;
            public uint SegFs;
            public uint SegEs;
            public uint SegDs;
            public uint Edi;
            public uint Esi;
            public uint Ebx;
            public uint Edx;
            public uint Ecx;
            public uint Eax;
            public uint Ebp;
            public uint Eip;
            public uint SegCs;
            public uint EFlags;
            public uint Esp;
            public uint SegSs;
            public fixed byte ExtendedRegisters[512];
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcessW(
            string lpApplicationName,
            string lpCommandLine,
            IntPtr lpProcessAttributes,
            IntPtr lpThreadAttributes,
            bool bInheritHandles,
            uint dwCreationFlags,
            IntPtr lpEnvironment,
            string lpCurrentDirectory,
            ref STARTUPINFO lpStartupInfo,
            out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetThreadContext(IntPtr hThread, ref CONTEXT lpContext);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern int SuspendThread(IntPtr hThread);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern int ResumeThread(IntPtr hThread);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadProcessMemory(
            IntPtr hProcess,
            IntPtr lpBaseAddress,
            byte[] lpBuffer,
            int nSize,
            out int lpNumberOfBytesRead);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteProcessMemory(
            IntPtr hProcess,
            IntPtr lpBaseAddress,
            byte[] lpBuffer,
            int nSize,
            out int lpNumberOfBytesWritten);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualProtectEx(
            IntPtr hProcess,
            IntPtr lpAddress,
            uint dwSize,
            uint flNewProtect,
            out uint lpflOldProtect);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FlushInstructionCache(
            IntPtr hProcess,
            IntPtr lpBaseAddress,
            uint dwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAllocEx(
            IntPtr hProcess,
            IntPtr lpAddress,
            uint dwSize,
            uint flAllocationType,
            uint flProtect);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualFreeEx(
            IntPtr hProcess,
            IntPtr lpAddress,
            uint dwSize,
            uint dwFreeType);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateRemoteThread(
            IntPtr hProcess,
            IntPtr lpThreadAttributes,
            uint dwStackSize,
            IntPtr lpStartAddress,
            IntPtr lpParameter,
            uint dwCreationFlags,
            out uint lpThreadId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeThread(IntPtr hThread, out uint lpExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern IntPtr GetModuleHandleA(string lpModuleName);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string lpProcName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

        [STAThread]
        private static int Main(string[] args)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string logPath = Path.Combine(baseDir, "conquistalauncher.log");
            var log = new StringBuilder();

            Action<string> appendLog = msg =>
            {
                string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss.fff}] {1}", DateTime.Now, msg);
                log.AppendLine(line);
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
            };

            bool interactiveDialog = args.Length == 0;
            string targetExeName = args.Length > 0 ? args[0] : "Conquer.exe";
            string targetArgs = args.Length > 1 ? args[1] : "blacknull";
            string exePath = Path.IsPathRooted(targetExeName) ? targetExeName : Path.Combine(baseDir, targetExeName);

            if (!File.Exists(exePath))
            {
                string err = "No se encontrÃ³ el ejecutable del cliente: " + exePath;
                appendLog("ERROR: " + err);
                if (interactiveDialog)
                    MessageBox.Show(err, "Conquista Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }

            appendLog("Launching suspended: " + exePath + " " + targetArgs);

            var si = new STARTUPINFO();
            si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
            PROCESS_INFORMATION pi;
            string cmdLine = "\"" + exePath + "\" " + targetArgs;

            if (!CreateProcessW(
                    exePath,
                    cmdLine,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    false,
                    CREATE_SUSPENDED,
                    IntPtr.Zero,
                    Path.GetDirectoryName(exePath),
                    ref si,
                    out pi))
            {
                int winErr = Marshal.GetLastWin32Error();
                string err = "CreateProcessW fallÃ³ con error Win32 " + winErr;
                appendLog("ERROR: " + err);
                if (interactiveDialog)
                    MessageBox.Show(err, "Conquista Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }

            bool parked = false;
            IntPtr entryAddress = IntPtr.Zero;
            byte[] originalBytes = new byte[2];
            uint oldProtect = 0;

            try
            {
                var ctx = new CONTEXT { ContextFlags = CONTEXT_FULL_X86 };
                if (!GetThreadContext(pi.hThread, ref ctx))
                    throw new InvalidOperationException("GetThreadContext inicial fallÃ³: " + Marshal.GetLastWin32Error());

                // On 32-bit Windows CREATE_SUSPENDED, Eax holds the image EntryPoint VA while
                // Eip starts at ntdll!RtlUserThreadStart. Parking an EB FE loop at EntryPoint
                // lets Windows complete ntdll/kernel32 loader initialization safely before
                // executing Conquer.exe code.
                entryAddress = new IntPtr(unchecked((int)ctx.Eax));
                appendLog(string.Format("Process PID={0}, Initial EIP=0x{1:X8}, EntryPoint(EAX)=0x{2:X8}",
                    pi.dwProcessId, ctx.Eip, ctx.Eax));

                int bytesRead;
                if (!ReadProcessMemory(pi.hProcess, entryAddress, originalBytes, 2, out bytesRead) || bytesRead != 2)
                    throw new InvalidOperationException("ReadProcessMemory en EntryPoint fallÃ³: " + Marshal.GetLastWin32Error());

                if (!VirtualProtectEx(pi.hProcess, entryAddress, 2, PAGE_EXECUTE_READWRITE, out oldProtect))
                    throw new InvalidOperationException("VirtualProtectEx fallÃ³: " + Marshal.GetLastWin32Error());

                byte[] infiniteLoop = new byte[] { 0xEB, 0xFE };
                int bytesWritten;
                if (!WriteProcessMemory(pi.hProcess, entryAddress, infiniteLoop, 2, out bytesWritten) || bytesWritten != 2)
                    throw new InvalidOperationException("WriteProcessMemory(EB FE) fallÃ³: " + Marshal.GetLastWin32Error());

                FlushInstructionCache(pi.hProcess, entryAddress, 2);
                parked = true;

                if (ResumeThread(pi.hThread) < 0)
                    throw new InvalidOperationException("ResumeThread(init) fallÃ³: " + Marshal.GetLastWin32Error());

                var sw = Stopwatch.StartNew();
                bool reachedEntry = false;
                while (sw.ElapsedMilliseconds < 10000)
                {
                    Thread.Sleep(5);
                    if (SuspendThread(pi.hThread) < 0)
                        throw new InvalidOperationException("SuspendThread(poll) fallÃ³: " + Marshal.GetLastWin32Error());

                    ctx.ContextFlags = CONTEXT_FULL_X86;
                    if (!GetThreadContext(pi.hThread, ref ctx))
                    {
                        ResumeThread(pi.hThread);
                        throw new InvalidOperationException("GetThreadContext(poll) fallÃ³: " + Marshal.GetLastWin32Error());
                    }

                    if (ctx.Eip == unchecked((uint)entryAddress.ToInt32()))
                    {
                        reachedEntry = true;
                        break;
                    }

                    ResumeThread(pi.hThread);
                }

                if (!reachedEntry)
                    throw new TimeoutException("Conquer.exe no alcanzÃ³ el EntryPoint antes de 10s (Ãºltimo EIP=0x" + ctx.Eip.ToString("X8") + ").");

                appendLog(string.Format("Parked safely at EntryPoint 0x{0:X8} in {1} ms.", ctx.Eip, sw.ElapsedMilliseconds));

                var dllSpecs = new[]
                {
                    new { Name = "COHook.dll", Required = true },
                    new { Name = "COFlashFixer.dll", Required = true }
                };

                var injected = new List<string>();
                foreach (var spec in dllSpecs)
                {
                    string dllPath = Path.Combine(baseDir, spec.Name);
                    if (!File.Exists(dllPath))
                    {
                        appendLog("Skipping missing optional DLL: " + spec.Name);
                        continue;
                    }

                    if (InjectDll(pi.hProcess, dllPath, spec.Required, appendLog))
                        injected.Add(spec.Name);
                }

                PatchLocalhostChecks(pi.hProcess, appendLog);

                // Restore EntryPoint bytes before resuming main thread.
                if (!WriteProcessMemory(pi.hProcess, entryAddress, originalBytes, 2, out bytesWritten) || bytesWritten != 2)
                    throw new InvalidOperationException("Restaurar bytes de EntryPoint fallÃ³: " + Marshal.GetLastWin32Error());

                uint ignored;
                VirtualProtectEx(pi.hProcess, entryAddress, 2, oldProtect, out ignored);
                FlushInstructionCache(pi.hProcess, entryAddress, 2);
                parked = false;

                if (ResumeThread(pi.hThread) < 0)
                    throw new InvalidOperationException("ResumeThread(final) fallÃ³: " + Marshal.GetLastWin32Error());

                appendLog("Resumed Conquer.exe cleanly. Injected DLLs: " + string.Join(", ", injected.ToArray()));
                if (interactiveDialog)
                {
                    EnterHelper.Start((uint)pi.dwProcessId, pi.hProcess, baseDir);
                    var runSw = Stopwatch.StartNew();
                    bool flashPatched = false;
                    while (!flashPatched && WaitForSingleObject(pi.hProcess, 200) == 0x00000102)
                    {
                        flashPatched = FlashPatcher.TryPatch(pi.hProcess, appendLog);
                    }
                    WaitForSingleObject(pi.hProcess, INFINITE);
                    uint procExit = 0;
                    GetExitCodeProcess(pi.hProcess, out procExit);
                    appendLog(string.Format("Conquer.exe exited with code 0x{0:X8} after {1} ms.", procExit, runSw.ElapsedMilliseconds));
                    if (procExit != 0)
                        LogLatestClientDebug(Path.GetDirectoryName(exePath), appendLog);
                }
                return 0;
            }
            catch (Exception ex)
            {
                appendLog("FATAL: " + ex);
                if (parked)
                {
                    try { TerminateProcess(pi.hProcess, 1); } catch { }
                }
                if (interactiveDialog)
                    MessageBox.Show("Error al iniciar Conquista:\n\n" + ex.Message, "Conquista Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            finally
            {
                if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
                if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
            }
        }

        // Pulsar Enter en la pantalla de login equivale a pulsar el boton "Enter".
        // Se considera "login" mientras el cliente no tiene conexion establecida con el MsgServer.
        private static class EnterHelper
        {
            [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
            [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
            [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
            [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
            [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
            [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
            [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT p);
            [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
            [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
            [DllImport("iphlpapi.dll", SetLastError = true)]
            private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int af, int tableClass, int reserved);

            private static bool HasGameConnection(uint pid, int port)
            {
                int size = 0;
                GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2, 5, 0);
                if (size <= 0) return false;
                IntPtr buf = Marshal.AllocHGlobal(size);
                try
                {
                    if (GetExtendedTcpTable(buf, ref size, false, 2, 5, 0) != 0) return false;
                    int count = Marshal.ReadInt32(buf);
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr row = new IntPtr(buf.ToInt64() + 4 + i * 24);
                        uint state = (uint)Marshal.ReadInt32(row, 0);
                        uint rport = (uint)Marshal.ReadInt32(row, 12);
                        uint owner = (uint)Marshal.ReadInt32(row, 20);
                        int remotePort = (int)(((rport & 0xFF) << 8) | ((rport >> 8) & 0xFF));
                        if (owner == pid && state == 5 && remotePort == port) return true;
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
                return false;
            }

            private static void Note(string dir, string msg)
            {
                try { File.AppendAllText(Path.Combine(dir, "enterhelper.log"), DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + Environment.NewLine); } catch { }
            }

            public static void Start(uint pid, IntPtr hProcess, string baseDir)
            {
                double relX = 0.650, relY = 0.947;
                int gamePort = 5816;
                try
                {
                    string cfg = Path.Combine(baseDir, "config.json");
                    if (File.Exists(cfg))
                    {
                        var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(cfg), "\"GamePort\"\\s*:\\s*(\\d+)");
                        if (m.Success) gamePort = int.Parse(m.Groups[1].Value);
                    }
                    string cal = Path.Combine(baseDir, "enterclick.txt");
                    if (File.Exists(cal))
                    {
                        foreach (string line in File.ReadAllLines(cal))
                        {
                            string[] kv = line.Split('=');
                            if (kv.Length != 2) continue;
                            double v;
                            if (!double.TryParse(kv[1].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) continue;
                            if (kv[0].Trim().ToUpperInvariant() == "X") relX = v;
                            if (kv[0].Trim().ToUpperInvariant() == "Y") relY = v;
                        }
                    }
                }
                catch { }

                var t = new Thread(() =>
                {
                    bool wasDown = false;
                    DateTime last = DateTime.MinValue;
                    while (WaitForSingleObject(hProcess, 0) == 0x00000102)
                    {
                        Thread.Sleep(25);
                        bool down = (GetAsyncKeyState(0x0D) & 0x8000) != 0;
                        if (down && !wasDown && (DateTime.Now - last).TotalSeconds > 4)
                        {
                            try
                            {
                                IntPtr fg = GetForegroundWindow();
                                uint fpid;
                                GetWindowThreadProcessId(fg, out fpid);
                                if (fpid == pid && !HasGameConnection(pid, gamePort))
                                {
                                    RECT r;
                                    GetClientRect(fg, out r);
                                    var pt = new POINT { X = (int)(r.Right * relX), Y = (int)(r.Bottom * relY) };
                                    ClientToScreen(fg, ref pt);
                                    // Esperar a que se suelte Enter y "mover" el mouse de verdad para que el juego registre el hover
                                    while ((GetAsyncKeyState(0x0D) & 0x8000) != 0) Thread.Sleep(10);
                                    SetCursorPos(pt.X - 6, pt.Y - 3);
                                    Thread.Sleep(60);
                                    mouse_event(0x0001, 2, 1, 0, UIntPtr.Zero);
                                    Thread.Sleep(60);
                                    mouse_event(0x0001, 2, 1, 0, UIntPtr.Zero);
                                    Thread.Sleep(60);
                                    SetCursorPos(pt.X, pt.Y);
                                    Thread.Sleep(150);
                                    mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
                                    Thread.Sleep(90);
                                    mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
                                    last = DateTime.Now;
                                    Note(baseDir, "Enter -> clic en login (" + pt.X + "," + pt.Y + ") cliente " + r.Right + "x" + r.Bottom);
                                }
                            }
                            catch (Exception ex) { Note(baseDir, "error: " + ex.Message); }
                        }
                        wasDown = down;
                    }
                });
                t.IsBackground = true;
                t.Start();
            }
        }

        private static class FlashPatcher
        {
            [DllImport("psapi.dll", SetLastError = true)]
            private static extern bool EnumProcessModulesEx(IntPtr hProcess, [Out] IntPtr[] lphModule, uint cb, out uint lpcbNeeded, uint dwFilterFlag);

            [DllImport("psapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            private static extern uint GetModuleBaseNameW(IntPtr hProcess, IntPtr hModule, StringBuilder lpBaseName, uint nSize);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, int dwSize, out int lpNumberOfBytesRead);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, int nSize, out int lpNumberOfBytesWritten);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool VirtualProtectEx(IntPtr hProcess, IntPtr lpAddress, uint dwSize, uint flNewProtect, out uint lpflOldProtect);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool FlushInstructionCache(IntPtr hProcess, IntPtr lpBaseAddress, uint dwSize);

            private static IntPtr ToPtr(long addr)
            {
                return IntPtr.Size == 8 ? new IntPtr(addr) : new IntPtr(unchecked((int)addr));
            }

            public static bool TryPatch(IntPtr hProcess, Action<string> log)
            {
                IntPtr[] mods = new IntPtr[512];
                uint needed = 0;
                if (!EnumProcessModulesEx(hProcess, mods, (uint)(mods.Length * IntPtr.Size), out needed, 0x03))
                    return false;

                int count = (int)(needed / (uint)IntPtr.Size);
                if (count > mods.Length) count = mods.Length;

                long flashBase = 0;
                for (int i = 0; i < count; i++)
                {
                    StringBuilder sb = new StringBuilder(260);
                    if (GetModuleBaseNameW(hProcess, mods[i], sb, (uint)sb.Capacity) > 0 &&
                        string.Equals(sb.ToString(), "Flash.ocx", StringComparison.OrdinalIgnoreCase))
                    {
                        flashBase = mods[i].ToInt64();
                        break;
                    }
                }
                if (flashBase == 0) return false;

                byte[] buf = new byte[0x50];
                int rd = 0;
                IntPtr addr = ToPtr(flashBase + 0x6060A);
                if (!ReadProcessMemory(hProcess, addr, buf, buf.Length, out rd) || rd < 0x40)
                    return false;

                if (buf[6] == 0xEB && buf[0x2E] == 0x90 && buf[0x2F] == 0x90 && buf[0x3E] == 0xEB)
                    return true;

                if (buf[6] == 0x74 && buf[7] == 0x29 &&
                    buf[0x2E] == 0x75 && buf[0x2F] == 0xD9 &&
                    buf[0x3E] == 0x74 && buf[0x3F] == 0x1F)
                {
                    uint oldProt = 0;
                    uint dummy = 0;
                    int wr = 0;
                    if (!VirtualProtectEx(hProcess, addr, 0x50, 0x40, out oldProt))
                        return false;

                    WriteProcessMemory(hProcess, ToPtr(flashBase + 0x60610), new byte[] { 0xEB }, 1, out wr);
                    WriteProcessMemory(hProcess, ToPtr(flashBase + 0x60648), new byte[] { 0xEB }, 1, out wr);
                    WriteProcessMemory(hProcess, ToPtr(flashBase + 0x60638), new byte[] { 0x90, 0x90 }, 2, out wr);
                    VirtualProtectEx(hProcess, addr, 0x50, oldProt, out dummy);
                    FlushInstructionCache(hProcess, addr, 0x50);
                    log(string.Format("Patched Flash.ocx teardown hang at 0x{0:X8} (+0x60610/+0x60638/+0x60648)", flashBase));
                    return true;
                }

                log(string.Format("Flash.ocx loaded at 0x{0:X8} with different signature; skipping patch.", flashBase));
                return true;
            }
        }

        private static bool InjectDll(IntPtr hProcess, string dllPath, bool required, Action<string> log)
        {
            byte[] pathBytes = Encoding.ASCII.GetBytes(dllPath + "\0");
            IntPtr remoteMem = VirtualAllocEx(hProcess, IntPtr.Zero, (uint)pathBytes.Length, MEM_COMMIT_RESERVE, PAGE_READWRITE);
            if (remoteMem == IntPtr.Zero)
                throw new InvalidOperationException("VirtualAllocEx fallÃ³ para " + dllPath + ": " + Marshal.GetLastWin32Error());

            try
            {
                int written;
                if (!WriteProcessMemory(hProcess, remoteMem, pathBytes, pathBytes.Length, out written) || written != pathBytes.Length)
                    throw new InvalidOperationException("WriteProcessMemory fallÃ³ para " + dllPath + ": " + Marshal.GetLastWin32Error());

                IntPtr hKernel32 = GetModuleHandleA("kernel32.dll");
                IntPtr loadLibraryAddr = GetProcAddress(hKernel32, "LoadLibraryA");
                if (loadLibraryAddr == IntPtr.Zero)
                    throw new InvalidOperationException("No se encontrÃ³ kernel32!LoadLibraryA.");

                uint tid;
                IntPtr hThread = CreateRemoteThread(hProcess, IntPtr.Zero, 0, loadLibraryAddr, remoteMem, 0, out tid);
                if (hThread == IntPtr.Zero)
                    throw new InvalidOperationException("CreateRemoteThread fallÃ³ para " + dllPath + ": " + Marshal.GetLastWin32Error());

                try
                {
                    uint wait = WaitForSingleObject(hThread, 15000);
                    if (wait != 0)
                        throw new TimeoutException("Timeout esperando LoadLibraryA para " + dllPath + " (wait=" + wait + ")");

                    uint moduleBase;
                    GetExitCodeThread(hThread, out moduleBase);
                    if (moduleBase == 0)
                    {
                        string msg = "LoadLibraryA devolviÃ³ NULL para " + Path.GetFileName(dllPath);
                        if (required)
                            throw new InvalidOperationException(msg);

                        log("WARN: " + msg + " (continuando sin ella)");
                        return false;
                    }

                    log(string.Format("Injected {0} at 0x{1:X8}", Path.GetFileName(dllPath), moduleBase));
                    return true;
                }
                finally
                {
                    CloseHandle(hThread);
                }
            }
            finally
            {
                VirtualFreeEx(hProcess, remoteMem, 0, MEM_RELEASE);
            }
        }

        private static void PatchLocalhostChecks(IntPtr hProcess, Action<string> log)
        {
            const uint textStart = 0x00401000;
            const uint textEnd = 0x00844000;
            const int chunkSize = 0x10000;
            const int overlap = 64;

            byte[] isLocalSig = new byte[]
            {
                0xFF, 0x74, 0x24, 0x04, 0xE8, 0x0D, 0xFF, 0xFF, 0xFF, 0x84, 0xC0, 0x59, 0x75, 0x11,
                0xFF, 0x74, 0x24, 0x04, 0xE8, 0x35, 0xFF, 0xFF, 0xFF, 0x84, 0xC0, 0x59, 0x75, 0x03,
                0x33, 0xC0, 0xC3, 0x6A, 0x01, 0x58, 0xC3
            };

            var connectPatched = new HashSet<uint>();
            var isLocalPatched = new HashSet<uint>();

            byte[] buf = new byte[chunkSize + overlap];
            for (uint addr = textStart; addr < textEnd; addr += chunkSize)
            {
                int toRead = (int)Math.Min((uint)(chunkSize + overlap), textEnd - addr);
                int bytesRead;
                if (!ReadProcessMemory(hProcess, new IntPtr(unchecked((int)addr)), buf, toRead, out bytesRead) || bytesRead < 36)
                    continue;

                for (int i = 0; i <= bytesRead - 36; i++)
                {
                    if (MatchesAntiLoopback(buf, i))
                    {
                        uint patchVa = addr + (uint)(i + 16);
                        if (!connectPatched.Contains(patchVa) && PatchRemoteBytes(hProcess, patchVa, new byte[] { 0xEB }))
                        {
                            connectPatched.Add(patchVa);
                            log(string.Format("Patched anti-loopback check at 0x{0:X8} (75 -> EB)", patchVa));
                        }
                    }

                    if (i <= bytesRead - isLocalSig.Length && MatchesExact(buf, i, isLocalSig))
                    {
                        uint fnVa = addr + (uint)i;
                        if (!isLocalPatched.Contains(fnVa) && PatchRemoteBytes(hProcess, fnVa, new byte[] { 0x33, 0xC0, 0xC3 }))
                        {
                            isLocalPatched.Add(fnVa);
                            log(string.Format("Patched IsLocalIP check at 0x{0:X8} (return 0)", fnVa));
                        }
                    }
                }
            }

            if (connectPatched.Count == 0)
                log("WARN: No anti-loopback signatures found in Conquer.exe .text.");
            if (isLocalPatched.Count == 0)
                log("WARN: IsLocalIP signature not found in Conquer.exe .text.");
        }

        private static bool MatchesAntiLoopback(byte[] buf, int i)
        {
            return buf[i] == 0x0F && buf[i + 1] == 0xB6 && buf[i + 2] == 0x85
                && buf[i + 7] == 0x99 && buf[i + 8] == 0x6A && buf[i + 9] == 0x07
                && buf[i + 10] == 0x59 && buf[i + 11] == 0xF7 && buf[i + 12] == 0xF9
                && buf[i + 13] == 0x83 && buf[i + 14] == 0xFA && buf[i + 15] == 0x01
                && buf[i + 16] == 0x75 && buf[i + 17] == 0x6A
                && buf[i + 18] == 0x0F && buf[i + 19] == 0xB6 && buf[i + 20] == 0x85
                && buf[i + 25] == 0x99 && buf[i + 26] == 0x6A && buf[i + 27] == 0x17
                && buf[i + 28] == 0x59 && buf[i + 29] == 0xF7 && buf[i + 30] == 0xF9
                && buf[i + 31] == 0x83 && buf[i + 32] == 0xFA && buf[i + 33] == 0x0C
                && buf[i + 34] == 0x75 && buf[i + 35] == 0x58;
        }

        private static bool MatchesExact(byte[] buf, int offset, byte[] sig)
        {
            for (int j = 0; j < sig.Length; j++)
            {
                if (buf[offset + j] != sig[j])
                    return false;
            }
            return true;
        }

        private static bool PatchRemoteBytes(IntPtr hProcess, uint va, byte[] bytes)
        {
            IntPtr target = new IntPtr(unchecked((int)va));
            uint oldProt;
            if (!VirtualProtectEx(hProcess, target, (uint)bytes.Length, PAGE_EXECUTE_READWRITE, out oldProt))
                return false;

            int written;
            bool ok = WriteProcessMemory(hProcess, target, bytes, bytes.Length, out written) && written == bytes.Length;
            uint ignored;
            VirtualProtectEx(hProcess, target, (uint)bytes.Length, oldProt, out ignored);
            FlushInstructionCache(hProcess, target, (uint)bytes.Length);
            return ok;
        }

        private static void LogLatestClientDebug(string clientDir, Action<string> log)
        {
            try
            {
                string debugDir = Path.Combine(clientDir, "debug");
                if (!Directory.Exists(debugDir))
                    return;

                FileInfo latest = null;
                foreach (var fi in new DirectoryInfo(debugDir).GetFiles("*.log"))
                {
                    if (latest == null || fi.LastWriteTimeUtc > latest.LastWriteTimeUtc)
                        latest = fi;
                }

                if (latest == null)
                    return;

                string[] lines = File.ReadAllLines(latest.FullName);
                int start = Math.Max(0, lines.Length - 5);
                for (int i = start; i < lines.Length; i++)
                    log("debug(" + latest.Name + "): " + lines[i]);
            }
            catch (Exception ex)
            {
                log("WARN: No se pudo leer debug log: " + ex.Message);
            }
        }
    }
}

