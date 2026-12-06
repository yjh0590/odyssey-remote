using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

namespace OdysseyRemote
{
    class Program
    {
        [DllImport("user32.dll")]
        static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumDelegate lpfnEnum, IntPtr dwData);

        delegate bool MonitorEnumDelegate(IntPtr hMonitor, IntPtr hdcMonitor, ref Rect lprcMonitor, IntPtr dwData);

        [StructLayout(LayoutKind.Sequential)]
        struct Rect
        {
            public int left, top, right, bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szPhysicalMonitorDescription;
        }

        [DllImport("dxva2.dll", SetLastError = true)]
        static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, ref uint pdwNumberOfPhysicalMonitors);

        [DllImport("dxva2.dll", SetLastError = true)]
        static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMonitor, byte bVCPCode, ref uint pvct, ref uint pdwCurrentValue, ref uint pdwMaximumValue);

        [DllImport("dxva2.dll", SetLastError = true)]
        static extern bool SetVCPFeature(IntPtr hMonitor, byte bVCPCode, uint dwNewValue);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        struct MONITORINFOEX
        {
            public int cbSize;
            public Rect rcMonitor;
            public Rect rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        const uint MONITORINFOF_PRIMARY = 1;
        const byte VCP_BRIGHTNESS = 0x10;
        const byte VCP_CONTRAST = 0x12;
        const byte VCP_RESTORE_LUMINANCE = 0x04;
        const byte VCP_INPUT_SOURCE = 0x60;

        class TargetMonitorInfo
        {
            public IntPtr hPhysical;
            public PHYSICAL_MONITOR[] allPhys;
            public uint physCount;
            public int width;
            public int height;
            public bool isPrimary;
            public string deviceName;
        }

        // Picks the primary monitor. Falls back to another monitor only when it is the
        // single DDC/CI-capable one, so we never silently drive the wrong screen.
        static TargetMonitorInfo FindTargetMonitor(out string error)
        {
            List<TargetMonitorInfo> candidates = new List<TargetMonitorInfo>();

            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdcMon, ref Rect rc, IntPtr data) =>
            {
                MONITORINFOEX mi = new MONITORINFOEX();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
                GetMonitorInfo(hMon, ref mi);

                uint count = 0;
                if (GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, ref count) && count > 0)
                {
                    PHYSICAL_MONITOR[] phys = new PHYSICAL_MONITOR[count];
                    if (GetPhysicalMonitorsFromHMONITOR(hMon, count, phys))
                    {
                        TargetMonitorInfo info = new TargetMonitorInfo();
                        info.hPhysical = phys[0].hPhysicalMonitor;
                        info.allPhys = phys;
                        info.physCount = count;
                        info.width = rc.right - rc.left;
                        info.height = rc.bottom - rc.top;
                        info.isPrimary = (mi.dwFlags & MONITORINFOF_PRIMARY) != 0;
                        info.deviceName = mi.szDevice;
                        candidates.Add(info);
                    }
                }
                return true;
            }, IntPtr.Zero);

            TargetMonitorInfo chosen = candidates.Find(c => c.isPrimary);
            if (chosen == null && candidates.Count == 1) chosen = candidates[0];

            foreach (TargetMonitorInfo c in candidates)
            {
                if (c != chosen) DestroyPhysicalMonitors(c.physCount, c.allPhys);
            }

            if (chosen != null) error = null;
            else if (candidates.Count == 0) error = "No DDC/CI capable monitor found";
            else error = "Primary monitor has no DDC/CI and multiple other monitors exist";
            return chosen;
        }

        static string JsonStr(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        static void Error(string message)
        {
            Console.WriteLine("{\"error\":\"" + JsonStr(message) + "\"}");
        }

        static bool TryParseUInt(string raw, out uint value)
        {
            if (raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return uint.TryParse(raw.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
            return uint.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                PrintHelp();
                return 0;
            }

            string command = args[0].ToLowerInvariant();
            string findError;
            TargetMonitorInfo target = FindTargetMonitor(out findError);
            if (target == null)
            {
                Error(findError);
                return 1;
            }

            try
            {
                IntPtr hPhys = target.hPhysical;

                switch (command)
                {
                    case "status":
                    {
                        uint pvct = 0, curB = 0, maxB = 0;
                        bool bSuccess = GetVCPFeatureAndVCPFeatureReply(hPhys, VCP_BRIGHTNESS, ref pvct, ref curB, ref maxB);
                        uint curIn = 0, maxIn = 0;
                        bool inSuccess = GetVCPFeatureAndVCPFeatureReply(hPhys, VCP_INPUT_SOURCE, ref pvct, ref curIn, ref maxIn);
                        uint curC = 0, maxC = 0;
                        bool cSuccess = GetVCPFeatureAndVCPFeatureReply(hPhys, VCP_CONTRAST, ref pvct, ref curC, ref maxC);

                        Console.WriteLine(string.Format(
                            "{{\"success\":true,\"device\":\"{0}\",\"resolution\":\"{1}x{2}\",\"brightness\":{{\"current\":{3},\"max\":{4},\"supported\":{5}}},\"input\":{{\"current\":{6},\"currentHex\":\"0x{6:X2}\",\"supported\":{7}}},\"contrast\":{{\"current\":{8},\"max\":{9},\"supported\":{10}}}}}",
                            JsonStr(target.deviceName), target.width, target.height,
                            curB, maxB, bSuccess.ToString().ToLower(),
                            curIn, inSuccess.ToString().ToLower(),
                            curC, maxC, cSuccess.ToString().ToLower()
                        ));
                        return 0;
                    }

                    // MCCS 0x04: restore factory luminance/contrast. On the G50D's HDMI input this is
                    // the only DDC way to raise the backlight again (factory = brightness 50, contrast 50).
                    case "restore-luminance":
                    {
                        if (SetVCPFeature(hPhys, VCP_RESTORE_LUMINANCE, 1))
                        {
                            Console.WriteLine("{\"success\":true}");
                            return 0;
                        }
                        Error("Failed to restore factory luminance");
                        return 12;
                    }

                    case "set-contrast":
                    {
                        uint val = 0;
                        if (args.Length < 2 || !TryParseUInt(args[1], out val))
                        {
                            Error("Invalid contrast value");
                            return 3;
                        }
                        uint pvct = 0, curC = 0, maxC = 0;
                        GetVCPFeatureAndVCPFeatureReply(hPhys, VCP_CONTRAST, ref pvct, ref curC, ref maxC);
                        if (maxC > 0 && val > maxC) val = maxC;

                        if (SetVCPFeature(hPhys, VCP_CONTRAST, val))
                        {
                            Console.WriteLine(string.Format("{{\"success\":true,\"contrast\":{0},\"max\":{1}}}", val, maxC));
                            return 0;
                        }
                        Error("Failed to set contrast");
                        return 4;
                    }

                    case "get-brightness":
                    {
                        uint pvct = 0, curB = 0, maxB = 0;
                        if (GetVCPFeatureAndVCPFeatureReply(hPhys, VCP_BRIGHTNESS, ref pvct, ref curB, ref maxB))
                        {
                            Console.WriteLine(curB);
                            return 0;
                        }
                        Error("Failed to read brightness");
                        return 2;
                    }

                    case "set-brightness":
                    {
                        uint val = 0;
                        if (args.Length < 2 || !TryParseUInt(args[1], out val))
                        {
                            Error("Invalid brightness value");
                            return 3;
                        }
                        uint pvct = 0, curB = 0, maxB = 0;
                        GetVCPFeatureAndVCPFeatureReply(hPhys, VCP_BRIGHTNESS, ref pvct, ref curB, ref maxB);
                        if (maxB > 0 && val > maxB) val = maxB;

                        if (SetVCPFeature(hPhys, VCP_BRIGHTNESS, val))
                        {
                            Console.WriteLine(string.Format("{{\"success\":true,\"brightness\":{0},\"max\":{1}}}", val, maxB));
                            return 0;
                        }
                        Error("Failed to set brightness");
                        return 4;
                    }

                    case "brightness-up":
                    case "brightness-down":
                    {
                        uint step = 5;
                        uint s = 0;
                        if (args.Length >= 2 && TryParseUInt(args[1], out s)) step = s;

                        uint pvct = 0, curB = 0, maxB = 0;
                        if (!GetVCPFeatureAndVCPFeatureReply(hPhys, VCP_BRIGHTNESS, ref pvct, ref curB, ref maxB))
                        {
                            Error("Failed to read brightness");
                            return 5;
                        }

                        long nextVal = (long)curB + (command == "brightness-up" ? (long)step : -(long)step);
                        if (nextVal < 0) nextVal = 0;
                        if (maxB > 0 && nextVal > maxB) nextVal = maxB;

                        if (SetVCPFeature(hPhys, VCP_BRIGHTNESS, (uint)nextVal))
                        {
                            Console.WriteLine(string.Format("{{\"success\":true,\"brightness\":{0},\"max\":{1}}}", nextVal, maxB));
                            return 0;
                        }
                        Error("Failed to update brightness");
                        return 6;
                    }

                    case "get-input":
                    {
                        uint pvct = 0, curIn = 0, maxIn = 0;
                        if (GetVCPFeatureAndVCPFeatureReply(hPhys, VCP_INPUT_SOURCE, ref pvct, ref curIn, ref maxIn))
                        {
                            Console.WriteLine(string.Format("{{\"current\":{0},\"hex\":\"0x{0:X2}\"}}", curIn));
                            return 0;
                        }
                        Error("Failed to read input source");
                        return 7;
                    }

                    case "set-input":
                    {
                        if (args.Length < 2)
                        {
                            Error("Target input value required (e.g. 15 for DP, 5 for HDMI)");
                            return 8;
                        }

                        uint targetIn = 0;
                        if (!TryParseUInt(args[1], out targetIn))
                        {
                            Error("Invalid input value format");
                            return 9;
                        }

                        if (SetVCPFeature(hPhys, VCP_INPUT_SOURCE, targetIn))
                        {
                            Console.WriteLine(string.Format("{{\"success\":true,\"targetInput\":{0},\"targetHex\":\"0x{0:X2}\"}}", targetIn));
                            return 0;
                        }
                        Error("Failed to switch input source");
                        return 10;
                    }

                    default:
                        Error("Unknown command: " + command);
                        return 11;
                }
            }
            finally
            {
                DestroyPhysicalMonitors(target.physCount, target.allPhys);
            }
        }

        static void PrintHelp()
        {
            Console.WriteLine("Odyssey G50D Monitor Controller CLI");
            Console.WriteLine("Usage: MonitorControl.exe <command> [args]");
            Console.WriteLine("Commands:");
            Console.WriteLine("  status                 - Get monitor status (brightness, input)");
            Console.WriteLine("  get-brightness         - Get current brightness");
            Console.WriteLine("  set-brightness <val>   - Set brightness (0..50)");
            Console.WriteLine("  brightness-up [step]   - Increase brightness (default step: 5)");
            Console.WriteLine("  brightness-down [step] - Decrease brightness (default step: 5)");
            Console.WriteLine("  set-contrast <val>     - Set contrast (0..50)");
            Console.WriteLine("  restore-luminance      - Restore factory brightness/contrast (VCP 0x04)");
            Console.WriteLine("  get-input              - Get current input source code");
            Console.WriteLine("  set-input <code|hex>   - Switch input (e.g. 15 / 0x0F for DP/PC, 5 / 0x05 for HDMI)");
        }
    }
}
