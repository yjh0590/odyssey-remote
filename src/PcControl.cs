using System;
using System.Runtime.InteropServices;
using System.Text;

namespace OdysseyRemote
{
    // Windows Core Audio COM interfaces (only the members we call, in vtable order)
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROPERTYKEY
    {
        public Guid fmtid;
        public int pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROPVARIANT
    {
        public ushort vt;
        public ushort reserved1, reserved2, reserved3;
        public IntPtr value;
        public IntPtr value2;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    // Undocumented but stable since Windows 7; the standard way to change the default audio device
    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    class PolicyConfigClient { }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(IntPtr a, IntPtr b);
        [PreserveSig] int GetDeviceFormat(IntPtr a, int b, IntPtr c);
        [PreserveSig] int ResetDeviceFormat(IntPtr a);
        [PreserveSig] int SetDeviceFormat(IntPtr a, IntPtr b, IntPtr c);
        [PreserveSig] int GetProcessingPeriod(IntPtr a, int b, IntPtr c, IntPtr d);
        [PreserveSig] int SetProcessingPeriod(IntPtr a, IntPtr b);
        [PreserveSig] int GetShareMode(IntPtr a, IntPtr b);
        [PreserveSig] int SetShareMode(IntPtr a, IntPtr b);
        [PreserveSig] int GetPropertyValue(IntPtr a, int b, IntPtr c, IntPtr d);
        [PreserveSig] int SetPropertyValue(IntPtr a, int b, IntPtr c, IntPtr d);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    class PcControl
    {
        [DllImport("user32.dll")]
        static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extraInfo);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool LockWorkStation();

        [DllImport("powrprof.dll", SetLastError = true)]
        static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

        [DllImport("user32.dll")]
        static extern int SetDisplayConfig(uint numPathArrayElements, IntPtr pathArray, uint numModeInfoArrayElements, IntPtr modeInfoArray, uint flags);

        const int E_RENDER = 0;
        const int E_MULTIMEDIA = 1;
        const int CLSCTX_ALL = 23;

        const byte VK_MEDIA_NEXT_TRACK = 0xB0;
        const byte VK_MEDIA_PREV_TRACK = 0xB1;
        const byte VK_MEDIA_PLAY_PAUSE = 0xB3;
        const uint KEYEVENTF_EXTENDEDKEY = 0x1;
        const uint KEYEVENTF_KEYUP = 0x2;

        const uint SDC_TOPOLOGY_INTERNAL = 0x1;
        const uint SDC_TOPOLOGY_CLONE = 0x2;
        const uint SDC_TOPOLOGY_EXTEND = 0x4;
        const uint SDC_VALIDATE = 0x40;
        const uint SDC_APPLY = 0x80;

        const int DEVICE_STATE_ACTIVE = 1;
        static PROPERTYKEY PKEY_FRIENDLY_NAME = new PROPERTYKEY { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 14 };

        static IMMDevice DefaultDevice()
        {
            IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            IMMDevice device;
            Check(enumerator.GetDefaultAudioEndpoint(E_RENDER, E_MULTIMEDIA, out device), "No default audio output device");
            return device;
        }

        static string DeviceName(IMMDevice device)
        {
            IPropertyStore store;
            if (device.OpenPropertyStore(0, out store) != 0) return "";
            PROPVARIANT pv;
            if (store.GetValue(ref PKEY_FRIENDLY_NAME, out pv) != 0 || pv.vt != 31 /* VT_LPWSTR */) return "";
            return Marshal.PtrToStringUni(pv.value);
        }

        // Active output devices as a JSON array, marking the current default
        static string DevicesJson()
        {
            string defaultId;
            DefaultDevice().GetId(out defaultId);

            IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            IMMDeviceCollection devices;
            Check(enumerator.EnumAudioEndpoints(E_RENDER, DEVICE_STATE_ACTIVE, out devices), "Cannot list audio devices");
            uint count;
            devices.GetCount(out count);

            StringBuilder sb = new StringBuilder("[");
            for (uint i = 0; i < count; i++)
            {
                IMMDevice device;
                if (devices.Item(i, out device) != 0) continue;
                string id;
                device.GetId(out id);
                if (sb.Length > 1) sb.Append(',');
                sb.Append("{\"id\":\"").Append(Json(id)).Append("\",\"name\":\"").Append(Json(DeviceName(device)))
                  .Append("\",\"default\":").Append(id == defaultId ? "true" : "false").Append('}');
            }
            return sb.Append(']').ToString();
        }

        static void SetDefaultDevice(string id)
        {
            IPolicyConfig policy = (IPolicyConfig)new PolicyConfigClient();
            for (int role = 0; role < 3; role++) // console, multimedia, communications
                Check(policy.SetDefaultEndpoint(id, role), "Cannot switch audio device");
        }

        static string Json(string s)
        {
            return (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        static IAudioEndpointVolume GetVolume()
        {
            IMMDevice device = DefaultDevice();
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            object iface;
            Check(device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out iface), "Cannot open audio volume control");
            return (IAudioEndpointVolume)iface;
        }

        static void Check(int hr, string message)
        {
            if (hr != 0) throw new Exception(message + " (0x" + hr.ToString("X8") + ")");
        }

        static void PrintVolume(IAudioEndpointVolume vol)
        {
            float level;
            bool muted;
            Check(vol.GetMasterVolumeLevelScalar(out level), "Cannot read volume");
            Check(vol.GetMute(out muted), "Cannot read mute state");
            Console.WriteLine(string.Format("{{\"success\":true,\"volume\":{0},\"muted\":{1}}}",
                (int)Math.Round(level * 100), muted ? "true" : "false"));
        }

        static void SetVolumePercent(IAudioEndpointVolume vol, int percent)
        {
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            Guid ctx = Guid.Empty;
            Check(vol.SetMasterVolumeLevelScalar(percent / 100f, ref ctx), "Cannot set volume");
        }

        static int CurrentPercent(IAudioEndpointVolume vol)
        {
            float level;
            Check(vol.GetMasterVolumeLevelScalar(out level), "Cannot read volume");
            return (int)Math.Round(level * 100);
        }

        static int ParseInt(string[] args, int index, int fallback, int min, int max)
        {
            if (args.Length <= index) return fallback;
            int v;
            if (!int.TryParse(args[index], out v) || v < min || v > max)
                throw new Exception("Number must be between " + min + " and " + max);
            return v;
        }

        static void PressKey(byte vk)
        {
            keybd_event(vk, 0, KEYEVENTF_EXTENDEDKEY, UIntPtr.Zero);
            keybd_event(vk, 0, KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP, UIntPtr.Zero);
        }

        static void Ok()
        {
            Console.WriteLine("{\"success\":true}");
        }

        static void Error(string message)
        {
            Console.WriteLine("{\"error\":\"" + message.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}");
        }

        static int Main(string[] args)
        {
            // Device names can be Korean; the Node server reads stdout as UTF-8 (no BOM)
            Console.OutputEncoding = new UTF8Encoding(false);

            if (args.Length == 0)
            {
                PrintHelp();
                return 0;
            }

            try
            {
                string command = args[0].ToLowerInvariant();
                string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "";

                switch (command)
                {
                    case "volume":
                        PrintVolume(GetVolume());
                        return 0;

                    // Volume, mute and output devices in one call (used by status polling)
                    case "status":
                    {
                        IAudioEndpointVolume vol = GetVolume();
                        float level;
                        bool muted;
                        Check(vol.GetMasterVolumeLevelScalar(out level), "Cannot read volume");
                        Check(vol.GetMute(out muted), "Cannot read mute state");
                        Console.WriteLine(string.Format("{{\"success\":true,\"volume\":{0},\"muted\":{1},\"devices\":{2}}}",
                            (int)Math.Round(level * 100), muted ? "true" : "false", DevicesJson()));
                        return 0;
                    }

                    case "audio-devices":
                        Console.WriteLine("{\"success\":true,\"devices\":" + DevicesJson() + "}");
                        return 0;

                    case "audio-set":
                        if (args.Length < 2) throw new Exception("Use: audio-set <device id>");
                        SetDefaultDevice(args[1]);
                        Console.WriteLine("{\"success\":true,\"devices\":" + DevicesJson() + "}");
                        return 0;

                    case "volume-set":
                    {
                        IAudioEndpointVolume vol = GetVolume();
                        SetVolumePercent(vol, ParseInt(args, 1, -1, 0, 100));
                        PrintVolume(vol);
                        return 0;
                    }

                    case "volume-up":
                    case "volume-down":
                    {
                        IAudioEndpointVolume vol = GetVolume();
                        int step = ParseInt(args, 1, 2, 1, 100);
                        SetVolumePercent(vol, CurrentPercent(vol) + (command == "volume-up" ? step : -step));
                        PrintVolume(vol);
                        return 0;
                    }

                    case "mute":
                    {
                        IAudioEndpointVolume vol = GetVolume();
                        bool muted;
                        Check(vol.GetMute(out muted), "Cannot read mute state");
                        bool next;
                        if (sub == "on") next = true;
                        else if (sub == "off") next = false;
                        else if (sub == "toggle") next = !muted;
                        else throw new Exception("Use: mute on|off|toggle");
                        Guid ctx = Guid.Empty;
                        Check(vol.SetMute(next, ref ctx), "Cannot set mute");
                        PrintVolume(vol);
                        return 0;
                    }

                    case "media":
                        if (sub == "play-pause") PressKey(VK_MEDIA_PLAY_PAUSE);
                        else if (sub == "next") PressKey(VK_MEDIA_NEXT_TRACK);
                        else if (sub == "prev") PressKey(VK_MEDIA_PREV_TRACK);
                        else throw new Exception("Use: media play-pause|next|prev");
                        Ok();
                        return 0;

                    case "lock":
                        if (!LockWorkStation()) throw new Exception("Lock failed (" + Marshal.GetLastWin32Error() + ")");
                        Ok();
                        return 0;

                    case "sleep":
                        // Returns after the PC wakes up again
                        if (!SetSuspendState(false, false, false)) throw new Exception("Sleep failed (" + Marshal.GetLastWin32Error() + ")");
                        Ok();
                        return 0;

                    case "display":
                    {
                        uint topology;
                        if (sub == "extend") topology = SDC_TOPOLOGY_EXTEND;
                        else if (sub == "clone") topology = SDC_TOPOLOGY_CLONE;
                        else if (sub == "internal") topology = SDC_TOPOLOGY_INTERNAL;
                        else throw new Exception("Use: display extend|clone|internal [--validate]");
                        bool validateOnly = args.Length > 2 && args[2] == "--validate";
                        int rc = SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, topology | (validateOnly ? SDC_VALIDATE : SDC_APPLY));
                        if (rc != 0) throw new Exception("Display change failed (" + rc + ")");
                        Ok();
                        return 0;
                    }

                    default:
                        Error("Unknown command: " + command);
                        return 11;
                }
            }
            catch (Exception e)
            {
                Error(e.Message);
                return 1;
            }
        }

        static void PrintHelp()
        {
            Console.WriteLine("Odyssey Remote PC Controller CLI");
            Console.WriteLine("Usage: PcControl.exe <command> [args]");
            Console.WriteLine("Commands:");
            Console.WriteLine("  status                         - Volume, mute state and output devices");
            Console.WriteLine("  audio-devices                  - List active output devices");
            Console.WriteLine("  audio-set <device id>          - Make a device the default output");
            Console.WriteLine("  volume                         - Get master volume (0..100) and mute state");
            Console.WriteLine("  volume-set <0..100>            - Set master volume");
            Console.WriteLine("  volume-up [step]               - Raise volume (default step: 2)");
            Console.WriteLine("  volume-down [step]             - Lower volume (default step: 2)");
            Console.WriteLine("  mute on|off|toggle             - Mute control");
            Console.WriteLine("  media play-pause|next|prev     - Send a media key");
            Console.WriteLine("  lock                           - Lock the PC");
            Console.WriteLine("  sleep                          - Put the PC to sleep");
            Console.WriteLine("  display extend|clone|internal  - Same as Win+P (internal = PC screen only)");
        }
    }
}
