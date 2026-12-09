// FoxConquer5517 - tipos de item que existen en el itemtype.dat del CLIENTE.
// El cliente no dibuja (ni deja tirar/vender/borrar) los items cuyo tipo no esta en su itemtype.dat.
// El archivo esta cifrado con TQ File Cipher (semilla 9527) y descifrado es texto "id@@nombre@@...".
using System;
using System.Collections.Generic;
using System.IO;

namespace MsgServer.Structures
{
    public static class ClientItems
    {
        private static HashSet<uint> _ids;
        private static bool _loaded;

        private static string FindFile()
        {
            var dirs = new List<string>();
            string env = Environment.GetEnvironmentVariable("QA_CLIENT_DIR");
            if (!string.IsNullOrWhiteSpace(env)) dirs.Add(env);
            dirs.Add(@"C:\Juegos\Cliente_limpio");
            foreach (var d in dirs)
            {
                string f = Path.Combine(d, "ini", "itemtype.dat");
                if (File.Exists(f)) return f;
            }
            return null;
        }

        /// <summary>Carga los ids del cliente. Devuelve false si no se encontro el archivo.</summary>
        public static bool Available
        {
            get { Load(); return _ids != null; }
        }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                string file = FindFile();
                if (file == null) return;
                byte[] data = File.ReadAllBytes(file);
                var key = new byte[128];
                uint state = 9527;
                for (int i = 0; i < 128; i++)
                {
                    ulong n = (ulong)state * 0x343FD + 0x269EC3;
                    state = (uint)(n & 0xFFFFFFFF);
                    key[i] = (byte)(((n >> 16) & 0x7FFF) % 256);
                }
                var ids = new HashSet<uint>();
                var sb = new System.Text.StringBuilder();
                bool first = true;
                for (int i = 0; i < data.Length; i++)
                {
                    int x = data[i] ^ key[i % 128];
                    int s = i % 8;
                    byte b = (byte)(((x >> s) | (x << (8 - s))) & 0xFF);
                    if (first)
                    {
                        if (b >= (byte)'0' && b <= (byte)'9') { sb.Append((char)b); continue; }
                        // fin del id (@) o cualquier otro caracter: cerrar y saltar hasta el fin de linea
                        if (sb.Length > 0 && uint.TryParse(sb.ToString(), out uint id)) ids.Add(id);
                        sb.Clear();
                        first = false;
                    }
                    if (b == (byte)'\n') first = true;
                }
                if (ids.Count > 1000) _ids = ids;
            }
            catch { _ids = null; }
        }

        /// <summary>True si el cliente conoce el tipo (o si no se pudo leer el archivo: no se filtra nada).</summary>
        public static bool Known(uint type)
        {
            Load();
            return _ids == null || _ids.Contains(type);
        }
    }
}
