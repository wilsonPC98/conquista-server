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
                string err = "No se encontró el ejecutable del cliente: " + exePath;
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
                string err = "CreateProcessW falló con error Win32 " + winErr;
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
                    throw new InvalidOperationException("GetThreadContext inicial falló: " + Marshal.GetLastWin32Error());

                // On 32-bit Windows CREATE_SUSPENDED, Eax holds the image EntryPoint VA while
                // Eip starts at ntdll!RtlUserThreadStart. Parking an EB FE loop at EntryPoint
                // lets Windows complete ntdll/kernel32 loader initialization safely before
                // executing Conquer.exe code.
                entryAddress = new IntPtr(unchecked((int)ctx.Eax));
                appendLog(string.Format("Process PID={0}, Initial EIP=0x{1:X8}, EntryPoint(EAX)=0x{2:X8}",
                    pi.dwProcessId, ctx.Eip, ctx.Eax));

                int bytesRead;
                if (!ReadProcessMemory(pi.hProcess, entryAddress, originalBytes, 2, out bytesRead) || bytesRead != 2)
                    throw new InvalidOperationException("ReadProcessMemory en EntryPoint falló: " + Marshal.GetLastWin32Error());

                if (!VirtualProtectEx(pi.hProcess, entryAddress, 2, PAGE_EXECUTE_READWRITE, out oldProtect))
                    throw new InvalidOperationException("VirtualProtectEx falló: " + Marshal.GetLastWin32Error());

                byte[] infiniteLoop = new byte[] { 0xEB, 0xFE };
                int bytesWritten;
                if (!WriteProcessMemory(pi.hProcess, entryAddress, infiniteLoop, 2, out bytesWritten) || bytesWritten != 2)
                    throw new InvalidOperationException("WriteProcessMemory(EB FE) falló: " + Marshal.GetLastWin32Error());

                FlushInstructionCache(pi.hProcess, entryAddress, 2);
                parked = true;

                if (ResumeThread(pi.hThread) < 0)
                    throw new InvalidOperationException("ResumeThread(init) falló: " + Marshal.GetLastWin32Error());

                var sw = Stopwatch.StartNew();
                bool reachedEntry = false;
                while (sw.ElapsedMilliseconds < 10000)
                {
                    Thread.Sleep(5);
                    if (SuspendThread(pi.hThread) < 0)
                        throw new InvalidOperationException("SuspendThread(poll) falló: " + Marshal.GetLastWin32Error());

                    ctx.ContextFlags = CONTEXT_FULL_X86;
                    if (!GetThreadContext(pi.hThread, ref ctx))
                    {
                        ResumeThread(pi.hThread);
                        throw new InvalidOperationException("GetThreadContext(poll) falló: " + Marshal.GetLastWin32Error());
                    }

                    if (ctx.Eip == unchecked((uint)entryAddress.ToInt32()))
                    {
                        reachedEntry = true;
                        break;
                    }

                    ResumeThread(pi.hThread);
                }

                if (!reachedEntry)
                    throw new TimeoutException("Conquer.exe no alcanzó el EntryPoint antes de 10s (último EIP=0x" + ctx.Eip.ToString("X8") + ").");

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

                // Restore EntryPoint bytes before resuming main thread.
                if (!WriteProcessMemory(pi.hProcess, entryAddress, originalBytes, 2, out bytesWritten) || bytesWritten != 2)
                    throw new InvalidOperationException("Restaurar bytes de EntryPoint falló: " + Marshal.GetLastWin32Error());

                uint ignored;
                VirtualProtectEx(pi.hProcess, entryAddress, 2, oldProtect, out ignored);
                FlushInstructionCache(pi.hProcess, entryAddress, 2);
                parked = false;

                if (ResumeThread(pi.hThread) < 0)
                    throw new InvalidOperationException("ResumeThread(final) falló: " + Marshal.GetLastWin32Error());

                appendLog("Resumed Conquer.exe cleanly. Injected DLLs: " + string.Join(", ", injected.ToArray()));
                if (interactiveDialog)
                {
                    var runSw = Stopwatch.StartNew();
                    WaitForSingleObject(pi.hProcess, INFINITE);
                    uint procExit = 0;
                    GetExitCodeProcess(pi.hProcess, out procExit);
                    appendLog(string.Format("Conquer.exe exited with code 0x{0:X8} after {1} ms.", procExit, runSw.ElapsedMilliseconds));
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

        private static bool InjectDll(IntPtr hProcess, string dllPath, bool required, Action<string> log)
        {
            byte[] pathBytes = Encoding.ASCII.GetBytes(dllPath + "\0");
            IntPtr remoteMem = VirtualAllocEx(hProcess, IntPtr.Zero, (uint)pathBytes.Length, MEM_COMMIT_RESERVE, PAGE_READWRITE);
            if (remoteMem == IntPtr.Zero)
                throw new InvalidOperationException("VirtualAllocEx falló para " + dllPath + ": " + Marshal.GetLastWin32Error());

            try
            {
                int written;
                if (!WriteProcessMemory(hProcess, remoteMem, pathBytes, pathBytes.Length, out written) || written != pathBytes.Length)
                    throw new InvalidOperationException("WriteProcessMemory falló para " + dllPath + ": " + Marshal.GetLastWin32Error());

                IntPtr hKernel32 = GetModuleHandleA("kernel32.dll");
                IntPtr loadLibraryAddr = GetProcAddress(hKernel32, "LoadLibraryA");
                if (loadLibraryAddr == IntPtr.Zero)
                    throw new InvalidOperationException("No se encontró kernel32!LoadLibraryA.");

                uint tid;
                IntPtr hThread = CreateRemoteThread(hProcess, IntPtr.Zero, 0, loadLibraryAddr, remoteMem, 0, out tid);
                if (hThread == IntPtr.Zero)
                    throw new InvalidOperationException("CreateRemoteThread falló para " + dllPath + ": " + Marshal.GetLastWin32Error());

                try
                {
                    uint wait = WaitForSingleObject(hThread, 15000);
                    if (wait != 0)
                        throw new TimeoutException("Timeout esperando LoadLibraryA para " + dllPath + " (wait=" + wait + ")");

                    uint moduleBase;
                    GetExitCodeThread(hThread, out moduleBase);
                    if (moduleBase == 0)
                    {
                        string msg = "LoadLibraryA devolvió NULL para " + Path.GetFileName(dllPath);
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
    }
}
