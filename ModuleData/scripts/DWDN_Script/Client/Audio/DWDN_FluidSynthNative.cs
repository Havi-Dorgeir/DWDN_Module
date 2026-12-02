#if !SERVER
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DWDN_Script.Client.Audio
{
    /// <summary>
    /// Win64 P/Invoke bindings and explicit native DLL preloader for libfluidsynth-3.dll + sndfile.dll.
    /// Preloading by full path ensures Bannerlord resolves the DLLs from the module's
    /// bin/Win64_Shipping_Client folder even when the game process CWD is Bannerlord's root bin.
    /// </summary>
    internal static class DWDN_FluidSynthNative
    {
        private const string FluidLibName = "libfluidsynth-3.dll";
        private const string SndFileLibName = "sndfile.dll";

        internal const int FLUID_OK = 0;
        internal const int FLUID_FAILED = -1;

        private static readonly object LoadLock = new object();
        private static bool _loaded;
        private static string _loadedDirectory = "";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string lpLibFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandleW(string lpModuleName);

        internal static bool IsLoaded
        {
            get
            {
                lock (LoadLock)
                {
                    return _loaded || GetModuleHandleW(FluidLibName) != IntPtr.Zero;
                }
            }
        }

        internal static string LoadedDirectory
        {
            get
            {
                lock (LoadLock)
                {
                    return _loadedDirectory;
                }
            }
        }

        /// <summary>
        /// Ensures sndfile.dll and libfluidsynth-3.dll (x64) are loaded into the current process.
        /// Never throws DllNotFoundException; returns false with a diagnostic message on failure.
        /// </summary>
        internal static bool EnsureLoaded(string preferredBinDir, out string errorMessage)
        {
            errorMessage = string.Empty;

            if (!Environment.Is64BitProcess)
            {
                errorMessage = "FluidSynth native binaries require a 64-bit (x64) process.";
                return false;
            }

            lock (LoadLock)
            {
                if (_loaded || GetModuleHandleW(FluidLibName) != IntPtr.Zero)
                {
                    _loaded = true;
                    return true;
                }

                List<string> candidates = BuildCandidateDirectories(preferredBinDir);
                for (int i = 0; i < candidates.Count; i++)
                {
                    string dir = candidates[i];
                    string fluidPath = Path.Combine(dir, FluidLibName);
                    if (!File.Exists(fluidPath))
                    {
                        continue;
                    }

                    string sndPath = Path.Combine(dir, SndFileLibName);
                    if (File.Exists(sndPath) && GetModuleHandleW(SndFileLibName) == IntPtr.Zero)
                    {
                        IntPtr hSnd = LoadLibraryW(sndPath);
                        if (hSnd == IntPtr.Zero)
                        {
                            int err = Marshal.GetLastWin32Error();
                            errorMessage = string.Format(
                                "Failed to load '{0}' (Win32 error {1}: {2}).",
                                sndPath,
                                err,
                                new Win32Exception(err).Message);
                            return false;
                        }
                    }

                    IntPtr hFluid = LoadLibraryW(fluidPath);
                    if (hFluid == IntPtr.Zero)
                    {
                        int err = Marshal.GetLastWin32Error();
                        errorMessage = string.Format(
                            "Failed to load '{0}' (Win32 error {1}: {2}).",
                            fluidPath,
                            err,
                            new Win32Exception(err).Message);
                        return false;
                    }

                    _loaded = true;
                    _loadedDirectory = dir;
                    return true;
                }

                errorMessage = string.Format(
                    "'{0}' was not found in any search directory ({1}).",
                    FluidLibName,
                    string.Join("; ", candidates));
                return false;
            }
        }

        private static List<string> BuildCandidateDirectories(string preferredBinDir)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddIfValid(string path)
            {
                if (string.IsNullOrEmpty(path)) return;
                try
                {
                    string full = Path.GetFullPath(path);
                    if (seen.Add(full))
                    {
                        result.Add(full);
                    }
                }
                catch
                {
                    // Ignore malformed path candidate
                }
            }

            if (!string.IsNullOrEmpty(preferredBinDir))
            {
                AddIfValid(preferredBinDir);
                AddIfValid(Path.Combine(preferredBinDir, "bin", "Win64_Shipping_Client"));
            }

            try
            {
                string asmDir = Path.GetDirectoryName(typeof(DWDN_FluidSynthNative).Assembly.Location);
                AddIfValid(asmDir);
                if (!string.IsNullOrEmpty(asmDir))
                {
                    string modRootFromAsm = FindModuleRootUpwards(asmDir);
                    if (!string.IsNullOrEmpty(modRootFromAsm))
                    {
                        AddIfValid(Path.Combine(modRootFromAsm, "bin", "Win64_Shipping_Client"));
                    }
                }
            }
            catch
            {
                // Ignore dynamic/in-memory assembly location exceptions
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            AddIfValid(baseDir);
            if (!string.IsNullOrEmpty(baseDir))
            {
                string modRootFromBase = FindModuleRootUpwards(baseDir);
                if (!string.IsNullOrEmpty(modRootFromBase))
                {
                    AddIfValid(Path.Combine(modRootFromBase, "bin", "Win64_Shipping_Client"));
                }
            }

            return result;
        }

        internal static string FindModuleRootUpwards(string startDir)
        {
            if (string.IsNullOrEmpty(startDir)) return null;
            try
            {
                var dir = new DirectoryInfo(startDir);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "SubModule.xml")))
                    {
                        return dir.FullName;
                    }
                    dir = dir.Parent;
                }
            }
            catch
            {
                // Ignore inaccessible parent directories
            }
            return null;
        }

        internal static byte[] ToUtf8NullTerminated(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return new byte[] { 0 };
            }
            int byteCount = Encoding.UTF8.GetByteCount(value);
            byte[] buffer = new byte[byteCount + 1];
            Encoding.UTF8.GetBytes(value, 0, value.Length, buffer, 0);
            buffer[byteCount] = 0;
            return buffer;
        }

        // Settings
        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr new_fluid_settings();

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void delete_fluid_settings(IntPtr settings);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_settings_setstr(IntPtr settings, byte[] name, byte[] str);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_settings_setnum(IntPtr settings, byte[] name, double val);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_settings_setint(IntPtr settings, byte[] name, int val);

        // Synth
        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr new_fluid_synth(IntPtr settings);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void delete_fluid_synth(IntPtr synth);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_synth_sfload(IntPtr synth, byte[] filename, int resetPresets);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_synth_sfunload(IntPtr synth, int id, int resetPresets);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void fluid_synth_set_gain(IntPtr synth, float gain);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_synth_set_polyphony(IntPtr synth, int polyphony);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_synth_noteon(IntPtr synth, int chan, int key, int vel);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_synth_noteoff(IntPtr synth, int chan, int key);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_synth_cc(IntPtr synth, int chan, int ctrl, int val);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_synth_program_change(IntPtr synth, int chan, int program);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_synth_program_select(IntPtr synth, int chan, int sfontId, int bankNum, int presetNum);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_synth_pitch_bend(IntPtr synth, int chan, int val);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_synth_all_notes_off(IntPtr synth, int chan);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_synth_all_sounds_off(IntPtr synth, int chan);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int fluid_synth_write_float(
            IntPtr synth,
            int len,
            float[] lout,
            int loff,
            int lincr,
            float[] rout,
            int roff,
            int rincr);

        // Audio driver
        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr new_fluid_audio_driver(IntPtr settings, IntPtr synth);

        [DllImport(FluidLibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void delete_fluid_audio_driver(IntPtr driver);
    }
}
#endif
