namespace Loupedeck.T3RingsPlugin
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Runtime.InteropServices;
    using System.Text.Json.Nodes;
    using System.Threading;

    // The New Thread action does what T3 Code's sidebar button does: it brings the app forward and
    // runs the app's own `chat.new` command, which opens a draft (with the project picker when there
    // are several projects). Nothing reaches the server until the user sends the draft.
    public static class T3Desktop
    {
        public const String DefaultBinding = "mod+shift+o";

        public static String NewThread()
        {
            if (OperatingSystem.IsWindows())
            {
                return NewThreadWindows();
            }

            if (OperatingSystem.IsMacOS())
            {
                return NewThreadMac();
            }

            throw new T3Exception("The New Thread action needs the T3 Code desktop app on Windows or macOS.");
        }

        // ---------- Windows ----------

        private static String NewThreadWindows()
        {
            var hwnd = FindOrLaunchWindow();
            Focus(hwnd);

            var binding = ReadBinding();
            var (modifiers, key) = ParseWindowsBinding(binding);
            SendWindows(modifiers, key);
            return "New thread";
        }

        private static IntPtr FindOrLaunchWindow()
        {
            var names = T3App.ProcessNames.Length > 0 ? T3App.ProcessNames : new[] { "T3 Code", "T3 Code (Nightly)" };
            var hwnd = FindWindow(names);
            if (hwnd != IntPtr.Zero)
            {
                return hwnd;
            }

            var exe = T3App.ExecutablePath();
            if (String.IsNullOrEmpty(exe))
            {
                throw new T3Exception("T3 Code isn't installed on this computer. Open it once, or pair a machine that has it.");
            }

            try
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                throw new T3Exception($"Couldn't start T3 Code: {ex.Message}");
            }

            for (var attempt = 0; attempt < 40; attempt++)
            {
                Thread.Sleep(250);
                hwnd = FindWindow(names);
                if (hwnd != IntPtr.Zero)
                {
                    // A freshly started window needs the renderer to hydrate before it accepts shortcuts.
                    Thread.Sleep(1200);
                    return hwnd;
                }
            }

            throw new T3Exception("T3 Code started but its window didn't appear.");
        }

        private static IntPtr FindWindow(String[] processNames)
        {
            var found = IntPtr.Zero;
            var visited = new HashSet<Int32>();
            foreach (var name in processNames)
            {
                foreach (var process in Process.GetProcessesByName(name))
                {
                    using (process)
                    {
                        if (!visited.Add(process.Id))
                        {
                            continue;
                        }

                        found = FindTopLevelWindow(process.Id);
                        if (found != IntPtr.Zero)
                        {
                            return found;
                        }
                    }
                }
            }

            return found;
        }

        private delegate Boolean EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern Boolean EnumWindows(EnumWindowsProc callback, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern UInt32 GetWindowThreadProcessId(IntPtr hwnd, out UInt32 processId);

        [DllImport("user32.dll")]
        private static extern Boolean IsWindowVisible(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hwnd, UInt32 command);

        [DllImport("user32.dll")]
        private static extern Int32 GetWindowTextLength(IntPtr hwnd);

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public Int32 Left;
            public Int32 Top;
            public Int32 Right;
            public Int32 Bottom;
        }

        [DllImport("user32.dll")]
        private static extern Boolean GetWindowRect(IntPtr hwnd, out Rect rect);

        private const UInt32 GW_OWNER = 4;

        // The main window is the largest visible top-level window of the process; preview PiP windows
        // and dialogs are smaller, so a "new thread" shortcut can't land in one of them.
        private static IntPtr FindTopLevelWindow(Int32 processId)
        {
            var found = IntPtr.Zero;
            var largest = 0L;
            EnumWindowsProc callback = (hwnd, _) =>
            {
                UInt32 owner;
                GetWindowThreadProcessId(hwnd, out owner);
                if (owner != processId || !IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero)
                {
                    return true;
                }

                if (GetWindowTextLength(hwnd) == 0 || !GetWindowRect(hwnd, out var rect))
                {
                    return true;
                }

                var area = (Int64)Math.Max(0, rect.Right - rect.Left) * Math.Max(0, rect.Bottom - rect.Top);
                if (area > largest)
                {
                    largest = area;
                    found = hwnd;
                }

                return true;
            };

            EnumWindows(callback, IntPtr.Zero);
            GC.KeepAlive(callback);
            return found;
        }

        private const Int32 SW_RESTORE = 9;

        [DllImport("user32.dll")]
        private static extern Boolean ShowWindow(IntPtr hwnd, Int32 command);

        [DllImport("user32.dll")]
        private static extern Boolean IsIconic(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern Boolean SetForegroundWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern Boolean BringWindowToTop(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern Boolean AttachThreadInput(UInt32 attach, UInt32 attachTo, Boolean doAttach);

        [DllImport("kernel32.dll")]
        private static extern UInt32 GetCurrentThreadId();

        private static void Focus(IntPtr hwnd)
        {
            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, SW_RESTORE);
            }

            if (GetForegroundWindow() != hwnd)
            {
                // Windows only lets the process that owns the foreground hand it over; joining that
                // thread briefly is the standard way to bring a window forward from a background service.
                var foreground = GetForegroundWindow();
                var foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, out var _);
                var current = GetCurrentThreadId();
                var attached = foregroundThread != 0 && foregroundThread != current && AttachThreadInput(current, foregroundThread, true);
                try
                {
                    SetForegroundWindow(hwnd);
                    BringWindowToTop(hwnd);
                }
                finally
                {
                    if (attached)
                    {
                        AttachThreadInput(current, foregroundThread, false);
                    }
                }
            }

            Thread.Sleep(180);
            if (GetForegroundWindow() != hwnd)
            {
                throw new T3Exception("Couldn't bring T3 Code to the front. Click its window once and try again.");
            }
        }

        private const UInt32 KEYEVENTF_KEYUP = 2;

        [DllImport("user32.dll")]
        private static extern void keybd_event(Byte key, Byte scan, UInt32 flags, UIntPtr extraInfo);

        private static void SendWindows(Byte[] modifiers, Byte key)
        {
            foreach (var modifier in modifiers)
            {
                keybd_event(modifier, 0, 0, UIntPtr.Zero);
                Thread.Sleep(12);
            }

            keybd_event(key, 0, 0, UIntPtr.Zero);
            Thread.Sleep(18);
            keybd_event(key, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            Thread.Sleep(12);

            for (var index = modifiers.Length - 1; index >= 0; index--)
            {
                keybd_event(modifiers[index], 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                Thread.Sleep(12);
            }
        }

        // ---------- the app's own new-thread binding ----------

        private static String ReadBinding()
        {
            var binding = DefaultBinding;
            var path = Path.Combine(T3App.DataDirectory(), "userdata", "keybindings.json");
            if (!File.Exists(path))
            {
                return binding;
            }

            try
            {
                if (JsonNode.Parse(File.ReadAllText(path)) is JsonArray rules)
                {
                    var keys = new List<String>();
                    foreach (var rule in rules)
                    {
                        if (rule?["command"]?.GetValue<String>() == "chat.new")
                        {
                            var key = rule["key"]?.GetValue<String>();
                            if (!String.IsNullOrWhiteSpace(key))
                            {
                                keys.Add(key);
                            }
                        }
                    }

                    // Both `mod+n` and `mod+shift+o` default to chat.new; prefer the one that isn't
                    // also terminal.new when a terminal has focus, so a press can't open a terminal.
                    binding = keys.LastOrDefault(key => !IsPlainNewThreadKey(key)) ?? keys.LastOrDefault() ?? binding;
                }
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, "Couldn't read T3 Code keybindings; using the default new-thread shortcut.");
            }

            return binding;
        }

        private static Boolean IsPlainNewThreadKey(String binding)
        {
            var parts = binding.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(value => value.ToLowerInvariant()).ToArray();
            return parts.Length == 2 && (parts[0] == "mod" || parts[0] == "ctrl" || parts[0] == "control") && parts[1] == "n";
        }

        private static (Byte[] Modifiers, Byte Key) ParseWindowsBinding(String binding)
        {
            if (String.IsNullOrWhiteSpace(binding))
            {
                throw new T3Exception("Assign a shortcut to \"New thread\" (chat.new) in T3 Code Settings → Keybindings.");
            }

            var parts = binding.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var key = KeyCode(parts[^1]);
            if (key == 0)
            {
                throw new T3Exception($"T3 Rings can't send the \"{binding}\" shortcut.");
            }

            var modifiers = new List<Byte>();
            foreach (var part in parts[..^1].Select(value => value.ToLowerInvariant()))
            {
                switch (part)
                {
                    case "mod":
                    case "ctrl":
                    case "control":
                        if (!modifiers.Contains(0x11))
                        {
                            modifiers.Add(0x11);
                        }

                        break;
                    case "alt":
                    case "option":
                        if (!modifiers.Contains(0x12))
                        {
                            modifiers.Add(0x12);
                        }

                        break;
                    case "shift":
                        if (!modifiers.Contains(0x10))
                        {
                            modifiers.Add(0x10);
                        }

                        break;
                    case "cmd":
                    case "meta":
                    case "super":
                    case "win":
                        if (!modifiers.Contains(0x5B))
                        {
                            modifiers.Add(0x5B);
                        }

                        break;
                }
            }

            return (modifiers.ToArray(), key);
        }

        private static Byte KeyCode(String key)
        {
            var name = key.ToLowerInvariant();
            if (name.Length == 1)
            {
                var character = name[0];
                if (character >= 'a' && character <= 'z')
                {
                    return (Byte)(0x41 + (character - 'a'));
                }

                if (character >= '0' && character <= '9')
                {
                    return (Byte)(0x30 + (character - '0'));
                }

                return character switch
                {
                    ' ' => 0x20,
                    '-' => 0xBD,
                    '=' => 0xBB,
                    '[' => 0xDB,
                    ']' => 0xDD,
                    '\\' => 0xDC,
                    ';' => 0xBA,
                    '\'' => 0xDE,
                    ',' => 0xBC,
                    '.' => 0xBE,
                    '/' => 0xBF,
                    '`' => 0xC0,
                    _ => 0,
                };
            }

            if (name.Length >= 2 && name[0] == 'f' && Int32.TryParse(name[1..], out var function) && function >= 1 && function <= 24)
            {
                return (Byte)(0x70 + function - 1);
            }

            return name switch
            {
                "enter" or "return" => 0x0D,
                "tab" => 0x09,
                "escape" or "esc" => 0x1B,
                "space" => 0x20,
                "backspace" => 0x08,
                "delete" or "del" => 0x2E,
                "insert" => 0x2D,
                "home" => 0x24,
                "end" => 0x23,
                "pageup" or "page-up" => 0x21,
                "pagedown" or "page-down" => 0x22,
                "up" or "arrowup" => 0x26,
                "down" or "arrowdown" => 0x28,
                "left" or "arrowleft" => 0x25,
                "right" or "arrowright" => 0x27,
                _ => 0,
            };
        }

        // ---------- macOS ----------

        private static String NewThreadMac()
        {
            var binding = ReadBinding();
            var parts = binding.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length < 2)
            {
                throw new T3Exception("Assign a shortcut to \"New thread\" (chat.new) in T3 Code Settings → Keybindings.");
            }

            var key = parts[^1].ToLowerInvariant();
            if (key.Length != 1 || !((key[0] >= 'a' && key[0] <= 'z') || (key[0] >= '0' && key[0] <= '9')))
            {
                throw new T3Exception($"T3 Rings can't send the \"{binding}\" shortcut to T3 Code on macOS yet.");
            }

            var modifiers = new List<String>();
            foreach (var part in parts[..^1].Select(value => value.ToLowerInvariant()))
            {
                switch (part)
                {
                    case "mod":
                    case "cmd":
                    case "meta":
                    case "super":
                        modifiers.Add("command down");
                        break;
                    case "ctrl":
                    case "control":
                        modifiers.Add("control down");
                        break;
                    case "alt":
                    case "option":
                        modifiers.Add("option down");
                        break;
                    case "shift":
                        modifiers.Add("shift down");
                        break;
                }
            }

            var script = $"tell application id \"{T3App.BundleId}\" to activate\n"
                + "delay 0.2\n"
                + $"tell application \"System Events\" to keystroke \"{key}\" using {{{String.Join(", ", modifiers)}}}";

            var start = new ProcessStartInfo("osascript")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            start.ArgumentList.Add("-e");
            start.ArgumentList.Add(script);

            using var process = Process.Start(start) ?? throw new T3Exception("Couldn't run the macOS shortcut.");
            if (!process.WaitForExit(5000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Already gone.
                }

                throw new T3Exception("macOS didn't answer the shortcut in time.");
            }

            if (process.ExitCode != 0)
            {
                throw new T3Exception("macOS didn't allow the shortcut. Give T3 Rings Accessibility permission in System Settings.");
            }

            return "New thread";
        }
    }
}
